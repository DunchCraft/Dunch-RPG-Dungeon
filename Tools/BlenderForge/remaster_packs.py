"""Track A: non-destructive remaster of the purchased packs.

  blender --background --factory-startup --python remaster_packs.py -- [--cats arch,props,chars,weapons,headwear,wild,shared,anims]
                                                                       [--only id,id] [--shard i/n] [--list]
Reads curated-remaster.json and the local vault cache; writes Assets/_Aetherfall/Art/Remastered/** and catalog fragments.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *
import re, glob, fnmatch, traceback

CFG = json.load(open(os.path.join(HERE, 'curated-remaster.json'), encoding='utf-8'))
A = os.path.join(SRC, 'Assets'); POLY = os.path.join(A, 'PolysplitGames'); OUT = os.path.join(ART, 'Remastered'); WORK = os.path.join(CACHE, 'work')
TEXDIR = {'dungeon': r'Fantastic Dungeon Pack\2d\Textures', 'interior': r'Fantastic Interior Pack\2d\textures', 'wild': r'Story Wildlands Bundle\2d\textures'}
CATDIR = {'arch': 'Architecture', 'props': 'Props', 'chars': 'Characters', 'weapons': 'Weapons', 'headwear': 'Headwear', 'wild': 'Wildlands', 'shared': 'SharedMaterials', 'anims': 'Animations'}


# ---------------------------------------------------------------- Tidal Flask materials
def tf_source(pack, mname):
    """Resolve an FBX material name to its source maps: (base colour, normal, metallic/smoothness, emission mask, metal, smooth)."""
    d = os.path.join(A, TEXDIR[pack]); base = re.sub(r'\.\d+$', '', mname); f = lambda n: os.path.join(d, n + '.png'); has = lambda n: os.path.exists(f(n))
    metal, smooth = None, None
    if pack == 'dungeon':
        t = {'M_ENV_MOD_Wall': 'T_ENV_MOD_Wall_01_v1', 'M_ENV_MOD_Floor_v1': 'T_ENV_MOD_Floor_01_v1', 'M_ENV_MOD_StoneStack': 'T_ENV_MOD_StoneStack_01_v1', 'M_PROP_candle_dungeon': 'T_PROP_candle _dungeon'}.get(base)
        if not t: t = 'T_metal_dungeon_01' if base.startswith('M_metal_dungeon') else base.replace('M_', 'T_', 1)
    elif pack == 'interior':
        t = {'M_ENV_MOD_Wall': 'T_ENV_MOD_Interior_WallPainted_v1', 'M_ENV_MOD_Floor': 'T_ENV_MOD_Interior_PlanksLong_01_v1', 'M_ENV_MOD_Deco': 'T_ENV_MOD_Interior_WoodGeneric_v1', 'M_ENV_MOD_gateway_interior': 'T_ENV_MOD_Interior_gateway'}.get(base)
        if not t: t = base.replace('M_ENV_MOD_', 'T_ENV_MOD_', 1) if base.startswith('M_ENV_MOD_Interior_') else base.replace('M_', 'T_', 1)
        if base == 'M_PROP_metal_interior': metal, smooth = 0.75, 0.6
    else:
        t = CFG['wildMaterials'].get(base) or base.replace('M_', 'T_', 1)
    bc = f(t + '_BC') if has(t + '_BC') else f(t)
    if not os.path.exists(bc): raise RuntimeError(f'no base colour for {pack}:{mname} -> {t}')
    stem = [t, re.sub(r'_v\d$', '', t), re.sub(r'_v\d$', '_v1', t), re.sub(r'_0\d$', '', t)]
    pick = lambda suf: next((f(s + suf) for s in stem if has(s + suf)), None)
    return dict(name=t, bc=bc, n=pick('_N'), ms=pick('_MTSM'), e=pick('_E'), metal=metal, smooth=smooth)


def alpha_used(path):
    a = read_raw(path, 256)[..., 3]; return bool((a < 0.5).any())


def tf_mat(pack, mname, uv):
    s = tf_source(pack, mname); key = f'{pack}:{s["name"]}:{uv}'
    if key in REG: return REG[key]
    m = Mat(key); t = m.tex(s['bc'], uv); t.image.alpha_mode = 'CHANNEL_PACKED'; m.ch['albedo'] = t.outputs['Color']
    if alpha_used(s['bc']): m.ch['alpha'] = t.outputs['Alpha']; m.ch['bevel'] = 0.0
    if s['ms']:
        x = m.tex(s['ms'], uv, True); x.image.alpha_mode = 'CHANNEL_PACKED'; sp = m.node('ShaderNodeSeparateColor'); m.nt.links.new(x.outputs['Color'], sp.inputs[0])
        m.ch['metal'] = sp.outputs[0]; m.ch['smooth'] = m.math('MULTIPLY', x.outputs['Alpha'], 1.15, True)
    else: m.ch['smooth'] = 0.35
    if s['metal'] is not None: m.ch['metal'], m.ch['smooth'] = s['metal'], s['smooth']
    if s['n']:
        x = m.tex(s['n'], uv, True); n = m.node('ShaderNodeNormalMap', uv_map=uv); m.nt.links.new(x.outputs['Color'], n.inputs['Color']); m.ch['normal'] = n.outputs[0]
    else: m.ch['normal'] = m.bump(t.outputs['Color'], 0.18, 0.006)
    if s['e']: x = m.tex(s['e'], uv, True); m.ch['emit'] = m.mix(1.0, t.outputs['Color'], x.outputs['Color'], 'MULTIPLY')
    return m


def shared_name(pack, mname): return 'env_' + re.sub(r'^T_(ENV_)?(MOD_)?', '', tf_source(pack, mname)['name']).lower().replace(' ', '')


def job_shared(sid, c):
    """Tileable set for modular pieces. AO and cavity are derived in texture space so neighbouring modules never show seams."""
    s = tf_source(c['pack'], c['material']); size = c.get('size', 2048); bc = read_raw(s['bc'], size); alpha = bc[..., 3]; rgb = srgb2lin(bc[..., :3]); cut = bool((alpha < 0.5).any())
    L = lin2srgb(rgb) @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    if cut: solid = alpha > 0.5; rgb = np.where(solid[..., None], rgb, rgb[solid].mean(0)); L = np.where(solid, L, L[solid].mean())
    if s['n']: n = read_raw(s['n'], size)[..., :3] * 2 - 1
    else:
        h = box_blur(L, 1, True) * (0.6 if cut else 1.6); gx = np.roll(h, -1, 1) - np.roll(h, 1, 1); gy = np.roll(h, -1, 0) - np.roll(h, 1, 0)
        n = np.stack([-gx * size / 512, -gy * size / 512, np.ones_like(h)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
    div = lambda r: sum((np.roll(b, -r, ax) - np.roll(b, r, ax)) for b, ax in ((box_blur(n[..., 0], r, True), 1), (box_blur(n[..., 1], r, True), 0)))
    cav = np.clip(0.5 + 0.9 * div(max(1, size // 1024)) + 0.6 * div(size // 256), 0, 1)
    low = sum(np.clip(box_blur(L, r, True) - L, 0, 1) / (box_blur(L, r, True) + 0.06) for r in (size // 170, size // 64)) / 2
    ao = np.clip(1 - 1.25 * low - 0.5 * np.clip(0.5 - cav, 0, 1), 0.25, 1)
    if s['ms']: ms = read_raw(s['ms'], size); metal, smooth = ms[..., 0], np.clip(ms[..., 3] * 1.15, 0, 1)
    else: metal, smooth = np.full_like(L, s['metal'] or 0.0), np.full_like(L, s['smooth'] or (0.2 if cut else 0.35))
    d = os.path.join(OUT, CATDIR['shared'], sid); b = os.path.join(d, sid)
    col = harmonize(rgb, 'wild' if c['pack'] == 'wild' else 'env', cav, 0.0 if cut else 0.25)
    write_png(b + '_Albedo.png', np.concatenate([col, (alpha if cut else np.ones_like(alpha))[..., None]], -1)); write_png(b + '_Normal.png', n * 0.5 + 0.5)
    write_png(b + '_MaskMap.png', pack_mask(metal, ao, cav, smooth))
    write_fragment(sid, {'kind': 'material', 'category': 'shared', 'pack': c['pack'], 'path': rel(d), 'tileable': True, 'textures': {'albedo': sid + '_Albedo.png', 'normal': sid + '_Normal.png', 'mask': sid + '_MaskMap.png', 'alphaClip': cut, 'size': size}})


# ---------------------------------------------------------------- static architecture, props, wildlands
def boundary_ratio(o):
    bm = bmesh.new(); bm.from_mesh(o.data); n = sum(1 for e in bm.edges if len(e.link_faces) == 1); t = max(1, len(bm.edges)); bm.free(); return n / t


def recentre(o):
    """Bottom-centre floor pivot. Returns where the artist's pivot went (doors still hinge there, lamps still hang there)."""
    mn, mx = world_bounds([o]); off = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z)); o.data.transform(Matrix.Translation(-off)); return -off


