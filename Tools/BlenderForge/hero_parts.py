"""Modular heroes (18B): one wardrobe of parts per sex, cut from the pack's characters, in two builds.

  blender --background --factory-startup --python hero_parts.py -- [--sex m,f] [--size 4096]

Every part is skinned to the shared Polysplit skeleton. A part is named for the item that wears it (mail_torso,
pickers_hands, stride_feet, watch_helm, veil); "plain" is what a hero without armour wears and "bare" is the body itself.
Hidden skin is removed, so there is little under the clothes to poke through; what skin is left is marked in the vertex
colour (white) for the Unity test that looks for it showing through. Hands leave the torso at one wrist plane and boots
leave the legs at one mid-shin plane, the same for every outfit, so any hands fit any sleeve.
All parts of a sex share one texture set. A build only moves vertices (skin and clothing alike), so both builds use it.

Writes Assets/_Aetherfall/Art/Remastered/Heroes/<sex>/: hero_<sex>_{Albedo,Normal,MaskMap}.png and one FBX per build.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *
from mathutils.bvhtree import BVHTree
from remaster_packs import POLY, cull_hidden_skin, poly_mat, rig_hanging_cloth

HEROES = os.path.join(POLY, 'LowPolyMedievalFantasyHeroes')


def hero(name): return rf'BasicHeroes\{name}.fbx'


def npc(name): return rf'NPCs\NPC\{name}.fbx'


ALL = ('torso', 'legs', 'feet')
# part prefix -> (source file, clothing palette, meshes above the waist, meshes below it, the halves to keep)
# extras: part -> (source file, palette, meshes): worn whole (headwear and cloaks)
SEXES = {
    'm': {'name': 'male', 'letter': 'M', 'base': r'BaseCharacters\BaseMale.fbx', 'body': 'bodyColor1',
          'hair': ('M_hair_1', 'M_hair_3', 'M_hair_7', 'M_hair_13'), 'beard': 'facialHair_1',
          'outfits': {
              'plain': (npc('M_Commoner'), 4, ['Top'], ['Bottom'], ALL),
              'robes': (hero('M_Mage'), 1, ['Top', 'SlingBag'], ['Bottom'], ALL),
              'leather': (hero('M_Rogue'), 13, ['Top'], ['Bottom'], ALL),
              'studded': (hero('M_Hunter'), 11, ['Top'], ['Bottom'], ALL),
              'mail': (hero('M_Fighter'), 9, ['Top'], ['Bottom'], ALL),
              'vestments': (hero('M_Knight'), 16, ['Top', 'Pauldrons', 'NeckScarf'], ['Bottom'], ALL),
              'warden_mail': (hero('M_Knight'), 13, ['Top', 'Pauldrons', 'NeckScarf'], ['Bottom'], ALL),
              'spectral_silk': (hero('M_Sorcerer'), 14, ['Top'], ['Bottom', 'Shoes'], ALL),
              'pickers': (hero('M_Rogue'), 12, ['Top'], ['Bottom'], ('hands',)),
              'iron_grip': (hero('M_Knight'), 9, ['Top'], ['Bottom'], ('hands',)),
              'stride': (hero('M_Swordsman'), 3, ['Top'], ['Bottom'], ('feet',)),
              'shade_steps': (hero('M_Warlock'), 12, ['Top'], ['Bottom'], ('feet',)),
          },
          'extras': {
              'watch_helm': (hero('M_Swordsman'), 6, ['SkullCap', 'SkullCap_ChainCoif']),
              'bone_crown': (npc('M_King'), 7, ['Crown']),
              'veil': (hero('M_Warlock'), 13, ['Cape']),
              'mantle': (npc('M_Priest'), 7, ['Cloak']),
          }},
    'f': {'name': 'female', 'letter': 'F', 'base': r'BaseCharacters\BaseFemale.fbx', 'body': 'bodyColor1',
          'hair': ('F_hair_1', 'F_hair_2', 'F_hair_5', 'F_hair_7'), 'beard': None,
          'outfits': {
              'plain': (npc('F_Commoner'), 4, ['Top'], ['Shoes'], ALL),
              'robes': (hero('F_Mage'), 1, ['Top', 'Scarf'], ['Bottom'], ALL),
              'leather': (hero('F_Rogue'), 13, ['Top'], ['Bottom'], ALL),
              'studded': (hero('F_Hunter'), 11, ['Top'], ['Bottom'], ALL),
              'mail': (hero('F_Fighter'), 9, ['Top'], ['Bottom'], ALL),
              'vestments': (hero('F_Knight'), 16, ['Top', 'Pauldrons'], ['Bottom', 'Skirt'], ALL),
              'warden_mail': (hero('F_Knight'), 13, ['Top', 'Pauldrons'], ['Bottom', 'Skirt'], ALL),
              'spectral_silk': (hero('F_Sorcerer'), 14, ['Top', 'Shawl'], ['Bottom', 'Shoes'], ALL),
              'pickers': (hero('F_Rogue'), 12, ['Top'], ['Bottom'], ('hands',)),
              'iron_grip': (hero('F_Knight'), 9, ['Top'], ['Bottom', 'Skirt'], ('hands',)),
              'stride': (hero('F_Archer'), 3, ['Top'], ['Bottom'], ('feet',)),
              'shade_steps': (hero('F_Witch'), 12, ['Top'], ['Bottom'], ('feet',)),
          },
          'extras': {
              'watch_helm': (hero('F_Swordsman'), 6, ['KettleHat']),
              'bone_crown': (hero('F_Sorcerer'), 7, ['Circlet']),
              'veil': (hero('F_Witch'), 13, ['Cape']),
              'mantle': (hero('F_Mage'), 7, ['Cape']),
          }},
}
# (side to side, front to back) for the trunk, one radial figure for limbs
BUILDS = {
    'muscular': dict(pelvis=(1.04, 1.03), waist=(1.05, 1.04), chest=(1.15, 1.12), clavicle=(1.11, 1.10), neck=(1.10, 1.09), shoulder=1.18, elbow=1.10, thigh=1.10, knee=1.07),
    'slender': dict(pelvis=(0.94, 0.95), waist=(0.91, 0.92), chest=(0.91, 0.92), clavicle=(0.94, 0.94), neck=(0.93, 0.93), shoulder=0.89, elbow=0.92, thigh=0.91, knee=0.93),
}
LIMBS = (('shoulder', 'elbow'), ('elbow', 'wrist'), ('thigh', 'knee'), ('knee', 'ankle'))
APART = 4.0      # parts stand this far apart while baking, so none shades another


def open_source(path):
    """Import a pack file with its skeleton at rest. Returns (armature, meshes by name)."""
    objs = import_fbx(os.path.join(HEROES, path))
    arm = next(o for o in objs if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    bpy.context.view_layer.update()
    meshes = {o.name.split('.')[0]: o for o in objs if o.type == 'MESH'}
    # some meshes (most hair styles) were saved in centimetres, lying down, without the turn and scale the head has
    head = next((o for n, o in meshes.items() if n.endswith('_Head') or n.endswith('_Head_NPC')), None)
    if head is not None:
        stand = head.matrix_world.copy()
        for o in meshes.values():
            if o is not head and any(abs((o.matrix_world @ v.co).z) > 3 for v in o.data.vertices): o.matrix_world = stand
        bpy.context.view_layer.update()
    return arm, meshes


def prepare(o, material_of, face=False, card=False, skin=False):
    """World-space mesh with the attributes the bake wants and our materials in its slots."""
    o.hide_set(False); o.hide_viewport = False; o.hide_render = False
    if o.data.users > 1: o.data = o.data.copy()
    m = o.matrix_world.copy(); o.parent = None; o.data.transform(m); o.matrix_world = Matrix.Identity(4)
    for mod in list(o.modifiers): o.modifiers.remove(mod)
    clean_mesh(o, weighted=False)
    o.data.uv_layers[0].name = 'SRC'
    for layer in [u.name for u in o.data.uv_layers][1:]: o.data.uv_layers.remove(o.data.uv_layers[layer])
    n = len(o.data.polygons)
    o.data.attributes.new('boost', 'FLOAT', 'FACE').data.foreach_set('value', [1.8 if face else 1.0] * n)
    o.data.attributes.new('veil', 'INT', 'FACE').data.foreach_set('value', [int(card)] * n)
    for slot in o.material_slots: slot.material = material_of(slot.material)
    for name in [c.name for c in o.data.color_attributes]: o.data.color_attributes.remove(o.data.color_attributes[name])
    flag = o.data.color_attributes.new('skin', 'BYTE_COLOR', 'CORNER')
    for p in o.data.polygons:
        v = 1.0 if skin and skin_of(o, p) else 0.0
        for i in p.loop_indices: flag.data[i].color = (v, v, v, 1.0)


def chain(arm, root):
    return {root} | {b.name for b in arm.data.bones[root].children_recursive}


def seam_planes(arm, kind):
    """[(bones beyond the seam, point, direction away from the body)] for both sides."""
    out = []
    for side in 'LR':
        head = lambda j: arm.matrix_world @ arm.data.bones[f'{side}_{j}_joint'].head_local
        if kind == 'wrist': out.append((chain(arm, f'{side}_shoulder_joint'), head('wrist'), (head('wrist') - head('elbow')).normalized()))
        else: out.append((chain(arm, f'{side}_thigh_joint'), head('knee').lerp(head('ankle'), 0.45), (head('ankle') - head('knee')).normalized()))
    return out


def cut(o, planes, beyond, shift):
    """A copy of `o` holding what is beyond the seams (`beyond`) or what is not. The seam moves `shift` metres toward the body."""
    d = o.copy(); d.data = o.data.copy(); bpy.context.collection.objects.link(d)
    names = [g.name for g in d.vertex_groups]
    bm = bmesh.new(); bm.from_mesh(d.data); deform = bm.verts.layers.deform.verify()

    def limb(face, bones):
        hit = 0
        for v in face.verts:
            w = v[deform]
            if w and names[max(w.items(), key=lambda kv: kv[1])[0]] in bones: hit += 1
        return hit * 2 > len(face.verts)

    for bones, point, away in planes:
        faces = [f for f in bm.faces if limb(f, bones)]
        geom = list({v for f in faces for v in f.verts}) + list({e for f in faces for e in f.edges}) + faces
        bmesh.ops.bisect_plane(bm, geom=geom, plane_co=point - away * shift, plane_no=away, dist=1e-5)
    far = {f for f in bm.faces for bones, point, away in planes if limb(f, bones) and (f.calc_center_median() - (point - away * shift)).dot(away) > 0}
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if (f in far) != beyond], context='FACES')
    if beyond and shift > 0:          # the overlapping ring sits just inside the sleeve or trouser leg over it
        bm.normal_update()
        for v in bm.verts:
            for bones, point, away in planes:
                s = (v.co - point).dot(away)
                if -shift - 1e-4 <= s <= 0.004 and (v.co - point).length < 0.2: v.co -= v.normal * 0.0025
    bm.to_mesh(d.data); bm.free()
    return d


def skin_of(o, face):
    slot = o.material_slots[face.material_index]
    return slot.material is not None and 'Body' in slot.material.name


def shoe(meshes):
    """A boot that reaches the floor is closed, but the cull can leave toes that graze through its facets: none stay."""
    if not any(min(v.co.z for v in o.data.vertices) < 0.03 and not any(skin_of(o, p) for p in o.data.polygons) for o in meshes if len(o.data.polygons)): return
    for o in meshes:
        dead = {p.index for p in o.data.polygons if skin_of(o, p) and max(o.data.vertices[i].co.z for i in p.vertices) < 0.17}
        if not dead: continue
        bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[bm.faces[i] for i in dead], context='FACES'); bm.to_mesh(o.data); bm.free()


def bare_by_design(o, face, bare):
    """Whether a polygon hangs mostly on one of the `bare` bones (for head, neck and hands: skin meant to be seen)."""
    hit = 0
    for i in face.vertices:
        groups = o.data.vertices[i].groups
        if groups and o.vertex_groups[max(groups, key=lambda g: g.weight).group].name in bare: hit += 1
    return hit * 2 > len(face.vertices)


def covered_bones(arm):
    return chain(arm, 'neck_joint') | chain(arm, 'L_wrist_joint') | chain(arm, 'R_wrist_joint')


def refine(meshes, arm, cuts=2):
    """Split the body's polygons under clothing so that the cull can take the covered share of one and leave the rest."""
    bare = covered_bones(arm)
    for o in meshes:
        picked = {p.index for p in o.data.polygons if skin_of(o, p) and not bare_by_design(o, p, bare)}
        if not picked: continue
        bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
        edges = list({e for i in picked for e in bm.faces[i].edges})
        bmesh.ops.subdivide_edges(bm, edges=edges, cuts=cuts, use_grid_fill=True)
        bm.to_mesh(o.data); bm.free()


