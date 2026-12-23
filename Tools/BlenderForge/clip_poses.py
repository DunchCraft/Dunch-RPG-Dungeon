"""Records where Blender puts the main joints in each humanoid clip, in Unity axes, for the EditMode retargeting test.
Run again after changing the animation export:  blender --background --factory-startup --python clip_poses.py"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from forge_common import *

SIDES = ['wrist_joint', 'elbow_joint', 'ankle_joint', 'knee_joint', 'indexFinger_joint3', 'equip_joint', 'coatTail_joint3']
JOINTS = ['pelvis_joint', 'head_joint', 'cape_joint3', 'Front_coatTail3', 'Back_coatTail3'] + [f'{s}_{j}' for s in 'LR' for j in SIDES]
OUT = os.path.join(ROOT, 'Assets', '_Aetherfall', 'Tests', 'EditMode', 'clip-poses.json')

assets = json.load(open(os.path.join(ART, 'asset-catalog.json'), encoding='utf-8'))['assets']
poses = {}
for _, a in sorted(assets.items()):
    if a['kind'] != 'animation': continue
    reset()
    arm = next(o for o in import_fbx(os.path.join(ROOT, a['fbx'])) if o.type == 'ARMATURE')
    action = next(iter(bpy.data.actions)); start, end = action.frame_range; poses[a['clip']] = []
    for part in (0, .25, .5, .75, 1):
        frame = round(start + (end - start) * part)
        play(arm, action, frame); bpy.context.view_layer.update()
        at = {j: (arm.matrix_world @ arm.pose.bones[j].matrix).translation for j in JOINTS}
        poses[a['clip']].append({'time': round((frame - start) / a['fps'], 5), 'joints': {j: [round(-v.x, 4), round(v.z, 4), round(-v.y, 4)] for j, v in at.items()}})
json.dump(poses, open(OUT, 'w', encoding='utf-8'), separators=(',', ':'))
print(f'[forge] wrote {len(poses)} clips to {OUT}')