def finish_static(aid, cat, o, frag, d, lod=True):
    triangulate(o); o.name = o.data.name = aid + '_LOD0'; objs = [o]; t0 = tris(o)
    if lod and t0 >= 60: objs.append(make_lod(o, aid + '_LOD1'))
    e = bpy.data.objects.new(aid, None); bpy.context.collection.objects.link(e)
    for x in objs: x.parent = e
    mn, mx = world_bounds([o]); p = os.path.join(d, aid + '.fbx'); export_static(p, [e] + objs)
    write_fragment(aid, {'category': cat, 'fbx': rel(p), 'bounds': unity_bounds(mn, mx), 'tris': [tris(x) for x in objs], 'pivot': 'bottom_center', **frag})


def job_static(aid, c, cat):
    objs = import_fbx(os.path.join(A, c['src'])); pack = c['pack']; ov = c.get('matOverride', {}); d = os.path.join(OUT, CATDIR[cat], aid)
    ms = [o for o in objs if o.type == 'MESH' and not o.hide_viewport and not o.hide_get() and not re.search(r'LOD[1-9]', o.name)]; shared = c.get('shared', False); used = []
    for o in ms:
        if o.data.users > 1: o.data = o.data.copy()
        o.data.uv_layers[0].name = 'SRC'
        for l in [l.name for l in o.data.uv_layers][1:]: o.data.uv_layers.remove(o.data.uv_layers[l])
        for sl in o.material_slots:
            nm = re.sub(r'\.\d+$', '', sl.material.name); nm = ov.get(nm, nm)
            if shared:
                sn = shared_name(pack, nm); used.append(sn); sl.material = bpy.data.materials.get('M_' + sn) or bpy.data.materials.new('M_' + sn)
            else: sl.material = tf_mat(pack, nm, 'SRC').m
    parts = sorted(o.name for o in ms); o = join(ms, aid); st = clean_mesh(o); piv = recentre(o); open_ = boundary_ratio(o)
    frag = {'kind': 'static', 'pack': pack, 'tags': c['tags'], 'sourcePivot': to_unity(piv), 'source': c['src'], 'cleanup': st, 'sourceParts': parts}
    if shared:
        o.data.uv_layers['SRC'].name = 'UVMap'; frag['materials'] = [s.material.name[2:] for s in o.material_slots]; frag['doubleSided'] = any(bpy.data.materials.get('M_' + u) and u in CFG['alphaSets'] for u in used)
        finish_static(aid, cat, o, frag, d)
        return
    triangulate(o); size = c.get('size') or atlas_size(o, c.get('density', 512), 256, 2048); unique_unwrap(o, size)
    mx = max(o.dimensions); tx = bake_set(o, d, aid, size, c.get('look') or ('wild' if pack == 'wild' else 'env'), ao_dist=min(0.5, max(0.06, mx * 0.3)), cav_dist=min(0.05, max(0.012, mx * 0.05)), bevel=min(0.010, max(0.0015, mx * 0.006)))
    keep_only_atlas(o); finish_materials([o], 'M_' + aid); frag.update(textures=tx, doubleSided=bool(tx.get('alphaClip')) or open_ > 0.2)
    finish_static(aid, cat, o, frag, d)


