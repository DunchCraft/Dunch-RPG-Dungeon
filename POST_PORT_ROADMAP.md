# AETHERFALL: THE LIVING CODEX — POST-PORT UNITY 6.7 LTS MASTER ROADMAP (PHASES 15A–18)

## ORCHESTRATOR EXECUTION PROTOCOL (READ & OBEY STRICTLY)
Steps 0–6 of the initial Unity 6.7 LTS (`6000.7.1f1`) URP port are complete. You are now executing the remaining feature roadmap (**Phases `15A`, `15B`, `15C`, `16A`, `16B`, `17`, and `18`**).

1. **Bootstrap on First Turn:**
   - Verify the working directory is the `Aetherfall-Unity` project root (`ProjectSettings/ProjectVersion.txt` = `6000.7.1f1`).
   - If this document is not already saved at `<UnityProject>/POST_PORT_ROADMAP.md`, write it verbatim to `POST_PORT_ROADMAP.md` so context compaction or resumed sessions never lose specifications.
   - Update `CLAUDE.md` with the **Global Invariants** below, create `POST_PORT_STATUS.md` with checkboxes for `15A`, `15B`, `15C`, `16A`, `16B`, `17`, `18A (Architecture Proposal)`, and `18B (Character Overhaul Build)`, and immediately execute **Phase 15A**.

2. **Strictly One Sub-Phase Per Turn + Mandatory Human Gate:**
   - **NEVER execute more than ONE sub-phase per turn!**
   - Re-read the active sub-phase directly from `POST_PORT_ROADMAP.md` before writing code.
   - Use subagents (`Task` tool) for Blender batch runs and Unity CLI compile / EditMode / PlayMode test runs so verbose logs do not bloat main context.
   - Every sub-phase MUST compile cleanly with `0` C# errors and pass all NUnit **EditMode** and **PlayMode** tests via Unity CLI before stopping.
   - Update `POST_PORT_STATUS.md` (and `G:\My Drive\Dunch Website\aetherfall_planning_log.txt` if accessible), report files changed, test counts, and screenshot paths, then **STOP** and ask: **"Phase <X> complete and verified. Reply `next` to begin Phase <Y> (or share adjustments)."**

---

