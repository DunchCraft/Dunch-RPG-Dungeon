"""Brings a Meshy character already rigged by the Spire project onto the shared Polysplit skeleton.

  blender --background --factory-startup --python Tools/BlenderForge/meshy_char.py

Reads Tools/BlenderForge/meshy/<source>/ (copies of Spire's Assets/_Spire/Art/Characters3D/<source>) and the vault's
fighter for the skeleton. The body is reshaped onto that skeleton's T-pose, so it shares the avatar and every clip.
Writes the body and its weapon under Art/Generated and adds both to asset-catalog.json.
"""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import forge_common as k
import bpy, bmesh
import numpy as np
from mathutils import Matrix, Vector

CHARS = {'chr_npc_death_knight': {'source': 'hs_dk', 'weapon': 'w_death_knight_runeblade', 'scale': 1.1, 'tris': 12000, 'weaponTris': 2500}}
FIGHTER = os.path.join(k.VAULT, 'Assets', 'PolysplitGames', 'LowPolyMedievalFantasyHeroes', 'BasicHeroes', 'M_Knight.fbx')
CATALOG = os.path.join(k.ART, 'asset-catalog.json')

CAPE = [f'cape_joint{i}' for i in range(1, 7)]
TABARD = [f'Front_coatTail{i}' for i in range(1, 4)]


def skeleton():
    """The fighter's armature, prepared exactly as the forge prepares it for every Polysplit body."""
    objs = k.import_fbx(FIGHTER); arm = next(o for o in objs if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    for o in [o for o in objs if o != arm]: bpy.data.objects.remove(o)
    mw = arm.matrix_world.copy(); arm.parent = None; arm.matrix_world = mw
    k.select([arm]); bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    arm.name = arm.data.name = 'rootSkeleton'
    return arm


def source(folder, name, scale):
    """Spire's mesh and joint positions, turned from facing +X to facing -Y and scaled."""
    objs = k.import_fbx(os.path.join(folder, name + '.fbx'))
    arm = next(o for o in objs if o.type == 'ARMATURE'); mesh = next(o for o in objs if o.type == 'MESH')
    turn = Matrix.Scale(scale, 4) @ Matrix.Rotation(-np.pi / 2, 4, 'Z')
    joints = {b.name: turn @ (arm.matrix_world @ b.head_local) for b in arm.data.bones}
    mw = mesh.matrix_world.copy(); mesh.parent = None; mesh.data.transform(turn @ mw); mesh.matrix_world = Matrix.Identity(4)
    for m in list(mesh.modifiers): mesh.modifiers.remove(m)
    bpy.data.objects.remove(arm)
    return mesh, joints


def split_weapon(mesh):
    slot = next(i for i, s in enumerate(mesh.material_slots) if s.material and s.material.name.startswith('Weapon'))
    blade = mesh.copy(); blade.data = mesh.data.copy(); bpy.context.collection.objects.link(blade)
    for o, keep in ((mesh, False), (blade, True)):
        bm = bmesh.new(); bm.from_mesh(o.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if (f.material_index == slot) != keep], context='FACES')
        bm.to_mesh(o.data); bm.free(); o.vertex_groups.clear() if keep else None
    return blade


def slim(o, budget):
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5); bm.to_mesh(o.data); bm.free()
    if 'custom_normal' in o.data.attributes: o.data.attributes.remove(o.data.attributes['custom_normal'])
    k.select([o]); m = o.modifiers.new('slim', 'DECIMATE'); m.ratio = min(1.0, budget / k.tris(o)); m.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=m.name)


def weights(mesh):
    names = [g.name for g in mesh.vertex_groups]
    out = []
    for v in mesh.data.vertices:
        w = {names[g.group]: g.weight for g in v.groups if g.weight > 1e-4}
        t = sum(w.values()) or 1.0
        out.append({n: x / t for n, x in w.items()} or {'Chest': 1.0})
    return out