# ---------------------------------------------------------------- Polysplit palettes
def mat_colors(name):
    p = next(iter(glob.glob(os.path.join(POLY, '**', name + '.mat'), recursive=True)), None)
    if not p: raise RuntimeError('missing ' + name)
    t = open(p).read(); g = lambda k: [float(x) for x in re.search(k + r': \{r: ([\d.e-]+), g: ([\d.e-]+), b: ([\d.e-]+)', t).groups()]
    return [g('_Color1'), g('_Color2'), g('_Color3')], g('_EyeWhiteColor')


GENERIC = os.path.join(POLY, r'LowPolyMedievalFantasyBipedCreatures\Materials_Shaders_Textures\genericRGB_medievalTexture.png')
# authored (metal, smoothness) for the palette's three material classes: R cloth or skin, G leather or hair, B metal
CLASS = {'objects': ((0, .18), (0, .50), (.85, .82)), 'body': ((0, .38), (0, .48), (0, .30)), 'stone': ((0, .10), (0, .25), (.2, .4)), 'bone': ((0, .42), (0, .25), (0, .35)),
         'normal': ((.85, .70), (0, .50), (.95, .85)), 'w_bone': ((0, .45), (0, .50), (.10, .50)), 'obsidian': ((.55, 1.0), (.25, .55), (.80, .80)), 'ornate': ((.10, .55), (1.0, .90), (.90, .85))}


def palette_images(kind, src):
    """Cached palette pair: flat colour (with skin behind the face decals) and per-class metal / smoothness."""
    os.makedirs(WORK, exist_ok=True); tag = f'{kind}_{zlib.crc32(str(src).encode()):08x}'; col, cls = os.path.join(WORK, tag + '_col.png'), os.path.join(WORK, tag + '_cls.png')
    if os.path.exists(col) and os.path.exists(cls): return col, cls
    g = read_raw(GENERIC, 1024); k = g[..., :3]
    if isinstance(src, str) and os.path.sep in src: px = read_raw(src, 1024); rgb = px[..., :3]; a = px[..., 3]
    else:
        c, white = mat_colors(src if isinstance(src, str) else src[0]); lin = srgb2lin(k) @ srgb2lin(np.array(c)); lin[(k.min(-1) > 0.78)] = srgb2lin(np.array(white)); rgb = lin2srgb(lin); a = g[..., 3]
    skin = rgb[int(1024 * .95):int(1024 * .97), int(1024 * .20):int(1024 * .24)].reshape(-1, 3).mean(0)
    rgb = np.where((a < 0.5)[..., None], skin, rgb); rgb = rgb * a[..., None] + skin * (1 - a[..., None]) if kind == 'body' else rgb
    i = np.argmax(k, -1); t = np.array(CLASS[kind], np.float32)[i]; t[k.max(-1) < 0.05] = (0, .2)
    tmp = f'.{os.getpid()}.png'                          # several workers may build the same palette; publish it atomically
    for path, arr in ((cls, np.concatenate([t, np.zeros(t.shape[:2] + (1,), np.float32)], -1)), (col, np.concatenate([rgb, a[..., None]], -1))):
        write_png(path + tmp, arr)
        try: os.replace(path + tmp, path)
        except PermissionError: os.remove(path + tmp)     # another worker already published it and has it open
    return col, cls


def poly_mat(name, kind, src, uv='SRC', bevel=None):
    col, cls = palette_images(kind, src); m = Mat(name); t = m.tex(col, uv); t.image.alpha_mode = 'CHANNEL_PACKED'; x = m.tex(cls, uv, True); s = m.node('ShaderNodeSeparateColor'); m.nt.links.new(x.outputs['Color'], s.inputs[0])
    grain = m.noise(38, 5, 0.65); m.ch['albedo'] = m.mix(1.0, t.outputs['Color'], m.ramp(grain, [(0.25, 0.80), (0.75, 1.0)]), 'MULTIPLY')      # brushed paint variation instead of flat vector colour
    m.ch['metal'] = s.outputs[0]; m.ch['smooth'] = m.math('ADD', s.outputs[1], m.math('MULTIPLY', m.math('SUBTRACT', grain, 0.5), 0.35), True); m.ch['alpha'] = t.outputs['Alpha']; m.ch['normal'] = m.bump(grain, 0.06, 0.002)
    if bevel is not None: m.ch['bevel'] = bevel
    return m