## GLOBAL INVARIANTS (PRESERVE ACROSS ALL PHASES)
1. **Engine Purity:** `Aetherfall.Engine.asmdef` keeps `"noEngineReferences": true`—zero `UnityEngine`, zero unsorted `Dictionary` iteration, deterministic `Round2` coordinates (`1 unit = 5 ft = 2.0 m`), and 100% `Store.Replay` hash parity.
2. **Read-Only Asset Vault:** `G:\My Drive\Dunch Website\Assets for Claude\` remains **100% READ-ONLY**. Export all Blender-processed `.fbx` / PBR `_MaskMap` outputs into `Assets/_Aetherfall/Art/`.
3. **Zero Player Flight:** Player characters must NEVER gain `flying`, hover, or flight movement from any class, spell, talent, scroll, or item (enforced by an EditMode data-audit test). Terrain gaps are traversed via **`Jump`** (`STR`-scaled) or tactical repositioning (`Misty Step` requires LoS & walkable floor).
4. **Quiet Grounded DM & Key Security:** Host LLM API keys live strictly in private static RAM (`AiProvider.cs`, default `'gemini-3.5-flash-lite'`, `maxOutputTokens: 1536`, non-`thought` part selection). Narrate ONLY Codex stunt submissions, Parley / Guard Challenges, and Room/Zone Discoveries in `<= 22` plain words (`GroundedFilter`: zero purple prose, zero fake injuries on `0` damage).
5. **1 Active Room Search Per Chamber:** Preserve `searchedRooms` (1 room-wide Perception search per room, phantom-prop rejection with `0` dice rolled, and strict doorway threshold reach `<= 0.75u` unless `Via.Magic` / `Via.Ranged`).

---

## PHASE 15A — POST-PORT AUDIT FIXES, DIVINITY COOLDOWNS, 20% TRAUMA CAP & `STR` JUMP

### 1. Post-Port Audit Sweep
1. Fix the clipped `ascension_circle` framing in the Hero Tome Talents & Ascension preview card and fix any HUD label overlap/typos at `1280×760` and `1920×1080`.
2. Fix `Shift+Click` tactical plan queuing when shift-clicking an enemy to attack or an NPC to parley.
3. Clear stale `aiSteps` carry-over across turn/combat boundaries, and fix `HeroBot` AoE friendly-fire scoring (`NaN` guard) so AI companions evaluate *Shatter* and *Grease* properly.
4. Keep the Host's private static RAM LLM API key intact when leaving a Co-op session back to Solo/Tavern (only wipe the key when the user clicks `Clear Key` in the AI DM modal or quits the application).

### 2. Divinity-Style Turn Cooldowns (Replacing Spell Slots)
1. Remove `slots_1`, `slots_2`, `slots_3` and rest-gated ability charge pools from `Aetherfall.Engine`, all 4 class kits (`Fighter`, `Rogue`, `Cleric`, `Wizard`), `HeroBot`, `TacticalAi`, Party Cards, Action Bar, Hero Tome, and `TooltipCard`.
2. Assign balanced per-ability turn cooldowns (`cooldownTurns: 0..5`, e.g., cantrips/basic attacks `0`, bread-and-butter tactical skills/maneuvers `2`, signature spells/heals `3`, heavy swing AoEs/surges like *Fireball*, *Spirit Guardians*, *Action Surge* `4–5`).
3. Cooldowns tick down by `1` at the **start of that creature's active combat turn** and reset to `0` when combat ends (`mode == FreeRoam`). Out of combat, utility/healing casts enforce a short real-time/world-beat cooldown so abilities aren't double-fired on the same frame.
4. Render crisp dark-overlay + turn-count badges (`2T`) on cooling Action Bar slots and list `"Cooldown: X Turns"` in the two-tone `TooltipCard` header.

### 3. 20% Trauma Wound Cap (Cooldown Healer Balance)
1. Add `trauma` (`int`, `0 .. maxHp - 1`) to creature state: whenever a party hero loses `dmg` actual HP (after temp HP / Ward absorption), accrue **`trauma = Clamp(trauma + FloorOrRound20Pct(dmg), 0, maxHp - 1)`** deterministically (use `Math.Max(1, (dmg * 20 + 50) / 100)` when `dmg >= 3`, or exact `20%` rounded half-up, documented in tests so tiny chip hits feel fair and big hits leave meaningful wounds).
2. **Healing Ceiling:** Cooldown healing spells, class skills, and passive regeneration cannot raise `hp` above **`maxHp - trauma`**.
3. **Clearing Trauma:**
   - Drinking a **Healing Draught** removes Trauma first (reducing `trauma` by the potion's heal roll/amount—or clearing `50%` of current Trauma, whichever is higher) and then heals HP into the newly freed ceiling!
   - Completing a **Short Rest** or **Long Rest** clears `100%` of `trauma` (`trauma = 0`).
4. Render `trauma` on Party Cards and in the Hero Tome using the dark-iron grey `fill_trauma` 9-slice bar anchored from the right edge of the HP track (`HP: 26 / 32 (6 Trauma)` in tooltip).

### 4. Universal `STR`-Scaled `Jump` Action (`J`) & Zero-Flight Enforcement
1. Add universal **`Jump`** (`id: "jump"`, hotkey `J`, icon `'jump'`, Bonus Action deck):
   - **Cost:** `1 Bonus Action + 2.0u (10 ft)` movement in tactical combat; free in `FreeRoam` (`moveLeft` check enforces `>= 2.0u` in combat).
   - **Max Range Formula:** `1.5 + 0.25 * Math.Max(0, STR - 8)` units (`7.5 ft` at `STR 8`, `10 ft` at `STR 10`, `17.5 ft` at `STR 16`, `22.5 ft` at `STR 20`).
   - **Trajectory & Hazard Bypass:** Blocked by walls, closed doors, pillars, and tall `blocks_los` obstacles; landing spot must be walkable floor clear of `CREATURE_RADIUS = 0.31`. Leaps cleanly **over** `chasm` tiles, armed floor traps, elemental surfaces (`fire`, `grease`, `water`, `ice`, `electrified`), and low props without triggering intermediate tile hazards or intermediate OAs (leaving an enemy's `1.45u` melee reach at launch still provokes OA normally unless `Disengaged`).
   - **3D Presentation:** Draw a golden parabolic 3D arc preview + landing ring + distance pill while aiming `Jump`, and animate the miniature along that smooth parabolic arc with takeoff/landing SFX.
2. Add an EditMode invariant test scanning all player abilities, talents, and items to guarantee **zero player flight**.
3. **Phase 15A Gate:** Pass all EditMode + PlayMode suites (including a updated `300`-fight `HeroBot` vs. `TacticalAi` balance run under Cooldowns + 20% Trauma + Jump!) and **STOP for approval**.

---

## PHASE 15B — CUSTOM 1–4 HERO PARTY BUILDER & DYNAMIC ENCOUNTER SCALING

1. **Slot-Based Party Architecture (`hero_1` .. `hero_4`):**
   - Decouple hero entity IDs from hardcoded class names everywhere (`Engine`, `Data`, `View`, `UI`, `Net`, `AI`, `SoloSaveManager`).
   - A party consists of **`1` to `4` heroes** (`hero_1` .. `hero_N`), each with `{ id, name, classId: Fighter | Rogue | Cleric | Wizard, tintIndex, ... }`.
   - Duplicate classes (e.g., `4 Wizards`, `2 Fighters + 2 Rogues`, or `1 Lone Rogue` with **zero forced hireling**) work seamlessly with distinct cloak/trim/ring color tints (`MaterialPropertyBlock`), unique portrait tint badges, and independent cooldowns/equipment.
2. **Party Roster Builder UI (Tavern / New Contract / Co-op Lobby):**
   - Build an obsidian-and-bronze **Party Roster Modal / Drawer** accessible on New Campaign, at the Boar & Bone Roster Ledger (between runs), and in the Co-op Lobby:
     - Add/remove slots from **1 to 4 Heroes**.
     - Per slot: editable hero name, Class selector (`Fighter`, `Rogue`, `Cleric`, `Wizard`), color-trim swatch, live 3D miniature preview, and Co-op seat claim (`Player`, `Shared`, `Host`).
3. **1–4 Hero Encounter Budget & Save Migration:**
   - Update `EncounterBudget` so enemy counts/HP/pack composition scale smoothly across **`1`, `2`, `3`, and `4`** party heroes (verify solo 1-hero and 2-hero win rates in `HeroBot` fuzz tests!).
   - Migrate legacy `fighter/rogue/cleric/wizard` save files cleanly in `SoloSaveManager`.
4. **Phase 15B Gate:** Verify 1-hero solo, 4-duplicate-class, and 4-player Co-op seat flows in EditMode + PlayMode tests, capture Roster UI screenshot, and **STOP for approval**.

---

## PHASE 15C — RUN-LOCKED PROCEDURAL BRANCHING DUNGEON & ACT II BOSS WAYGATE

1. **Procedural Branching Dungeon Graph (`7–10` Rooms):**
   - Upgrade `FloorBuilder` from a linear 7-room chain into a seeded **branching dungeon graph (`7–10` rooms)**:
     - From `T01`, generate a randomized `3–4` room main spine + `1–3` branching offshoots (`N/S/E/W` sockets + procedural `2–3` tile stone connector corridors with torches) leading into `T13 Warden's Antechamber -> T14 Ashcrown Sanctum`.
     - Gate `1–2` optional relic/shrine branches or tactical shortcuts behind `'locked'` doors, `'secret'` walls, or **chasm gaps traversable with `Jump`**.
     - Guarantee `0` room overlaps and full connectivity across seeds `1..200`, room combat isolation behind closed doors, `AssignMapPatrols` sentry routes, and Level-Up Milestones at ~40% and ~80% main-path progress (max Level 5 in Act I).