def unpierce(meshes, arm, reach=0.035):
    """Three things the hidden-skin cull leaves that come through clothing:
      pierced - the body is bulkier than what it wears and stands out through it: cull it, the garment lying just inside
                shows in its place, so nothing opens;
      snug    - skin under a garment that hangs too loose for the cull, but covers it from every angle within 40 degrees;
      near    - skin left beside or just under a garment takes that garment's bone weights, so the two bend as one."""
    bare = covered_bones(arm)
    verts, polys, owner = [], [], []
    for o in meshes:
        base = len(verts); verts += [v.co.copy() for v in o.data.vertices]
        for p in o.data.polygons:
            if not skin_of(o, p): polys.append([base + i for i in p.vertices]); owner.append((o, tuple(p.vertices)))
    if not polys: return 0
    cloth = BVHTree.FromPolygons(verts, polys)

    def pierced(spot, n, facing):
        loc, normal, _, _ = cloth.ray_cast(spot + n * 0.001, -n, reach)
        return loc is not None and normal.dot(n) > facing

    def covered(spot, n):
        t = n.orthogonal().normalized(); b = n.cross(t); a = math.radians(40)
        around = [(n * math.cos(a) + (t * math.cos(i * math.pi / 4) + b * math.sin(i * math.pi / 4)) * math.sin(a)).normalized() for i in range(8)]
        return all(cloth.ray_cast(spot + n * 0.001, d, 0.2)[0] is not None for d in [n] + around)

    # nothing is meant to be bare between hip and boot under trousers, so there the test is the more willing one
    legs = chain(arm, 'L_thigh_joint') | chain(arm, 'R_thigh_joint')
    removed = 0
    for o in meshes:
        dead = []
        for p in o.data.polygons:
            if not skin_of(o, p) or bare_by_design(o, p, bare): continue
            middle = Vector(p.center); n = Vector(p.normal)
            spots = [middle] + [middle.lerp(o.data.vertices[i].co, 0.8) for i in p.vertices]
            facing, need = (0.15, 0.5) if bare_by_design(o, p, legs) else (0.4, 0.75)
            if sum(pierced(s, n, facing) for s in spots) >= len(spots) * need or all(covered(s, n) for s in spots): dead.append(p.index)
        if not dead: continue
        bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[bm.faces[i] for i in dead], context='FACES'); bm.to_mesh(o.data); bm.free()
        removed += len(dead)

    # weights last. Culling skin renumbers a mesh's vertices, so the garments are read again
    verts, polys, owner = [], [], []
    for o in meshes:
        base = len(verts); verts += [v.co.copy() for v in o.data.vertices]
        for p in o.data.polygons:
            if not skin_of(o, p): polys.append([base + i for i in p.vertices]); owner.append((o, tuple(p.vertices)))
    cloth = BVHTree.FromPolygons(verts, polys)
    for o in meshes:
        skin = {i for p in o.data.polygons if skin_of(o, p) and not bare_by_design(o, p, bare) for i in p.vertices}
        for vi in skin:
            p = o.data.vertices[vi].co
            loc, _, idx, _ = cloth.find_nearest(p, 0.045)
            if loc is None: continue
            # the weights of the garment at that very spot: its corners', the nearer the more
            src, face = owner[idx]; w = {}; total = 0.0
            for i in face:
                share = 1.0 / max((src.data.vertices[i].co - loc).length_squared, 1e-6); total += share
                for g in src.data.vertices[i].groups:
                    name = src.vertex_groups[g.group].name; w[name] = w.get(name, 0.0) + g.weight * share
            w = dict(sorted(((n, x / total) for n, x in w.items() if x > 0), key=lambda kv: -kv[1])[:4])
            if not w: continue
            for g in o.vertex_groups: g.remove([vi])
            for name, weight in w.items(): (o.vertex_groups.get(name) or o.vertex_groups.new(name=name)).add([vi], weight, 'REPLACE')
    return removed