# ---------------------------------------------------------------- characters (Phase 0 cull + tuck + weight transfer)
def cull_hidden_skin(meshes, arm):
    """Remove geometry that sits underneath other geometry so nothing can poke through when the rig deforms.
    Skin / hair / face meshes (rank 0) are tested against every clothing polygon:
      tight  - rays start 15 mm *inside* the surface, must hit the inner side of a garment within 6.5 cm on the centre
               ray and >= 75% of a 22-degree cone;
      loose  - the whole 70-degree outward cone is blocked within 45 cm (robes, bodices, helmets);
      skirt  - below the waist, every ray toward a possible camera is blocked (legs inside a dress or robe).
    Clothing is tested against *other* garments with the tight rule only, and only by cloth lying outside it.
    A polygon is deleted when all its corners are covered. Covered corners that survive on boundary polygons are
    tucked 6 mm inward and take the bone weights of the garment over them, so cuffs and collars move in lockstep."""
    from mathutils.bvhtree import BVHTree
    bpy.context.view_layer.update()
    body_slots = lambda o: {i for i, sl in enumerate(o.material_slots) if sl.material and 'Body' in sl.material.name}
    is_body = lambda o: len(body_slots(o)) == len(o.material_slots)
    verts, polys, owner = [], [], []
    for o in meshes:
        bs = body_slots(o); base = len(verts); mw = o.matrix_world; verts += [mw @ v.co for v in o.data.vertices]
        for p in o.data.polygons:
            if p.material_index in bs: continue
            polys.append([base + i for i in p.vertices]); owner.append((o, tuple(p.vertices)))
    if not polys: return {'culled': 0, 'tucked': 0}
    bvh = BVHTree.FromPolygons(verts, polys); waist = (arm.matrix_world @ arm.data.bones['pelvis_joint'].head_local).z
    cam_dirs = [Vector((math.cos(az) * math.cos(el), math.sin(az) * math.cos(el), math.sin(el))) for el in map(math.radians, (20, 35, 50)) for az in [i * math.pi / 6 for i in range(12)]] + [Vector((0, 0, 1))]
    IN = 0.015

    def cast(origin, d, maxd, skip=None, beyond=0.0):
        o = origin; left = maxd; travelled = 0.0
        for _ in range(4):
            loc, nrm, idx, dist = bvh.ray_cast(o, d, left)
            if loc is None: return None
            travelled += dist
            if nrm.dot(d) > 0.0 and owner[idx][0] is not skip and travelled >= beyond: return idx
            o = loc + d * 0.0006; left -= dist + 0.0006; travelled += 0.0006
            if left <= 0: return None
        return None

    def cone(n, ang, k=8):
        t = n.orthogonal().normalized(); b2 = n.cross(t); a = math.radians(ang)
        return [(n * math.cos(a) + (t * math.cos(i * 2 * math.pi / k) + b2 * math.sin(i * 2 * math.pi / k)) * math.sin(a)).normalized() for i in range(k)]

    def tight(p, n, skip=None, beyond=0.0):
        o = p - n * IN
        if cast(o, n, IN + 0.05, skip, beyond) is None: return False
        return sum(cast(o, d, IN + 0.06, skip, beyond) is not None for d in cone(n, 22)) >= 6
    removed = tucked = 0; doomed = []
    for o in meshes:
        body = is_body(o); bs = body_slots(o); mw = o.matrix_world; mwi = mw.inverted(); nmat = mw.to_3x3().inverted().transposed()
        me = o.data; tcov = [False] * len(me.vertices); cov = [False] * len(me.vertices); cand = set()
        for pl in me.polygons:
            if body or pl.material_index not in bs: cand.update(pl.vertices)
        for vi in cand:
            v = me.vertices[vi]; p = mw @ v.co; n = (nmat @ v.normal).normalized()
            if n.length < 0.5: continue
            if body:
                tcov[vi] = tight(p, n); c = tcov[vi] or all(cast(p - n * IN, d, 0.45) is not None for d in [n] + cone(n, 40) + cone(n, 70))
                if not c and p.z < waist - 0.05: c = sum(cast(p + d * 0.004, d, 2.0) is not None for d in cam_dirs) >= 0.8 * len(cam_dirs)
                cov[vi] = c
            else: cov[vi] = tcov[vi] = tight(p, n, skip=o, beyond=IN + 0.001)
        dead = {pl.index for pl in me.polygons if (body or pl.material_index not in bs) and all(cov[i] for i in pl.vertices)}
        keep = {i for pl in me.polygons if pl.index not in dead for i in pl.vertices}
        if body:
            for vi in keep:
                if not tcov[vi]: continue
                v = me.vertices[vi]; p = mw @ v.co; n = (nmat @ v.normal).normalized(); loc, nrm, idx, dist = bvh.find_nearest(p, 0.03)
                if loc is not None:
                    src, pv = owner[idx]; smw = src.matrix_world; sv = min(pv, key=lambda i: (smw @ src.data.vertices[i].co - p).length)
                    w = {src.vertex_groups[g.group].name: g.weight for g in src.data.vertices[sv].groups if g.weight > 0}
                    if w:
                        for g in o.vertex_groups: g.remove([vi])
                        for name, wt in w.items(): (o.vertex_groups.get(name) or o.vertex_groups.new(name=name)).add([vi], wt, 'REPLACE')
                v.co = mwi @ (p - n * 0.006); tucked += 1
        if dead: doomed.append((me, dead))
    for me, dead in doomed:                                  # only now: deleting renumbers vertices that `owner` still points at
        bm = bmesh.new(); bm.from_mesh(me); bm.faces.ensure_lookup_table(); bmesh.ops.delete(bm, geom=[bm.faces[i] for i in dead], context='FACES'); bm.to_mesh(me); bm.free(); removed += len(dead)
    return {'culled': removed, 'tucked': tucked}


SKIRT = {'Front': ['Front_coatTail1', 'Front_coatTail2', 'Front_coatTail3', 'Front_oatTail4'], 'Back': ['Back_coatTail1', 'Back_coatTail2', 'Back_coatTail3', 'Back_coatTail4'],
         'L': [f'L_coatTail_joint{i}' for i in (1, 2, 3, 4)], 'R': [f'R_coatTail_joint{i}' for i in (1, 2, 3, 4)]}


