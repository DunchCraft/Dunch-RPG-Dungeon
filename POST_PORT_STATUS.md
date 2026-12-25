# Post-port roadmap status

Specification: `POST_PORT_ROADMAP.md`. One sub-phase per turn, then stop for approval.

- [x] 15A: audit fixes, turn cooldowns, 20% trauma cap, Strength jump
- [x] 15B: custom 1-4 hero party builder and encounter scaling
- [x] 15C: run-locked branching dungeon and Act II waygate
- [x] 16A: Wildlands assets, overland bestiary, outdoor lighting
- [x] 16B: Act I outdoor start and regional overworld
- [x] 17: production co-op transport (`ITableTransport`): approved 2026-12-24 on local results; real Relay unverified
- [x] 18A: character overhaul architecture proposal: approach A (pack parts) chosen 2026-12-24
- [x] 18B: character overhaul build: approved 2026-12-24, bow draw kept as eased
- [x] Post-18B runtime bug-fix audit (2026-12-24)
- [x] Outdoor 3D heightmaps and graded tactical elevation (2026-12-24)
- [x] Act I L1-L5 progression, 2-short-rest cap & physical cellar exits (2026-12-24)
- [x] Asymmetric class balance, player ranged weapons, thicket stealth & chasm accessibility (2026-12-25)
- [x] Part B overland enemy kits & camp stunt props + patrol-freeze/animation/UI/model fixes (2026-12-25)
- [x] Outdoor cliff stone material & movement/hover microfreeze optimizations (2026-12-25)
- [x] GPU splat/triplanar terrain shader, GPU depth-projected vision cones/rings & zero-alloc grid pathfinding (2026-12-25)
- [x] Full codebase web-holdover clean-up & Unity 6 / URP 17 batching, serialization & UI optimization pass (2026-12-25)

## Full codebase web-holdover clean-up & Unity 6 / URP 17 batching, serialization & UI optimization pass (2026-12-25)

