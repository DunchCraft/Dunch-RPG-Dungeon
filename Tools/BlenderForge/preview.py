"""Render exported assets back from disk (FBX + texture set), so a preview is also a round-trip check.

  blender --background --factory-startup --python preview.py -- --ids a,b [--size 420] [--frames 3] [--views 2] [--out file.png]
Static assets: --views angles around the model. Rigged assets: --frames poses of every clip. One row per asset / clip.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *


def load(aid, tint=None):
    f = json.load(open(os.path.join(FRAG, aid + '.json'), encoding='utf-8')); objs = import_fbx(os.path.join(ROOT, f['fbx'])); d = os.path.dirname(os.path.join(ROOT, f['fbx'])); ms = [o for o in objs if o.type == 'MESH']
    for o in list(ms):
        if o.name.split('.')[0].endswith('_LOD1'): ms.remove(o); objs.remove(o); bpy.data.objects.remove(o)
    info = {m['name']: m for m in f.get('meshes', []) if isinstance(m, dict)}

    def mat(name, t, base, em=2.0, alpha=None):
        p = lambda k: os.path.join(base, t[k]) if t.get(k) else None
        m = principled(name, p('albedo'), p('normal'), p('mask'), p('emission'), bool(t.get('alphaClip')), em, tint)
        if alpha is not None: next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Alpha'].default_value = alpha
        return m
    for o in ms:
        i = info.get(o.name.split('.')[0], {})
        for s in o.material_slots:
            if 'textures' in f: s.material = mat('p', f['textures'], d, i.get('emissionIntensity', 2.5), i.get('alpha'))
            else:
                g = json.load(open(os.path.join(FRAG, s.material.name.split('.')[0][2:] + '.json'), encoding='utf-8')); s.material = mat('p', g['textures'], os.path.join(ROOT, g['path']))
    return f, ms, next((o for o in objs if o.type == 'ARMATURE'), None)


def montage(rows, size, out):
    h = len(rows); w = max(len(r) for r in rows); A = np.full((h * size, w * size, 3), .06, np.float32)
    for y, r in enumerate(rows):
        for x, p in enumerate(r): A[(h - 1 - y) * size:(h - y) * size, x * size:(x + 1) * size] = read_raw(p)[..., :3]
    write_png(out, A)


def main():
    o = args(); size = int(o.get('size', 420)); nf = int(o.get('frames', 3)); nv = int(o.get('views', 2)); rows = []; tmp = os.path.join(CACHE, 'preview'); os.makedirs(tmp, exist_ok=True)
    for aid in o['ids'].split(','):
        reset(); studio(size, 32); f, ms, arm = load(aid); hide = [m['name'] for m in f.get('meshes', []) if isinstance(m, dict) and m.get('defaultHidden')]
        if arm and f.get('clips'):
            for c in f['clips']:
                a = next((x for x in bpy.data.actions if c['name'] in x.name), None); assert a, f'{aid}: clip {c["name"]} missing from FBX'
                play(arm, a, 0); r = []; b = f['bounds']; ub = (Vector((-b['max'][0], -b['max'][2], b['min'][1])), Vector((-b['min'][0], -b['min'][2], b['max'][1])))
                for i in range(nf): bpy.context.scene.frame_set(int(round((c['frames'] - 1) * (i + .5 if c['loop'] else i + .6) / nf))); p = os.path.join(tmp, f'{aid}_{c["name"]}_{i}.png'); shoot(ms, p, pad=1.35, bounds=ub); r.append(p)
                rows.append(r)
        else:
            for state in ([None, hide] if hide else [None]):
                r = []
                for m in ms: m.hide_render = (m.name.split('.')[0] in hide) if state is None else (m.name.split('.')[0] in [x['name'] for x in f['meshes'] if x.get('stateOf') and not x.get('defaultHidden')])
                vis = [m for m in ms if not m.hide_render]
                for i in range(nv): p = os.path.join(tmp, f'{aid}_{"b" if state else "a"}{i}.png'); shoot(vis, p, az=-32 + i * 180 / max(1, nv - .5), el=20 + 12 * (i % 2)); r.append(p)
                rows.append(r)
    out = o.get('out') or os.path.join(CACHE, 'preview', 'preview.png'); montage(rows, size, out); log('wrote', out, len(rows), 'rows')


if __name__ == '__main__': main()
