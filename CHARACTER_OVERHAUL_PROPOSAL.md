# Phase 18A: character overhaul proposal

**Decided 2026-12-24: A.** The 18B pilot is recorded in `POST_PORT_STATUS.md`.

## Recommendation
**Make the four heroes from the male and female base bodies in the Polysplit pack we already own, with swappable parts
cut from that pack's characters.** Muscular and slender are made by a script that widens or narrows skin and clothing
together.

**What you give up:** the heroes stay in the Polysplit style. They become customisable and show their gear, but they are
not new bespoke models, which is what the roadmap describes. If a distinct new look is the point, choose B below.

## What the audit found
| Area | Today |
| --- | --- |
| Heroes | One merged model per class: fighter male, wizard male, cleric female, rogue female |
| Gear on the model | Only weapons and shields. Armour, helm, cloak, gloves and boots change nothing |
| Items that should show | 7 armours, 2 helms, 2 cloaks, 2 gloves, 2 boots, 11 weapons, 3 shields |
| Portraits | A fixed picture per class |
| Animation | 16 clips. **No jump** (a leap slides along an arc with no motion). No dual-wield clip, and nothing needs one: the off hand only takes shields |
| Hero Tome figure | Uses the same token as the board, so one assembler serves both |
| Pack contents | Male and female base bodies, one 99-bone skeleton, tops and bottoms per character, capes, cloaks, boots, shoes, pauldrons, many hats, 14 or more hair styles each, faces and beards |

`Builds/Screenshots/18a_modular_parts.png` shows the two base bodies, then tops and bottoms swapped between pack
characters. They fit in the standing pose. **Animated clipping has not been tested.**

**Performance** (road map, 2560x1440, RTX 4070 Ti only, measured in the editor, SRP Batcher on): 4.2 ms a frame, of which characters are about 0.5 ms. There
are 68 skinned characters, 17 in view at the default camera. Most of the 2,168 draw calls are scenery. Four modular
heroes are well within budget if each is merged into one mesh.

## How to swap gear: the options compared
| Approach | Clipping | Animation | Art work | GPU cost |
| --- | --- | --- | --- | --- |
| **Body parts cut at seams, covered skin removed** | Best: skin under clothing is not there | Good; seam edges must match | Low with pack parts | One draw per hero after merging |
| Morph targets (blendshapes) for the builds | Every garment needs matching shapes | Good | High for hand-made art | Extra morph work; harder to merge |
| Overlays attached to bones | Poor on torso and legs when they bend | Rigid | Lowest | One draw per piece |

Use the first for body and clothing, and attachments only for helms, weapons and shields. The builds are baked as
separate meshes rather than morphed at run time.

## Specification
**Base bodies:** the pack's male and female (about 1,350 and 1,630 triangles), same height and joints for all four
builds, so every clip and the camera framing still fit. Starting widths, to be tuned by eye: muscular adds 12-18% to
chest, shoulders and upper arms and about 8% to forearms and thighs; slender takes 6-10% off.

**Seams:**
| Seam | Where | Source |
| --- | --- | --- |
| Neck | under the collar | the pack's own split |
| Waist | under the belt, with overlap | the pack's own split |
| Wrist | under the cuff | new cut, by skin weights |
| Mid-shin | at the boot top | new cut, by skin weights |

**A gap in the pack:** it has no separate glove pieces and almost no separate boots. Both would be cut from outfit tops
and bottoms at the wrist and mid-shin seams, so their choice of looks is limited to what those outfits show.

**Slots:** armour sets torso and legs; gloves set the hands; boots set the feet; helm sets headwear and hides or
swaps hair; cloak sets a cape; weapons use the hand sockets. Amulet, ring and belt show nothing. With no armour a hero
wears plain clothes.

**Starting wardrobe:** Scribe Robes = Mage; Black Leather = Rogue; Studded Leather = Hunter; Watch Mail = Fighter;
Reliquary Plate = Knight; Warden Mail = Knight in dark colours; Spectral Silk = Sorcerer in pale colours.

**Textures:** one shared atlas set per sex, 4096 px: albedo (sRGB), normal (OpenGL), MaskMap (linear: R metallic up to
0.65, G occlusion, B cavity, A smoothness 0.18-0.48). The two builds of a sex share it, since only vertices move.

**Workflow**
1. A forge script cuts the parts at the seams and removes hidden skin (it already does the latter for current heroes).
2. The same script applies each build to skin and clothing alike, then bakes and exports.
3. `ModularHeroAssembler` merges the chosen parts into one mesh when gear changes. Part meshes need Read/Write enabled.
4. Portraits are rendered from the Tome camera, cropped to the head, and cached per look.
5. Sex, build and hair join the Party Roster, saves and co-op. Old saves keep each class's current sex and load as
   before. Equipped items are already saved and synced.
6. A test plays every clip on all four builds and checks for skin through clothing, with a contact sheet to check by eye.

**18B order:** first a pilot (one sex, both builds, two outfits, all clips) for you to look at, then the rest.

## B: bespoke models instead
Four new base bodies and new outfits, from Meshy or an artist. A generated character arrives as one fused mesh (the
Spire ones used here are 12,000 triangles), so each needs retopology, cutting at the seams, weighting and refitting to
the four builds before gear can swap. It is much slower, carries the most clipping risk, costs money, and the gain
shows mostly in the Tome and portraits and little at board distance.

You would supply: four T-pose bodies (about 3,000 triangles, 2 m tall, clean single skin) and each outfit as separate
pieces. The seams, assembler and roster work from A are reused, so **A now and bespoke pieces later** loses little.

## Your decisions
1. **A** (recommended) or **B**.
2. Jump motion: you download a jump clip from Mixamo (your account), or a simple one is posed in Blender.