def dress_outfit(top, bottom, arm, names):
    """One outfit on its body: cull what it hides, rig hanging cloth, then cut each half at its seam. `names` gives the
    part name for each of torso / hands / legs / feet that is wanted."""
    for group in (top, bottom):
        if any('Body' not in sl.material.name for o in group for sl in o.material_slots): refine(group, arm)
        skin_only = [o for o in group if o.material_slots and all('Body' in sl.material.name for sl in o.material_slots)]
        report = cull_hidden_skin(group, arm)
        if skin_only and len(skin_only) < len(group) and not report['culled'] and group is top:
            raise RuntimeError(f'{names}: clothing hides no skin, so the cull did not see the skin')
    # a robe or dress also hides the legs under it: armour always sets torso and legs together, so those can go too
    if min(v.co.z for o in top for v in o.data.vertices if o.data.polygons) < 0.6:
        stand_in = []
        for o in top:
            d = o.copy(); d.data = o.data.copy(); bpy.context.collection.objects.link(d); stand_in.append(d)
        cull_hidden_skin(stand_in + bottom, arm)
        for d in stand_in: bpy.data.objects.remove(d)
    unpierce(top + bottom, arm)
    shoe(bottom)
    rig_hanging_cloth(top + bottom, arm)
    parts = []
    for group, seam, shift, near, far in ((top, 'wrist', 0.015, 'torso', 'hands'), (bottom, 'shin', 0.02, 'legs', 'feet')):
        keep = [o for o in group if len(o.data.polygons)]
        whole = join(keep, 'half')
        planes = seam_planes(arm, seam)
        for half, beyond, move in ((near, False, 0.0), (far, True, shift)):
            if half not in names: continue
            d = cut(whole, planes, beyond, move); d.name = names[half]; parts.append(d)
        bpy.data.objects.remove(whole)
    return parts


