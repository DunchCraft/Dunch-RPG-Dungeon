"""Thumbnails for the catalog sheet, rendered from the exported FBX + textures (never from build-time scenes).

  blender --background --factory-startup --python render_catalog.py -- [--shard i/n] [--only id,id] [--cats chars]
Characters are posed with the retargeted combat idle and hold their catalog gear, so the sheet also exercises the rig,
the sockets and the clips. compose_sheet.py lays the thumbnails out.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import preview as P, grips
from forge_common import *


def deformed_bounds(objs):
    """Bounds of what is actually visible, after the armature has moved it."""
    dg = bpy.context.evaluated_depsgraph_get(); lo, hi = np.full(3, 1e9), np.full(3, -1e9)
    for o in objs:
        e = o.evaluated_get(dg); me = e.to_mesh(); a = np.zeros(len(me.vertices) * 3, np.float32); me.vertices.foreach_get('co', a); m = np.array(e.matrix_world); a = a.reshape(-1, 3) @ m[:3, :3].T + m[:3, 3]; e.to_mesh_clear()
        if len(a): lo = np.minimum(lo, a.min(0)); hi = np.maximum(hi, a.max(0))
    return Vector(lo.tolist()), Vector(hi.tolist())


def humanoid_clip(aid):
    f = json.load(open(os.path.join(FRAG, aid + '.json'), encoding='utf-8')); have = set(bpy.data.actions); objs = import_fbx(os.path.join(ROOT, f['fbx'])); a = next(x for x in bpy.data.actions if x not in have)
    for o in objs: bpy.data.objects.remove(o)
    return a, f['frames']


def hold(arm, side, wid):
    """Put a weapon in a socket with the catalog's grip offset, exactly what the Unity prefab will do."""
    f, ms, _ = P.load(wid); bpy.context.view_layer.update(); m = arm.matrix_world @ arm.pose.bones[grips.SOCKET[side]].matrix; at = Matrix.LocRotScale(m.to_translation(), (m.to_3x3().normalized() @ grips.local(arm, side, f['grip'])).to_quaternion(), None)
    for o in ms: w = o.matrix_world.copy(); o.parent = None; o.matrix_world = at @ w          # w is the importer's own Y-up to Z-up turn
    return ms


def cut_floor(c, r=6.0):
    """A plain floor with the asset's cut-out, so a recessed model is judged the way it is seen in play."""
    (x0, y0), (x1, y1) = c['min'], c['max']; me = bpy.data.meshes.new('floor'); v = []; q = []
    for a, b, cc, d in ((-r, -r, r, y0), (-r, y1, r, r), (-r, y0, x0, y1), (x1, y0, r, y1)): q.append(tuple(range(len(v), len(v) + 4))); v += [(a, b, 0), (cc, b, 0), (cc, d, 0), (a, d, 0)]
    me.from_pydata(v, [], q); o = bpy.data.objects.new('floor', me); bpy.context.collection.objects.link(o); m = bpy.data.materials.new('floor'); m.use_nodes = True
    next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'].default_value = (.07, .075, .09, 1); me.materials.append(m)


def shots(aid, f, size):
    out = os.path.join(THUMB, aid + '.png')
    if f['kind'] == 'material':
        bpy.ops.mesh.primitive_plane_add(size=2); o = bpy.context.object; t = f['textures']; b = os.path.join(ROOT, f['path']); o.data.materials.append(principled('m', os.path.join(b, t['albedo']), os.path.join(b, t['normal']), os.path.join(b, t['mask']), alpha=t.get('alphaClip', False))); shoot([o], out, az=-25, el=55, pad=.95); return
    if f['kind'] == 'animation':
        a, n = humanoid_clip(aid); _, ms, arm = P.load('chr_pc_fighter'); play(arm, a, n * .45); shoot(ms, out, bounds=deformed_bounds(ms), pad=1.05); return
    _, ms, arm = P.load(aid); hidden = {m['name'] for m in f.get('meshes', []) if isinstance(m, dict) and m.get('defaultHidden')}; base = lambda o: o.name.split('.')[0]
    if f['kind'] == 'character':
        a, n = humanoid_clip('anim_idle_combat'); play(arm, a, 8); gear = f.get('gear') or {}
        for side in ('right', 'left'):
            if gear.get(side): ms = ms + hold(arm, side, gear[side])
        shoot(ms, out, az=-46, bounds=deformed_bounds(ms), pad=1.04); return
    if arm: play(arm, next(x for x in bpy.data.actions if f['clips'][0]['name'] in x.name), 6)
    for m in ms: m.hide_render = base(m) in hidden
    if f['category'] == 'weapons' and f['grip'] in ('blade', 'staff', 'shield'):             # stand them up: grip down, business end up
        for m in ms: w = m.matrix_world.copy(); m.parent = None; m.matrix_world = Matrix.Rotation(-math.pi / 2, 4, 'X') @ w
        bpy.context.view_layer.update()
    if f.get('floorCutout'): cut_floor(f['floorCutout']); lo, hi = deformed_bounds(ms); shoot(ms, out, bounds=(Vector((lo.x, lo.y, -.35)), hi), pad=1.0, az=-28, el=52); return
    vis = [m for m in ms if not m.hide_render]; shoot(vis, out, bounds=deformed_bounds(vis), pad=1.06, az=-32 if f['category'] != 'weapons' else -20, el=20 if f['category'] != 'ui' else 35)
    if hidden:                                               # second state: sealed gate becomes the open portal, brazier becomes rubble
        off = {m['name'] for m in f['meshes'] if m.get('stateOf') and not m.get('defaultHidden')}
        for m in ms: m.hide_render = base(m) in off
        vis = [m for m in ms if not m.hide_render]; shoot(vis, os.path.join(THUMB, aid + '__alt.png'), bounds=deformed_bounds(vis), pad=1.06)


def main():
    o = args(); cat = json.load(open(os.path.join(ART, 'asset-catalog.json'), encoding='utf-8'))['assets']; ids = sorted(cat); bad = 0
    if 'cats' in o: ids = [i for i in ids if cat[i]['category'] in o['cats'].split(',')]
    if 'only' in o: ids = o['only'].split(',')
    ids = shard(ids, o.get('shard'))
    for i in ids:
        reset(); big = cat[i]['category'] == 'generated'; studio(512 if big else 256, 64 if big else 48)
        try: shots(i, cat[i], 0); log('ok', i)
        except Exception as e: bad += 1; log('FAIL', i, type(e).__name__, e)
    log(f'done {len(ids) - bad}/{len(ids)}'); sys.exit(1 if bad else 0)


main()