def along(a, b, A, B, parent=Matrix.Identity(3)):
    """The transform taking the segment a-b onto A-B: turn (following the parent's turn), then stretch along the bone."""
    d = b - a; D = B - A
    turn = (parent @ d).rotation_difference(D).to_matrix() @ parent
    u = d.normalized(); stretch = D.length / d.length
    axial = Matrix([[(1 if i == j else 0) + (stretch - 1) * u[i] * u[j] for j in range(3)] for i in range(3)])
    return (Matrix.Translation(A) @ (turn @ axial).to_4x4() @ Matrix.Translation(-a)), turn


def bone_maps(mesh, W, J, arm):
    """One transform for every Spire bone, from the pose the mesh is in to the shared skeleton's T-pose."""
    T = lambda n: arm.data.bones[n].head_local.copy()
    maps, turns = {}, {}
    maps['Hips'], turns['Hips'] = along(J['Hips'], J['Head'], T('pelvis_joint'), T('neck_joint'))
    for n in ('Torso', 'Chest', 'Cape_1', 'Cape_2', 'Skirt_1', 'Skirt_2'): maps[n] = maps['Hips']
    maps['Head'], _ = along(J['Head'], J['head_joint'], T('neck_joint'), T('neck_joint') + (J['head_joint'] - J['Head']), turns['Hips'])
    co = [v.co for v in mesh.data.vertices]
    for s in 'LR':
        maps[f'Arm_{s}_Upper'], turn = along(J[f'Arm_{s}_Upper'], J[f'Arm_{s}_Lower'], T(f'{s}_shoulder_joint'), T(f'{s}_elbow_joint'), turns['Hips'])
        maps[f'Arm_{s}_Lower'], turn = along(J[f'Arm_{s}_Lower'], J[f'Hand_{s}'], T(f'{s}_elbow_joint'), T(f'{s}_wrist_joint'), turn)
        # the hand keeps its size: it is only turned to carry on from the forearm
        wrist, grip = J[f'Hand_{s}'], J[f'{s}_equip_joint']
        aim = (T(f'{s}_midFinger_joint1') - T(f'{s}_wrist_joint')).normalized() * (grip - wrist).length
        maps[f'Hand_{s}'], _ = along(wrist, grip, T(f'{s}_wrist_joint'), T(f'{s}_wrist_joint') + aim, turn)
        maps['Weapon_R'] = maps['Hand_R'] if s == 'R' else maps.get('Weapon_R')
        maps[f'Leg_{s}_Upper'], turn = along(J[f'Leg_{s}_Upper'], J[f'Leg_{s}_Lower'], T(f'{s}_thigh_joint'), T(f'{s}_knee_joint'), turns['Hips'])
        maps[f'Leg_{s}_Lower'], turn = along(J[f'Leg_{s}_Lower'], J[f'Foot_{s}'], T(f'{s}_knee_joint'), T(f'{s}_ankle_joint'), turn)
        # feet: level, toes forward. The toe direction is where the sole reaches furthest from the ankle.
        ankle = J[f'Foot_{s}']
        sole = [co[i] for i, w in enumerate(W) if w.get(f'Foot_{s}', 0) > 0.6]
        tip = max(sole, key=lambda p: (p.x - ankle.x) ** 2 + (p.y - ankle.y) ** 2)
        yaw = Vector((tip.x - ankle.x, tip.y - ankle.y, 0)).rotation_difference(Vector((0, -1, 0))).to_matrix()
        maps[f'Foot_{s}'] = Matrix.Translation(T(f'{s}_ankle_joint')) @ yaw.to_4x4() @ Matrix.Translation(-ankle)
    return maps


def reshape(mesh, W, maps):
    """Linear blend skinning run backwards, so that posing the bones the Spire way gives the Spire shape back."""
    inverse = {n: m.inverted() for n, m in maps.items()}
    for v, w in zip(mesh.data.vertices, W):
        blend = Matrix([[0.0] * 4 for _ in range(4)])
        for n, x in w.items():
            for i in range(4):
                for j in range(4): blend[i][j] += inverse[n][i][j] * x
        v.co = blend.inverted_safe() @ v.co


