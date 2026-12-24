# Unity Rewrite Status

Spec: `UNITY_REWRITE_PLAN.md`. One step per turn, each needs the user's approval before the next begins.

- [x] Step 1: Blender 5.x asset remaster and bespoke 3D model forge (2026-12-22, approved)
- [x] Step 2: Unity URP architecture, prefab pipeline and post-FX look-test (2026-12-22, approved)
- [x] Step 3: Pure C# deterministic rules engine, data catalogs and EditMode suite (2026-12-22, approved)
- [x] Step 4: 3D tabletop view, 360 degree camera, stride controller and URP lighting (2026-12-22, approved)
- [x] Step 5: UI Toolkit HUD, split Codex dock and 3-column Hero Tome (2026-12-22, approved)
- [x] Step 6: Multiplayer, host-RAM AI DM, autosave and Windows build (2026-12-22, approved)

## Step 1 notes
Finished and approved 2026-12-22.

- **Output:** 377 assets in `Assets/_Aetherfall/Art` (368 remastered, 9 new), listed in `asset-catalog.json`. About 600 MB.
- **Rebuild:** `python Tools/BlenderForge/run_forge.py all` (about 10 minutes). Conventions are in `Tools/BlenderForge/README.md`.
- **Contact sheet:** `Tools/BlenderForge/renders/catalog_sheet.png`, plus one larger sheet per category.

| Check | Result |
| --- | --- |
| Catalog | 377 assets, 0 missing, 0 broken references |
| Blender re-import of every export (`run_forge.py verify`) | 377 of 377 passed |
| Unity 6000.7.1f1 import in a throwaway project | 364 of 364 model and clip files passed (the other 13 entries are texture sets) |

### For Step 2
- `_MaskMap` must import as linear; `emissionIntensity` in the catalog multiplies `_Emission`.
- Skinned bounds must cover each clip's `bounds`, or creatures are culled when they attack.
- `Mesh_Ooze` needs a refractive transparent shader (`refraction`, `ior` in the catalog).
- Weapons sit in the hand sockets with the rotation in `grips`. Blade swarm sockets need no rotation.
- `defaultHidden` / `stateOf` mark the second state of the waygate and the brazier.
- The cellar stairwell needs a hole in the floor (`floorCutout`).
- The blade swarm and wisp keep glowing after death unless emission is faded.
- The 9 new models have no LOD1.

## Step 2 notes
Finished and approved 2026-12-22.

- **Rebuild everything:** `Unity.exe -batchmode -quit -projectPath . -executeMethod Aetherfall.EditorTools.AetherfallAssetBuilder.BuildAll`
  (about a minute), or the menu Aetherfall > Build All Assets. Safe to repeat: assets are updated in place and keep their ids.
- **Screenshots:** `-executeMethod Aetherfall.EditorTools.LookTestCapture.Capture` (needs a GPU, so no `-nographics`).
- **Tests:** `Unity.exe -batchmode -projectPath . -runTests -testPlatform EditMode -testResults Logs/tests-EditMode.xml` (no `-quit`), same for `PlayMode`.
- **Made:** 9 assemblies, 362 prefabs with `PrefabCatalog.asset`, 346 materials, one shared humanoid avatar, 2 animator controllers and
  5 creature overrides, the URP pipeline and post profile in `Settings/`, and `Scenes/LookTest.unity`.

| Check | Result |
| --- | --- |
| Batchmode asset build | exit 0, 0 compile errors |
| EditMode | 44 of 44 passed |
| PlayMode | 17 of 17 passed |
| Second build in a row | 1,470 of 1,473 generated files identical; the 2 controllers and the scene only get new internal ids (compared just before the last two small fixes) |
| Humanoid clips in Unity against Blender | largest error 1.7 cm (fingertip), under 1 cm at every other joint |
| Look-test | `Builds/Screenshots/unity_looktest.png`, plus `unity_looktest_1.png` to `_6.png` |

### For Step 3
- `Aetherfall.Engine` holds only `Quantize.Round2` so far. `Math.Round` rounds halves to even; JavaScript's `Math.round` rounds them up, so
  check exact halves when comparing with the TypeScript tests.
