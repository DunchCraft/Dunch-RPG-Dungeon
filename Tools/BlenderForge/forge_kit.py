"""Modelling kit for the bespoke Track B assets: primitives, procedural PBR materials, rigs, clips and finishing.

A model module in Tools/BlenderForge/generated/<asset_id>.py exposes  build(k)  where k is this module, and ends by
calling k.finish(...). Units are metres, Z up, front faces -Y, origin at floor centre.
"""
from forge_common import *
from forge_common import _islands as islands
from mathutils import Euler, Quaternion, noise as mnoise
import random

OUT = os.path.join(ART, 'Generated')


# ---------------------------------------------------------------- primitives (each returns a mesh object in world space)
def _obj(bm, name='part'):
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free(); o = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(o); return o


def place(o, loc=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1)):
    """Bake a transform into the mesh. rot is XYZ Euler degrees; scale may be a number."""
    s = (scale,) * 3 if isinstance(scale, (int, float)) else scale
    M = Matrix.Translation(loc) @ Euler([math.radians(a) for a in rot]).to_matrix().to_4x4() @ Matrix.Diagonal((*s, 1)); o.data.transform(M)
    if M.determinant() < 0: o.data.flip_normals()
    return o


def bevel(o, width, seg=2, angle=30.0, clamp=True):
    select([o]); m = o.modifiers.new('B', 'BEVEL'); m.width = width; m.segments = seg; m.limit_method = 'ANGLE'; m.angle_limit = math.radians(angle); m.use_clamp_overlap = clamp; m.miter_outer = 'MITER_ARC'
    bpy.ops.object.modifier_apply(modifier=m.name); return o


def box(size, loc=(0, 0, 0), rot=(0, 0, 0), b=0.01, seg=2):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0); o = _obj(bm, 'box'); o.data.transform(Matrix.Diagonal((*size, 1)))
    if b: bevel(o, b, seg)
    return place(o, loc, rot)


def cyl(r, h, loc=(0, 0, 0), rot=(0, 0, 0), n=16, r2=None, b=0.0, seg=2, caps=True):
    """Cylinder / cone standing on z = 0 before placement (r at the bottom, r2 at the top)."""
    bm = bmesh.new(); bmesh.ops.create_cone(bm, cap_ends=caps, segments=n, radius1=r, radius2=r if r2 is None else r2, depth=h); o = _obj(bm, 'cyl'); o.data.transform(Matrix.Translation((0, 0, h / 2)))
    if b: bevel(o, b, seg, 40)
    return place(o, loc, rot)


def lathe(profile, n=24, loc=(0, 0, 0), rot=(0, 0, 0), close=False):
    """Revolve [(radius, z), ...] around Z. radius 0 makes a pole. close joins the last ring to the first."""
    bm = bmesh.new(); rings = []
    for r, z in profile: rings.append([bm.verts.new((0, 0, z))] if r < 1e-6 else [bm.verts.new((r * math.cos(i * 2 * math.pi / n), r * math.sin(i * 2 * math.pi / n), z)) for i in range(n)])
    pairs = list(zip(rings, rings[1:])) + ([(rings[-1], rings[0])] if close else [])
    for a, b in pairs:
        for i in range(n):
            j = (i + 1) % n
            f = [a[0], b[j], b[i]] if len(a) == 1 and len(b) > 1 else [a[i], a[j], b[0]] if len(b) == 1 and len(a) > 1 else [a[i], a[j], b[j], b[i]] if len(a) > 1 else None
            if f: bm.faces.new(f)
    bm.normal_update(); fix_normals(bm); return place(_obj(bm, 'lathe'), loc, rot)


def torus(R, r, n=32, m=10, loc=(0, 0, 0), rot=(0, 0, 0), squash=1.0):
    """Ring around Z. squash scales the tube along Z (use >1 for bands, <1 for flat rings)."""
    return lathe([(R + r * math.cos(a), r * squash * math.sin(a)) for a in [i * 2 * math.pi / m for i in range(m)]], n, loc, rot, True)


