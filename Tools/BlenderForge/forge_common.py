"""Shared library for the Aetherfall Blender 5.x forge (Step 1).

Everything here runs inside headless Blender:  blender --background --factory-startup --python <script> -- <args>
The purchased packs are only ever read. All output goes to Assets/_Aetherfall/Art and Library/AetherfallForgeCache.

Conventions
  1 Blender unit = 1 m, 1 board tile = 2.0 m, Z up, models face -Y (which becomes +Z forward in Unity).
  FBX -> Unity maps a Blender point (x, y, z) to (-x, z, -y).
  Texture sets are URP Lit: _Albedo (sRGB, A = cut-out), _Normal (OpenGL +Y), _MaskMap (linear: R metallic <= 0.65,
  G ambient occlusion, B cavity, A smoothness 0.18..0.48), optional _Emission (sRGB).
"""
import bpy, bmesh, sys, os, json, math, time, zlib, struct
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
VAULT = os.environ.get('AETHERFALL_VAULT', r'G:\My Drive\Dunch Website\Assets for Claude\Assets for Claude')
CACHE = os.path.join(ROOT, 'Library', 'AetherfallForgeCache')
SRC = os.path.join(CACHE, 'vault')                      # disposable local copy of the vault (see run_forge.py sync)
ART = os.path.join(ROOT, 'Assets', '_Aetherfall', 'Art')
FRAG = os.path.join(CACHE, 'catalog')                   # one json fragment per asset, merged into asset-catalog.json
THUMB = os.path.join(CACHE, 'thumbs')
RENDERS = os.path.join(HERE, 'renders')
METAL_MAX, SMOOTH_MIN, SMOOTH_MAX = 0.65, 0.18, 0.48


def args():
    """Arguments after `--` as {name: value}; a flag without a value is True."""
    a = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    out, i = {}, 0
    while i < len(a):
        k = a[i].lstrip('-'); v = True
        if i + 1 < len(a) and not a[i + 1].startswith('--'): v = a[i + 1]; i += 1
        out[k] = v; i += 1
    return out


def shard(items, spec):
    if not spec: return list(items)
    i, n = (int(x) for x in str(spec).split('/'))
    return [x for k, x in enumerate(items) if k % n == i]


def log(*a): print('[forge]', *a, flush=True)


# ---------------------------------------------------------------- scene
def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type = 'OPTIX'; prefs.get_devices()
        for d in prefs.devices: d.use = d.type == 'OPTIX'
        sc.cycles.device = 'GPU'
    except Exception:
        sc.cycles.device = 'CPU'
    sc.render.fps = 30
    sc.unit_settings.scale_length = 1.0
    return sc


def import_fbx(path):
    before = set(bpy.data.objects)
    if not os.path.exists(path): raise FileNotFoundError(path)
    bpy.ops.wm.fbx_import(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    for a in [o for o in new if o.type == 'ARMATURE' and any(b.use_connect for b in o.data.bones)]:       # the importer connects bones that happen to line up, and connected bones ignore location keys
        a.hide_set(False); select([a]); bpy.ops.object.mode_set(mode='EDIT')
        for b in a.data.edit_bones: b.use_connect = False
        bpy.ops.object.mode_set(mode='OBJECT')
    bpy.context.view_layer.update()
    return new


def play(arm, action, frame):
    """Pose `arm` with the skeleton track of `action`. A clip file also holds a track for its Mesh_Body stand-in, and tracks are
    sorted by name, so taking the first one leaves the skeleton in its T-pose without any error."""
    bags = [b for l in action.layers for s in l.strips for b in s.channelbags if any(c.data_path.startswith('pose.bones') for c in b.fcurves)]
    if not bags: raise RuntimeError(f'{action.name} has no skeleton track')
    ad = arm.animation_data_create(); ad.action = action; ad.action_slot = max(bags, key=lambda b: len(b.fcurves)).slot; bpy.context.scene.frame_set(int(frame))


def motion(arm, action, samples=6):
    """(degrees from the rest pose, furthest any point 10 cm along a bone travels in metres during the clip). Zero means the clip does not reach this skeleton."""
    a, b = action.frame_range; was = arm.data.pose_position; arm.data.pose_position = 'POSE'; turn = 0.0; heads = []
    for i in range(samples):
        play(arm, action, round(a + (b - a) * i / (samples - 1))); bpy.context.view_layer.update()
        turn = max(turn, max(math.degrees(p.matrix_basis.to_quaternion().angle) for p in arm.pose.bones)); heads.append([p.head + (p.tail - p.head).normalized() * 0.1 for p in arm.pose.bones])      # imported end bones have arbitrary lengths
    travel = max((h[k] - heads[0][k]).length for h in heads for k in range(len(h))); arm.animation_data.action = None
    for p in arm.pose.bones: p.matrix_basis = Matrix()
    arm.data.pose_position = was; bpy.context.view_layer.update(); return turn, travel * max(arm.matrix_world.to_scale())


def select(objs, active=None):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.hide_set(False); o.hide_viewport = False; o.select_set(True)
    bpy.context.view_layer.objects.active = active or objs[0]


def edit(o, fn):
    """Run fn() with object o in edit mode and everything selected."""
    select([o]); bpy.ops.object.mode_set(mode='EDIT')
    try:
        bpy.ops.mesh.select_all(action='SELECT'); fn()
    finally: bpy.ops.object.mode_set(mode='OBJECT')


def join(objs, name):
    """Join mesh objects into one with an identity transform (world space is preserved)."""
    objs = [o for o in objs if o.type == 'MESH']
    for o in objs:
        if o.data.users > 1: o.data = o.data.copy()
        mw = o.matrix_world.copy(); o.parent = None
        o.data.transform(mw); o.matrix_world = Matrix.Identity(4)
        if mw.determinant() < 0: o.data.flip_normals()
    select(objs)
    if len(objs) > 1: bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name; o.data.name = name
    return o


def apply_modifiers(o):
    select([o])
    for m in list(o.modifiers):
        if m.type != 'ARMATURE': bpy.ops.object.modifier_apply(modifier=m.name)


def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)