def rig_hanging_cloth(meshes, arm):
    """Tabards, loincloths and coat tails skinned rigidly to the pelvis move onto the rig's coat-tail chains, which the
    retargeter swings with the legs, so a striding knee lifts the cloth instead of punching through it."""
    aw = arm.matrix_world; pel = aw @ arm.data.bones['pelvis_joint'].head_local; heads = {k: [(aw @ arm.data.bones[b].head_local).z for b in v] for k, v in SKIRT.items()}; n = 0
    for o in meshes:
        if all(sl.material and 'Body' in sl.material.name for sl in o.material_slots): continue
        pg = o.vertex_groups.get('pelvis_joint')
        if not pg: continue
        mw = o.matrix_world
        for v in o.data.vertices:
            tot = sum(g.weight for g in v.groups) or 1.0; pw = next((g.weight for g in v.groups if g.group == pg.index), 0.0); w = mw @ v.co; drop = pel.z - w.z
            if pw / tot < 0.5 or drop < 0.10: continue
            dx, dy = w.x - pel.x, w.y - pel.y; side = ('Front' if dy < 0 else 'Back') if abs(dy) >= abs(dx) * 0.8 else ('L' if dx > 0 else 'R'); f = min(1.0, (drop - 0.10) / 0.12)
            hz = heads[side]; j = max(i for i in range(4) if w.z <= hz[i] or i == 0)
            if j < 3 and w.z < hz[j]: t = min(1.0, (hz[j] - w.z) / max(1e-4, hz[j] - hz[j + 1])); shares = {SKIRT[side][j]: 1 - t, SKIRT[side][j + 1]: t}
            else: shares = {SKIRT[side][j]: 1.0}
            pg.add([v.index], pw * (1 - f), 'REPLACE')
            for name, sh in shares.items():
                if sh > 0.001: (o.vertex_groups.get(name) or o.vertex_groups.new(name=name)).add([v.index], pw * f * sh, 'ADD')
            n += 1
    return n


FULL = ('GreatHelm', 'ArmetHelmet', 'Hood', 'Coif', 'Wimple', 'Cowl'); PART = ('Hat', 'Beret', 'Headwear', 'SkullCap', 'Escoffion', 'Headband')
HELD = ('_Sword', '_Greatsword', '_GreatswordScabbard', '_SwordSheathed', '_Bow', '_Arrow', '_Staff', '_Dagger', '_Dagger_L', '_Dagger_R', '_Hammer', '_Ladle')


def visible_parts(c, meshes):
    """Which source meshes make up the look. Curated recipes win; otherwise the FBX visibility flags plus a hair rule:
    full helmets and hoods hide hair, partial hats use the pack's under-hat hair, bare heads use hair_1."""
    names = [o.name for o in meshes if not (o.hide_viewport or o.hide_render or o.hide_get())]; every = {o.name for o in meshes}
    if 'hair' in c: names = [n for n in names if 'hair' not in n.lower()] + [h for h in c['hair'] if h in every]
    elif c['kind'] in ('hero', 'npc'):
        gear = [n for n in names if 'hair' not in n.lower() and 'unworn' not in n]; full = any(k in n for n in gear for k in FULL); part = any(k in n for n in gear for k in PART)
        names = [n for n in names if 'hair_' not in n.lower() or n.startswith('facialHair')]; sex = c['src'].split('\\')[-1][0]
        pick = None if full else (f'{sex}_hair_{"1b" if sex == "F" else "2b"}' if part else f'{sex}_hair_1')
        if pick in every: names.append(pick)
    drop = list(c.get('drop', [])) + (['*' + h for h in HELD] if c['kind'] in ('hero', 'npc') else [])
    return [n for n in names if not any(fnmatch.fnmatch(n, p) for p in drop)]