def tube(points, radius, sides=8, closed=False, caps=True, twist=0.0):
    """Sweep a circle along points. radius is a number or one value per point (taper)."""
    P = [Vector(p) for p in points]; n = len(P); R = [radius] * n if isinstance(radius, (int, float)) else list(radius); bm = bmesh.new(); rings = []; up = None
    for i, p in enumerate(P):
        t = ((P[(i + 1) % n] - P[i - 1]) if closed or 0 < i < n - 1 else (P[1] - P[0] if i == 0 else P[-1] - P[-2])).normalized()
        if up is None: up = t.orthogonal().normalized()
        up = (up - t * up.dot(t)).normalized(); s = t.cross(up)
        rings.append([bm.verts.new(p + (up * math.cos(a) + s * math.sin(a)) * R[i]) for a in [twist * i + k * 2 * math.pi / sides for k in range(sides)]])
    for a, b in list(zip(rings, rings[1:])) + ([(rings[-1], rings[0])] if closed else []):
        for k in range(sides): bm.faces.new((a[k], a[(k + 1) % sides], b[(k + 1) % sides], b[k]))
    if caps and not closed: bm.faces.new(rings[0][::-1]); bm.faces.new(rings[-1])
    bm.normal_update(); fix_normals(bm); return _obj(bm, 'tube')


def ball(r, loc=(0, 0, 0), sub=2, scale=(1, 1, 1)):
    bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=r); return place(_obj(bm, 'ball'), loc, (0, 0, 0), scale)


def prism(outline, depth, b=0.0, seg=2, loc=(0, 0, 0), rot=(0, 0, 0)):
    """Extrude a 2-D outline [(x, z), ...] (counter-clockwise seen from -Y) along Y, centred on y = 0."""
    bm = bmesh.new(); f = bm.faces.new([bm.verts.new((x, -depth / 2, z)) for x, z in outline]); r = bmesh.ops.extrude_face_region(bm, geom=[f]); bmesh.ops.translate(bm, vec=(0, depth, 0), verts=[v for v in r['geom'] if isinstance(v, bmesh.types.BMVert)])
    bm.normal_update(); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); o = _obj(bm, 'prism')
    if b: bevel(o, b, seg)
    return place(o, loc, rot)


def text(s, size, depth, loc=(0, 0, 0), rot=(0, 0, 0), font=None):
    """Extruded centred text in the XY plane, facing +Z."""
    c = bpy.data.curves.new('t', 'FONT'); c.body = s; c.size = size; c.extrude = depth / 2; c.align_x = 'CENTER'; c.align_y = 'CENTER'; c.resolution_u = 3
    if font and os.path.exists(font): c.font = bpy.data.fonts.load(font, check_existing=True)
    o = bpy.data.objects.new('t', c); bpy.context.collection.objects.link(o); select([o]); bpy.ops.object.convert(target='MESH'); o = bpy.context.view_layer.objects.active
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5); bm.to_mesh(o.data); bm.free(); return place(o, loc, rot)


def rune(seed, size=0.06, thick=0.012, depth=0.008, loc=(0, 0, 0), rot=(0, 0, 0)):
    """A small carved-looking rune in the XZ plane, facing -Y."""
    r = random.Random(seed); pts = [(-.5, -1), (-.5, 0), (-.5, 1), (.5, -1), (.5, 0), (.5, 1), (0, .5), (0, -.5)]; parts = []
    segs = [((-.5, -1), (-.5, 1))] if r.random() < .6 else [((0, -1), (0, 1))]
    for _ in range(r.choice((2, 2, 3))): segs.append(tuple(r.sample(pts, 2)))
    for a, b in segs:
        d = Vector((b[0] - a[0], b[1] - a[1])) * size / 2; L = d.length
        if L < 1e-4: continue
        parts.append(box((L + thick * .6, depth, thick), ((a[0] + b[0]) * size / 4, 0, (a[1] + b[1]) * size / 4), (0, -math.degrees(math.atan2(d.y, d.x)), 0), 0))
    return place(join(parts, 'rune'), loc, rot)


