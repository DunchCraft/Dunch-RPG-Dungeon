"""Independent check of what is on disk: every exported FBX is imported again and measured, every texture is read back.

  blender --background --factory-startup --python verify_outputs.py -- [--shard i/n] [--only id,id] [--cats chars]
Nothing here trusts the build scripts; the catalog says what an asset claims to be, the files have to agree.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *
from forge_common import _islands, _winding_conflict

CLIPS = {'chr_en_treasure_mimic': ['idle_disguised', 'ambush_bite', 'hit', 'death'], 'chr_en_cistern_ooze': ['idle', 'move', 'attack_slam', 'death'], 'chr_en_blade_swarm': ['idle_orbit', 'slash_flurry', 'hit', 'death'],
         'chr_en_gloom_wisp': ['idle_hover', 'zap_cast', 'death_burst'], 'chr_sum_spectral_mace': ['idle_float', 'strike']}                                  # named in the rewrite plan
MESHES = {'prop_waygate_act2': ['Chains_Sealed', 'Portal_Unsealed'], 'prop_soul_brazier': ['Mesh_Intact', 'Mesh_Shattered']}
BONES = {'chr_en_treasure_mimic': ['tongue_1', 'tongue_2', 'tongue_3', 'lid'], 'chr_en_blade_swarm': ['sword_socket_a', 'sword_socket_b', 'sword_socket_c']}
E = []


def need(ok, aid, msg):
    if not ok: E.append((aid, msg)); log('FAIL', aid, msg)
    return ok


def textures(aid, base, t):
    size = t['size']; need(size & (size - 1) == 0, aid, f'texture size {size} is not a power of two')
    for k in ('albedo', 'normal', 'mask') + (('emission',) if 'emission' in t else ()):
        p = os.path.join(base, t[k])
        if not need(os.path.exists(p), aid, f'missing {t[k]}'): continue
        a = read_raw(p); need(a.shape[:2] == (size, size), aid, f'{t[k]} is {a.shape[:2]}, catalog says {size}'); c = a[..., :3]
        if k == 'mask':
            need(a[..., 0].max() <= METAL_MAX + .004, aid, f'metallic {a[..., 0].max():.3f} above {METAL_MAX}'); need(a[..., 3].min() >= SMOOTH_MIN - .004 and a[..., 3].max() <= SMOOTH_MAX + .004, aid, f'smoothness {a[..., 3].min():.3f}..{a[..., 3].max():.3f} outside range')
        elif k == 'normal': n = c * 2 - 1; need((n[..., 2] > 0).mean() > .995, aid, f'normal map faces inward on {(n[..., 2] <= 0).mean():.1%}'); need(abs(np.linalg.norm(n, axis=-1).mean() - 1) < .05, aid, 'normal map is not unit length')
        elif k == 'albedo': need(.02 < c.mean() < .85 and c.std() > .004, aid, f'albedo looks blank (mean {c.mean():.3f}, std {c.std():.3f})')
        else: need(c.max() > .1, aid, 'emission map is black')


def mesh(aid, o, unique):
    me = o.data; need(len(me.uv_layers) == 1, aid, f'{o.name}: {len(me.uv_layers)} UV layers'); need(all(len(p.vertices) == 3 for p in me.polygons), aid, f'{o.name}: not triangulated'); s = o.matrix_world.to_scale()
    need(all(abs(x - 1) < 1e-3 for x in s), aid, f'{o.name}: scale {tuple(round(x, 4) for x in s)}'); n = np.zeros(len(me.loops) * 3, np.float32); me.corner_normals.foreach_get('vector', n); n = n.reshape(-1, 3); need(np.isfinite(n).all() and (np.abs(np.linalg.norm(n, axis=1) - 1) < .01).all(), aid, f'{o.name}: bad vertex normals')
    fn = np.zeros(len(me.polygons) * 3, np.float32); me.polygons.foreach_get('normal', fn); lp = np.zeros(len(me.polygons), np.int32); me.polygons.foreach_get('loop_total', lp); against = float(((n * np.repeat(fn.reshape(-1, 3), lp, 0)).sum(1) < -.2).mean()); need(against < .01, aid, f'{o.name}: {against:.1%} of corner normals point into the surface')
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5); inward = faces = 0
    for isl in _islands(bm):
        inner = [e for e in {e for f in isl for e in f.edges}]
        if len(isl) < 4 or any(len(e.link_faces) != 2 for e in inner) or any(_winding_conflict(e) for e in inner): continue
        c = isl[0].verts[0].co; v = sum((f.verts[0].co - c).dot((f.verts[1].co - c).cross(f.verts[2].co - c)) for f in isl); faces += len(isl)
        if v < -1e-9: inward += len(isl)
    bm.free(); need(inward == 0, aid, f'{o.name}: {inward} faces on inside-out closed parts')
    if unique:
        uv = np.zeros(len(me.loops) * 2, np.float32); me.uv_layers.active.data.foreach_get('uv', uv); need(uv.min() > -.001 and uv.max() < 1.001, aid, f'{o.name}: UVs leave the atlas'); return overlap(o)
    return 0.0, 0.0


def cut_share(f, ms):
    """Share of the surface, not of the atlas, that alpha removes."""
    im = bpy.data.images.load(os.path.join(ROOT, os.path.dirname(f['fbx']), f['textures']['albedo'])); w, h = im.size; a = np.empty(w * h * 4, np.float32); im.pixels.foreach_get(a); a = a.reshape(h, w, 4)[..., 3]; hit = tot = 0
    for o in ms:
        me = o.data; me.calc_loop_triangles(); n = len(me.loop_triangles); lp = np.empty(n * 3, np.int32); me.loop_triangles.foreach_get('loops', lp); uv = np.empty(len(me.loops) * 2, np.float32); me.uv_layers[0].data.foreach_get('uv', uv)
        p = np.einsum('nsk,nkd->nsd', np.random.default_rng(1).dirichlet((1, 1, 1), (n, 60)), uv.reshape(-1, 2)[lp].reshape(n, 3, 2)); v = a[np.clip((p[..., 1] * h).astype(int), 0, h - 1), np.clip((p[..., 0] * w).astype(int), 0, w - 1)] < .5; hit += int(v.sum()); tot += v.size
    return hit / max(1, tot)


def rig(aid, f, arm, ms):
    b = arm.data.bones; need(all(abs(x - 1) < 1e-3 for x in arm.matrix_world.to_scale()), aid, f'armature scale {tuple(arm.matrix_world.to_scale())}')
    if f.get('rig') == 'humanoid':
        need(len(b) == 99, aid, f'{len(b)} bones, the shared skeleton has 99')
        for s in ('R_equip_joint', 'L_equip_joint', 'head_joint'): need(s in b, aid, f'socket {s} missing')
    for s in list((f.get('sockets') or {}).values()) + BONES.get(aid, []): need(s in b, aid, f'bone {s} missing')
    for o in ms:
        names = {g.index: g.name for g in o.vertex_groups}; w = [[g.weight for g in v.groups if g.weight > 0 and names[g.group] in b] for v in o.data.vertices]
        need(max(map(len, w)) <= 4, aid, f'{o.name}: {max(map(len, w))} weights on a vertex'); bad = sum(1 for x in w if abs(sum(x) - 1) > .02); need(bad == 0, aid, f'{o.name}: {bad} vertices not fully weighted')


def check(aid, f):
    base = os.path.join(ROOT, f['path']) if 'path' in f else os.path.dirname(os.path.join(ROOT, f['fbx']))
    if 'textures' in f: textures(aid, base, f['textures'])
    if 'fbx' not in f: return ''
    if not need(os.path.exists(os.path.join(ROOT, f['fbx'])), aid, 'fbx missing'): return ''
    objs = import_fbx(os.path.join(ROOT, f['fbx'])); arm = next((o for o in objs if o.type == 'ARMATURE'), None)
    if arm: arm.data.pose_position = 'REST'; bpy.context.view_layer.update()
    ms = [o for o in objs if o.type == 'MESH']; lod = {k: [o for o in ms if o.name.endswith(k)] for k in ('_LOD0', '_LOD1')}; first = lod['_LOD0'] or ms; note = ''
    if f['kind'] == 'animation':
        acts = [a for a in bpy.data.actions if f['clip'] in a.name]; need(len(acts) == 1, aid, f'clips on disk: {[a.name for a in bpy.data.actions]}'); need(len(arm.data.bones) == 99, aid, 'skeleton differs')
        if acts: n = acts[0].frame_range[1] - acts[0].frame_range[0] + 1; need(abs(n - f['frames']) <= 1, aid, f'{n} frames, catalog says {f["frames"]}')
        if acts: turn, travel = motion(arm, acts[0]); need(turn > 25 and travel > .004, aid, f'skeleton does not move: {turn:.0f} degrees from rest, {travel * 1000:.0f} mm travel'); note = f', bones turn {turn:.0f} deg and travel {travel:.2f} m'
        return f'{f["frames"]} frames{note}'
    cover = [mesh(aid, o, 'textures' in f) for o in ms]
    if 'textures' in f: ov = max(c[0] for c in cover); need(ov < .01, aid, f'{ov:.1%} of the atlas is overlapped'); note += f'uv {sum(c[1] for c in cover[:len(first)]):.0%} '
    mn, mx = world_bounds(first); ub = unity_bounds(mn, mx)
    need(max(abs(ub[k][i] - f['bounds'][k][i]) for k in ('min', 'max') for i in range(3)) < .02, aid, f'bounds on disk {ub} differ from catalog {f["bounds"]}'); d = mx - mn; note += f'{d.x:.2f}x{d.y:.2f}x{d.z:.2f} m '
    if (f.get('textures') or {}).get('alphaClip'): c = cut_share(f, first); need(c > .0003, aid, f'flagged alphaClip, but only {c:.3%} of the surface is cut out'); note += f'cut-out {c:.1%} '
    if f.get('pivot') == 'bottom_center' and f['category'] != 'generated': need(abs(mn.z) < .002 and abs(mn.x + mx.x) < .004 and abs(mn.y + mx.y) < .004, aid, f'pivot is not bottom-centre: {tuple(mn)} {tuple(mx)}')
    if f['kind'] == 'character': need(abs(mn.z) < .06 and .5 < mx.z < 4, aid, f'feet at {mn.z:.3f}, height {mx.z:.2f}')
    if lod['_LOD1']: r = sum(map(tris, lod['_LOD1'])) / sum(map(tris, first)); need(.35 <= r <= .72, aid, f'LOD1 keeps {r:.0%}'); note += f'lod {r:.0%} '
    elif f['kind'] == 'static' and f['category'] in ('arch', 'props') and tris(first[0]) >= 60: need(False, aid, 'LOD1 missing')
    if arm: rig(aid, f, arm, ms)
    names = [o.name.split('.')[0] for o in ms]
    for m in MESHES.get(aid, []): need(m in names, aid, f'submesh {m} missing, has {names}')
    for c in f.get('clips', []): a = [x for x in bpy.data.actions if c['name'] in x.name]; need(len(a) >= 1, aid, f'clip {c["name"]} missing') and need(abs(a[0].frame_range[1] - a[0].frame_range[0] + 1 - c['frames']) <= 1, aid, f'clip {c["name"]} has {a[0].frame_range[:]} frames')
    for c in f.get('clips', []): turn, travel = motion(arm, next(x for x in bpy.data.actions if c['name'] in x.name)); need(travel > .002, aid, f'clip {c["name"]} does not move the skeleton: {travel * 1000:.1f} mm'); note += f'{c["name"]} {travel:.3f} m, '
    if aid in CLIPS: need([c['name'] for c in f['clips']] == CLIPS[aid] or sorted(c['name'] for c in f['clips']) == sorted(CLIPS[aid]), aid, f'clips {[c["name"] for c in f["clips"]]}')
    return note + f'{sum(map(tris, first))} tris'


def main():
    o = args(); cat = json.load(open(os.path.join(ART, 'asset-catalog.json'), encoding='utf-8'))['assets']; ids = sorted(cat)
    if 'cats' in o: ids = [i for i in ids if cat[i]['category'] in o['cats'].split(',')]
    if 'only' in o: ids = o['only'].split(',')
    ids = shard(ids, o.get('shard'))
    for i in ids:
        reset(); n = len(E)
        try: note = check(i, cat[i])
        except Exception as e: need(False, i, f'{type(e).__name__}: {e}'); note = ''
        if len(E) == n: log('pass', i, note)
    bad = len({a for a, _ in E}); log(f'done {len(ids) - bad}/{len(ids)}'); sys.exit(1 if E else 0)


main()