def job_char(cid, c):
    objs = import_fbx(os.path.join(POLY, c['src'])); arm = next(o for o in objs if o.type == 'ARMATURE'); arm.data.pose_position = 'REST'; bpy.context.view_layer.update(); meshes = [o for o in objs if o.type == 'MESH']; want = set(visible_parts(c, meshes)); keep = []
    for o in meshes:
        if o.name in want: o.hide_set(False); o.hide_viewport = False; o.hide_render = False; keep.append(o)
        else: bpy.data.objects.remove(o)
    held = set(c.get('weaponParts', [])); report = {}
    # outfits that show skin carry it inside the clothing mesh; the standalone body half underneath is then redundant
    for half in ('Top', 'Bottom'):
        if any(half in o.name and 'Body' not in o.name and len(o.material_slots) > 1 and any(s.material and 'Body' in s.material.name for s in o.material_slots) for o in keep):
            for o in [o for o in keep if f'{half}Body' in o.name]: keep.remove(o); bpy.data.objects.remove(o)
    worn = [o for o in keep if o.name not in held]
    report.update(cull_hidden_skin(worn, arm)); report['skirtVerts'] = rig_hanging_cloth(worn, arm); keep = [o for o in keep if len(o.data.polygons)]
    mw = arm.matrix_world.copy(); select([arm]); head = []
    for o in keep:
        if o.data.users > 1: o.data = o.data.copy()
        m = o.matrix_world.copy(); o.parent = None; o.data.transform(m); o.matrix_world = Matrix.Identity(4)
    select([arm]); arm.parent = None; arm.matrix_world = mw; bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    st = {'welded': 0, 'flipped': 0}
    for o in keep:
        r = clean_mesh(o, weighted=False)
        for k in st: st[k] += r.get(k, 0)
        o.data.uv_layers[0].name = 'SRC'
        for l in [l.name for l in o.data.uv_layers][1:]: o.data.uv_layers.remove(o.data.uv_layers[l])
        face = any(k in o.name for k in ('Head', 'eyes', 'mouth', 'eyebrows', 'facialHair')) and 'Headwear' not in o.name; at = o.data.attributes.new('boost', 'FLOAT', 'FACE'); at.data.foreach_set('value', [1.8 if face else 1.0] * len(o.data.polygons))
        card = any(k in o.name.lower() for k in ('eyes', 'mouth', 'eyebrows')); vl = o.data.attributes.new('veil', 'INT', 'FACE'); vl.data.foreach_set('value', [int(card)] * len(o.data.polygons))
        wp = o.data.attributes.new('held', 'INT', 'FACE'); wp.data.foreach_set('value', [1 if o.name in held else 0] * len(o.data.polygons))
    if 'recolor' in c: b, ob = c['recolor'].get('body'), c['recolor'].get('objects')
    else:
        tx = lambda sub, n: os.path.join(POLY, 'LowPolyMedievalFantasyHeroes', 'Materials_Shaders_Textures', sub, f'medievalTexture_{n}.png'); b, ob = tx('BodyPreColors', c['body']), tx('ObjectPreColors', c['objects'])
    mb = poly_mat(cid + ':body', c.get('bodyClass', 'body'), b); mo = poly_mat(cid + ':objects', 'objects', ob) if ob else mb
    for o in keep:
        for s in o.material_slots: s.material = mb.m if s.material and 'Body' in s.material.name else mo.m
    names = sorted(o.name for o in keep); mesh = join(keep, cid); triangulate(mesh); weighted_normals(mesh)
    n = len(mesh.data.polygons); v = np.zeros(n, np.float32); mesh.data.attributes['boost'].data.foreach_get('value', v); size = c.get('size', 1024); unique_unwrap(mesh, size, 4, boost={i: float(x) for i, x in enumerate(v) if x != 1.0})
    d = os.path.join(OUT, CATDIR['chars'], cid); tx = bake_set(mesh, d, cid, size, 'char', ao_dist=0.30, cav_dist=0.03, bevel=0.004); keep_only_atlas(mesh); finish_materials([mesh], 'M_' + cid)
    parts = [mesh]
    if held:                                             # built-in weapons stay a separate skinned mesh so gear can replace them
        bm = bmesh.new(); bm.from_mesh(mesh.data); lay = bm.faces.layers.int['held']; w = mesh.copy(); w.data = mesh.data.copy(); bpy.context.collection.objects.link(w); w.name = w.data.name = 'Mesh_Weapon'
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[lay]], context='FACES'); bm.to_mesh(mesh.data); bm.free(); b2 = bmesh.new(); b2.from_mesh(w.data); l2 = b2.faces.layers.int['held']; bmesh.ops.delete(b2, geom=[f for f in b2.faces if not f[l2]], context='FACES'); b2.to_mesh(w.data); b2.free(); parts.append(w)
    mesh.name = mesh.data.name = 'Mesh_Body'; arm.name = 'rootSkeleton'; arm.data.name = 'rootSkeleton'
    for p in parts:
        for a in ('boost', 'held', 'veil'):
            if a in p.data.attributes: p.data.attributes.remove(p.data.attributes[a])
        for m in list(p.modifiers): p.modifiers.remove(m)
        limit_weights(p); p.parent = arm; m = p.modifiers.new('Armature', 'ARMATURE'); m.object = arm
    for o in [o for o in bpy.data.objects if o.type == 'EMPTY']: bpy.data.objects.remove(o)
    arm.data.pose_position = 'POSE'; p = os.path.join(d, cid + '.fbx'); mn, mx = world_bounds(parts); open_ = boundary_ratio(mesh); export_rig(p, arm, parts)
    write_fragment(cid, {'category': 'chars', 'kind': 'character', 'family': c['kind'], 'rig': 'humanoid', 'fbx': rel(p), 'textures': tx, 'bounds': unity_bounds(mn, mx), 'tris': [sum(tris(x) for x in parts)], 'pack': 'polysplit', 'source': 'PolysplitGames/' + c['src'].replace('\\', '/'),
                         'sockets': {'right': 'R_equip_joint', 'left': 'L_equip_joint', 'head': 'head_joint'}, 'gear': {k: c[k] for k in ('right', 'left') if k in c}, 'meshes': [x.name for x in parts], 'bones': len(arm.data.bones), 'clipSet': 'humanoid', 'cleanup': {**st, **report}, 'sourceParts': names, 'doubleSided': open_ > 0.02, 'pivot': 'feet_center'})


# ---------------------------------------------------------------- weapons and headwear
TIERS = {'Normal': ('normal', 'common'), 'Ornate': ('ornate', 'uncommon'), 'Obsidian': ('obsidian', 'rare'), 'Bone': ('bone', 'very_rare')}


def weapon_jobs():
    out = []
    for tier, (tag, rarity) in TIERS.items():
        for f in sorted(glob.glob(os.path.join(POLY, 'LowPolyMedievalFantasyAdvancedWeapons', 'AdvancedWeapons', tier, '*.fbx'))):
            n = os.path.splitext(os.path.basename(f))[0]; k = re.sub(r'_?(BoneSet|OrnateSet|ObsidianSet|Set|Bone|Ornate|Obsidian|solo)', '', n).strip('_').lower().replace('bow_arrowquiver', 'bow_quiver').replace('crossbow_boltquiver', 'crossbow_quiver')
            wid = 'w_' + k + ('' if tag == 'normal' else '_' + tag); grip = 'shield' if 'shield' in k else 'staff' if k in ('staff', 'spear', 'poleaxe') else 'bow' if k in ('bow', 'longbow', 'crossbow') else 'none' if 'quiver' in k or k in ('arrow', 'bolt') else 'blade'
            out.append((wid, {'src': os.path.relpath(f, POLY), 'tier': tag, 'rarity': rarity, 'grip': grip, 'type': k, 'rel': 'weapon'}))
    return out


def headwear_jobs():
    out = []
    for f in sorted(glob.glob(os.path.join(POLY, 'LowPolyMedievalFantasyHeroes', 'BasicHeadwear', '*.fbx')) + glob.glob(os.path.join(POLY, 'LowPolyMedievalFantasyHeroes', 'AdvancedHeadwear', '*', '*.fbx'))):
        n = os.path.splitext(os.path.basename(f))[0]; grp = os.path.basename(os.path.dirname(f)); rules = CFG['headwearColors']; col = next((v for k, v in rules.items() if k in n), rules.get(grp, 'objectColor6'))
        out.append(('hw_' + n.lower().replace('_addon', ''), {'src': os.path.relpath(f, POLY), 'objects': col, 'group': grp}))
    return out