def displace(o, amp, scale=3.0, seed=0, octaves=3, axis=None):
    """Push vertices along their normals (or a fixed axis) by fractal noise. Works on any vertex density."""
    off = Vector((seed * 7.13, seed * 3.71, seed * 1.93)); ns = [v.normal.copy() for v in o.data.vertices]
    for v, n in zip(o.data.vertices, ns): v.co += (Vector(axis) if axis else n) * (mnoise.fractal(v.co * scale + off, 1.0, 2.0, octaves) * amp)
    o.data.update(); return o


def subdivide(o, cuts=1, smooth=False):
    select([o]); m = o.modifiers.new('S', 'SUBSURF'); m.levels = cuts; m.subdivision_type = 'CATMULL_CLARK' if smooth else 'SIMPLE'; bpy.ops.object.modifier_apply(modifier=m.name); return o


def boolean(o, cutter, op='DIFFERENCE', keep=False):
    """Exact boolean. Faces cut into `o` take the cutter's material (engraving inlays, sockets)."""
    was = len(o.data.polygons); select([o]); m = o.modifiers.new('BO', 'BOOLEAN'); m.object = cutter; m.operation = op; m.solver = 'EXACT'
    try: m.material_mode = 'TRANSFER'
    except Exception: pass
    bpy.ops.object.modifier_apply(modifier=m.name)
    if op == 'DIFFERENCE' and len(o.data.polygons) < was * 0.3: raise RuntimeError(f'boolean ate {o.name}: {was} -> {len(o.data.polygons)} faces; triangulate it first')
    if not keep: bpy.data.objects.remove(cutter)
    return o


def decimate(o, ratio):
    select([o]); m = o.modifiers.new('D', 'DECIMATE'); m.ratio = ratio; bpy.ops.object.modifier_apply(modifier=m.name); return o


def remesh(o, voxel):
    """Fuse overlapping parts into one organic skin."""
    select([o]); m = o.modifiers.new('R', 'REMESH'); m.mode = 'VOXEL'; m.voxel_size = voxel; m.use_smooth_shade = True; bpy.ops.object.modifier_apply(modifier=m.name); return o


def smooth(o, it=5, f=0.5):
    select([o]); m = o.modifiers.new('SM', 'SMOOTH'); m.iterations = it; m.factor = f; bpy.ops.object.modifier_apply(modifier=m.name); return o


def dup(o): d = o.copy(); d.data = o.data.copy(); bpy.context.collection.objects.link(d); return d


# ---------------------------------------------------------------- materials (dark-fantasy miniature palette, linear colours)
def hexc(h): return tuple(float(x) for x in srgb2lin(np.array([int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)])))


def metal(name, base='#4a4c52', worn='#a9a49a', grime='#1c1712', smooth=0.72, m=1.0, scale=14.0, edge=0.010, rust=None):
    """Forged metal: noise-broken tone, bright worn edges, grime in the creases, optional rust colour."""
    x = Mat(name); n = x.noise(scale, 8, 0.62); a = x.ao(0.06); c = x.mix(x.ramp(n, [(.35, 0), (.7, 1)]), tuple(v * .72 for v in hexc(base)), hexc(base)); rf = 0.0
    if rust: rf = x.ramp(x.noise(scale * .45, 9, .7), [(.52, 0), (.66, 1)]); c = x.mix(rf, c, hexc(rust))
    c = x.mix(x.math('MULTIPLY', x.edge(edge), .85), c, hexc(worn)); c = x.mix(x.ramp(a, [(.25, 1), (.75, 0)]), c, hexc(grime)); x.ch['albedo'] = c
    x.ch['metal'] = x.math('MULTIPLY', m, x.math('SUBTRACT', 1.0, x.math('MULTIPLY', rf, .75))) if rust else m; x.ch['smooth'] = x.math('SUBTRACT', smooth, x.math('MULTIPLY', n, .35), True); x.ch['normal'] = x.bump(n, .16, .004); return x