def world_bounds(objs):
    vs = [o.matrix_world @ v.co for o in objs for v in o.data.vertices]
    return Vector([min(v[i] for v in vs) for i in range(3)]), Vector([max(v[i] for v in vs) for i in range(3)])


def to_unity(v): return [round(-v[0], 4) + 0.0, round(v[2], 4) + 0.0, round(-v[1], 4) + 0.0]


def unity_bounds(mn, mx):
    a, b = to_unity(mn), to_unity(mx)
    return {'min': [min(a[i], b[i]) for i in range(3)], 'max': [max(a[i], b[i]) for i in range(3)]}


# ---------------------------------------------------------------- mesh clean-up
def _islands(bm):
    seen, out = set(), []
    for f in bm.faces:
        if f in seen: continue
        stack, isl = [f], []; seen.add(f)
        while stack:
            g = stack.pop(); isl.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h not in seen: seen.add(h); stack.append(h)
        out.append(isl)
    return out


def _winding_conflict(e):
    """True when the two faces on an edge run along it in the same direction (inconsistent winding)."""
    a, b = e.link_loops
    return a.vert == b.vert


def fix_normals(bm):
    """Closed islands are oriented outward by signed volume. Open islands (one-sided walls, cards, cloth) keep the
    side the artist drew; only faces that disagree with their neighbours are re-wound to the majority."""
    flipped = 0
    for isl in _islands(bm):
        inner = [e for e in {e for f in isl for e in f.edges} if len(e.link_faces) == 2]
        old = {f: f.normal.copy() for f in isl}
        if any(_winding_conflict(e) for e in inner):
            bmesh.ops.recalc_face_normals(bm, faces=isl)
            area = lambda s: sum(f.calc_area() for f in isl if (f.normal.dot(old[f]) > 0) == s)
            if area(False) > area(True): bmesh.ops.reverse_faces(bm, faces=isl)
        closed = all(len(e.link_faces) == 2 for f in isl for e in f.edges)
        if closed and not any(_winding_conflict(e) for e in inner):
            c = isl[0].verts[0].co
            vol = sum((l[0].vert.co - c).dot((l[1].vert.co - c).cross(l[2].vert.co - c)) for f in isl for l in [f.loops] for l in [[l[0], l[i], l[i + 1]] for i in range(1, len(l) - 1)])
            if vol < 0: bmesh.ops.reverse_faces(bm, faces=isl)
        flipped += sum(1 for f in isl if f.normal.dot(old[f]) < 0)
    return flipped


def clean_mesh(o, weld=1e-4, sharp_deg=12.0, weighted=True):
    """Weld, drop degenerate faces, fix normals and re-derive shading. Creases come from the *source* split normals, so
    the artist's hard / soft edges survive, then Weighted Normals (keep_sharp) flattens the large faces."""
    me = o.data; stats = {}
    n = len(me.loops); buf = np.zeros(n * 3, np.float32)
    if n == 0: return {'verts': 0}
    me.corner_normals.foreach_get('vector', buf)
    at = me.attributes.new('src_n', 'FLOAT_VECTOR', 'CORNER'); at.data.foreach_set('vector', buf)
    bm = bmesh.new(); bm.from_mesh(me)
    lay = bm.loops.layers.float_vector['src_n']
    v0 = len(bm.verts)
    # back-to-back faces (two-sided cards / capes) must keep separate vertices or welding deletes one side
    keys = {}
    for f in bm.faces: keys.setdefault(tuple(sorted(tuple(round(c, 4) for c in v.co) for v in f.verts)), []).append(f)
    skip = {v for fs in keys.values() if len(fs) > 1 for f in fs for v in f.verts}
    bmesh.ops.remove_doubles(bm, verts=[v for v in bm.verts if v not in skip], dist=weld)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges[:])
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.normal_update()
    old = {f: f.normal.copy() for f in bm.faces}
    stats['flipped'] = fix_normals(bm); bm.normal_update()
    for f in bm.faces:
        if f.normal.dot(old[f]) < 0:
            for l in f.loops: l[lay] = -l[lay]
    # a face bent around a trunk or fold has no single normal: cut it into triangles before creases and normals are judged
    bent = [f for f in bm.faces if len(f.verts) > 3 and any(l.is_convex and l.calc_normal().dot(f.normal) < 0.94 or not l.is_convex for l in f.loops)]
    if bent: bmesh.ops.triangulate(bm, faces=bent, quad_method='BEAUTY', ngon_method='BEAUTY'); bm.normal_update()
    lim = math.cos(math.radians(sharp_deg))
    for e in bm.edges:
        e.smooth = True
        if len(e.link_faces) != 2: e.smooth = len(e.link_faces) < 2; continue       # three or more faces on an edge (leaf fans) must not share a normal
        if e.calc_face_angle(0) > 1.75: e.smooth = False; continue            # folds past 100 degrees (leaf tips, hems): a shared normal would face away from both sides
        for v in e.verts:
            na, nb = [next(l for l in f.loops if l.vert == v)[lay] for f in e.link_faces]
            if na.length > 1e-5 and nb.length > 1e-5 and na.normalized().dot(nb.normalized()) < lim: e.smooth = False; break
    for f in bm.faces: f.smooth = True
    stats['welded'] = v0 - len(bm.verts)
    bm.to_mesh(me); bm.free()
    for a in ('src_n', 'custom_normal'):
        if a in me.attributes: me.attributes.remove(me.attributes[a])
    if weighted: weighted_normals(o)
    return stats


