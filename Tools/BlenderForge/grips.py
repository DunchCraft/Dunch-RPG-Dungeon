"""How each weapon grip sits in a socket bone, solved from the shared skeleton's bind pose (same rule as the reference
game's miniatureBuilder.ts: in the T-pose a blade points forward out of the fist, a shield faces out, and a staff runs back along the arm, so it
stands upright once the arm hangs down).

  blender --background --factory-startup --python grips.py        writes Library/AetherfallForgeCache/grips.json
The json holds Unity local rotations (x, y, z, w) for a weapon parented to R_equip_joint / L_equip_joint at position 0.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *
from mathutils import Euler

H = math.pi / 2; SOCKET = {'right': 'R_equip_joint', 'left': 'L_equip_joint'}
TO_YUP = Matrix(((1, 0, 0), (0, 0, 1), (0, -1, 0)))             # Blender (x, y, z) -> Y-up (x, z, -y)
three = lambda x, y, z: (Euler((x, 0, 0)).to_matrix() @ Euler((0, y, 0)).to_matrix() @ Euler((0, 0, z)).to_matrix())           # three.js 'XYZ' order = Rx Ry Rz
three_zyx = lambda x, y, z: (Euler((0, 0, z)).to_matrix() @ Euler((0, y, 0)).to_matrix() @ Euler((x, 0, 0)).to_matrix())
WORLD = {'right': {'blade': three(0, 0, H), 'staff': three(0, H, 0), 'shield': three(H, 0, math.pi)}, 'left': {'blade': three(0, 0, -H), 'staff': three(0, -H, 0), 'shield': three_zyx(H, 0, math.pi)}}
for s in WORLD.values(): s['bow'] = s['staff']                 # `bow` is new in this catalog; the reference held bows like a staff


def local(arm, side, grip):
    """Weapon rotation in the socket bone's Blender space."""
    b = (arm.matrix_world @ arm.data.bones[SOCKET[side]].matrix_local).to_3x3().normalized()
    return b.inverted() @ TO_YUP.inverted() @ WORLD[side][grip] @ TO_YUP


def unity(arm, side, grip):
    """Same rotation for Unity: weapon vertices are already Y-up in the FBX, and Unity mirrors X on import."""
    q = (local(arm, side, grip) @ TO_YUP.inverted()).to_quaternion(); return [round(v, 6) + 0.0 for v in (q.x, -q.y, -q.z, q.w)]


if __name__ == '__main__':
    reset(); f = json.load(open(os.path.join(FRAG, 'chr_pc_fighter.json'), encoding='utf-8')); arm = next(o for o in import_fbx(os.path.join(ROOT, f['fbx'])) if o.type == 'ARMATURE')
    data = {side: {'bone': SOCKET[side], **{g: unity(arm, side, g) for g in sorted(WORLD[side])}} for side in WORLD}
    json.dump(data, open(os.path.join(CACHE, 'grips.json'), 'w', encoding='utf-8'), indent=1); log('done 1/1', data)