2. **Run-Locked Dungeon Persistence (`lockedFloor`):**
   - Once a run begins, lock its `dungeonSeed` and live dungeon `EngineState` (`lockedFloor`) for that entire run.
   - Returning to town / **Boar & Bone Tavern** mid-run snapshots `lockedFloor` (slain enemies stay dead, looted chests stay empty, opened/smashed doors stay open, `searchedRooms` stay marked) while syncing party gear, stash, flasks, talents, and rested HP/Trauma; re-entering resumes the exact locked dungeon at `T01` (with an explicit confirmation prompt in Quest Board only if the player chooses `Abandon Run & Roll New Seed`).
3. **Act I $\rightarrow$ Act II Boss Waygate (`prop_waygate_act2`):**
   - Place `prop_waygate_act2` behind Vaelen Ashcrown's dais in `T14` (`Chains_Sealed` while Vaelen lives).
   - Defeating Vaelen unseals `Portal_Unsealed` (HDR emerald/gold bloom + fanfare) in `FreeRoam` so players can loot Vaelen and Sanctum chests before clicking the **Unsealed Waygate** to complete Act I and save carryover for Act II.
4. **Phase 15C Gate:** Pass 200-seed topology tests + round-trip Tavern $\leftrightarrow$ Locked Dungeon persistence & Waygate PlayMode tests, and **STOP for approval**.

