# AETHERFALL: THE LIVING CODEX — MASTER UNITY 6.7 LTS & BLENDER 5.X REWRITE ORCHESTRATOR

## ORCHESTRATOR EXECUTION PROTOCOL (READ & OBEY STRICTLY)
You are executing a **6-Step Migration** of *Aetherfall: The Living Codex* from Three.js/TypeScript into the current **Unity 6.7 LTS (`6000.7.1f1`) Universal Render Pipeline (URP)** project, with all 3D assets remastered or newly modeled in **Blender 5.x**.

1. **Step 0 (Bootstrap on First Turn Only):**
   - Verify the current working directory is our Unity 6.7 LTS project root (check `ProjectSettings/ProjectVersion.txt`; if not yet initialized or at a different path, ask me before writing files).
   - If this specification is not already saved at `<UnityProject>/UNITY_REWRITE_PLAN.md`, write it verbatim to `UNITY_REWRITE_PLAN.md` so future compactions or resumed sessions never lose detail.
   - Write `<UnityProject>/CLAUDE.md` containing the **Global Invariants** below, and create `<UnityProject>/UNITY_REWRITE_STATUS.md` tracking Steps `1` through `6` (`[ ]` / `[x]`).
   - Immediately proceed into **Step 1** after completing Step 0 (or ask first only if a required path/binary like `blender`, Unity Editor CLI, `G:\My Drive\Dunch Website\Aetherfall Source\`, or `G:\My Drive\Dunch Website\Assets for Claude\` cannot be located).

2. **Strictly One Step at a Time + Mandatory Human Approval Gate:**
   - **NEVER execute more than ONE numbered step (`Step 1` .. `Step 6`) per turn!**
   - Before starting Step `N`, re-read Step `N` directly from `UNITY_REWRITE_PLAN.md` on disk.
   - Use subagents (`Task` tool) for heavy codebase scanning, Blender batch runs, and Unity CLI compile/test loops so verbose logs stay out of the main conversation context.
   - Run every automated verification check required by Step `N` until `0` errors remain, update `UNITY_REWRITE_STATUS.md`, log notes to `G:\My Drive\Dunch Website\aetherfall_planning_log.txt`, and **STOP COMPLETELY**.
   - End your turn by reporting: (a) files/prefabs created, (b) exact test/build results, (c) any screenshot paths to glance at, and ask: **"Step N complete and verified. Reply `next` to begin Step N+1 (or tell me any adjustments first)."** Do NOT touch Step `N+1` until I reply!

---

## GLOBAL INVARIANTS (WRITE INTO `CLAUDE.md`)
1. **Read-Only Reference & Asset Vaults:**
   - `G:\My Drive\Dunch Website\Aetherfall Source\` is our 411-test TypeScript reference implementation. Read it freely for 1:1 rule parity; do not break it.
   - `G:\My Drive\Dunch Website\Assets for Claude\` (including `Assets for Claude\UI\` with our 7 custom painted UI PNG sheets) is **100% READ-ONLY**. Never modify, move, or overwrite raw purchased Unity Asset Store files.
2. **Compile-Time Engine Purity:**
   - `Aetherfall.Engine.asmdef` MUST enforce `"noEngineReferences": true`. Zero `UnityEngine`, zero `MonoBehaviour`, zero `UnityEngine.Random`, zero `Time.deltaTime`, and zero unsorted `Dictionary` iteration. All coordinates use `Round2(v) = Math.Round(v * 100.0) / 100.0`.
3. **Credential & AI DM Security:**
   - Host LLM API keys (`Gemini` defaulting to `'gemini-3.5-flash-lite'` with `maxOutputTokens: 1536` and non-`thought` part selection, `OpenAI` `'gpt-4o-mini'`, `Anthropic` `'claude-sonnet-4-5'`, or `Offline`) live **strictly in private static RAM** in `AiProvider.cs`—never written to `PlayerPrefs`, disk, `Debug.Log`, or network messages.
   - Quiet DM rule: narrate **only** player Codex stunt submissions, Parley / Guard Challenges, and Room Discoveries in `<= 22` plain, grounded words (`GroundedFilter`: zero purple prose, zero invented injuries when `0` damage occurred).

---

## STEP 1 OF 6 — BLENDER 5.X ASSET REMASTER & BESPOKE 3D MODEL FORGE
Read `G:\My Drive\Dunch Website\Aetherfall Source\tools\build_bundles.py`, `tools\curated-phase0.json`, and `src\view\procRigs.ts`. Build repeatable headless Blender 5.x scripts (`blender --background --python ...`) under `Tools/BlenderForge/`, outputting processed `.fbx` files, baked PBR maps, and `Assets/_Aetherfall/Art/asset-catalog.json` into `Assets/_Aetherfall/Art/{Remastered,Generated}/`:

1. **Track A — Non-Destructive Remaster of Purchased Packs (`remaster_packs.py`):**
   - Process curated architecture, props, Polysplit Heroes, NPCs, Biped Creatures (Skeletons, Ghouls, Zombies, Goblins, Orcs, Trolls, Ogres, Golems), 4-tier weapons, headwear, and a starter slice of `STORY - Wildlands` trees/boulders/camp props.
   - Weld duplicate vertices (`0.1 mm`), fix outward normals, apply **Weighted Normals** (`keep_sharp=True`), normalize transforms (`scale=1`, bottom-center floor pivot aligned to `1 tile = 2.0 m`), and generate `LOD0` + `LOD1` (`~50%` seam-safe decimation) on static architecture/large props.
   - Port the Phase 0 BVH raycast clothing-occlusion cull + `6 mm` cuff/collar tuck + garment bone-weight transfer across all Polysplit humanoids so skin never clips through clothes/armor; preserve `R_equip_joint`, `L_equip_joint`, and `head_joint` sockets + export the 16 Mixamo humanoid animations cleanly.
   - Bake unified **Unity URP PBR Texture Sets** (`_Albedo.png` sRGB harmonized, `_Normal.png`, `_MaskMap.png` Linear with **R**=Metallic `<=0.65`, **G**=Baked AO, **B**=Cavity, **A**=Smoothness `0.18..0.48`, plus `_Emission.png` where glowing).
2. **Track B — Bespoke Blender-Modeled & Rigged 3D Assets (`forge_generated.py`):**
   - Replace every procedural code kitbash with beveled, UV-unwrapped, PBR-baked `.fbx` models (+ armatures/clips where animated):
     1. `chr_en_treasure_mimic.fbx` (articulated lid-jaw, interlocking fangs, 3-bone tongue, glowing gullet; `idle_disguised`, `ambush_bite`, `hit`, `death`)
     2. `chr_en_cistern_ooze.fbx` (refractive chamfered ooze outer mesh + suspended inner skull/ribcage/brass key; `idle`, `move`, `attack_slam`, `death`)
     3. `chr_en_blade_swarm.fbx` (runic core + 3 orbiting sword socket bones; `idle_orbit`, `slash_flurry`, `hit`, `death`)
     4. `chr_en_gloom_wisp.fbx` (wrought-iron cage lantern + spectral tendril rig + HDR core; `idle_hover`, `zap_cast`, `death_burst`)
     5. `chr_sum_spectral_mace.fbx` (flanged cathedral war-mace + floating runic rings; `idle_float`, `strike`)
     6. `prop_waygate_act2.fbx` (`4m` carved stone archway with toggleable `Chains_Sealed` and `Portal_Unsealed` submeshes)
     7. `prop_soul_brazier.fbx` (gothic iron-and-bone ritual brazier with `Mesh_Intact` necrotic embers + `Mesh_Shattered` debris)
     8. `prop_cellar_stairwell.fbx` (recessed stone stairwell with descending steps & thrown-back iron doors for Boar & Bone)
     9. `ui_tabletop_d20.fbx` (beveled metal-and-ivory icosahedron with engraved UV numerals `1`–`20` aligned to known face normals)
3. **Step 1 Gate:** Export `asset-catalog.json`, render `Tools/BlenderForge/renders/catalog_sheet.png`, visually verify clean normals/proportions, and **STOP for my approval**.

---

## STEP 2 OF 6 — UNITY 6.7 LTS URP ARCHITECTURE, PREFAB PIPELINE & POST-FX LOOK-TEST
1. **Packages & `.asmdef` Boundaries:**
   - Configure `Packages/manifest.json` with `com.unity.render-pipelines.universal`, `com.unity.inputsystem`, `com.unity.ugui` + UI Toolkit (`UnityEngine.UIElements`), `com.unity.netcode.gameobjects`, `com.unity.services.multiplayer`, and `com.unity.test-framework`.
   - Create `Aetherfall.Engine` (`"noEngineReferences": true`), `Aetherfall.Data`, `Aetherfall.View`, `Aetherfall.Net`, `Aetherfall.AI`, `Aetherfall.UI`, `Aetherfall.Editor`, `Aetherfall.Tests.EditMode`, and `Aetherfall.Tests.PlayMode`.
2. **Automated Importer & Prefab Builder (`AetherfallAssetBuilder.cs`):**
   - Import all Polysplit humanoids + 16 Mixamo clips as `Humanoid` sharing a validated `PolysplitHumanoidAvatar`, and the 5 forged non-humanoid rigs as `Generic`.
   - Build SRP-Batcher-compatible `Universal Render Pipeline/Lit` materials (`_BaseMap`, `_BumpMap`, `_MetallicGlossMap`, HDR `_EmissionMap > 1.4`), programmatic `HeroHumanoid.controller` & `GenericCreature.controller` state machines, socket-ready Prefabs under `Assets/_Aetherfall/Prefabs/`, and `PrefabCatalog.asset`.
3. **URP Forward+, SSAO & `LookTest.unity`:**
   - Configure URP Renderer for **Forward+**, `4x` MSAA, HDR, `2048` Soft Shadows, and **SSAO** contact shadows.
   - Build `Assets/_Aetherfall/Scenes/LookTest.unity` showing `T06 Crypt` and `Boar & Bone Tavern` + newly forged monsters/props under a global `Volume` (ACES Tonemapping, Selective HDR Bloom `Threshold = 1.08`, Vignette `0.16`).
4. **Step 2 Gate:** Run Unity CLI batchmode asset build + EditMode prefab/avatar validation (`0` compile errors, `0` broken references), capture `Builds/Screenshots/unity_looktest.png`, inspect it, and **STOP for my approval**.

---

## STEP 3 OF 6 — PURE C# DETERMINISTIC RULES ENGINE, DATA CATALOGS & EDITMODE SUITE
Port `Aetherfall Source\src\engine\` and `src\data\` 1:1 into `Aetherfall.Engine` and `Aetherfall.Data`:
1. **Event-Sourced `Store` & Continuous Free-Space Geometry:**
   - Pure `Decide` + `ApplyEvent`, 50-event snapshots, `Replay`, deterministic `HashState`.
   - `0.01`-quantized `Round2` coords (`1 unit = 5 ft = 2.0 m`, `(3,4)` = cell center), `CREATURE_RADIUS = 0.31` circular collision (`0.62` spacing so heroes stand side-by-side in doorways), half-unit lattice A\* + `Pull` + `Tighten`, `LineCost` (`2x` rubble/water), `TrimPath`, `ReachField`, `ReachOutline`.
2. **Continuous `0.2u` `Stepper`, Cones, Doors, 1-Search-Per-Room & Garrison Parley Truce:**
   - `0.2u` movement sampling (OAs at `1.45` reach, `2.2u` passive trap/secret lookahead, trap edge triggers, once-per-cell surfaces, `1.0u` dim-glimpse buffer).
   - Cylindrical pillar/beam sight blockers (`POST_RADIUS = 0.28` on `dng_column*` & `int_column`), `SightLine`, `CastRay`, `SightFan`.
   - **Wary-Guard Challenge + Garrison Truce:** First sight by unharmed `wary`/`neutral` speaker (or `Spokesman` for nearby undead) halts move (`Challenged`) and starts Group Parley (`<= 8u` LoS). During active `free_roam` parley, same-chamber watchers pause patrols/sight-combat; when a speaker stands down or yields peacefully, unalerted `mindless` escorts in that chamber become `neutral` (unless another unconvinced non-mindless hostile speaker remains).
   - `AtDoorway` (`<= 0.75` threshold, double-door pairing, `Via.Magic` / `Via.Ranged` bypass), `searchedRooms` (1 room search per chamber + phantom-prop refusal with `0` dice), L1–5 kits, smart armed reactions, elemental surfaces, props, `D25` chasm shoves, 36 talents, 10-slot gear + stash, `Milestones`, `Carryover`.
3. **Data & NUnit EditMode Gate:**
   - Port all 14 rooms (`T01`–`T14`), `Boar & Bone Tavern`, `FloorBuilder`, `AssignMapPatrols`, 10 enemy archetypes (Vaelen + 2 Soul-Brazier wards), 35+ items, `HeroBot`, and `TacticalAi`.
   - **Step 3 Gate:** Run Unity CLI EditMode tests (`noEngineReferences` reflection audit, free-move collision, `300+`-point `SightFan == SightDetail` parity, doorway/search/parley-truce rules, seeds `1..50` floors, `Replay` hash parity, and `300`-fight balance/zero-stall fuzz gate) and **STOP for my approval**.

---

## STEP 4 OF 6 — 3D TABLETOP VIEW, 360° PERSPECTIVE CAMERA, STRIDE CONTROLLER & URP LIGHTING
Build `Aetherfall.View` driven strictly by `EventDirector`:
1. **360° Perspective Camera (`TacticalCameraRig.cs`):**
   - Perspective `FOV = 38°`, `WASD`/drag pan, wheel zoom, **continuous 360° `Q`/`E` and Right/Middle-drag orbit**, and **`24°–56°` pitch tilt** (peeking behind pillars and under archways with real 3D parallax; `Alt+Right-Click` quick ping preserved), HUD inset centering, and smooth `> 3°` live-yaw wall cutaway.
2. **URP Forward+ & Baked Room Lightmap + Dynamic Torch Pool (`RoomLightingController.cs`, `FogOfWarVolume.cs`):**
   - Combine URP Forward+ lights with a fast `4×4`-subtexel static room light/shadow `Texture2D` (`< 1 ms` local patch updates on door/brazier changes + subtle explored floor visibility in dark rooms) and dynamic flickering lights on **carried hero torches**, ground fires, and spells, plus smooth 3-state GPU Fog of War.
3. **Anti-Teleport Stride Movement, Closest-Spot Auto-Walk & `Esc` Cancel (`MovementInputController.cs`, `TabletopOverlays.cs`):**
   - Grid lines off by default (`F3` toggles); floor meshes for `5 ft`-notched tape-measure ruler (`"18 / 30 ft"` pill + stealth warning marker), marching-squares reach outline, circle spell rings, and 120–180-ray Red/Orange beam-sliced vision cones at live mid-stride guard poses + `1.35s` real-time `free_roam` patrols (after first player action).
   - Clicking beyond combat `moveLeft` walks via `TrimPath` to the **closest reachable spot** (shown with a gold stop-ring on the ruler).
   - **`0.18s` pre-step `Esc` cancel (`0 ft` spent)** + **`~1.25u` (`~6 ft`) authoritative stride ticks**: `Esc` mid-walk halts at the current stride preserving remaining `moveLeft`, and rapid spam-clicking updates `activeMove.goal` cleanly with **zero position teleports**!
4. **3D Fresnel Target Highlights, 3D `d20` & Swappable Audio (`TokenView.cs`, `SoundscapeController.cs`):**
   - Per-instance `MaterialPropertyBlock` rim highlights + ground reticles on hovered single targets and all creatures inside hovered AoE rings (`hostile` crimson, `warn` amber, `ally` emerald, `interact` gold).
   - Authoritative 3D `ui_tabletop_d20` roll + `SoundscapeController` (`AudioOverrideCatalog` + 35 synthesized SFX + 3 crossfading ambience beds + material footsteps).
5. **Step 4 Gate:** Run PlayMode tests verifying 10× spam-click zero-teleport bound, `Esc` grace/mid-walk halt, AoE highlight isolation, and `Replay` parity, and **STOP for my approval**.

---

## STEP 5 OF 6 — UI TOOLKIT DARK-FANTASY HUD, SPLIT CODEX DOCK & 3-COLUMN HERO TOME
Build `Aetherfall.UI` in **UI Toolkit (`UnityEngine.UIElements`)** using our 7 painted sheets in `G:\My Drive\Dunch Website\Assets for Claude\UI\` (`ui_filigree_hardware.png`, `ui_painted_abilities_1.png`, `ui_painted_abilities_2.png`, `ui_painted_items_and_spells.png`, `ui_paperdoll_slots.png`, `ui_codex_ornaments.png`, `ui_class_crests.png`), curated `Fantasy UI RPG` frames, and `Cinzel` / `Crimson Pro` / `JetBrains Mono` fonts:
1. **UI Slicer & 9-Slice `.uss` Kit (`AetherfallUiAssetBuilder.cs`):**
   - Key white backdrops with unpremultiplied glow extraction (`codex_eye_book`, `ascension_circle` have zero white fringe on dark `#12151c` obsidian), generate true 9-slice `Sprite` borders (double-bronze obsidian windows, pointed hexagonal crown plaque, overhanging party cards, emerald/amber/amethyst recessed trays, octagonal buttons, attribute plaques, rarity cells, bronze-trimmed parchment), and bake 16 `128×128` 3D miniature portraits.
2. **VTT HUD & Non-Shifting Split Dock (`HudRoot.uxml`, `HudStyles.uss`):**
   - Top Crown (left chamber plaque, center pointed hexagonal `AETHERFALL: THE LIVING CODEX` plaque with cyan diamond gems, right `Co-op`, `AI DM`, `Tome`, `Tavern`, `FX`, `Sound`, `Guide ?`), arrow-linked Initiative medallions, overhanging-medallion Party Cards (ruby HP bar with grey right-side Trauma track ready + sapphire Ward + jewel pips + `C/I/T`).
   - Stationary Bottom-Left **Living Codex** (`0 px` shift when hover text changes, auto-folds in combat, `codex_eye_book` emblem, `"Why?"` roll badges, stunt chips), Bottom-Right **Forecast** (`pickingMode = Ignore`), and 3-Deck Jewel Action Bar (`● ACTIONS` emerald, `▲ BONUS ACTIONS` amber, `◆ REACTIONS` 2-column horizontal amethyst toggle pills, stacked octagonal `END TURN`/`WAIT` & `SHORT REST`), plus two-tone custom `TooltipCard` and all modals.
3. **3-Column Hero Tome (`C / I / T`) with Live 3D Paperdoll (`HeroTomeController.cs`):**
   - `Equipment & Inventory [I]`: Left live offscreen URP `RenderTexture` 3D hero miniature on stone pedestal (updates live on weapon/shield swap, sleeps at `0 ms` when closed) + 5+5 slots with `Painter2D` bent golden anatomical leader lines | Center `5×4` (`20+` slot) beveled Inventory grid + Item Inspection Card (gold-bordered passive callout) | Right Character summary with `ac_shield`, 2×3 attribute plaques, and 2-column skills.
   - `Talents & Ascension [T]`: Left Hero Summary + `LEVEL 10 ASCENSION PREVIEW` (`ascension_circle` + `crest_<class>` + `ascension_ribbon` + path medallions); Right 3 Emerald/Amber/Amethyst columns with heraldic banners, glowing rune-circuit pipes, padlocks, and `#reset-talents`.
4. **Step 5 Gate:** Run PlayMode UI tests at `1280×760` & `1920×1080` (`0 px` Codex shift, `0` text overflow, live 3D paperdoll swap), capture `unity_hud_1920.png`, `unity_tome_inv.png`, and `unity_tome_talents.png`, inspect them, and **STOP for my approval**.

---

## STEP 6 OF 6 — UNITY 6 MULTIPLAYER (`LOBBY` + `RELAY`), HOST-RAM AI DM, AUTOSAVE & WINDOWS BUILD
1. **Multiplayer (`Aetherfall.Net`):**
   - Implement `ITableTransport` with `InMemoryHubTransport` (deterministic latency/jitter/drop chaos tests), `LocalLoopbackTransport` (Multiplayer Play Mode / local multi-instance), and `UgsRelaySessionTransport` (`com.unity.services.multiplayer` anonymous auth + Sessions/Lobby shareable join codes + Unity Relay over UDP on Windows / WebSockets on Web).
   - Full `HostSession` & `ClientSession` parity (`256`-intent dedupe, `50`-event snapshots, `10`-event hash beats, seat permissions & AFK reassignment, 25s disconnect grace, seamless longest-peer **Host Failover**, `220 ms` planning ghosts, 4-mode 3D pings, 6s Ally Consent).
2. **Host-RAM AI DM (`Aetherfall.AI`) & Solo Save (`SoloSaveManager.cs`):**
   - `AiProvider.cs` (RAM-only key, `'gemini-3.5-flash-lite'` default, `maxOutputTokens: 1536`, non-`thought` part extraction, in-modal `Test Key` probe), `FastCommandParser`, whitelisted `Arbitrator`, quiet `<= 22`-word `GroundedFilter` `Narrator`, `ParleyAi` (with friendly Tavern voices), and `FloorDirector`.
   - `SoloSaveManager.cs` writing credential-scrubbed, schema-validated `af_save_v1.json` (`guideSeen`, `fxOn`, `scenario`, `carryover`, `activeRun` floor resume & clear).
3. **Production Scenes & Standalone Build (`AetherfallLaunch.unity`, `DevBoard.unity`):**
   - `AetherfallLaunch.unity` opens in **Boar & Bone Tavern** (showing Adventurer's Primer once on first visit); `DevBoard.unity` opens in `T06` with `F3` inspector.
   - **Step 6 Final Gate:** Pass all EditMode + PlayMode suites (4-peer jitter/drop/failover chaos test, AI key-leak reflection/source scan, full Tavern -> Seed `731` -> Reload Resume -> Sanctum Victory -> Tavern Long Rest e2e test) and compile `Builds/Windows/Aetherfall.exe` with `0` errors. Update `UNITY_REWRITE_STATUS.md` and `G:\My Drive\Dunch Website\aetherfall_planning_log.txt`, and report completion!