def shade_by_angle(o, deg=35.0):
    """Mark creases by dihedral angle (used for forged meshes that have no source shading)."""
    bm = bmesh.new(); bm.from_mesh(o.data)
    for f in bm.faces: f.smooth = True
    for e in bm.edges: e.smooth = not (len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(deg))
    bm.to_mesh(o.data); bm.free()
    if 'custom_normal' in o.data.attributes: o.data.attributes.remove(o.data.attributes['custom_normal'])


def weighted_normals(o):
    select([o])
    m = o.modifiers.new('WN', 'WEIGHTED_NORMAL'); m.keep_sharp = True; m.weight = 50; m.mode = 'FACE_AREA'
    while o.modifiers[0] != m: bpy.ops.object.modifier_move_up(modifier=m.name)
    bpy.ops.object.modifier_apply(modifier=m.name)


def triangulate(o):
    select([o])
    m = o.modifiers.new('TRI', 'TRIANGULATE'); m.quad_method = 'BEAUTY'; m.keep_custom_normals = True
    while o.modifiers[0] != m: bpy.ops.object.modifier_move_up(modifier=m.name)
    bpy.ops.object.modifier_apply(modifier=m.name)


def make_lod(o, name, ratio=0.5):
    """Seam-safe decimation: vertices on UV seams, open borders and material borders are weighted against collapse."""
    d = o.copy(); d.data = o.data.copy(); d.name = name; d.data.name = name
    bpy.context.collection.objects.link(d)
    bm = bmesh.new(); bm.from_mesh(d.data); uv = bm.loops.layers.uv.active; keep = set()
    for e in bm.edges:
        lf = e.link_faces
        if len(lf) != 2 or lf[0].material_index != lf[1].material_index: keep.update(v.index for v in e.verts); continue
        for v in e.verts:
            a, b = [next(l for l in f.loops if l.vert == v)[uv].uv for f in lf]
            if (a - b).length > 1e-4: keep.update(w.index for w in e.verts); break
    n = len(bm.verts); bm.free()
    g = d.vertex_groups.new(name='_lod'); g.add([i for i in range(n) if i not in keep], 1.0, 'REPLACE')
    if len(keep) < n: g.add(list(keep), 0.15, 'REPLACE')
    select([d]); want = tris(o) * ratio; r = ratio
    m = d.modifiers.new('DEC', 'DECIMATE'); m.vertex_group = '_lod'; m.vertex_group_factor = 0.3; m.use_collapse_triangulate = True      # a strong factor keeps every seam but caves in rims and lids
    for _ in range(7):                                   # weighting shifts the result, so search the ratio that lands on target
        m.ratio = r; dg = bpy.context.evaluated_depsgraph_get(); ev = d.evaluated_get(dg); t = len(ev.data.polygons)
        if abs(t - want) <= max(4, want * 0.04): break
        r = min(1.0, max(0.05, r * (want / max(t, 1))))
    bpy.ops.object.modifier_apply(modifier=m.name)
    d.vertex_groups.remove(d.vertex_groups['_lod'])
    bm = bmesh.new(); bm.from_mesh(d.data)               # collapsed edges lose their crease, and a smooth 90-degree corner shades black
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(32): e.smooth = False
    bm.to_mesh(d.data); bm.free(); weighted_normals(d)
    return d


# ---------------------------------------------------------------- UVs
def overlap(o, res=512):
    """Share of the atlas claimed by more than one triangle (interior texel centres only)."""
    o.data.calc_loop_triangles(); uv = np.zeros(len(o.data.loops) * 2, np.float32); o.data.uv_layers.active.data.foreach_get('uv', uv); uv = uv.reshape(-1, 2); L = np.zeros(len(o.data.loop_triangles) * 3, np.int32); o.data.loop_triangles.foreach_get('loops', L)
    T = uv[L.reshape(-1, 3)] * res; hit = np.zeros((res, res), np.uint8)
    for a, b, c in T:
        d = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
        if abs(d) < 2: continue
        x0, y0 = np.floor(np.minimum(np.minimum(a, b), c)).astype(int); x1, y1 = np.ceil(np.maximum(np.maximum(a, b), c)).astype(int); x0, y0 = max(x0, 0), max(y0, 0); X, Y = np.meshgrid(np.arange(x0, min(x1, res)) + .5, np.arange(y0, min(y1, res)) + .5)
        if X.size: w1 = ((X - a[0]) * (c[1] - a[1]) - (Y - a[1]) * (c[0] - a[0])) / d; w2 = ((b[0] - a[0]) * (Y - a[1]) - (b[1] - a[1]) * (X - a[0])) / d; hit[y0:y0 + X.shape[0], x0:x0 + X.shape[1]] += ((w1 > .02) & (w2 > .02) & (w1 + w2 < .98))
    return float((hit > 1).sum() / max(1, (hit > 0).sum())), float((hit > 0).mean())