---

## PHASE 16A — FULL `STORY - WILDLANDS` ASSET PIPELINE, OVERLAND BESTIARY & OUTDOOR URP PROFILE

1. **Full Wildlands & Overland Bestiary Import (`BlenderForge` + `AetherfallAssetBuilder`):**
   - Expand `remaster_packs.py` and `PrefabCatalog` to process the curated `STORY - Wildlands` kit (modular terrain/grass/dirt roads, cliffs, wooden bridges, creek banks, palisade walls/gates/towers, camp tents, banners, supply wagons, campfires, trees, bushes, boulders, and timber/stone village & town buildings) plus Polysplit overland creatures & NPCs (`Goblins`, `Orcs`, `Trolls`, `Ogres`, `Bandits/Deserters`, `Townsfolk`, `Merchants`, `Town Guards`) with unified URP `_MaskMap` textures, `LOD0/LOD1`, and validated `PolysplitHumanoidAvatar` retargeting.
2. **Outdoor URP Lighting, Tree/Boulder Sight Occluders & Multi-Zone Travel:**
   - Add `wildlands` daylight & golden-dusk URP `Volume` / directional sun-shadow profiles + outdoor wind/forest/town ambience beds.
   - Register tree trunks, boulders, wagons, and palisade posts as cylindrical/box sight blockers in `los.cs` so red (bright) and orange (dim/foliage-concealed) enemy vision cones cast crisp real-time shadow wedges outdoors!
   - Build a clean multi-zone `WorldCampaignState` manager supporting seamless party transitions across `Overworld <-> Small Town <-> Large Town (Boar & Bone) <-> Run-Locked Boss Dungeon`, persisted in `af_save_v1.json` and synced across Co-op `HostSession`.
3. **Phase 16A Gate:** Render & inspect `Builds/Screenshots/unity_wildlands_looktest.png`, pass asset/avatar/LoS/zone-transition tests, and **STOP for approval**.

---

## PHASE 16B — ACT I OUTDOOR START & REGIONAL OVERWORLD MAP