def wood(name, base='#5b3a22', dark='#2a170c', axis=2, scale=9.0, smooth=0.30, planks=None):
    """Grained timber. axis is the grain direction (0 x, 1 y, 2 z)."""
    x = Mat(name); s = [scale] * 3; s[axis] = scale * .08; v = x.coords(s); g = x.noise(2.2, 8, .68, v, .8); fine = x.noise(9, 4, .6, v)
    c = x.mix(x.ramp(g, [(.32, 0), (.68, 1)]), hexc(dark), hexc(base)); c = x.mix(.35, c, x.ramp(fine, [(.3, .15), (.8, 1)]), 'MULTIPLY'); c = x.mix(x.math('MULTIPLY', x.edge(.012), .5), c, tuple(min(1, k * 2.1) for k in hexc(base)))
    x.ch['albedo'] = x.mix(x.ramp(x.ao(.07), [(.2, 1), (.7, 0)]), c, tuple(k * .35 for k in hexc(dark))); x.ch['smooth'] = x.math('MULTIPLY', g, smooth * 1.6, True); x.ch['normal'] = x.bump(g, .35, .006); return x


def stone(name, base='#5e5f69', dark='#2f3038', light='#8b8a92', scale=5.0, smooth=0.28, moss=None, cracks=True):
    """Hand-chiselled stone that sits beside the Fantastic Dungeon walls (cool blue-grey)."""
    x = Mat(name); n = x.noise(scale, 10, .65); big = x.noise(scale * .3, 3, .5); c = x.mix(x.ramp(n, [(.3, 0), (.7, 1)]), hexc(dark), hexc(base)); c = x.mix(x.math('MULTIPLY', big, .45), c, hexc(light)); h = n
    if cracks: cr = x.ramp(x.voronoi(scale * .55, x.coords((1, 1, 1)), 'DISTANCE_TO_EDGE'), [(0, 0), (.022, 1)]); c = x.mix(x.math('MULTIPLY', x.math('SUBTRACT', 1.0, cr), .55), c, tuple(k * .4 for k in hexc(dark))); h = x.math('MULTIPLY', n, cr)
    c = x.mix(x.math('MULTIPLY', x.edge(.018), .6), c, hexc(light)); occ = x.ramp(x.ao(.12), [(.2, 1), (.75, 0)]); c = x.mix(occ, c, tuple(k * .45 for k in hexc(dark)))
    if moss: c = x.mix(x.math('MULTIPLY', occ, x.ramp(x.noise(scale * 1.7, 6, .7), [(.45, 0), (.6, 1)])), c, hexc(moss))
    x.ch['albedo'] = c; x.ch['smooth'] = x.math('MULTIPLY', n, smooth * 1.7, True); x.ch['normal'] = x.bump(h, .55, .010); return x


def bone(name, base='#cdbb95', dark='#6a4f33', scale=11.0, smooth=0.42):
    x = Mat(name); n = x.noise(scale, 8, .62); c = x.mix(x.ramp(n, [(.30, 0), (.62, 1)]), tuple(k * .62 for k in hexc(base)), hexc(base)); x.ch['albedo'] = x.mix(x.ramp(x.ao(.05), [(.2, 1), (.8, 0)]), c, hexc(dark)); x.ch['smooth'] = x.math('MULTIPLY', n, smooth * 1.6, True); x.ch['normal'] = x.bump(n, .22, .004); return x


def flesh(name, base='#7a2b3a', dark='#2c0a14', smooth=0.95, scale=16.0):
    x = Mat(name); n = x.noise(scale, 6, .6); v = x.voronoi(scale * 1.6); x.ch['albedo'] = x.mix(x.ramp(x.ao(.08), [(.15, 1), (.8, 0)]), x.mix(n, hexc(dark), hexc(base)), tuple(k * .5 for k in hexc(dark))); x.ch['smooth'] = smooth; x.ch['normal'] = x.bump(v, .35, .006); return x