def separate_folds(o, res=512):
    """Plates that fan out from one shared hinge edge (layered pauldrons, hat brims) project on top of each other inside
    a single UV island at any angle. Faces that land on an earlier face move to an island of their own."""
    for _ in range(4):
        edit(o, lambda: bpy.ops.uv.pack_islands(rotate=False, scale=True, margin_method='FRACTION', margin=0.004, shape_method='AABB'))
        if overlap(o)[0] <= 0.004: return
        me = o.data; me.calc_loop_triangles(); d = me.uv_layers.active.data; uv = np.zeros(len(me.loops) * 2, np.float32); d.foreach_get('uv', uv); uv = uv.reshape(-1, 2); own = np.full((res, res), -1, np.int32); layer = {}
        for t in me.loop_triangles:
            a, b, c = uv[list(t.loops)] * res; k = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
            if abs(k) < 2: continue
            x0, y0 = np.maximum(np.floor(np.min([a, b, c], 0)).astype(int), 0); x1, y1 = np.minimum(np.ceil(np.max([a, b, c], 0)).astype(int), res); X, Y = np.meshgrid(np.arange(x0, x1) + .5, np.arange(y0, y1) + .5)
            w1 = ((X - a[0]) * (c[1] - a[1]) - (Y - a[1]) * (c[0] - a[0])) / k; w2 = ((b[0] - a[0]) * (Y - a[1]) - (b[1] - a[1]) * (X - a[0])) / k; hit = (w1 > .02) & (w2 > .02) & (w1 + w2 < .98); box = own[y0:y1, x0:x1]; p = t.polygon_index
            under = {int(q) for q in np.unique(box[hit]) if q >= 0 and q != p}
            if under and p not in layer: layer[p] = 1 + max(layer.get(q, 0) for q in under)
            box[hit] = p
        for p, n in layer.items():
            for li in me.polygons[p].loop_indices: d[li].uv.x += 2.0 * n


def unique_unwrap(o, size, margin_px=6, angle=66.0, boost=None):
    """Non-overlapping atlas UVs (AABB packing: the convex / concave packers take a minute for 0.3 % more coverage). `boost` maps polygon index -> texel density multiplier (faces of heroes)."""
    me = o.data
    while len(me.uv_layers) > 7: me.uv_layers.remove(me.uv_layers[-1])
    uv = me.uv_layers.new(name='UVAtlas', do_init=False); me.uv_layers.active = uv; uv.active_render = True

    def fn():
        bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=0.0, area_weight=0.0, correct_aspect=False, scale_to_bounds=False)
        bpy.ops.uv.select_all(action='SELECT'); bpy.ops.uv.average_islands_scale()
    edit(o, fn)
    separate_folds(o)
    if boost:
        d = me.uv_layers['UVAtlas'].data
        for p in me.polygons:
            k = boost.get(p.index, 1.0)
            if k != 1.0:
                for li in p.loop_indices: d[li].uv *= k
    edit(o, lambda: (bpy.ops.uv.select_all(action='SELECT'), bpy.ops.uv.pack_islands(rotate=True, rotate_method='AXIS_ALIGNED', scale=True, margin_method='FRACTION', margin=margin_px / size, shape_method='AABB')))
    me.uv_layers.active = me.uv_layers['UVAtlas']


def keep_only_atlas(o):
    me = o.data
    for l in [l.name for l in me.uv_layers if l.name != 'UVAtlas']: me.uv_layers.remove(me.uv_layers[l])
    me.uv_layers['UVAtlas'].name = 'UVMap'


def atlas_size(o, density=512, lo=256, hi=2048, fill=0.6):
    area = sum(p.area for p in o.data.polygons)
    s = math.sqrt(area * density * density / fill); p = lo
    while p < s * 0.8 and p < hi: p *= 2
    return p


# ---------------------------------------------------------------- numpy images
def srgb2lin(c): c = np.asarray(c, np.float32); return np.where(c <= 0.04045, c / 12.92, ((np.maximum(c, 0) + 0.055) / 1.055) ** 2.4)
def lin2srgb(c): c = np.asarray(c, np.float32); return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 1e-9) ** (1 / 2.4) - 0.055)


def write_png(path, a):
    """a: HxWxC in 0..1, row 0 at the bottom (Blender order). Small, deterministic, no colour management."""
    a = np.clip(np.asarray(a, np.float32), 0, 1); h, w, c = a.shape
    if c == 4 and a[..., 3].min() > 0.996: a = a[..., :3]; c = 3
    b = (a[::-1] * 255 + 0.5).astype(np.uint8)
    raw = b.reshape(h, w * c); up = raw.copy(); up[1:] = raw[1:] - raw[:-1]                # PNG "Up" filter
    data = np.concatenate([np.full((h, 1), 2, np.uint8), up], 1).tobytes()
    chunk = lambda t, d: struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, {1: 0, 3: 2, 4: 6}[c], 0, 0, 0)) + chunk(b'IDAT', zlib.compress(data, 6)) + chunk(b'IEND', b''))


def pixels(img):
    w, h = img.size; a = np.empty(w * h * 4, np.float32); img.pixels.foreach_get(a); return a.reshape(h, w, 4)


def read_raw(path, size=None):
    """Stored 8-bit values (0..1) of an image file, without colour conversion."""
    img = bpy.data.images.load(path, check_existing=False); img.colorspace_settings.name = 'Non-Color'
    if size and tuple(img.size) != (size, size): img.scale(size, size)
    a = pixels(img); bpy.data.images.remove(img); return a


def box_blur(a, r, wrap=False):
    """Separable box blur of a 2-D array."""
    for ax in (0, 1):
        p = np.pad(a, [(r + 1, r) if i == ax else (0, 0) for i in (0, 1)], mode='wrap' if wrap else 'edge')
        c = np.cumsum(p, axis=ax, dtype=np.float64)
        n = a.shape[ax]; hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), ax); lo = np.take(c, np.arange(0, n), ax)
        a = ((hi - lo) / (2 * r + 1)).astype(np.float32)
    return a