*(Before finalizing named quest copy in 16B, if I haven't confirmed my chosen Act I story title/town names yet, ask me briefly or keep names in a single `Act1StoryConfig.cs` table so story flavor swaps cleanly.)*

Build the complete Act I regional progression loop driving the party from the outside road to the Act II Dungeon Waygate:
1. **Act I Outdoor Road Start & 1 Small Town:**
   - New campaigns launch **outdoors** on the frontier road approaching the **Small Town** (opening encounter/hook on the road, friendly Small Town NPCs, basic provisioner/healer, and leads pointing across the valley to the Large Town).
2. **5 Fixed Enemy Camps:**
   - Author **5 distinct tactical outdoor enemy camps** across key landmarks of the overworld map (e.g., fortified bridge toll-camp, goblin scrap-palisade, forest watchtower camp, rocky quarry/mine warband camp, and ash-cult boundary-stone camp).
   - Each camp features `AssignMapPatrols` sentry loops, tree/palisade-blocked red/orange sight cones, a `"Halt!"` parleyable commander (with garrison stand-down truce if talked down), loot chests, and camp-specific rewards/seals/intel that aid entry into the Large Town or weaken wards/unlock routes in the Boss Dungeon.
3. **10 Seeded Wandering Enemy Groups:**
   - Per run seed, spawn **10 wandering enemy groups** distributed across small regional patrol zones (`tetherRadius` roam loops along roads, crossroads, woods, and stream crossings).
   - Groups patrol smoothly in real time during `FreeRoam` within proximity range so players can spot their cones, sneak past through tree cover, ambush them, or parley with wary scouts.
4. **1 Large Town + Boss Dungeon Entrance:**
   - Build the **Large Town** hub district housing merchants, town guards/faction NPCs, the **Boar & Bone Tavern** interior/district, and the entrance down into the **Phase 15C Run-Locked Procedural Boss Dungeon** (leading to Vaelen and the **Act II Waygate**).
5. **Phase 16B Gate:** Pass end-to-end PlayMode campaign flow tests (`Outdoor Start -> Small Town -> Camp & Wandering Patrol -> Large Town -> Locked Procedural Dungeon -> Boss Waygate`), capture overworld & camp screenshots, and **STOP for approval**.

---

## PHASE 17 — PRODUCTION CO-OP NETWORKING TRANSPORT (`ITableTransport`)

1. **Brief Transport Choice Check:**
   - Before coding Phase 17, confirm with me whether we are locking in **(A) Direct P2P / Hole-Punched / Relay Join Codes** or **(B) Lightweight Dedicated Hosted Relay Server** (self-hosted on my server infrastructure) behind `ITableTransport`.
2. **Implementation & Chaos Verification:**
   - Implement the chosen production `ITableTransport` adapter, wire 4-letter/short room codes, lobby roster sync (supporting 1–4 custom heroes from Phase 15B and multi-zone transitions from Phase 16), reconnect state-hash recovery, and seamless longest-peer **Host Failover**.
   - Pass the 4-peer latency/jitter/packet-drop/failover chaos test and verify two standalone `Aetherfall.exe` instances connecting end-to-end. **STOP for approval**.

---

## PHASE 18 (FINAL PHASE) — PLAYER CHARACTER & MODULAR 3D GEAR OVERHAUL (CONSULTATION FIRST!)

We want to replace the temporary Polysplit hero meshes with **4 bespoke human player models** (**2 Male: `Muscular` & `Slender`** and **2 Female: `Muscular` & `Slender`**) built from base bodies with **modular swappable 3D clothing and armor** across gear tiers.

### Step 18A — MANDATORY ENGINE-GROUNDED ARCHITECTURE PROPOSAL (DO NOT BUILD MESHES YET!)
When I reply `next` after Phase 17, **STOP and inspect the finished Phase 17 game state first**:
1. Audit our live `HeroHumanoid.controller` (including `Jump`, casting, dual-wield, bow, and sneak clips), `PrefabCatalog`, `PaperdollStage`, all equipment items across our 10 gear slots, SRP Batcher / skinned-mesh draw-call performance on the Phase 16B Overworld map, and our installed Blender 5.x + external 3D generation tooling (such as Meshy).
2. Present me with your **best, candid technical recommendation** for implementing the 4 body builds (`Male/Female × Muscular/Slender`) + swappable 3D clothing/armor in *this exact version* of *Aetherfall*:
   - Compare modular body-chunk seam-slicing (`Head/Hair`, `Torso+Legs`, `Hands`, `Feet` + Blender Surface-Deform/Cage auto-refitting across the 4 builds) against blendshape/morph-target bodies or socketed overlays, noting exact trade-offs in clipping prevention, animation deformation, art-production speed, and runtime GPU cost.
   - Recommend the exact base-body spec, seam locations, texture/MaskMap layout, and workflow for generating the base bodies and outfits, and **WAIT for my decision and assets before starting Step 18B**.

### Step 18B — MODULAR HERO PIPELINE & IN-GAME INTEGRATION (AFTER 18A APPROVAL)
1. Build the agreed Blender 5.x rigging, weight-transfer, 4-body auto-refit, and URP `_MaskMap` baking scripts under `Tools/BlenderForge/`.
2. Add **`Gender` (`Male` / `Female`) × `Build` (`Muscular` / `Slender`)** (plus modular hair/head styling) into the Phase 15B **Party Roster Builder** and `SoloSaveManager` / Co-op Lobby sync.
3. Implement `ModularHeroAssembler.cs` so equipping `Helm`, `Cloak`, `Armor`, `Gloves`, `Boots`, `Main Hand`, and `Off Hand` dynamically updates the 3D hero on the tabletop board, dynamic headshot portraits, and the Hero Tome's live 3D Paperdoll pedestal with zero skin-through-cloth clipping.
4. Run the full EditMode + PlayMode regression gate and compile a clean standalone Windows release (`Builds/Windows/Aetherfall.exe`) ready for Nwah Launcher!