def job_gear(wid, c, cat):
    objs = import_fbx(os.path.join(POLY, c['src'])); ms = [o for o in objs if o.type == 'MESH' and not (o.hide_viewport or o.hide_get())]
    if cat == 'weapons':
        m2 = [o for o in ms if 'Scabbard' not in o.name]
        if len(m2) > 1: m2 = [o for o in m2 if not o.name.startswith(('Arrow', 'Bolt'))]
        ms = m2
        t = os.path.join(POLY, 'LowPolyMedievalFantasyAdvancedWeapons', 'Materials_Shaders_Textures', 'WeaponPreColoredTextures', f'medievalTexture_{c["tier"]}_col.png'); kind = 'w_bone' if c['tier'] == 'bone' else c['tier']; bev = 0.003
    else: t = os.path.join(POLY, 'LowPolyMedievalFantasyHeroes', 'Materials_Shaders_Textures', 'ObjectPreColors', f'medievalTexture_{c["objects"]}.png'); kind = 'objects'; bev = 0.0025
    for o in ms:
        o.data.uv_layers[0].name = 'SRC'
        for l in [l.name for l in o.data.uv_layers][1:]: o.data.uv_layers.remove(o.data.uv_layers[l])
    names = [o.name for o in ms]; o = join(ms, wid); o.modifiers.clear(); o.vertex_groups.clear(); mt = poly_mat('gear', kind, t, bevel=bev); o.data.materials.clear(); o.data.materials.append(mt.m); st = clean_mesh(o, sharp_deg=12)
    frag = {'kind': 'weapon' if cat == 'weapons' else 'headwear', 'pack': 'polysplit', 'source': 'PolysplitGames/' + c['src'].replace('\\', '/'), 'cleanup': st, 'sourceParts': names, 'category': cat}
    if cat == 'headwear':
        r = import_fbx(os.path.join(POLY, CFG['chars']['chr_pc_fighter']['src'])); arm = next(x for x in r if x.type == 'ARMATURE'); hp = arm.matrix_world @ arm.data.bones['head_joint'].head_local
        for x in r: bpy.data.objects.remove(x)
        o.data.transform(Matrix.Translation(-hp)); frag.update(pivot='head_joint', socket='head_joint', group=c['group'])
    else: frag.update(pivot='grip', grip=c['grip'], tier=c['tier'], rarity=c['rarity'], weaponType=c['type'])
    triangulate(o); size = atlas_size(o, 900, 256, 512); unique_unwrap(o, size, 4); d = os.path.join(OUT, CATDIR[cat], wid)
    tx = bake_set(o, d, wid, size, 'char', ao_dist=0.10, cav_dist=0.015, bevel=bev, cav_albedo=0.45); keep_only_atlas(o); finish_materials([o], 'M_' + wid); o.name = o.data.name = wid; mn, mx = world_bounds([o]); p = os.path.join(d, wid + '.fbx'); export_static(p, [o])
    write_fragment(wid, {**frag, 'fbx': rel(p), 'textures': tx, 'bounds': unity_bounds(mn, mx), 'tris': [tris(o)], 'doubleSided': boundary_ratio(o) > 0.02})


# ---------------------------------------------------------------- animation (Mixamo -> Polysplit)
MAP = {'Hips': 'pelvis_joint', 'Spine': 'waist_joint', 'Spine2': 'chest_joint', 'Neck': 'neck_joint', 'Head': 'head_joint'}
for S, s in (('Left', 'L'), ('Right', 'R')):
    MAP.update({f'{S}Shoulder': f'{s}_clavicle_joint', f'{S}Arm': f'{s}_shoulder_joint', f'{S}ForeArm': f'{s}_elbow_joint', f'{S}Hand': f'{s}_wrist_joint', f'{S}UpLeg': f'{s}_thigh_joint', f'{S}Leg': f'{s}_knee_joint', f'{S}Foot': f'{s}_ankle_joint', f'{S}ToeBase': f'{s}_ball_joint'})
    for fm, fp in (('Index', 'index'), ('Middle', 'mid'), ('Ring', 'ring'), ('Pinky', 'pinky'), ('Thumb', 'thumb')):
        for i in (1, 2, 3): MAP[f'{S}Hand{fm}{i}'] = f'{s}_{fp}Finger_joint{i}'
LOOPS = {'idle', 'idle_combat', 'walk', 'run', 'sneak'}