def wardrobe(spec):
    """Every part of one sex on one skeleton, neutral build."""
    letter = spec['letter']
    skin_src = os.path.join(HEROES, 'Materials_Shaders_Textures', 'BodyPreColors', f'medievalTexture_{spec["body"]}.png')
    cloth_src = lambda n: os.path.join(HEROES, 'Materials_Shaders_Textures', 'ObjectPreColors', f'medievalTexture_objectColor{n}.png')
    skin = poly_mat('hero:Body', 'body', skin_src).m      # the hidden-skin cull knows skin by 'Body' in its material's name
    palettes = {}

    def cloth(n):
        if n not in palettes: palettes[n] = poly_mat(f'hero:cloth{n}', 'objects', cloth_src(n)).m
        return palettes[n]

    def material_of(palette): return lambda m: skin if 'Body' in m.name else cloth(palette)

    arm, base = open_source(spec['base'])
    parts = []
    face = [base.pop(f'{letter}_{n}') for n in ('Head', 'eyes0', 'eyebrows0', 'mouth0')]
    for o in face: prepare(o, lambda _: skin, face=True, card=o.name.split('.')[0] != f'{letter}_Head', skin=True)
    parts.append(join(face, 'head'))
    hair = [(f'hair{i}', source) for i, source in enumerate(spec['hair'])] + ([('beard', spec['beard'])] if spec['beard'] else [])
    for part, source in hair:
        o = base.pop(source); prepare(o, lambda _: skin, face=part == 'beard'); o.name = part; parts.append(o)

    # the body itself, uncovered
    body = open_source(spec['base'])[1]
    top, bottom = [body.pop(f'{letter}_TopBody')], [body.pop(f'{letter}_BottomBody')]
    for o in top + bottom: prepare(o, lambda _: skin, skin=True)
    parts += dress_outfit(top, bottom, arm, {h: f'bare_{h}' for h in ('torso', 'hands', 'legs', 'feet')})

    for outfit, (path, palette, above, below, keep) in spec['outfits'].items():
        under = open_source(spec['base'])[1]      # skin always comes from the base file: some hero files hold it metres out of place
        _, meshes = open_source(path)
        stem = os.path.splitext(os.path.basename(path))[0]
        halves = []
        for half, wanted in (('Top', above), ('Bottom', below)):
            group = [meshes.pop(f'{stem}_{n}') for n in wanted]
            if not any(sl.material and 'Body' in sl.material.name for o in group for sl in o.material_slots):
                group.append(under.pop(f'{letter}_{half}Body'))
            for o in group: prepare(o, material_of(palette), skin=True)
            halves.append(group)
        parts += dress_outfit(*halves, arm, {h: f'{outfit}_{h}' for h in keep})

    for part, (path, palette, wanted) in spec['extras'].items():
        _, meshes = open_source(path)
        stem = os.path.splitext(os.path.basename(path))[0]
        group = [meshes.pop(f'{stem}_{n}') for n in wanted]
        for o in group: prepare(o, material_of(palette))
        o = join(group, part); o.name = part; parts.append(o)

    # one skeleton for everything
    for o in [o for o in bpy.data.objects if o.type == 'MESH' and o not in parts]: bpy.data.objects.remove(o)
    for o in [o for o in bpy.data.objects if o.type == 'ARMATURE' and o != arm]: bpy.data.objects.remove(o)
    mw = arm.matrix_world.copy(); arm.parent = None; arm.matrix_world = mw
    select([arm]); bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    arm.name = arm.data.name = 'rootSkeleton'
    for o in [o for o in bpy.data.objects if o.type == 'EMPTY']: bpy.data.objects.remove(o)
    bones = {b.name for b in arm.data.bones}
    for o in parts:
        mn, mx = world_bounds([o])
        if mn.z < -0.1 or mx.z > 2.4 or max(-mn.x, mx.x) > 1.3 or max(-mn.y, mx.y) > 0.9: raise RuntimeError(f'{o.name} is out of place: {tuple(mn)} to {tuple(mx)}')
        used = {o.vertex_groups[g.group].name for v in o.data.vertices for g in v.groups if g.weight > 0}
        if not used or used - bones: raise RuntimeError(f'{o.name} has weights the skeleton does not know: {sorted(used - bones)}')
    return arm, parts