- `Newtonsoft.Json` is available to the test assemblies and the editor code for reading reference data.

### For Step 4
- Place models with `PrefabCatalog`: yaw is `180 - 90 * quarter turns` for layout pieces and `facing * 45` for tokens.
- Weapons and hats go on with `SocketRig.Attach` and the rotations in the catalog (`Grip`, `HeadRotation`).
- Any camera that draws to a texture (portraits, paperdoll) needs an HDR target with 4x MSAA. URP copies the target's format, so an 8-bit one
  loses bloom and anti-aliasing.
- To make something glow, a Lit material needs the `RealtimeDirectEmission` flag; URP resets the keyword otherwise.
- Some creatures have no clip of their own for a moment and hold the idle pose instead: moving (all but the ooze), being hit (ooze, wisp, mace)
  and dying (mace, which only fades). The view should slide or bob them.
- Capes swing through the floor when a character falls. The clips are like that at the source.
- d20 face data and the stairwell's `floorCutout` are only in `asset-catalog.json`.

## Step 3 notes
Finished and approved 2026-12-22.

- **Made:** `Scripts/Engine` (the rules, item/class/creature/ability catalogs and the bot and monster tactics) and `Scripts/Data`
  (14 rooms, the tavern, encounters, floor builder, milestones). `Aetherfall.AI` stays empty until Step 6.
- **Reference comparison:** `Tools/Parity` runs the TypeScript reference under Node, read-only, and records floors and scripted runs in
  `Tests/EditMode/Parity/golden.json`. Regenerate with `node Tools/Parity/gen-golden.mjs` (add `--full <file> <scenario>` to see a differing line).
  Rooms are generated from the reference with `node Tools/Parity/gen-data.mjs`.

| Check | Result |
| --- | --- |
| EditMode | 103 of 103 passed, no warnings from project code |
| PlayMode (Step 2 suite) | 17 of 17 passed |
| Reference comparison | 50 floor layouts and 18,130 commands in 183 runs, 0 differences |
| Fuzz fights | 301 fights in 7 brackets: 0 stalls, 0 refused commands, win rates 67 to 84%, 4.8 to 6.6 rounds |

### Differences from the reference
- Coordinates round halves to even (`Math.Round`, as the plan says); the reference rounds them up.
- While a parley is open, the other watchers in the speaker's chamber stop patrolling and do not start a fight by sight (as the plan says).
  The reference holds only the speaker.
- Both are patched into the reference in memory by `Tools/Parity/ts-loader.mjs` when recording.

### Kept as the reference has it
- The hero bot never picks Shatter or Grease: its friendly-fire penalty is infinity times zero friends, which is not a number.

### Not covered by the reference comparison
- `REQUEST_PARLEY`, `SPAWN` and `DESPAWN` commands, any accepted `REQUEST_STUNT`, `STABILIZE`, `SPECTRAL_HELP` or `DELAY_TURN`, and the
  `EDGE_BROKEN` event.