def job_anim(aid, c):
    clip, fname = c['clip'], c['file']; objs = import_fbx(os.path.join(POLY, CFG['chars']['chr_pc_fighter']['src'])); tgt = next(o for o in objs if o.type == 'ARMATURE')
    for o in objs:
        if o is not tgt: bpy.data.objects.remove(o)
    tgt.parent = None; select([tgt]); bpy.ops.object.transform_apply(location=True, rotation=True, scale=True); tgt.name = tgt.data.name = 'rootSkeleton'; tgt.animation_data_clear()
    for a in list(bpy.data.actions): bpy.data.actions.remove(a)
    so = import_fbx(os.path.join(SRC, 'Animations', fname)); src = next(o for o in so if o.type == 'ARMATURE'); act = src.animation_data.action; f0, f1 = [int(round(x)) for x in act.frame_range]
    sname = lambda b: 'mixamorig:' + b if 'mixamorig:' + b in src.pose.bones else b; Ws, Wt = src.matrix_world.copy(), tgt.matrix_world.copy()
    srest = {k: (Ws @ src.data.bones[sname(k)].matrix_local).to_quaternion() for k in MAP}; trest = {b.name: b.matrix_local.copy() for b in tgt.data.bones}
    hip_s = Ws @ src.data.bones[sname('Hips')].head_local; scale = trest['pelvis_joint'].to_translation().z / max(hip_s.z, 1e-6); inv = {v: k for k, v in MAP.items()}; order = list(tgt.data.bones)
    new = bpy.data.actions.new(clip); tgt.animation_data_create().action = new; Prest = trest['pelvis_joint'].to_3x3(); last = {}
    for pb in tgt.pose.bones: pb.rotation_mode = 'QUATERNION'
    for fr in range(f0, f1 + 1):
        bpy.context.scene.frame_set(fr); pose = {}
        for b in order:
            rest = trest[b.name]; par = pose[b.parent.name] if b.parent else None; rel_ = (trest[b.parent.name].inverted() @ rest) if b.parent else rest
            if b.name in inv:
                sb = src.pose.bones[sname(inv[b.name])]; d = (Ws @ sb.matrix).to_quaternion() @ srest[inv[b.name]].inverted(); qt = Wt.to_quaternion().inverted() @ d @ (Wt @ rest).to_quaternion()
                if b.parent: head = (par @ rel_).to_translation()
                else: dp = (Ws @ sb.head - hip_s) * scale; dp.x = dp.y = 0; head = rest.to_translation() + dp
                M = Matrix.Translation(head) @ qt.to_matrix().to_4x4()
            else: M = par @ rel_ if par else rest
            pose[b.name] = M
        # skirt drive: front follows the most-forward thigh, back the most-backward, sides follow their own leg
        P = pose['pelvis_joint']; toRest = Prest @ P.to_3x3().inverted(); ang = {}
        for sd in ('L', 'R'):
            dv = toRest @ (pose[f'{sd}_knee_joint'].to_translation() - pose[f'{sd}_thigh_joint'].to_translation()); ang[sd] = (math.atan2(-dv.y, -dv.z), math.atan2(dv.x if sd == 'L' else -dv.x, -dv.z))
        fwd = max(ang['L'][0], ang['R'][0], 0.0); back = max(-ang['L'][0], -ang['R'][0], 0.0)
        drive = {'Front': Matrix.Rotation(-min(fwd, 1.5), 3, 'X'), 'Back': Matrix.Rotation(min(back, 1.2), 3, 'X'), 'L': Matrix.Rotation(-max(ang['L'][1], 0.0), 3, 'Y') @ Matrix.Rotation(-0.6 * ang['L'][0], 3, 'X'), 'R': Matrix.Rotation(max(ang['R'][1], 0.0), 3, 'Y') @ Matrix.Rotation(-0.6 * ang['R'][0], 3, 'X')}
        frame = P.to_3x3() @ Prest.inverted()
        for sd, chain in SKIRT.items():
            M0 = pose[chain[0]]; h = M0.to_translation(); R = (frame @ drive[sd] @ frame.inverted()).to_4x4(); pose[chain[0]] = Matrix.Translation(h) @ R @ Matrix.Translation(-h) @ M0
            for a_, b_ in zip(chain, chain[1:]): pose[b_] = pose[a_] @ (trest[a_].inverted() @ trest[b_])
        for b in order:
            rest = trest[b.name]; par = pose[b.parent.name] if b.parent else None; rel_ = (trest[b.parent.name].inverted() @ rest) if b.parent else rest; basis = ((par @ rel_) if par else rest).inverted() @ pose[b.name]
            pb = tgt.pose.bones[b.name]; q = basis.to_quaternion()
            if b.name in last and last[b.name].dot(q) < 0: q.negate()
            last[b.name] = q.copy(); pb.rotation_quaternion = q; pb.keyframe_insert('rotation_quaternion', frame=fr - f0)
            if not b.parent: pb.location = basis.to_translation(); pb.keyframe_insert('location', frame=fr - f0)
    for o in so: bpy.data.objects.remove(o)
    bpy.data.actions.remove(act); sc = bpy.context.scene; sc.frame_start = 0; sc.frame_end = f1 - f0; new.use_fake_user = True
    p = os.path.join(OUT, CATDIR['anims'], aid + '.fbx'); export_rig(p, tgt, [], [new])
    write_fragment(aid, {'category': 'anims', 'kind': 'animation', 'clip': clip, 'loop': clip in LOOPS, 'frames': f1 - f0 + 1, 'fps': 30, 'rig': 'humanoid', 'clipSet': 'humanoid', 'fbx': rel(p), 'source': 'Animations/' + fname})


# ---------------------------------------------------------------- driver
def jobs(cats):
    j = []
    if 'shared' in cats: j += [('shared', s, c) for s, c in CFG['shared'].items()]
    for k in ('arch', 'props', 'wild'):
        if k in cats: j += [(k, i, c) for i, c in CFG[k].items()]
    if 'chars' in cats: j += [('chars', i, c) for i, c in CFG['chars'].items()]
    if 'weapons' in cats: j += [('weapons', i, c) for i, c in weapon_jobs()]
    if 'headwear' in cats: j += [('headwear', i, c) for i, c in headwear_jobs()]
    if 'anims' in cats: j += [('anims', 'anim_' + n, {'clip': n, 'file': f}) for n, f in CFG['anims'].items()]
    return j


def main():
    o = args(); cats = str(o.get('cats', 'shared,arch,props,wild,chars,weapons,headwear,anims')).split(','); todo = jobs(cats)
    if 'only' in o: s = set(o['only'].split(',')); todo = [t for t in todo if t[1] in s]
    todo = shard(todo, o.get('shard'))
    if 'list' in o:
        for t in todo: print(t[0], t[1])
        return
    bad = 0
    for cat, jid, c in todo:
        t = time.time(); reset(); REG.clear()
        try:
            {'shared': job_shared, 'chars': job_char, 'anims': job_anim}[cat](jid, c) if cat in ('shared', 'chars', 'anims') else job_gear(jid, c, cat) if cat in ('weapons', 'headwear') else job_static(jid, c, cat)
            log('ok', cat, jid, f'{time.time() - t:.1f}s', {k: round(v, 1) for k, v in TIMES.items()}); TIMES.clear()
        except Exception:
            bad += 1; log('FAIL', cat, jid); traceback.print_exc()
    log(f'done {len(todo) - bad}/{len(todo)}')
    if bad: sys.exit(1)


if __name__ == '__main__': main()