def by_height(z, names, heights):
    """Shares of a chain of joints (highest first) for a point at height z."""
    if z >= heights[0]: return {names[0]: 1.0}
    for i in range(len(heights) - 1):
        if z >= heights[i + 1]:
            t = (heights[i] - z) / (heights[i] - heights[i + 1])
            return {names[i]: 1 - t, names[i + 1]: t}
    return {names[-1]: 1.0}


RENAME = {'Head': 'head_joint', 'Weapon_R': 'R_wrist_joint'}
for _s in 'LR':
    RENAME.update({f'Arm_{_s}_Upper': f'{_s}_shoulder_joint', f'Arm_{_s}_Lower': f'{_s}_elbow_joint', f'Hand_{_s}': f'{_s}_wrist_joint',
                   f'Leg_{_s}_Upper': f'{_s}_thigh_joint', f'Leg_{_s}_Lower': f'{_s}_knee_joint', f'Foot_{_s}': f'{_s}_ankle_joint'})


def reweigh(mesh, W, arm):
    z = lambda n: arm.data.bones[n].head_local.z
    spine = ['chest_joint', 'waist_joint', 'pelvis_joint']
    chains = {'Cape_1': CAPE, 'Cape_2': CAPE, 'Skirt_1': TABARD, 'Skirt_2': TABARD}
    mesh.vertex_groups.clear(); groups = {}
    for v, w in zip(mesh.data.vertices, W):
        out = {}
        for n, x in w.items():
            if n in chains: shares = by_height(v.co.z, chains[n], [z(b) for b in chains[n]])
            elif n in ('Hips', 'Torso', 'Chest'): shares = by_height(v.co.z, spine, [z(b) for b in spine])
            else: shares = {RENAME[n]: 1.0}
            for b, share in shares.items(): out[b] = out.get(b, 0.0) + x * share
        for b, x in out.items():
            if b not in groups: groups[b] = mesh.vertex_groups.new(name=b)
            groups[b].add([v.index], x, 'REPLACE')


def align_blade(blade, grip):
    """Put the sword the way the pack's blades are made: grip at the origin, blade along -Y, cross-guard along X."""
    co = np.array([v.co for v in blade.data.vertices]); mid = co.mean(0)
    _, _, axes = np.linalg.svd(co - mid, full_matrices=False)
    long, wide = Vector(axes[0]), Vector(axes[1])
    g = Vector(grip) - Vector(mid)
    if g.dot(long) > 0: long = -long                      # the tip is the end away from the hand
    thick = long.cross(wide).normalized(); wide = thick.cross(long).normalized()
    # rows map the sword's own axes onto X (guard), Y (from tip back to pommel) and Z (flat)
    y = -long; x = wide; zz = x.cross(y).normalized()
    R = Matrix((x, y, zz))
    origin = Vector(mid) + long * (Vector(grip) - Vector(mid)).dot(long)
    blade.data.transform(R.to_4x4() @ Matrix.Translation(-origin))


def textures(folder, stem, out, name, size):
    def load(suffix):
        return k.read_raw(os.path.join(folder, f'{stem}_{suffix}.png'), size)
    k.write_png(os.path.join(out, f'{name}_Albedo.png'), load('Albedo')[..., :3])
    k.write_png(os.path.join(out, f'{name}_Normal.png'), load('Normal')[..., :3])
    m = load('MaskMap')
    mask = k.pack_mask(m[..., 0], m[..., 1], np.ones_like(m[..., 0]), m[..., 3])
    k.write_png(os.path.join(out, f'{name}_MaskMap.png'), mask)
    return {'albedo': f'{name}_Albedo.png', 'normal': f'{name}_Normal.png', 'mask': f'{name}_MaskMap.png', 'size': size}