def glow(name, color='#7fd8ff', strength=1.0, core=None, scale=6.0):
    """Emissive surface. The emission map holds colour (0..1); Unity multiplies it by the HDR intensity in the catalog."""
    x = Mat(name); n = x.noise(scale, 4, .55); c = x.mix(x.ramp(n, [(.35, 0), (.65, 1)]), tuple(k * .55 for k in hexc(color)), hexc(core or color)); x.ch['albedo'] = tuple(k * .5 for k in hexc(color)); x.ch['emit'] = x.mix(1.0, c, (strength,) * 3, 'MULTIPLY'); x.ch['smooth'] = .6; x.ch['bevel'] = 0.0; return x


def cloth(name, base='#5a1420', dark='#22070c', smooth=0.05):
    x = Mat(name); n = x.noise(7, 6, .6); w = x.noise(120, 2, .5); x.ch['albedo'] = x.mix(x.ramp(x.ao(.08), [(.2, 1), (.8, 0)]), x.mix(n, hexc(dark), hexc(base)), tuple(k * .4 for k in hexc(dark))); x.ch['smooth'] = smooth; x.ch['normal'] = x.bump(w, .2, .002); return x


# ---------------------------------------------------------------- parts, rigs, clips
def part(o, mat, bone=None, mesh='Mesh_Body', crease=35.0):
    """Tag an object with its material, its rigid bone (or None: use vertex groups you painted yourself) and target mesh."""
    if isinstance(mat, Mat): o.data.materials.clear(); o.data.materials.append(mat.m); [setattr(p, 'material_index', 0) for p in o.data.polygons]
    if bone: o.vertex_groups.clear(); o.vertex_groups.new(name=bone).add(range(len(o.data.vertices)), 1.0, 'REPLACE')
    o['mesh'] = mesh; o['crease'] = crease; return o


def weight(o, fn):
    """Skin by function: fn(world_co) -> {bone: weight}. Weights are normalised."""
    o.vertex_groups.clear(); g = {}
    for v in o.data.vertices:
        w = {b: x for b, x in fn(v.co).items() if x > 1e-4}; t = sum(w.values()) or 1.0
        for b, x in w.items(): (g.get(b) or g.setdefault(b, o.vertex_groups.new(name=b))).add([v.index], x / t, 'REPLACE')
    return o


def rig(bones):
    """bones: [(name, head, tail, parent or None), ...]. The first must be 'root' at the origin."""
    a = bpy.data.armatures.new('Rig'); o = bpy.data.objects.new('Rig', a); bpy.context.collection.objects.link(o); select([o]); bpy.ops.object.mode_set(mode='EDIT')
    for n, h, t, p in bones:
        b = a.edit_bones.new(n); b.head = h; b.tail = t; b.roll = 0
        if p: b.parent = a.edit_bones[p]
    bpy.ops.object.mode_set(mode='OBJECT')
    for pb in o.pose.bones: pb.rotation_mode = 'QUATERNION'
    return o


class Pose:
    """Per-frame pose in *model* axes, which is easier to reason about than bone-local axes: rotations are XYZ Euler
    degrees about the bone's rest head, offsets are metres, both relative to the parent's motion."""
    def __init__(self, arm): self.arm = arm; self.d = {}
    def set(self, bone, rot=(0, 0, 0), loc=(0, 0, 0), scale=1.0):
        assert bone in self.arm.data.bones, f'no bone {bone}'
        self.d[bone] = (rot, loc, (scale,) * 3 if isinstance(scale, (int, float)) else scale)
    def basis(self, bone):
        rot, loc, sc = self.d.get(bone, ((0, 0, 0), (0, 0, 0), (1, 1, 1))); R = self.arm.data.bones[bone].matrix_local; h = R.to_translation()
        M = Matrix.Translation(h + Vector(loc)) @ Euler([math.radians(a) for a in rot]).to_matrix().to_4x4() @ Matrix.Translation(-h); L = R.inverted() @ M @ R
        return L.to_translation(), L.to_quaternion(), Vector(sc)