LOOK = {  # saturation, black lift, white ceiling, warm tint (display space). Pulls three art packs toward one look.
    'env': (0.92, 0.030, 0.90, (1.000, 0.965, 0.925)), 'char': (0.74, 0.045, 0.86, (0.985, 0.945, 0.890)),
    'wild': (0.80, 0.035, 0.86, (1.000, 0.965, 0.905)), 'rock': (0.26, 0.030, 0.74, (0.960, 0.965, 1.000)), 'forge': (0.96, 0.025, 0.92, (1.0, 1.0, 1.0))}


KNEE = {'env': 0.42, 'char': 0.34, 'wild': 0.45, 'rock': 0.45, 'forge': 1.0}     # chroma above this is compressed


def harmonize(rgb_lin, look, cavity=None, depth=0.35):
    sat, lo, hi, tint = LOOK[look]
    s = np.clip(lin2srgb(np.clip(rgb_lin, 0, 1)), 0, 1)
    if cavity is not None: s = s * (1 - depth * (1 - np.clip(cavity * 2, 0, 1)))[..., None] * (1 + 0.18 * np.clip(cavity * 2 - 1, 0, 1))[..., None]
    l = (s @ np.array([0.2126, 0.7152, 0.0722], np.float32))[..., None]
    c = s.max(-1, keepdims=True) - s.min(-1, keepdims=True); knee = KNEE[look]          # flat vector primaries roll off, muted colours pass
    s = l + (s - l) * sat * np.where(c > knee, (knee + (c - knee) * 0.35) / np.maximum(c, 1e-4), 1.0)
    return np.clip((lo + s * (hi - lo)) * np.array(tint, np.float32), 0, 1)              # display-space sRGB, ready to store


def pack_mask(metal, ao, cavity, smooth):
    """Compose the URP mask map. smooth is 0..1 authored smoothness, remapped into the project range."""
    s = SMOOTH_MIN + np.clip(smooth, 0, 1) * (SMOOTH_MAX - SMOOTH_MIN)
    return np.stack([np.clip(metal, 0, 1) * METAL_MAX, np.clip(ao, 0, 1), np.clip(cavity, 0, 1), s], -1)


# ---------------------------------------------------------------- materials with bakeable channels
class Mat:
    """A Blender material described by bakeable channels. ch[...] holds a node socket or a constant:
    albedo (linear rgb), metal 0..1, smooth 0..1 (remapped to 0.18..0.48 on output), alpha, emit (linear rgb), normal."""
    def __init__(self, name):
        self.m = bpy.data.materials.get(name) or bpy.data.materials.new(name); self.m.use_nodes = True
        self.nt = self.m.node_tree; self.nt.nodes.clear()
        self.ch = {'albedo': (0.5, 0.5, 0.5), 'metal': 0.0, 'smooth': 0.4, 'alpha': 1.0, 'emit': None, 'normal': None, 'bevel': None}
        REG[self.m.name] = self

    def node(self, t, **kw):
        n = self.nt.nodes.new(t)
        for k, v in kw.items():
            if k == 'inputs':
                for a, b in v.items(): self.put(n.inputs[a], b)
            else: setattr(n, k, v)
        return n

    def put(self, sock, val):
        if isinstance(val, bpy.types.NodeSocket): self.nt.links.new(val, sock)
        elif sock.type == 'RGBA' and not isinstance(val, (int, float)): sock.default_value = tuple(val)[:3] + (1.0,)
        elif sock.type == 'RGBA': sock.default_value = (val, val, val, 1.0)
        elif sock.type == 'VECTOR' and isinstance(val, (int, float)): sock.default_value = (val, val, val)
        else: sock.default_value = val

    # small vocabulary used by procedural materials
    def math(self, op, a, b=0.0, clamp=False): n = self.node('ShaderNodeMath', operation=op, use_clamp=clamp); self.put(n.inputs[0], a); self.put(n.inputs[1], b); return n.outputs[0]
    def mix(self, f, a, b, mode='MIX'):
        n = self.node('ShaderNodeMix', data_type='RGBA', blend_type=mode); self.put(n.inputs[0], f); self.put(n.inputs[6], a); self.put(n.inputs[7], b); return n.outputs[2]
    def ramp(self, f, stops):
        n = self.node('ShaderNodeValToRGB'); e = n.color_ramp.elements
        while len(e) < len(stops): e.new(0.5)
        for i, (p, c) in enumerate(stops): e[i].position = p; e[i].color = (tuple(c) if hasattr(c, '__len__') else (c, c, c)) + (1.0,)
        self.put(n.inputs[0], f); return n.outputs[0]
    def coords(self, scale=(1, 1, 1), kind='Object'):
        t = self.node('ShaderNodeTexCoord'); mp = self.node('ShaderNodeMapping'); mp.inputs['Scale'].default_value = scale if hasattr(scale, '__len__') else (scale,) * 3
        self.nt.links.new(t.outputs[kind], mp.inputs['Vector']); return mp.outputs[0]
    def noise(self, scale=5.0, detail=6.0, rough=0.6, vec=None, distortion=0.0):
        n = self.node('ShaderNodeTexNoise', inputs={'Scale': scale, 'Detail': detail, 'Roughness': rough, 'Distortion': distortion}); self.put(n.inputs['Vector'], vec or self.coords()); return n.outputs[0]
    def voronoi(self, scale=5.0, vec=None, feature='F1', out='Distance'):
        n = self.node('ShaderNodeTexVoronoi', feature=feature, inputs={'Scale': scale}); self.put(n.inputs['Vector'], vec or self.coords()); return n.outputs[out]
    def bump(self, height, strength=0.4, distance=0.01, normal=None):
        n = self.node('ShaderNodeBump', inputs={'Strength': strength, 'Distance': distance, 'Height': height})
        if normal: self.nt.links.new(normal, n.inputs['Normal'])
        return n.outputs[0]
    def edge(self, radius=0.012):
        """0..1 mask of worn convex and concave edges (how far a bevelled normal leaves the true normal)."""
        b = self.node('ShaderNodeBevel', samples=8, inputs={'Radius': radius}); g = self.node('ShaderNodeNewGeometry'); d = self.node('ShaderNodeVectorMath', operation='DOT_PRODUCT')
        self.nt.links.new(b.outputs[0], d.inputs[0]); self.nt.links.new(g.outputs['Normal'], d.inputs[1]); return self.math('MULTIPLY', self.math('SUBTRACT', 1.0, d.outputs['Value']), 6.0, True)
    def ao(self, dist=0.1): n = self.node('ShaderNodeAmbientOcclusion', samples=8, inputs={'Distance': dist}); return n.outputs['AO']
    def tex(self, path, uv, noncolor=False):
        n = self.node('ShaderNodeTexImage'); n.image = bpy.data.images.load(path, check_existing=True)
        n.image.colorspace_settings.name = 'Non-Color' if noncolor else 'sRGB'
        u = self.node('ShaderNodeUVMap', uv_map=uv); self.nt.links.new(u.outputs[0], n.inputs[0]); return n