def bake(parts, out, name, size):
    """One atlas for all parts. Returns the parts again, each with its share of the UVs."""
    names = [o.name for o in parts]
    for i, o in enumerate(parts):
        o.data.attributes.new('part', 'INT', 'FACE').data.foreach_set('value', [i] * len(o.data.polygons))
        o.data.transform(Matrix.Translation((i * APART, 0, 0)))
    mesh = join(parts, 'wardrobe'); triangulate(mesh); weighted_normals(mesh)
    boost = np.zeros(len(mesh.data.polygons), np.float32); mesh.data.attributes['boost'].data.foreach_get('value', boost)
    unique_unwrap(mesh, size, 4, boost={i: float(x) for i, x in enumerate(boost) if x != 1.0})
    textures = bake_set(mesh, out, name, size, 'char', ao_dist=0.30, cav_dist=0.03, bevel=0.004)
    keep_only_atlas(mesh); finish_materials([mesh], 'M_' + name)
    again = []
    for i, part in enumerate(names):
        o = mesh.copy(); o.data = mesh.data.copy(); bpy.context.collection.objects.link(o); o.name = o.data.name = part
        bm = bmesh.new(); bm.from_mesh(o.data); lay = bm.faces.layers.int['part']
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[lay] != i], context='FACES'); bm.to_mesh(o.data); bm.free()
        o.data.transform(Matrix.Translation((-i * APART, 0, 0)))
        for a in ('part', 'boost', 'veil'):
            if a in o.data.attributes: o.data.attributes.remove(o.data.attributes[a])
        again.append(o)
    bpy.data.objects.remove(mesh)
    return again, textures