def clip(arm, name, frames, fn, loop=False):
    """Create an action at 30 fps. fn(pose, t, f) fills a Pose; t runs 0..1. For loops the last frame repeats the first."""
    act = bpy.data.actions.new(name); arm.animation_data_create().action = act; act.use_fake_user = True; last = {}
    for f in range(frames + 1):
        p = Pose(arm); fn(p, (f / frames) % 1.0 if loop else f / frames, f)
        for pb in arm.pose.bones:
            l, q, s = p.basis(pb.name)
            if pb.name in last and last[pb.name].dot(q) < 0: q.negate()
            last[pb.name] = q.copy(); pb.location, pb.rotation_quaternion, pb.scale = l, q, s
            for c in ('location', 'rotation_quaternion', 'scale'): pb.keyframe_insert(c, frame=f)
    arm.animation_data.action = None
    for pb in arm.pose.bones: pb.matrix_basis = Matrix.Identity(4)
    act['loop'] = loop; act['frames'] = frames + 1; return act


def ease(t, a=0.0, b=1.0):
    """Smoothstep of t between a and b."""
    x = min(1.0, max(0.0, (t - a) / max(b - a, 1e-6))); return x * x * (3 - 2 * x)


def wave(t, n=1, phase=0.0): return math.sin(2 * math.pi * (n * t + phase))


# ---------------------------------------------------------------- finishing: unwrap, bake, split, export, catalog
def clip_bounds(arm, meshes, action, step=3):
    """Unity-space box around everything the clip reaches. Rest-pose bounds would cull a lunging mimic at the screen edge."""
    ad = arm.animation_data_create(); ad.action = action; ad.action_slot = action.slots[0]; lo, hi = np.full(3, 1e9), np.full(3, -1e9); end = int(action.frame_range[1])
    for f in sorted({*range(0, end, step), end}):
        bpy.context.scene.frame_set(f); dg = bpy.context.evaluated_depsgraph_get()
        for o in meshes:
            e = o.evaluated_get(dg); me = e.to_mesh(); a = np.zeros(len(me.vertices) * 3, np.float32); me.vertices.foreach_get('co', a); m = np.array(e.matrix_world); a = a.reshape(-1, 3) @ m[:3, :3].T + m[:3, 3]; e.to_mesh_clear(); lo = np.minimum(lo, a.min(0)); hi = np.maximum(hi, a.max(0))
    ad.action = None; return unity_bounds(lo.tolist(), hi.tolist())