REG = {}


def principled(name, albedo=None, normal=None, mask=None, emission=None, alpha=False, emit_strength=2.0, tint=None):
    """Preview material that reads a baked texture set the way URP Lit does."""
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; b = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')

    def tx(p, nc):
        n = nt.nodes.new('ShaderNodeTexImage'); n.image = bpy.data.images.load(p, check_existing=True); n.image.colorspace_settings.name = 'Non-Color' if nc else 'sRGB'; return n
    if albedo:
        t = tx(albedo, False); nt.links.new(t.outputs[0], b.inputs['Base Color'])
        if alpha: nt.links.new(t.outputs[1], b.inputs['Alpha'])
        if tint:
            mx = nt.nodes.new('ShaderNodeMix'); mx.data_type = 'RGBA'; mx.blend_type = 'MULTIPLY'; mx.inputs[0].default_value = 1.0; mx.inputs[7].default_value = tuple(tint) + (1,)
            nt.links.new(t.outputs[0], mx.inputs[6]); nt.links.new(mx.outputs[2], b.inputs['Base Color'])
    if mask:
        t = tx(mask, True); s = nt.nodes.new('ShaderNodeSeparateColor'); nt.links.new(t.outputs[0], s.inputs[0]); nt.links.new(s.outputs[0], b.inputs['Metallic'])
        i = nt.nodes.new('ShaderNodeMath'); i.operation = 'SUBTRACT'; i.inputs[0].default_value = 1.0; nt.links.new(t.outputs[1], i.inputs[1]); nt.links.new(i.outputs[0], b.inputs['Roughness'])
    if normal:
        t = tx(normal, True); n = nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(t.outputs[0], n.inputs['Color']); nt.links.new(n.outputs[0], b.inputs['Normal'])
    if emission:
        t = tx(emission, False); nt.links.new(t.outputs[0], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = emit_strength
    return m


# ---------------------------------------------------------------- baking
TIMES = {}


def _count(o, name): a = np.zeros(len(o.data.polygons), np.int32); o.data.attributes[name].data.foreach_get('value', a); return int(a.sum())


def upright(nrm):
    """On thin parts the bevel samples the far side and returns normals pointing into the surface. Those texels become
    flat and grazing ones are limited, so lighting can never invert."""
    n = np.clip(nrm, 0, 1) * 2 - 1; n = np.where(n[..., 2:] < 0.02, np.array([0, 0, 1], np.float32), n); n[..., 2] = np.maximum(n[..., 2], 0.2)
    return n / np.linalg.norm(n, axis=-1, keepdims=True) * 0.5 + 0.5


def _bake(o, size, kind, samples, setup):
    t0 = time.time()
    sc = bpy.context.scene; sc.cycles.samples = samples; sc.cycles.use_denoising = False
    img = bpy.data.images.new('bake', size, size, alpha=False, float_buffer=True, is_data=True)
    made = []
    for sl in o.material_slots:
        mt = REG[sl.material.name]; nt = mt.nt; keep = set(nt.nodes)
        out = nt.nodes.new('ShaderNodeOutputMaterial'); out.is_active_output = True
        nt.links.new(setup(mt), out.inputs['Surface'])
        t = nt.nodes.new('ShaderNodeTexImage'); t.image = img
        for n in nt.nodes: n.select = False
        t.select = True; nt.nodes.active = t; made.append((nt, keep))
    select([o]); bk = sc.render.bake; bk.margin = max(4, size // 64); bk.margin_type = 'EXTEND'; bk.use_clear = True; bk.target = 'IMAGE_TEXTURES'; bk.use_selected_to_active = False
    if kind == 'NORMAL': bk.normal_space = 'TANGENT'; bpy.ops.object.bake(type='NORMAL')
    else: bpy.ops.object.bake(type='EMIT')
    for nt, keep in made:
        for n in [n for n in nt.nodes if n not in keep]: nt.nodes.remove(n)
    a = pixels(img)[..., :3].copy(); bpy.data.images.remove(img)
    k = f'{kind}@{samples}'; TIMES[k] = TIMES.get(k, 0) + time.time() - t0; return a


def bake_set(o, out_dir, name, size, look='env', ao_dist=0.35, cav_dist=0.05, bevel=0.006, others=(), cav_albedo=0.35):
    """Bake every Mat on `o` into one URP texture set on the active UV layer. `others` are extra objects that occlude."""
    for x in bpy.data.objects:
        if x.type == 'MESH': x.hide_render = not (x is o or x in others)

    def emit(mt, col):
        e = mt.node('ShaderNodeEmission'); mt.put(e.inputs[0], col); return e.outputs[0]

    def rgb(mt, r, g, b):
        n = mt.node('ShaderNodeCombineColor'); mt.put(n.inputs[0], r); mt.put(n.inputs[1], g); mt.put(n.inputs[2], b); return n.outputs[0]

    def normal(mt):
        r = mt.ch['bevel'] if mt.ch['bevel'] is not None else bevel
        d = mt.node('ShaderNodeBsdfDiffuse'); src = mt.ch['normal']
        if r > 0:
            b = mt.node('ShaderNodeBevel', samples=12, inputs={'Radius': r})
            if src: mt.nt.links.new(src, b.inputs['Normal'])
            src = b.outputs[0]
        if src: mt.nt.links.new(src, d.inputs['Normal'])
        return d.outputs[0]

    def convex(mt):  # bright on exposed edges, dark in creases: AO measured outward and inward
        i = mt.node('ShaderNodeAmbientOcclusion', samples=8, inside=True, inputs={'Distance': cav_dist * 0.5}); return i.outputs['AO']
    mats = [REG[s.material.name] for s in o.material_slots]
    alb = _bake(o, size, 'EMIT', 8, lambda m: emit(m, m.ch['albedo']))
    surf = lambda m: emit(m, rgb(m, m.ch['metal'], m.ao(ao_dist), m.ch['smooth'])); cav = lambda m: emit(m, rgb(m, m.ao(cav_dist), convex(m), m.ch['alpha']))
    if 'veil' in o.data.attributes and _count(o, 'veil'):
        # cut-out cards (eyes, brows, mouth) hover over the skin; the AO node sees them as solid and would blacken the face
        solid = o.copy(); solid.data = o.data.copy(); bpy.context.collection.objects.link(solid); bm = bmesh.new(); bm.from_mesh(solid.data); v = bm.faces.layers.int['veil']; bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[v]], context='FACES'); bm.to_mesh(solid.data); bm.free(); o.hide_render = True
        a, c, nrm = _bake(solid, size, 'EMIT', 48, surf), _bake(solid, size, 'EMIT', 32, cav), _bake(solid, size, 'NORMAL', 24, normal); bpy.data.objects.remove(solid); o.hide_render = False
        card = _bake(o, size, 'EMIT', 1, lambda m: emit(m, m.node('ShaderNodeAttribute', attribute_name='veil').outputs['Fac']))[..., :1] > .5; flat = _bake(o, size, 'EMIT', 4, lambda m: emit(m, rgb(m, m.ch['metal'], 1.0, m.ch['smooth']))); cut = _bake(o, size, 'EMIT', 4, lambda m: emit(m, rgb(m, 1.0, 1.0, m.ch['alpha'])))
        a = np.where(card, flat, a); c = np.where(card, cut, c); nrm = np.where(card, np.array([.5, .5, 1], np.float32), nrm)
    else: a, c, nrm = _bake(o, size, 'EMIT', 48, surf), _bake(o, size, 'EMIT', 32, cav), _bake(o, size, 'NORMAL', 24, normal)
    edge = np.clip(1 - box_blur(c[..., 1], 1), 0, 1); cavity = np.clip(0.5 * box_blur(c[..., 0], 1) + 0.5 * edge, 0, 1)      # 0.5 = flat
    alpha = c[..., 2] if any(not isinstance(m.ch['alpha'], float) for m in mats) else np.ones(c.shape[:2], np.float32)
    alpha = np.where(np.maximum(a.max(-1), c.max(-1)) < .004, 1.0, alpha).astype(np.float32)      # empty atlas is not a cut-out: left transparent it frays seams in the smaller mips
    if (alpha < 0.5).mean() < 1e-4: alpha[:] = 1.0
    ao = np.clip(box_blur(a[..., 1], 1), 0, 1) ** 0.9
    col = harmonize(alb, look, cavity, cav_albedo)
    base = os.path.join(out_dir, name); t = {}
    write_png(base + '_Albedo.png', np.concatenate([col, alpha[..., None]], -1)); t['albedo'] = name + '_Albedo.png'
    write_png(base + '_Normal.png', upright(nrm)); t['normal'] = name + '_Normal.png'
    write_png(base + '_MaskMap.png', pack_mask(a[..., 0], ao, cavity, a[..., 2])); t['mask'] = name + '_MaskMap.png'
    if any(m.ch['emit'] is not None for m in mats):
        e = _bake(o, size, 'EMIT', 8, lambda m: emit(m, m.ch['emit'] if m.ch['emit'] is not None else (0, 0, 0)))
        if e.max() > 0.02: write_png(base + '_Emission.png', lin2srgb(np.clip(e, 0, 1))); t['emission'] = name + '_Emission.png'
    if (alpha < 0.5).any(): t['alphaClip'] = True
    t['size'] = size
    return t