def girth(arm, figures):
    """bone -> function moving a point the way a build thickens the body around that bone (identity where unlisted)."""
    head = {b.name: arm.matrix_world @ b.head_local for b in arm.data.bones}
    out = {}

    def trunk(bone, key):
        a, (kx, ky) = head[bone], figures[key]
        return lambda p: Vector((a.x + (p.x - a.x) * kx, a.y + (p.y - a.y) * ky, p.z))

    def limb(a, b, k):
        axis = (head[b] - head[a]).normalized(); start = head[a]

        def move(p):
            along = start + axis * (p - start).dot(axis)
            return along + (p - along) * k
        return move

    for bone in head:
        if 'coatTail' in bone or bone == 'Front_oatTail4' or bone == 'pelvis_joint': out[bone] = trunk('pelvis_joint', 'pelvis')
        elif bone == 'waist_joint': out[bone] = trunk('waist_joint', 'waist')
        elif bone in ('chest_joint', 'bosom_joint') or bone.startswith('cape_joint'): out[bone] = trunk('chest_joint', 'chest')
        elif 'clavicle' in bone: out[bone] = trunk('chest_joint', 'clavicle')
        elif bone == 'neck_joint': out[bone] = trunk('neck_joint', 'neck')
    for side in 'LR':
        for a, b in LIMBS: out[f'{side}_{a}_joint'] = limb(f'{side}_{a}_joint', f'{side}_{b}_joint', figures[a])
    return out


