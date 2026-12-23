"""Tabletop d20: ivory faces with numerals cut into the surface and filled with gold, held in a worn bronze frame.
Opposite faces add up to 21. Every face's outward normal and reading direction go to the catalog as `faces`."""
import math


def build(k):
    from mathutils import Matrix, Vector
    import bmesh, bpy, os
    ivory = k.bone('ivory', '#d8c8a4', '#7a5c38', 6, .60); gold = k.metal('inlay', '#5a2f12', '#a8702c', '#1c0d05', .6, .55, 20); red = k.metal('crit', '#8a160c', '#c8402a', '#2a0503', .6, .35, 20); violet = k.metal('fumble', '#3c1a68', '#7a50b0', '#12061f', .6, .35, 20); bronze = k.metal('frame', '#8a6230', '#e4bc74', '#24150a', .82, 1.0, 14)
    R = .5; bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=1, radius=R); bm.faces.ensure_lookup_table(); bm.normal_update(); F = [(f.calc_center_median().copy(), f.normal.copy(), [v.co.copy() for v in f.verts]) for f in bm.faces]; E = [tuple(v.co.copy() for v in e.verts) for e in bm.edges]; V = [v.co.copy() for v in bm.verts]; bm.free(); assert len(F) == 20
    # number the faces: walk them in a stable order, give each opposite pair n and 21 - n, high and low spread around the die
    order = sorted(range(20), key=lambda i: tuple(round(x, 4) for x in (-F[i][1].z, F[i][1].x, F[i][1].y))); num = {}; seq = [20, 2, 14, 8, 17, 5, 11, 1 + 11, 18, 6]
    for i in order:
        if i in num: continue
        j = min(range(20), key=lambda q: F[q][1].dot(F[i][1])); n = seq.pop(0); num[i] = n; num[j] = 21 - n
    assert sorted(num.values()) == list(range(1, 21)); P = []; faces = []; font = next((f for f in (r'C:\Windows\Fonts\georgiab.ttf', r'C:\Windows\Fonts\palab.ttf') if os.path.exists(f)), None)
    for i, (c, n, vs) in enumerate(F):
        up = (vs[0] - c).normalized(); right = up.cross(n); M = Matrix((right, up, n)).transposed().to_4x4(); M.translation = c
        # ivory plate: the face pulled in from its corners, a little proud of the core
        tri = [M.inverted() @ (c + (v - c) * .845) for v in vs]; b = bmesh.new(); b.faces.new([b.verts.new((v.x, v.y, 0)) for v in tri]); b.normal_update()
        if b.faces[:][0].normal.z < 0: bmesh.ops.reverse_faces(b, faces=b.faces[:])
        r = bmesh.ops.extrude_face_region(b, geom=b.faces[:]); bmesh.ops.translate(b, vec=(0, 0, -.05), verts=[g for g in r['geom'] if isinstance(g, bmesh.types.BMVert)]); bmesh.ops.recalc_face_normals(b, faces=b.faces[:]); pl = k._obj(b, 'plate'); k.bevel(pl, .010, 3); k.part(pl, ivory)
        v = num[i]; s = str(v); cut = k.text(s, .205 if v < 10 else .175, .036, (0, -.018, .002), (0, 0, 0), font)
        if v in (6, 9): cut = k.join([cut, k.box((.085, .016, .036), (0, -.115, .002), b=0)], 'cut')
        k.part(cut, red if v == 20 else violet if v == 1 else gold); k.boolean(pl, cut); pl.data.transform(M); pl['mesh'] = 'Mesh_Die'; pl['crease'] = 30.0; P.append(pl)
        faces.append({'value': v, 'normal': k.to_unity(n), 'up': k.to_unity(up)})
    core = bmesh.new(); bmesh.ops.create_icosphere(core, subdivisions=1, radius=R * .955); P.append(k.part(k._obj(core, 'core'), bronze, mesh='Mesh_Die'))
    for a, b in E: P.append(k.part(k.tube([a * .985, b * .985], .021, 8), bronze, mesh='Mesh_Die', crease=50))
    for v in V: P.append(k.part(k.ball(.036, v * .985, 2), bronze, mesh='Mesh_Die', crease=60))
    k.finish('ui_tabletop_d20', P, None, (), 2048, ['ui', 'dice'], {'Mesh_Die': {}}, {'faces': sorted(faces, key=lambda f: f['value']), 'pivot': 'center', 'radius': R}, bevel_r=.003, ao_dist=.06, cav_dist=.012)