Completed all three architectural clean-up batches eliminating remaining TypeScript/web-port bottlenecks and Unity 6 / URP 17 overhead before starting new gameplay updates:
- **Batch 1 — Engine speed & memory (`Grid.cs`, `Reducer.cs`, `Los.cs`, `Awareness.cs`, `Nav.cs`, `Light.cs`, `Combat.cs`, `Approach.cs`, `MonsterAi.cs`, `HeroBot.cs`, `Narrator.cs`, `DungeonMaster.cs`, `HostSession.cs`, `Store.cs`, `SoloSaveManager.cs`, `CoopTable.cs`):** replaced shared `GridCache` reference-equality edge indexing (which thrashed across `GridState.Copy()`) with per-`GridState` `O(1)` `Edge[]` arrays; moved `Blockers` tile cells and `SightCtx` foliage masks to flat `bool[]` arrays (`0` string allocations per DDA ray step); replaced multi-KB `StringBuilder` cache keys in `Navigation.Of` and `Lighting.Map` with zero-alloc 64-bit FNV-1a `ulong` arithmetic signatures; rewrote `Combat.CoverBetween` as a zero-alloc integer AABB scan and shared `Blockers` + pre-filtered `Creatures` across `MonsterAi`, `HeroBot` (removing `Rogue`'s duplicate full-board Dijkstra), `Combat.PreviewAttack`, and `Approach.Find` (replacing 50–100x `s.With(...)` 350-node tree clones per hover with an in-place restore); guarded `store.state.Copy()` behind `Narrator.NeedsCompose(events)`; bounded `Store` to `16` snapshots and `8,192` contiguous log entries; and switched `Exits.Destination` checks from every-frame 350-entity scans to `seq`-driven checks.
- **Batch 2 — Unity 6 / URP 17 GPU batching, portraits, glows & picking (`MaterialBuilder.cs`, `RenderSetup.cs`, `TabletopBuilder.cs`, `AetherfallURP.asset`, `AetherfallRenderer.asset`, `FogOfWar.shader`, `PaperdollStage.cs`, `HeroPortraits.cs`, `Rim.shader`, `Highlight.cs`, `RoomView.cs`, `TabletopBoard*.cs`, `TokenView.cs`, `Shapes.cs`, `FogOfWarVolume.cs`, `RoomLightingController.cs`, `ModularHeroAssembler.cs`, `SoundscapeController.cs`, `Intents.cs`, `StrideController.cs`, `Protocol.cs`):** enabled `enableInstancing = true` across materials plus Unity 6 `GPUResidentDrawerMode.InstancedDrawing`, switched SSAO from full-res `DepthNormals` (eliminating the 1,400-draw-call `DepthNormals` prepass) to half-res `Depth`, set `2xBilinear` opaque downsampling and gated camera opaque copies on active `cistern_ooze` tokens; protected offscreen `(-500, 0, 500..700)` portrait/paperdoll studios from outdoor `_AetherFogFloor` darkening, throttled `PaperdollStage` to 30 Hz manual `Render()`, and cached bone sockets; added `CBUFFER_START(UnityPerMaterial)` to `Rim.shader` for SRP Batcher compatibility and skipped ~35 inactive modular wardrobe `SkinnedMeshRenderer`s per hero in `Glow.Build()`; cached picking `Bounds` on `PropView`/`DoorView`/`BreakView` and pre-filtered `interactivePropIds` per `seq`; defaulted `Shapes` to `UInt16` indices; early-outed idle `FogOfWarVolume.Tick`; parallelized `RoomLightingController.Paint` with `Parallel.For`; reused mesh vertex buffers in `ModularHeroAssembler.Wear`; pre-warmed `SoundSynth.Bed` asynchronously; and replaced per-intent reflection (`GetField("entity")`) with virtual `Intent.EntityIdOf`.
- **Batch 3 — Serialization, co-op & UI Toolkit (`Canon.cs`, `Codec.cs`, `ClientSession.cs`, `SoloSave.cs`, `HudController.cs`, `HudPanel.asset`, `AetherfallUiAssetBuilder.cs`, `TabletopOverlays.cs`):** implemented zero-alloc streaming FNV-1a hashing in `Canon.Hash` (`100%` bit-identical to `Canon.Fnv1a(Canon.Stringify)`), fast-pathed `CellKind[]` / `int[]` / ordinal-sorted `SMap<T>` without enum boxing or key re-sorting, and cached `FieldSpec[]` + `MapValueCache` in `Codec`; eliminated duplicate `Codec.Read<EngineEvent>` deserialization in `ClientSession.Take`; fast-pathed clean saves in `SaveCodec.Write` via compiled `BadKey`/`Secret` regex pre-check before falling back to `JToken` DOM scrubbing; replaced per-frame `StringBuilder` HUD signatures and `Keys()` LINQ allocations in `HudController` with a zero-alloc `HudSignature` struct; raised UI Toolkit's Dynamic Atlas `m_MaxSubTextureSize` from `64` to `256` (`HudPanel.asset`); and pooled 3D `Label` floaters/ghost names with a shared background material and reusable path buffers in `TabletopOverlays`.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; `182/182` headless NUnit + `FastCheck` + 300-fight `BalanceTests` pass (total compile + run time down to 28s); `111/111` Unity-native EditMode tests (`RenderTests`, `ArchitectureTests`, `AssetTests`, `HeroWardrobeTests`, `AiAndSaveTests`, `WildlandsTests`, `RelayChaosTests`) pass; standalone Windows build updated at `Builds/Windows/Aetherfall.exe`.

## GPU splat/triplanar terrain shader, GPU depth-projected vision cones/rings & zero-alloc grid pathfinding (2026-12-25)

Replaced legacy CPU-side terrain submeshes, CPU vision-cone/ring triangle draping, and heap-allocating grid/sound searches with GPU shaders and zero-allocation flat-array data structures:
- **Single-pass URP height-blended splat + triplanar cliff terrain shader (`OutdoorTerrain.shader`, `RoomView.cs`, `TabletopAssets.cs`, `Highlight.cs`, `TabletopBuilder.cs`):** replaced the 3-submesh terrain split with a 1-draw-call URP Forward+ PBR shader (`ForwardLit`, `ShadowCaster`, `DepthOnly`, `DepthNormals`) featuring distance-feathered vertex splat weights (grass, dirt roads/clearings, wet riverbanks, macro meadow tone), height-modulated texture transitions, dual-scale anti-tiling UVs, 3-axis world-space triplanar cliff stone projection with sedimentary strata, and `FastNoiseLite`-style FBM/ridged micro-relief.
- **GPU depth-projected vision cones, blast circles & hover/goal rings (`FogOfWar.shader`, `FogOfWarVolume.cs`, `TabletopOverlays.cs`, `TabletopBoard.cs`):** extended the `FogOfWar` URP depth pass (`Blend One SrcAlpha` + `_AetherHeight` terrain elevation mask) to project up to 32 active enemy vision cones from a compact `64 x 2304` 2D polar shadowmap texture (`_AetherConeMap`) alongside SDF anti-aliased spell blast circles, hover rings, and movement goal rings directly onto 3D floors/hills/cliffs with 0 CPU cone/ring vertices and 0 C# redraws during `SUSPICIOUS` cone pulsing.
- **Zero-allocation binary-heap A*, `LineCost`, `SoundField` & `Trails` (`Nav.cs`, `Pathfinding.cs`, `Awareness.cs`, `Trails.cs`):** eliminated `List<double>` allocations in `Navigation.LineCost`, upgraded `Pathfinding.FindPath` and `Field` to pooled array-backed binary min-heaps with generation-stamped scratch arrays and pre-filtered living creature blockers (`NearestStand` / `ReachableTiles`), replaced `Awareness.SoundField`'s `O(N^2)` string-keyed list scan with a flat-array Dial bucket queue, and converted `Trails` ("The Quiet Way") to flat integer grid arrays while preserving 100% deterministic co-op replay parity.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 181/181 headless NUnit + `FastCheck` + 300-fight `BalanceTests` pass; standalone Windows build updated at `Builds/Windows/Aetherfall.exe`.

## Outdoor cliff stone material & movement/hover microfreeze optimizations (2026-12-25)

Eliminated black textures on sloped elevation terrain and removed six compounding main-thread stalls during hero movement and mouse hover:
- **Seamless cliff stone material (`RoomView.cs`):** replaced `ExtractMaterial("wld_boulder_a", dirtMat)` (a `TextureWrapMode.Clamp` prop UV island with solid `#000000` black border padding that clamped world terrain UVs to pitch black on slopes) with an owned, `Dispose`-cleaned slate-tinted seamless `OutdoorCliffRock` material cloned from `ground_dirt_2x2` (`_BaseColor` `(0.62, 0.71, 0.84)`, `1.45x` tiling, `_BumpScale` `1.35`, `_Smoothness` `0.35`) plus elevation-blended `3D` terrain UVs (`(p.x + p.y * 0.38) * 0.25`) so steep cliffs render crisp stratified stone without vertical stretching or UV seams; excluded far outer-ring decorative forest trees from `Canopy` and dirty-cached `ClearTheView` raycasts against watched token/camera motion.
- **Movement, hover & autosave hot-path optimizations (`Light.cs`, `Awareness.cs`, `Previews.cs`, `Stepper.cs`, `HudModel.cs`, `HudController.cs`, `TabletopBoard.cs`, `TabletopOverlays.cs`, `TabletopBoard.Input.cs`, `StrideController.cs`, `SoloSaveManager.cs`, `SoloSave.cs`, `Wildlands.cs`):** added `"bright"` daylight fast-paths to `Lighting.Map` and `Lighting.Field` (so Fighter's carried torch no longer triggers ~100 `Awareness.Context` rebuilds per hovered path or 7 rebuilds per stride outdoors); shared `OpaqueTiles` and `foliage` sets across `StealthPreview.AlongPath` and `Stepper.Run`, distance-culled distant watchers before `Detail`, and gated `StealthPreview` footstep `SoundField` Dijkstra runs on nearby `UNAWARE` watchers; replaced `PartyVision`'s `9,604` `Str.Key` red-black tree lookups per stride with a flat `bool[]` bitmask; filtered `HudModel.StuntChips` by stunt/flippable tag and distance *before* running `OpaqueTiles` + `HasLineOfSight` (eliminating ~290 `OpaqueTiles` scans per HUD build) and deferred intermediate `free_roam` stride DOM rebuilds in `HudController` until motion settles; dirty-gated `DrawCones()` (dropping stationary sentry cone mesh rebuilds from 20x/sec / ~384k vertices/frame to 0 when watchers haven't moved or turned, while distance-culling distant unhovered `UNAWARE` cones on large outdoor boards); cached pointer rays and sub-tile preview thresholds in `Hover` and cached `StrideController.ShownGoal`; replaced `SoloSaveManager.Finished`'s recursive `HudModel.Build` with a zero-allocation party/waygate check, deferred debounced autosaves while `board.Busy || Strides.Walking`, and omitted deterministic `Wildlands` heightmap arrays from `af_save_v1.json` (restoring them automatically on `SaveCodec.Read`).
- **Verified:** all 9 assemblies compile with 0 errors; 181/181 headless NUnit + `FastCheck` regression and performance budget assertions (`WildlandsTests.OutdoorPreviewStrideAndPartyVisionStayFastWithLitTorch`) pass; standalone Windows build updated at `Builds/Windows/Aetherfall.exe`.

## Part B overland enemy kits & camp stunt props + patrol-freeze/animation/UI/model fixes (2026-12-25)

Implemented Part B overland tactical enemy abilities, camp stunt props, upgraded dungeon skeletons, and OA-smart AI alongside performance, animation, UI, and 3D weapon-model uniqueness fixes:
- **Overland enemy kits, camp stunt props, upgraded skeletons & OA-aware AI (`AbilityDefs.cs`, `Creatures.cs`, `Abils.cs`, `Combat.cs`, `Conditions.cs`, `Turns.cs`, `Wildlands.cs`, `Encounters.cs`, `MonsterAi.cs`):** gave every overland archetype a signature mechanic—Goblin Skirmisher (`pack_tactics` + Bonus Action `nimble_escape`), Bandit Archer (`pinning_arrow`), Road Bandit (`pocket_grit` 1-turn blind), Army Deserter & Town Guard (`shield_wall` + hazard/ledge shoving), Orc Raider (`blood_rush` `+3` move), Ogre Brute (`sweeping_club` 2-tile knockback + `STR` save prone), and Hill Troll (`troll_regen` `+5 HP` at turn start unless scorched by **fire** or **acid**); placed interactive `barrel_oil`, `barrel_water`, `powder_keg`, `crate_dng`, and flippable `table_dng` stunt props across all 5 Frontier Road camps; upgraded legacy `"skeleton"` / `"skeleton_archer"` spawns to `bone_thrall` / `crypt_longbowman`; and taught `MonsterAi` Opportunity Attack threat weighting.
- **2-second patrol freeze, hero animations, New Campaign menu & 1-of-1 weapon/shield models (`Los.cs`, `Awareness.cs`, `EventDirector.cs`, `TabletopBoard.cs`, `TokenView.cs`, `HudController.cs`, `HudStyles.uss`, `CrownView.cs`, `ModalViews.cs`, `Items.cs`, `TomeModel.cs`):** indexed round tree/pillar posts in a flat cell grid (`Blockers.HasPost`) so `Los.TraceLine` and `Los.CastRay` test posts in `O(1)` per traversed ray cell instead of scanning all ~450 trees on `w01_frontier_road`, skipped redundant `Vision()` rebuilds on unlit enemy patrol steps, coalesced `RefreshVision` to once per frame, filtered background patrol beats out of `HudController` DOM rebuilds, and removed invalid runtime `cursor: link` warning spam from `HudStyles.uss`; set `AnimatorCullingMode.AlwaysAnimate` on visible tokens in `TokenView` so modular heroes with runtime-merged `Mesh_Body` renderers never freeze in bind pose; exposed `"New Run"` / `"New campaign"` across all solo boards; and assigned every one of the 19 weapons and shields in `Items.cs` its own distinct 3D `PrefabCatalog` mesh.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 180/180 headless NUnit + 300-fight `BalanceTests` fuzz checks (including `PartBOverlandAndTacticsTests`) pass.

## Asymmetric class balance, player ranged weapons, thicket stealth & chasm accessibility (2026-12-25)

Implemented Part C role-preserving class balance, player ranged weapons, outdoor thicket stealth, and `STR 8` 1-tile chasm crossing across `Engine`, `Data`, `View`, `UI`, and `Tests`:
- **Player ranged weapons & melee trade-offs (`Items.cs`, `Equipment.cs`, `Combat.cs`, `Stepper.cs`, `Abils.cs`, `Services.cs`, `TomeModel.cs`, `HudModel.cs`):** added five two-handed player ranged weapons (`shortbow`, `light_crossbow`, `hunters_bow` / *Crowwatch Recurve*, `sentinel_arbalest` / *Watchman's Arbalest*, and `whisperstring`) wired to existing `PrefabCatalog` meshes (`w_bow*` / `w_longbow*` in `Gear.left` for `anim_bow_shot`, `w_crossbow*` in `Gear.right`) and stocked starter `Shortbow` + `Light Crossbow` at Willowmere and Highcairn Provisioner stalls; ranged weapons scale hit and damage with `DEX`, benefit from `+1/+2` high ground, and enforce asymmetric melee trade-offs (forfeiting shields, melee `Opportunity Attacks`, Fighter `Riposte` / `Intercept`, and melee-only `Precision Trip` / `Driving Push` / `Ruthless Gouge`).
- **Rogue `Feinting Strike` & outdoor daylight thicket stealth (`Classes.cs`, `AbilityDefs.cs`, `Abils.cs`, `Approach.cs`, `Awareness.cs`, `Combat.cs`, `HeroBot.cs`):** added `feinting_strike` (`1 Guile`, `2T` cooldown, dynamic melee-or-ranged weapon reach) granting self-Advantage to open solo or ranged `Sneak Attack` (refunding `+1 Guile` on an advantaged hit); enabled `Shadowstep` into `foliage` (`wld_bush_*` thickets) during `"bright"` daylight, allowed `shadow_poise` Advantage on the next weapon attack (melee or ranged), and added `-3` undergrowth obscurity against watcher Passive Perception beyond `1.5` tiles.
- **Cleric armor/cadence, Wizard cooldown windows, `STR 8` 1-tile chasm jump & composition-aware budget (`Items.cs`, `Creatures.cs`, `ModularHeroAssembler.cs`, `AbilityDefs.cs`, `Abils.cs`, `Jump.cs`, `Encounters.cs`):** adjusted Cleric's starter `vestments` (*Sanctum Mail*) to `16 AC` while promoting `18 AC` *Reliquary Plate* (`wardrobe = "vestments"`) to a Rare upgrade; moved `Guiding Bolt` from `2T -> 3T` cooldown; tuned `Arcane Recovery` from `-2T -> -1T` across cooling spells; raised `Jump.Range` base floor from `1.5 u -> 2.0 u` (`10 ft` at `STR 8`) with `STR`-scaled `Jump.MaxClimb` (`1.35 m` at `STR 8` to `1.85 m` at `STR 16`) so `STR 8` Wizards clear 1-tile chasm gates while Fighters retain 2-tile chasm and tall cliff superiority; added `EncounterBudget.CompositionWeight` so zero-caster custom parties aren't overloaded by slash/pierce-resistant flier stacks.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 177/177 headless NUnit + 300-fight `BalanceTests` fuzz checks (including `PartCClassBalanceTests` and `NoFlightTests`) pass.

## Act I L1-L5 progression, 2-short-rest cap & physical cellar exits (2026-12-24)

Unified Act I's `Level 1 -> Level 5` campaign curve, capped Short Rests at two per excursion, and locked down enclosed-dungeon and mid-combat teleports:
- **Max 2 Short Rests per excursion (`Types.cs`, `Abils.cs`, `Reducer.cs`, `Zones.cs`, `Encounters.cs`, `HudModel.cs`):** added `EngineState.shortRestsUsed` (`Abils.MaxShortRests = 2`), preserved across outdoor signpost travel and reset only on a Tavern Long Rest (including locked-floor re-entry via `Encounters.ReenterFloor`); common-bar `Short Rest` shows remaining rests (`2/2`, `1/2`, `0/2`) and exact block reasons.
- **Physical cellar exit stair & anti-teleport rules (`FloorBuilder.cs`, `Exits.cs`, `RoomPlan.cs`, `RoomView.cs`, `HudModel.cs`, `CrownView.cs`, `SoloSaveManager.cs`, `CoopTable.cs`, `ModalViews.cs`):** placed a 3D stone stairwell (`r0_exit_stair`, tag `cellar_exit`) in `t01_cellar_stair` leading back to the Boar & Bone Tavern and fixed the Tavern's `cellar_hatch` rendering its forged `prop_cellar_stairwell` over an `int_floor_hole` cut-out; `Exits.Take` rejects travel during `tactical` combat or while any living hostile foe is `ALERT`; removed the HUD `"Tavern"` teleport button inside dungeon floors, disabled board/plaque switching during fights or inside the cellar, and made mid-dungeon quits in `free_roam` reopen directly on the locked floor unrested (preserving exact room positions) in both solo and co-op.
- **Overland `L1 -> L3` milestones & progressive `L3 -> L5` cellar (`Act1.cs`, `DungeonMaster.cs`, `HostSession.cs`, `Encounters.cs`):** resolving Frontier Road deeds (combat, parley stand-downs/yields, or stealth strongbox heists) advances the party to **Level 2** (`>= 3` deed points) and **Level 3** (`>= 6` deed points or opening Highcairn's East Gate via seal or Gate Warden Hale); `BuildFloorEncounter` scales rooms along the floor's milestone curve (`L3 -> L4` past 40% `-> L5` at `T13 Antechamber` and `T14 Sanctum`) and tunes Vaelen Ashcrown cleanly across Levels `1..5` (reaching full `L5` boss stats on a standard campaign run).
- **Direct Cellar Stair descent & Quest Board Custom Skirmish (`TabletopBoard.Input.cs`, `TabletopBootstrap.cs`, `SoloSaveManager.cs`, `CoopTable.cs`, `ModalViews.cs`):** clicking the Tavern's Cellar Stair descends immediately at the party's current campaign level (or resumes a locked floor), while the Quest Board offers campaign status (`Descend` / `Return` / `Abandon`) plus a dedicated **`Custom Skirmish…`** button for custom Seed / Level `1..5` / Difficulty / Party runs.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 174/174 headless NUnit tests (including `CampaignProgressionAndExitTests`) pass.

## Outdoor 3D heightmaps and graded tactical elevation (2026-12-24)

Added 3D terrain heightmaps and elevation tactics across `Engine`, `Data` and `View`:
- **Engine elevation & cliff rules (`Grid.cs`, `Combat.cs`, `Los.cs`, `Awareness.cs`, `Nav.cs`, `Jump.cs`, `Props.cs`, `Abils.cs`):** optional row-major `int[] heights` (centimetres, `null` indoors so existing dungeon saves/hashes are unchanged); graded ranged attack modifiers (`+2` at `>= 2.0 m` downhill, `+1` at `0.75..1.99 m`, `0` within `0.75 m`, `-1` at `-0.75..-1.99 m`, `-2` at `<= -2.0 m` uphill) applied to ranged weapon and ranged spell attacks (skipped on melee) and surfaced in hover hints; symmetric `+1.5 m` eye-height 3D ridge occlusion in `Los.TraceLine` and `Awareness.Fan` (carving blind shadow valleys behind ridges while taller peaks beyond remain visible); sheer ledges (`>= 1.45 m`) block walking, 1-tile melee and opportunity attacks while allowing `Jump` (`<= 1.85 m` climb, `<= 3.20 m` drop) and downhill `Shove` / `Driving Push` ledge falls (`1d6` / `2d6` bludgeoning + `prone`); `HeroBot` and `MonsterAi` weigh high ground and ledge shoves.
- **Outdoor terrain sculpting (`Wildlands.cs`):** deterministic heightmaps for `w01_frontier_road` (recessed `-0.85 m` river channel and `-0.18 m` shallow ford, sunken Rattlefen hollow ringed by wooded knolls, Redford Toll river bluffs, Crowwatch `+2.8 m` watch-ridge with sheer north/east/upper-west rock faces and south gate ramp, Greystone Quarry `+2.5 m` cliff rim overlooking its excavated `+0.20 m` pit floor, Boundary Stones barrow mound, and rising forest border hills), `w02_hamlet` (Willowmere valley bowl and levelled building pads), and `w03_highcairn` (hill-town terraces climbing to the northern tavern square).
- **3D URP terrain, water & draped overlays (`RoomView.cs`, `Shapes.cs`, `TabletopOverlays.cs`, `TokenView.cs`, `TacticalCameraRig.cs`, `TabletopBoard*.cs`):** single 3-submesh procedural terrain mesh (grass, dirt tracks/quarry floor, exposed cliff rock) + recessed river water mesh built from existing `PrefabCatalog` URP Lit PBR materials; pure-math raymarch + bisection terrain picking (`RaycastGround`); slope-following token walks, props, surface flames, co-op pings and camera target; subdivided terrain-draped reach ribbons, 5-ft movement rulers, spell blasts/squares and radial vision cones.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 172/172 headless NUnit tests (including `WildlandsTests`, `TrailsTests`, `BalanceTests`, `BugFixRegressionTests` and `ElevationAndTerrainTests`) pass.

## Post-18B runtime bug-fix audit (2026-12-24)

Patched runtime, UI, save and co-op bugs found in a full source audit:
- **Mouse doors & secret walls:** `RoomView.PickEdge` resets `nearest = float.PositiveInfinity` and writes `distance`; `TabletopBoard.Input` hovers, highlights and breaks revealed secret walls as well as doors, and `Shatter` checks both cells sharing a breakable edge.
- **Abilities & combat soft-locks:** `Magic Missile` casts from UI multi-picks (`target = null` with `targets`), validates range/sight/faction per dart, and triggers armed `Shield` reactions; `Abils.Use` validates `PreviewAttack` (full cover / indestructible props) before spending actions, Guile or cooldowns; smashing props or one-shotting the last enemy in `free_roam` no longer starts a 0-enemy `tactical` fight; breaking or interrupting parley turns non-tavern neutral NPCs hostile so they enter initiative.
- **Economy & rules:** common-bar `Heal Draught` consumes `healing_draught_item` from `stash`; `Short Rest` requires an unspent Hit Die; `Arcane Ward` recharges on leveled spells in `tactical` combat only; `Load Sample Vault` is hidden in solo/co-op campaigns; Opportunity Attacks apply condition Adv/Disadv, `Shield`/`Shield Wall` AC, armed defensive reactions and `Sneak Attack`; newly turned Shades get `action = 1` on their 3rd failed death save; timed `stunned` keeps `turnsLeft > 0`; ground surfaces and `Spiritual Weapon` stop at walls and closed doors; `Campaign.Advance` preserves cooldowns and natural monster hireling stats.
- **Campaign, co-op, UI & AI:** Defeat waits for active death saves; Frontier Road wipes regroup at Willowmere / road start instead of skipping Highcairn's gate; Quest Contract defaults to current party level; 1-hero Sanctum douses the unlinked second `Soul-Brazier`; `WorldCampaignState.Arrive` keeps `reserveBuilds`; `SaveCodec.ValidBoard` checks `s.looted`; Co-op preserves level, carryover, camp boons and Tavern `"Set Out"` state; unmodified `F3` selects Hero 3 (`G` / `Shift+F3` toggle grid); HUD tooltips show live scaling stats; `AiProvider` strips markdown JSON fences; outdoor parley uses road dialogue and dynamic 12-tile range; `HeroPortraits` and `TabletopOverlays` release temporary textures/labels.
- **Verified:** all 9 assemblies compile with 0 errors and 0 warnings; 163/163 headless NUnit engine/balance/data/net and `BugFixRegressionTests` (`Tests/EditMode/Engine/CooldownTraumaJumpTests.cs`) pass.

## 18B (2026-12-24): approved

The game's heroes are now modular: male and female, muscular and slender, with every armour, glove, boot, helm and
cloak that can be worn. Pilot proportions unchanged. Nothing committed, published or released.

What is in
- Board, Hero Tome paperdoll and party portraits show each hero's own body and gear. Portraits are drawn from the hero
  the first time a look is seen; the painted class portraits remain the stand-in where nothing can be drawn.
- Party Roster: sex, build, hair (4 styles) and beard (men). Kept in saves and in the co-op room. A hero with no choice
  stores nothing, and keeps the sex their class miniature had, so old saves and replay hashes are unchanged. At a co-op
  table the host sets the roster, guests included.
- A posed jump clip, and a closed fist on any hand holding a weapon or shield (separate animator layers).

Gate: EditMode 248/248, PlayMode 72/72. Windows build at `Builds/Windows/Aetherfall.exe` (0 errors); started once on a
copy of the save, no errors in its log.
Checkpoints: `Builds/Checkpoints/18B-armfold/Play.cmd` (current) and `18B-heroes/` (before the elbow fix), each with its own
copy of the save. The build from before this step, with the
save as it was, is `Builds/Checkpoints/before-18B/`; earlier checkpoints are untouched.

Skin through clothing (`HeroClippingTests`)
- 4 builds x 12 looks (8 armours, 4 mixes) x 17 clips at the poses that bend them hardest. Heads, necks and hands are
  not judged: they are bare by design.
- Fails if any pose passes 140 cm2, any look passes 125 cm2 standing, or any look shows 15 cm2 more than the figures
  in `Tests/EditMode/HeroClippingBaseline.txt`. A control pushes armour out through itself to prove it is seen.
- It is not zero. Worst reviewed: 125 cm2, the sorceress walking, nearly all of it the bare forearm band that is part of
  the outfit (110 standing). Then studded leather sneaking, 89 cm2. Every figure is in the baseline file.
- Arm fold, fixed after review: the overhead cast and the flinch shut the elbow to about 153 degrees and the forearm
  passed into the sleeve. `ElbowEase` (modular heroes only) slows the bend past 80 degrees so it never reaches 105, and
  keeps the hand's angle, so a staff still points where the clip aimed it. Worst arm-fold pose 158 -> 39 cm2.
- Found and fixed with it: the base body stood out through several garments, underwear included (`unpierce` in
  `hero_parts.py`; the worst was 779 cm2).

Screenshots (`Builds/Screenshots/`): `18b_lineup_{m,f}.png`, `18b_backs_{m,f}.png`, `18b_hero_<sex>_<build>_motion.png`
(17 clips x 4 mixes), `18b_hero_<sex>_<build>_grips.png`, `18b_jump.png`, `18b_flagged_hero_<sex>_<build>.png` (what the
clipping check finds, marked), `18b_roster_looks.png`, `18b_hud_portraits.png`, `18b_tome_hero.png`.

Final checks on the approved build (`Builds/Checkpoints/18B-armfold/`), throwaway saves only
- Played by hand: dressed a hero, changed sex, build and hair on the Roster Ledger, walked, started a fight, healed,
  cast a spell, quit mid-fight and started again. The same turn, spent action, health, gear and body came back. No errors
  in either log. The fight was not played to its end.
- The save from that run, read by the game's loader and written again, is identical apart from its timestamp (checked
  in the editor on the same code).
- Two copies at one co-op table, over loopback and over the UDP link: the guest dropped, rejoined and matched the host
  at every shared position.
- Real save, launcher install, earlier checkpoints, release zip and `Builds/Windows`: unchanged (file hashes).

Open
- Real Unity Relay is unverified and needs the owner setup in `COOP_SETUP.md`; no test between two computers.
- Skin still shows in places (figures above).
- Roster miniatures show the class outfit, not the gear the hero is wearing.
- Party trim colour still washes the whole miniature, face included.
- Capes are stiff in the sneak and hit clips.
- The jump is posed by hand (no motion capture).

## 17 (2026-12-24)

Transport chosen: **A, Unity Relay**. Local work only: no cloud service turned on, no terms, sign-in or deployment.
Gate: EditMode 209/209, PlayMode 71/71, 0 compile errors. Nothing committed or released. Owner steps: `COOP_SETUP.md`.

Fixed in the Relay path and the table:
- A dropped player is rejoined automatically (same seat); a restarted link asks for the room again.
- Seats are written by the host alone (two claims at once could leave copies disagreeing).
- Visited zones live in the room, so travel and a new host keep them; a table starts from the host's own kept zones.
- A slow join no longer reports an empty table; only the host's copy is handed out; a stalled player is listed again.
- Unanswered requests are resent (the host drops repeats).

Verified locally:
- `RelayChaosTests`: the replicated room over a simulated relay (latency, jitter, loss, stalls, cuts, two failovers,
  rosters of 1-4 custom heroes), and the adapter's own link over UDP on 127.0.0.1 with 5% packet loss.
- Two standalone copies, over loopback and over that UDP link: same state at every shared position, guest rejoined
  after a forced break; over loopback the guest took over after the host process was killed.

**Not verified:** anything that touches Unity's services (sign-in, join codes, Relay traffic, relay migration, rejoin
through a session). The UDP link has no hand-over of its own, so failover over Relay depends on Unity's migration.
Open: what happens at a table is not written back to the host's solo save (unchanged).

Checkpoint: `Builds/Checkpoints/17-coop/Play.cmd` (own `saves` folder; `16B-quiet-way` kept).

## 16A (2026-12-23)

Gate: EditMode 184/184, PlayMode 68/68, 0 compile errors. Nothing committed, no release built, not played by hand.

- **Art:** 419 catalog assets, verify clean. The Wildlands pack is mostly a camping kit, so the palisade wall and gate,
  watchtower, cottage, townhouse, stone hall, market stall, supply wagon and banner are original forge models.
- **Bestiary:** goblin, orc, troll, ogre, road bandit, bandit archer, deserter, town guard (stat blocks, models, parley
  personas for the last four).
- **Zones:** `w01_frontier_road` (camp, creek ford, six foes) and `w02_hamlet` (dusk, no foes). "Set Out" in the tavern,
  signposts between zones, state kept in `af_save_v1.json`; the road mends nothing, only the tavern does.
- **Sight:** trunks are round posts, boulders/wagons/palisade block, thickets turn bright sight into dim beyond 1.5 tiles.
- **Look:** day and golden-dusk sun/grade, forest and town ambience, trees drawn at 0.36 size, crowns in front of a
  creature or the pointer are drawn as shadow only.

Open:
- Co-op road travel is written (the host carries the table) but has no test, and a co-op host's outdoor state is not saved.
- The five new character models and the smallest plants have one detail level, like the existing characters.
- Fight balance on the frontier road is untested.

Screenshots in `Builds/Screenshots/`: `unity_wildlands_looktest.png`, `unity_wildlands_overview.png`,
`unity_wildlands_camp.png`, `unity_hamlet_dusk.png`.

## 16B (2026-12-24)

Gate: EditMode 195/195, PlayMode 69/69, 0 compile errors. Nothing committed, no release built, not played by hand.

- **Start:** a new campaign sets out on the frontier road (66x50) by a plundered wagon: a carter, two goblins, lanes
  west to Willowmere and east to Highcairn. "New campaign" rolls a new run seed; a first-ever launch uses 42.
- **Places:** Willowmere (reeve, provisioner, healer), Highcairn (new board: stalls, watch, townsfolk, the Boar and
  Bone's door; the cellar is still entered from the tavern). The tavern's "Set Out" now steps into Highcairn.
- **Camps:** Redford Toll, Rattlefen, Crowwatch, Greystone Quarry, the Boundary Stones. Each strongbox pays out: toll
  writ or watch signet open Highcairn's gate (or talk the warden round), tunnel map marks secret doors on new floors,
  sapper's notes reveal their traps, ash censer halves brazier hit points.
- **Wanderers:** ten bands a run from twelve haunts, one ogre or troll among them.
- **Rules added:** out of doors a fight draws in only the bands it reaches; a camp member can call "Halt!" from 12 tiles
  and standing down covers the whole band; the tavern button is hidden outdoors.
- **Names:** all in `Data/Act1StoryConfig.cs`. They are placeholders until confirmed.
- Town cots heal hit points only and stalls refill the pouch. There is no money, so both are free.

Open:
- Fight balance for camps and wandering bands is untested.
- Frame rate on the big road board was not measured. A save there takes about 37 ms; patrol steps no longer save.
- Camp boons are applied by the solo game only; co-op road travel still has no test and is not saved.

Screenshots in `Builds/Screenshots/`: `unity_wildlands_{looktest,overview}.png`,
`unity_camp_{bridge,goblin,tower,quarry,ash}.png`, `unity_hamlet_dusk.png`, `unity_highcairn_dusk.png`.

### 16B adjustment: the quiet way (2026-12-24)

Gate: EditMode 199/199, PlayMode 70/70, 0 compile errors. Nothing committed or released.

- A wandering band talked round (stood down or yielded, not refused or left) marks a walk of small stacked stones from
  open country to a camp's blind side: unseen over that camp's whole patrol round and out of its earshot
  (`Engine/Trails.cs`). One telling to a band, one walk to a camp. Stones are ordinary board props, so saves keep them.
- Across 12 seeds, about half of the camp-and-seed cases have such a walk; all of those walked in the test went unseen.
  Rattlefen never has one (its palisade leaves only the watched gate). Wanderers on the way are not covered.
- The search replays the camp's patrols, so the talk that triggers it pauses the game for about 0.3 to 1 s.

Checkpoint: `Builds/Checkpoints/16B-quiet-way/Play.cmd` (its own `saves` folder; other builds and the real save are
untouched). The built game loaded a save with stones, travelled a road and saved, run windowless; it has not been played
on screen. Screenshots: `unity_quiet_way.png`, `unity_quiet_way_stone.png`.

## 15A (2026-12-23)

Gate: EditMode 152/152, PlayMode 55/55, 0 compile errors. Nothing committed, no release built.

Done
- Turn cooldowns replace spell slots and per-rest charges (Guile and Arcane Ward stay). Numbers: `Engine/Catalog/AbilityDefs.cs`.
- Trauma: a hero takes `(lost * 20 + 50) / 100` per blow (1-2 gives 0, 3-7 gives 1, 8 gives 2), `Engine/Trauma.cs`.
- Jump (J), `Engine/Jump.cs`; arc, landing ring, distance label and animation.
- Audit: ascension circle framing, Shift+Click on enemies and talkable NPCs, AI step count per turn, HeroBot NaN,
  AI key kept after leaving co-op (the button now reads `Clear Key`).
- Old saves drop their slot pools on load.

Changed on purpose
- The fight-by-fight comparison with the TypeScript reference is retired (the rules now differ). The 50 floor layouts
  are still compared.

Worth knowing
- The port has no multi-waypoint Shift+Click planning like the web version; Shift+Click on floor just walks.
- Balance (43 fights a row): wins 63-98%, no stalls. Wizard does 47% of party damage at levels 3 and 5 (test limit 50%);
  L3 duo and hireling wins 98%.
- The 1.5 s recast guard while exploring and the AI step reset have no test of their own.

Screenshots: `Builds/Screenshots/phase15a_*_{1280,1920}.png`, `unity_tome_talents*.png`, `unity_hud_{1280,1920}.png`.

## 15B (2026-12-23)

Gate: EditMode 174/174, PlayMode 60/60, 0 compile errors. Nothing committed, no release built, not played by hand.

Done
- Heroes are `hero_1`..`hero_4` (`Data/Party.cs`): one to four, any mix of classes, each with a name, a trim colour and
  their own gear and cooldowns. No hireling is added any more.
- Party Roster screen (`UI/ModalViews.Roster.cs`) with live miniatures: the tavern's new Roster button, New campaign
  (was Clear save), the Quest Contract, and the co-op lobby, where the host also sets each seat.
- Saves keep the roster. Saves keyed by class name move to the numbered slots, saved floor included.
- A hero who is dismissed or changes class returns found gear to the stash; their talent picks are dropped.
- Scaling (`EncounterBudget` in `Data/Encounters.cs`), four heroes unchanged. For 1 / 2 / 3 heroes: 40 / 60 / 80% of a
  garrison, foes at 70 / 85 / 95% HP (50% for a lone rogue).
- The Warden with 1 or 2 heroes: one swing, 40 / 75% HP, braziers at 50 / 75% HP. A lone hero also faces one brazier,
  -2 to his hit and no necrotic damage.

Balance (bot players)
- Three shipped rooms, levels 1 and 3, 36 fights a line: lone fighter 78%, rogue 56%, cleric 86%, wizard 64%; pairs
  86-89%; three 97%; four 83-100%.
- The Warden's hall, 16 fights a line (temporary probe): lone fighter 75%, cleric 50%, wizard 18%, rogue 0%; pairs 31%
  and 50%; four heroes 68%.
- A lone rogue is weak: Sneak Attack needs an ally beside the foe, or advantage.
- The budget follows party size, not mix: in the tuned arenas four wizards win 100%, two fighters and two rogues 33%.

Worth knowing
- The trim colour washes the whole miniature, face included (a Verdant wizard looks green). Colouring only the cloak
  needs a mask texture; 18B is the place.
- Starting an encounter from the co-op lobby builds a fresh board without campaign gear or talents, as before 15B.

Screenshots: `Builds/Screenshots/phase15b_roster_{1280,1920}.png`, `phase15b_roster_solo_{1280,1920}.png`.

## 15C (2026-12-23)

Gate: EditMode 178/178, PlayMode 66/66, 0 compile errors. Nothing committed, no release built, not played by hand.

Done
- `FloorBuilder` makes a seeded branching floor of 7-10 rooms: entry, 3-4 chambers, antechamber, sanctum, and 1-3 side
  rooms, joined by 2-3 tile stone passages with torches. One or two side rooms are gated by a locked door, a secret wall
  or a one-tile chasm that must be jumped. The way forward is never gated.
- Checked over seeds 1-200: no touching rooms, all floor reachable, each chamber sealed off for combat and searches,
  same seed gives the same floor.
- Levels come at about 40% and 80% of the main path. Side rooms do not count.
- A run keeps its floor. Going to the tavern long-rests the party; going back down returns to the same floor at the entry
  with kills, loot, doors and searches kept, wounded foes still wounded, and sentries back on patrol.
- While a run is under way the Quest Board offers Return or Abandon (asks twice), and the roster is locked.
- The waygate stands behind Vaelen, chained. It unseals when Vaelen dies; a hero next to it clicks it to complete Act I.
  Gear, talents and supplies are saved, with `actOneComplete`, for Act II.
- Walls are half height where another room or passage lies behind them.
- No leaving a fight in the cellar: the Tavern button is greyed out and other boards are refused. A game quit mid-fight
  (or left for a co-op table) reopens in that fight, unrested. (Asked for after the gate.)

Retired
- The floor-layout comparison with the TypeScript version (`Tests/EditMode/Parity`, `Tools/Parity/gen-golden.mjs`).

Known limits
- A fight that could neither be won nor lost would have no way out. None has been seen.
- A floor saved by release 0.1.2 cannot be rebuilt: it is dropped with a message and the party keeps its gear.
- Strength 8 heroes (wizards) cannot jump a chasm gate.
- Run locking is solo only; the co-op table was not extended or play-tested with the waygate.
- Difficulty across a whole floor was not measured.

Screenshots: `Builds/Screenshots/phase15c_{waygate_sealed,waygate_unsealed,chasm_gate,run_under_way}_{1280,1920}.png`.
