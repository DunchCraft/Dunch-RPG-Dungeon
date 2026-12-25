# Blender forge

Headless Blender 5.3 scripts that produce every 3D asset in `Assets/_Aetherfall/Art`. Nothing here is edited by hand in
Blender, so any asset can be rebuilt from its script.

```
python Tools/BlenderForge/run_forge.py all                      # sync, build, catalog, sheet, verify
python Tools/BlenderForge/run_forge.py build --only chr_en_goblin
python Tools/BlenderForge/run_forge.py build --cats chars --jobs 4         # --cats generated for the bespoke models
python Tools/BlenderForge/run_forge.py catalog | sheet | verify
```

`--jobs` is the number of Blender processes (each needs about 1 GB of video memory). Set `BLENDER` or
`AETHERFALL_VAULT` if the tools live elsewhere. The contact sheet needs Pillow in normal Python.

| File | What it does |
| --- | --- |
| `run_forge.py` | Entry point. Copies the read-only vault into `Library/AetherfallForgeCache/vault` and runs the steps. |
| `curated-remaster.json` | Which pack assets are used, their materials, gear, and the game archetype to asset map. |
| `remaster_packs.py` | Track A: cleans, re-bakes and exports the purchased packs and the 16 Mixamo clips. |
| `forge_kit.py`, `forge_generated.py`, `generated/*.py` | Track B: one module per bespoke model, written with the kit. |
| `forge_common.py` | Mesh clean-up, unwrap, baking, harmonising, FBX export. |
| `grips.py` | Rotation of each weapon grip in the hand sockets, solved from the bind pose. |
| `verify_outputs.py` | Imports every exported file again and compares it with the catalog. |
| `render_catalog.py`, `compose_sheet.py` | `renders/catalog_sheet.png` and one larger sheet per category. |
| `preview.py` | Quick look at one asset: every clip, or several angles. |
| `clip_poses.py` | Records joint positions from every humanoid clip, which Unity's EditMode tests check the retargeting against. |

## Conventions

- Metres, 1 tile = 2.0 m, scale 1. Models face +Z in Unity (-Y in Blender). `(x, y, z)` in Blender is `(-x, z, -y)` in Unity.
- Pivots: statics sit on the floor at their bottom centre (`sourcePivot` in the catalog is where the artist's own pivot
  was, which doors need for their hinge). Weapons pivot at the grip, headwear at `head_joint`, characters between the feet.
- Statics carry `<id>_LOD0` and `<id>_LOD1`; Unity builds the LODGroup from those names.
- `_Albedo` sRGB; `_Normal` OpenGL (+Y); `_MaskMap` **linear**: R metallic (at most 0.65), G occlusion, B cavity,
  A smoothness (0.18 to 0.48); `_Emission` sRGB, multiplied by `emissionIntensity` from the catalog.
- Modular walls, floors and foliage use the tiling sets in `SharedMaterials`. Everything else has its own atlas.
- All Polysplit characters share one 99-bone skeleton, so any `anim_*` clip plays on any of them. Weapons go under
  `R_equip_joint` / `L_equip_joint` at position 0 with the rotation from `grips.<side>.<grip>` in the catalog.
- Every clip of a generated creature lists its own `bounds`. Attacks reach well outside the rest pose, so skinned bounds in
  Unity must cover the largest of them or the model is culled mid-swing.
- Submeshes with `defaultHidden` are alternate states (`stateOf`), for example `Portal_Unsealed` on the Act II waygate.

## Modular heroes (18B)

`hero_parts.py` cuts the pack's characters into swappable parts, male and female (`-- --sex m,f`, both by default), in
two builds, and writes `Art/Remastered/Heroes/<sex>/` (not part of `run_forge.py` or the catalog). Then run Unity menu
`Aetherfall > Build Hero Wardrobes`, or `Capture Hero Wardrobes` for the contact sheets in `Builds/Screenshots`.

After any change to the parts, run the EditMode tests: `HeroClippingTests` holds each look to the skin it showed when its
pictures were last reviewed. Look at the new pictures, then copy the `*.measured.txt` figures from `Builds/Screenshots`
into `Assets/_Aetherfall/Tests/EditMode/HeroClippingBaseline.txt`.

## Adding a model

Create `generated/<asset_id>.py` with a `build(k)` function that ends in `k.finish(...)`, add the id to `IDS` in
`forge_generated.py`, then run `build --only <asset_id>`, `catalog`, `sheet` and `verify`.