# ---------------------------------------------------------------- export
def _fbx(path, objs, **kw):
    os.makedirs(os.path.dirname(path), exist_ok=True); select(objs)
    o = dict(filepath=path, use_selection=True, axis_forward='-Z', axis_up='Y', global_scale=1.0, apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL',
             use_mesh_modifiers=False, mesh_smooth_type='OFF', use_tspace=False, use_custom_props=False, add_leaf_bones=False, path_mode='STRIP', embed_textures=False, bake_anim=False)
    o.update(kw); bpy.ops.export_scene.fbx(**o)


def export_static(path, objs):
    """objs share one origin. LOD meshes must end in _LOD0 / _LOD1 so Unity builds the LODGroup itself."""
    _fbx(path, objs, object_types={'MESH', 'EMPTY'}, bake_space_transform=True)


def limit_weights(o, n=4):
    select([o]); bpy.ops.object.vertex_group_limit_total(group_select_mode='ALL', limit=n); bpy.ops.object.vertex_group_normalize_all(group_select_mode='ALL', lock_active=False)


def export_rig(path, arm, meshes, clips=None):
    """Skinned FBX. clips: list of actions to write as takes (each take is named after its action)."""
    kw = {}
    if clips:
        ad = arm.animation_data_create(); ad.action = None
        for t in list(ad.nla_tracks): ad.nla_tracks.remove(t)
        for a in clips:
            tr = ad.nla_tracks.new(); tr.name = a.name; st = tr.strips.new(a.name, int(a.frame_range[0]), a); st.name = a.name; st.extrapolation = 'NOTHING'
        for pb in arm.pose.bones: pb.matrix_basis = Matrix.Identity(4)
        bpy.context.scene.frame_set(-100)                   # outside every strip: node transforms must be the rest pose, or a mesh-less clip FBX imports with frame 1 as its T-pose
        kw = dict(bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=True, bake_anim_use_all_actions=False, bake_anim_force_startend_keying=True, bake_anim_step=1.0, bake_anim_simplify_factor=0.0)
    else:
        for pb in arm.pose.bones: pb.matrix_basis = Matrix.Identity(4)
    # Unity folds a file with one top-level node into that node: its -90 degree turn lands on the prefab root and bone paths
    # lose the "rootSkeleton/" prefix, so clips no longer bind to characters. Two top-level nodes keep every rig file alike; the stand-in is
    # called Mesh_Body because the exporter animates it too, and that path exists on every character.
    extra = []
    for m in meshes: w = m.matrix_world.copy(); m.parent = None; m.matrix_world = w
    if not meshes: extra = [bpy.data.objects.new('Mesh_Body', None)]; bpy.context.collection.objects.link(extra[0])
    _fbx(path, [arm] + list(meshes) + extra, object_types={'ARMATURE', 'MESH', 'EMPTY'}, bake_space_transform=False, primary_bone_axis='Y', secondary_bone_axis='X', **kw)