### For Step 4
- The view must not send `ADVANCE_WORLD_BEAT` while a parley is open, a dialog is up or a hero is mid-walk (the reference's board does this).
- Engine to Unity: (x, y) is (x * 2, height, -y * 2). Draw previews from `Previews.cs`, vision cones from `Awareness.Fan`, reach from
  `Pathfinding.ReachOutline`.
- `Engine/csc.rsp` and `Data/csc.rsp` turn off Unity's static-field warnings (UAL0010, UAL0013): those assemblies cannot use Unity's
  attribute, and every static in them is read-only.

## Step 4 notes
Finished and approved 2026-12-22.

- **Play it:** open `Assets/_Aetherfall/Scenes/Tabletop.unity` and press Play. The list at the top left loads the tavern, a seeded floor or any
  of the 14 rooms. Rebuild the scene with the menu Aetherfall > Build Tabletop Scene.
- **Controls:** click to move, attack, use and talk; Shift-click to force a lock or attack someone you could talk to; Esc cancels or halts;
  WASD or drag to pan; wheel to zoom; Q/E or right/middle drag to turn and tilt; F focus; C sight cones; F3 grid; Space ends the turn (waits
  while exploring); Enter fires a multi-target spell early; Alt+right-click pings.
- **Made:** `Scripts/View` (the board, tokens, room, camera, lighting, fog, overlays, dice, sound, stride and input controllers), 3 shaders, a
  fog pass in the renderer, `TabletopBuilder`, `Settings/TabletopAssets.asset` and `Tests/PlayMode/TabletopTests.cs`.
- **The HUD is temporary** (`TabletopHud.cs`, plain IMGUI). It has no buttons for Shove, Ready, Help or Stabilize. Step 5 replaces it.

| Check | Result |
| --- | --- |
| PlayMode | 34 of 34 passed (17 new), no warnings from project code |
| EditMode | 103 of 103 passed |
| Gate: 10 quick clicks | never moved more than one frame of running in a frame; ended at the last click |
| Gate: Esc | before the first step 0 ft spent; mid-walk halts at the stride and keeps the rest |
| Gate: area highlights | only creatures and props in the area light up; an identical neighbour stays dark |
| Gate: replay | a board fed the event log ends on the same state and token positions |
| Light map patch on a door | 0.7 to 0.9 ms in the editor (696 of 27,456 texels) |
| Screenshots | `Builds/Screenshots/step4_1_tavern.png` to `step4_6_low_tilt_and_d20.png` |

Not checked: the temporary HUD by eye, the sounds by ear, frame rate, and a player build.

### For Step 5
- While a dialog or text box is open, set `TabletopBoard.WorldRuns` to false so patrols hold still. A long walk still gets its patrol beats
  between strides, as in the reference.
- A board fed by `Feed` (replay, later a network client) advances `Director.Mirror` only, not `Store.state`, which `State` reads. Decide where
  a client's state lives before Step 6.
- The HUD should set the camera's `InsetLeft`, `InsetRight` and `InsetBottom` so the board stays centred in the free space.
- The spider web is near-white in the source art and stands out in dark corners. Tint its material if that bothers you.

## Step 5 notes
Finished 2026-12-22. Step 6 has not been started.

- **Play it:** open `Assets/_Aetherfall/Scenes/Tabletop.unity` and press Play. The boards list opens from the chamber plaque at the top left.
  New keys: C / I / T for the Hero Tome, ? for the guide. Sight cones moved from C to V; H hides.
- **Made:** `Scripts/UI` (HUD, action decks, Living Codex, modals, parley, Hero Tome, paperdoll stage), `UI/HudRoot.uxml`,
  `UI/HudStyles.uss`, the art in `UI/Art`, `Scripts/Editor/AetherfallUiAssetBuilder.cs`, `Tools/UiForge` and `Tests/PlayMode/HudTests.cs`.
- **Changed:** `TabletopBootstrap` moved to `Aetherfall.UI`; the temporary `TabletopHud.cs` is deleted.
- **Rebuild the art:** `Tools/UiForge/port_reference_art.py` (web build's frames and fonts, PNG copies of the painted sheets), then the menu
  Aetherfall > Build Tabletop Scene (it runs the UI asset builder first).
- The 7 painted sheets are WebP files named `.png`, which Unity cannot read. `Tools/UiForge/sheets` holds PNG copies; the originals are untouched.
- Frames and fonts are the web build's own. Nothing is read directly from the purchased "Fantasy UI RPG" pack; its ledger and some glyphs
  come across inside the web build's art.

| Check | Result |
| --- | --- |
| PlayMode | 44 of 44 passed (10 new HUD tests) |
| EditMode | 103 of 103 passed |
| Clean recompile of the 9 project assemblies | 0 warnings, 0 errors from project code |
| Gate: 1280x760 and 1920x1080 | 0 px Codex shift as hover text changes, no text overflow found, no control leaving its window |
| Gate: paperdoll | a weapon swap changes the live 3D figure; it stops rendering when the tome is closed |
| Screenshots | `Builds/Screenshots/unity_hud_1920.png`, `unity_tome_inv.png`, `unity_tome_talents.png`, plus HUD, tome, guide, parley and tooltip shots at both sizes |

The overflow test skips the headings and badges that overhang their frames on purpose. Not checked: playing it by hand, frame rate,
controller input, sizes other than the two above, and a player build. The test runs used a copy of the project (the editor had this one open).

### For Step 6
- The HUD talks to `IDungeonMaster` and `ICoopTable` (`Scripts/UI/HudServices.cs`). Stand-ins say "not connected", so stunt attempts,
  free speech in a parley, the AI DM key window and the co-op lobby are screens only. No key is stored anywhere.
- The reaction consent window exists (`ModalViews.Consent`) and nothing calls it yet.
- The Trauma bar draws from `HeroVM.trauma`, which is always 0: neither this engine nor the reference has a rule for it.
- A board fed by `Feed` still advances `Director.Mirror` only (see Step 4).
- Top-right button labels only appear on very wide screens; at 1280 and 1920 they are icons with tooltips.

## Step 6 notes
Finished 2026-12-22. This was the last step.

- **Game:** `Builds/Windows/Aetherfall.exe` (about 1.5 GB). Rebuild with Aetherfall > Build Windows Player.
- **Scenes:** `AetherfallLaunch.unity` (tavern, save, Primer once) and `DevBoard.unity` (T06, F3 grid and inspector), from Aetherfall > Build Launch and Dev Scenes.
- **Co-op:** Co-op button, then "This computer" (loopback, several copies on one PC) or "Online" (Unity Relay).
- **AI DM:** AI DM button. The key is held in memory only; offline DM without one.
- **Save:** `af_save_v1.json` in the player data folder. `-aetherfall-saves <folder>` points a trial run elsewhere.

| Check | Result |
| --- | --- |
| EditMode | 113 of 113 passed |
| PlayMode | 47 of 47 passed |
| Windows build | succeeded, 0 errors. 211 warnings, none from Aetherfall code (most are Unity AI Inference package shaders) |
| Built game | started twice on a throwaway save folder; tavern and Primer drawn, no exceptions in the last run |

The gate tests: four seats with latency, reordering, drops, a rejoin and a host failover; key-leak reflection and source scan; tavern, seed 731, quit, resume, sanctum victory, long rest; two boards sharing a loopback table; leaving a table restores your own campaign.

### Not tested
- Online co-op has never connected. It needs Relay and Lobby (Sessions) enabled for the Unity Cloud project.
- No real AI provider was called; the tests fake the network.
- Co-op between two separate running copies of the .exe (tests run both seats in one process).
- Pings, planning ghosts, the consent dialog and the dev inspector have not been looked at or clicked.
- Nobody has played it by hand; frame rate is unmeasured. No web (WebGL) build.

### Not ported
- The optional co-op turn timer (60 or 90 seconds) from the web game.

## Play-test fixes after Step 6 (2026-12-22)
All six steps are done and approved. These came from playing the build.

- **Walls:** melee, opportunity attacks, shoves and blasts no longer pass through walls, windows or closed doors. Monsters walk round.
- **Move and attack:** clicking a foe out of range walks there first, when this turn's movement allows (attacks, shove, trip, single-target abilities).
- **Opportunity warning:** hovering such a walk or an ordinary move shows a red label, board marks and the attacker's name.
- **Co-op:** undecided. It will be peer-to-peer or a hosted server, to be brainstormed later. The Unity Relay path is unused until then.
- **Web game:** still lets blows pass through walls. `golden.json` records that, so only the parity test sets `Los.WallsStopBlows = false`.

| Check | Result |
| --- | --- |
| EditMode | 121 of 121 passed |
| PlayMode | 49 of 49 passed |
| Windows build | rebuilt, 0 errors |
| Screenshots | `Builds/Screenshots/step7_*.png` |


## Published to GitHub and Nwah Launcher (2026-12-22)

- Source: https://github.com/DunchCraft/Dunch-RPG-Dungeon (public). Purchased-pack art, Mixamo clips and UI art are not committed.
- Latest release v0.1.2 (heroes can walk while a talk is open; Death Knight added as a character no encounter uses yet) carries `Aetherfall-Windows.zip`; the launcher lists the game as `aetherfall-the-living-codex`.
- Publish an update: close Unity, then `Tools\Release\publish.ps1 -Notes "..."` (see README).