def finish(aid, parts, arm=None, clips=(), size=1024, tags=(), materials=None, meta=None, bevel_r=0.004, ao_dist=0.25, cav_dist=0.03, boost=None, collider=None, preview=True, lod=False):
    """parts: objects tagged by part(). Parts sharing a mesh name become one submesh. All submeshes share one atlas.
    materials: {mesh name: {'surface': 'transparent', 'alpha': .5, 'emissionIntensity': 3.0, 'defaultHidden': True, ...}} is
    copied to the catalog for the Unity prefab builder. Submeshes are baked apart so alternates never shade each other."""
    groups = {}
    for p in parts: groups.setdefault(p['mesh'], []).append(p)
    names = list(groups); joined = []
    for g in names:
        for p in groups[g]:
            bm = bmesh.new(); bm.from_mesh(p.data); bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5); bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges[:]); bm.to_mesh(p.data); bm.free(); shade_by_angle(p, p['crease'])
        o = join(groups[g], g); triangulate(o); weighted_normals(o); at = o.data.attributes.new('grp', 'INT', 'FACE'); at.data.foreach_set('value', [names.index(g)] * len(o.data.polygons)); joined.append(o)
    for i, o in enumerate(joined): o.data.transform(Matrix.Translation((i * 40.0, 0, 0)))
    full = join(joined, aid) if len(joined) > 1 else joined[0]
    bst = None
    if boost: v = np.zeros(len(full.data.polygons), np.int32); full.data.attributes['grp'].data.foreach_get('value', v); bst = {i: boost.get(names[x], 1.0) for i, x in enumerate(v)}
    unique_unwrap(full, size, 5, boost=bst); d = os.path.join(OUT, aid)
    if arm: arm.data.pose_position = 'REST'
    tx = bake_set(full, d, aid, size, 'forge', ao_dist=ao_dist, cav_dist=cav_dist, bevel=bevel_r, cav_albedo=0.25); keep_only_atlas(full); outs = []
    own = lambda g: bool((materials or {}).get(g, {}).get('surface') or (materials or {}).get(g, {}).get('ownMaterial')); glow = lambda g: (materials or {}).get(g, {}).get('emissionIntensity')
    base = next((glow(g) for g in names if not own(g)), None)             # one Unity material holds one glow strength, so a different strength needs its own
    for i, g in enumerate(names):
        o = dup(full); o.name = o.data.name = g; bm = bmesh.new(); bm.from_mesh(o.data); lay = bm.faces.layers.int['grp']; bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[lay] != i], context='FACES'); bm.to_mesh(o.data); bm.free()
        o.data.transform(Matrix.Translation((-i * 40.0, 0, 0))); o.data.attributes.remove(o.data.attributes['grp']); finish_materials([o], 'M_' + aid + (('_' + g.split('_', 1)[-1]) if own(g) or glow(g) != base else '')); outs.append(o)
    bpy.data.objects.remove(full); mn, mx = world_bounds(outs); p = os.path.join(d, aid + '.fbx'); info = []
    for o in outs: o.name = o.data.name = o.name.split('.')[0]
    if arm:
        arm.data.pose_position = 'POSE'; arm.name = arm.data.name = 'Rig'
        for o in outs: o.modifiers.clear(); limit_weights(o); o.parent = arm; o.modifiers.new('Armature', 'ARMATURE').object = arm
        bpy.context.scene.frame_start = 0; bpy.context.scene.frame_end = max([int(a.frame_range[1]) for a in clips] or [1]); info = [{'name': a.name, 'frames': int(a['frames']), 'loop': bool(a['loop']), 'fps': 30, 'bounds': clip_bounds(arm, outs, a)} for a in clips]; export_rig(p, arm, outs, list(clips))
    else:
        e = bpy.data.objects.new(aid, None); bpy.context.collection.objects.link(e)
        for o in outs: o.vertex_groups.clear(); o.parent = e
        lows = []
        if lod:                                           # one submesh: the far copy takes the place of the whole model
            assert len(outs) == 1; outs[0].name = outs[0].data.name = aid + '_LOD0'; low = make_lod(outs[0], aid + '_LOD1'); low.parent = e; lows.append(low)
        export_static(p, [e] + outs + lows)
    write_fragment(aid, {'category': 'generated', 'kind': 'creature' if aid.startswith('chr_') else 'ui' if aid.startswith('ui_') else 'prop', 'rig': 'generic' if arm else None, 'pack': 'aetherfall', 'fbx': rel(p), 'textures': tx, 'bounds': unity_bounds(mn, mx), 'tris': [sum(tris(o) for o in outs)], 'tags': list(tags),
                         'meshes': [{'name': o.name, 'tris': tris(o), 'material': o.data.materials[0].name, **(materials or {}).get(o.name, {})} for o in outs], 'clips': info, 'bones': [b.name for b in arm.data.bones] if arm else [], 'pivot': 'bottom_center', **(meta or {})})
    log('finish', aid, 'tris', sum(tris(o) for o in outs), 'size', tuple(round(x, 2) for x in (mx - mn)))
    return outs, arm