# ---------------------------------------------------------------- catalog
def rel(path): return os.path.relpath(path, ROOT).replace('\\', '/')


def write_fragment(cid, data):
    os.makedirs(FRAG, exist_ok=True); p = os.path.join(FRAG, cid + '.json')
    with open(p, 'w', encoding='utf-8', newline='\n') as f: json.dump({'id': cid, **data}, f, indent=1, sort_keys=True)


def finish_materials(objs, name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)        # submeshes that share a look share one material
    for o in objs:
        o.data.materials.clear(); o.data.materials.append(m)
        for p in o.data.polygons: p.material_index = 0
    return m


# ---------------------------------------------------------------- preview renders
def studio(size=320, samples=40):
    sc = bpy.context.scene; sc.cycles.samples = samples; sc.cycles.use_denoising = True
    sc.cycles.denoiser = 'OPENIMAGEDENOISE'; sc.cycles.use_adaptive_sampling = False      # adaptive sampling stops early and leaves speckle on lit faces
    sc.render.resolution_x = sc.render.resolution_y = size; sc.render.film_transparent = False; sc.view_settings.view_transform = 'AgX'; sc.view_settings.look = 'AgX - Medium High Contrast'
    w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True; bg = next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND')
    bg.inputs[0].default_value = (0.055, 0.062, 0.08, 1); bg.inputs[1].default_value = 1.5
    out = []
    for nm, e, rot, sz, col in (('key', 5.0, (48, 0, 38), 0.25, (1, 0.86, 0.68)), ('fill', 2.2, (62, 0, -65), 0.6, (0.62, 0.74, 1)), ('rim', 3.0, (-58, 0, 25), 0.2, (0.8, 0.88, 1))):
        l = bpy.data.lights.new(nm, 'SUN'); l.energy = e; l.angle = sz; l.color = col; ob = bpy.data.objects.new(nm, l); ob.rotation_euler = [math.radians(a) for a in rot]; bpy.context.collection.objects.link(ob); out.append(ob)
    return out


def shoot(objs, path, az=-32.0, el=20.0, pad=1.12, bounds=None):
    """Render objects to a square PNG, framed to their bounds, seen from the front (-Y) quarter."""
    sc = bpy.context.scene
    mn, mx = bounds or world_bounds([o for o in objs if o.type == 'MESH'])
    c = (mn + mx) / 2; r = max((mx - mn).length / 2, 0.02)
    a, e = math.radians(az), math.radians(el); d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
    cam = bpy.data.objects.get('cam')
    if not cam: cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); bpy.context.collection.objects.link(cam)
    cam.data.lens = 85; cam.data.clip_start = 0.01; cam.data.clip_end = 500
    fov = 2 * math.atan(18 / 85); cam.location = c + d * (r * pad / math.sin(fov / 2)); cam.rotation_euler = d.to_track_quat('Z', 'Y').to_euler(); sc.camera = cam
    sc.render.filepath = path; sc.render.image_settings.file_format = 'PNG'; os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.render.render(write_still=True)