def shape(o, moves):
    names = [g.name for g in o.vertex_groups]
    for v in o.data.vertices:
        total, sum_ = 0.0, Vector()
        for g in v.groups:
            move = moves.get(names[g.group])
            sum_ += (move(v.co) if move else v.co) * g.weight; total += g.weight
        if total > 0: v.co = sum_ / total


def build_sex(key, size):
    spec = SEXES[key]
    out = os.path.join(ART, 'Remastered', 'Heroes', spec['name'])
    reset(); REG.clear()
    arm, parts = wardrobe(spec)
    parts, textures = bake(parts, out, f'hero_{key}', size)
    neutral = {o.name: [v.co.copy() for v in o.data.vertices] for o in parts}
    for o in parts: limit_weights(o); o.parent = arm; o.modifiers.new('Armature', 'ARMATURE').object = arm
    for build, figures in BUILDS.items():
        moves = girth(arm, figures)
        for o in parts:
            for v, co in zip(o.data.vertices, neutral[o.name]): v.co = co
            shape(o, moves)
            o.data.update()
        arm.data.pose_position = 'POSE'
        export_rig(os.path.join(out, f'chr_hero_{key}_{build}.fbx'), arm, parts)
        for o in parts: o.parent = arm
    log('parts', key, {o.name: tris(o) for o in parts}, textures)


if __name__ == '__main__':
    o = args()
    for key in str(o.get('sex', 'm,f')).split(','):
        build_sex(key, int(o.get('size', 4096)))