def build(cid, c):
    k.reset()
    folder = os.path.join(k.HERE, 'meshy', c['source'])
    arm = skeleton()
    mesh, J = source(folder, c['source'], c['scale'])
    blade = split_weapon(mesh)
    slim(mesh, c['tris']); slim(blade, c['weaponTris'])
    W = weights(mesh)
    maps = bone_maps(mesh, W, J, arm)
    reshape(mesh, W, maps)
    drop = min(v.co.z for v in mesh.data.vertices)
    for v in mesh.data.vertices: v.co.z -= min(0.0, drop)          # nothing under the floor
    reweigh(mesh, W, arm)

    out = os.path.join(k.ART, 'Generated', cid)
    mesh.name = mesh.data.name = 'Mesh_Body'
    k.shade_by_angle(mesh, 40); k.finish_materials([mesh], 'M_' + cid)
    k.limit_weights(mesh); mesh.parent = arm; mod = mesh.modifiers.new('Armature', 'ARMATURE'); mod.object = arm
    arm.data.pose_position = 'POSE'
    tex = textures(folder, c['source'], out, cid, 1024)
    mn, mx = k.world_bounds([mesh]); path = os.path.join(out, cid + '.fbx'); open_ = True
    body = {'kind': 'character', 'family': 'npc', 'rig': 'humanoid', 'fbx': k.rel(path), 'textures': tex, 'bounds': k.unity_bounds(mn, mx), 'tris': [k.tris(mesh)],
            'pack': 'meshy', 'source': f'Spire/{c["source"]}', 'sockets': {'right': 'R_equip_joint', 'left': 'L_equip_joint', 'head': 'head_joint'}, 'gear': {'right': c['weapon']},
            'meshes': ['Mesh_Body'], 'bones': len(arm.data.bones), 'clipSet': 'humanoid', 'doubleSided': open_, 'pivot': 'feet_center'}
    k.export_rig(path, arm, [mesh])

    wid = c['weapon']; wout = os.path.join(k.ART, 'Generated', wid)
    align_blade(blade, J['R_equip_joint'])
    blade.name = blade.data.name = wid
    k.shade_by_angle(blade, 30); k.finish_materials([blade], 'M_' + wid)
    wtex = textures(folder, c['source'] + '_Weapon', wout, wid, 512)
    mn, mx = k.world_bounds([blade]); wpath = os.path.join(wout, wid + '.fbx'); k.export_static(wpath, [blade])
    weapon = {'kind': 'weapon', 'pack': 'meshy', 'source': f'Spire/{c["source"]}', 'fbx': k.rel(wpath), 'textures': wtex, 'bounds': k.unity_bounds(mn, mx), 'tris': [k.tris(blade)],
              'doubleSided': True, 'pivot': 'grip', 'grip': 'blade', 'tier': 'obsidian', 'rarity': 'very_rare', 'weaponType': 'greatsword'}
    k.log('ok', cid, body['tris'], 'bounds', body['bounds'], '| sword', weapon['tris'], weapon['bounds'])
    return {cid: ('chars', body), wid: ('weapons', weapon)}


def add_to_catalog(made):
    with open(CATALOG, encoding='utf-8') as f: data = json.load(f)
    for aid, (category, entry) in made.items():
        k.write_fragment(aid, entry)
        data['assets'][aid] = {**dict(sorted(entry.items())), 'category': category}
    data['assets'] = dict(sorted(data['assets'].items()))
    counts = {}
    for a in data['assets'].values(): counts[a['category']] = counts.get(a['category'], 0) + 1
    data['counts'] = dict(sorted(counts.items()))
    with open(CATALOG, 'w', encoding='utf-8', newline='\n') as f: json.dump(data, f, indent=1, sort_keys=False); f.write('\n')


def main():
    made = {}
    for cid, c in CHARS.items(): made.update(build(cid, c))
    add_to_catalog(made)


main()
