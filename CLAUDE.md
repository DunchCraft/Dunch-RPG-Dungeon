# Aetherfall: The Living Codex (Unity 6.7 LTS)

- **Current work:** `POST_PORT_ROADMAP.md` (Phases 15A-18, verbatim). Progress: `POST_PORT_STATUS.md`.
- Run **one sub-phase per turn**. Re-read it from `POST_PORT_ROADMAP.md` first; it must compile with 0 errors and pass all
  EditMode and PlayMode tests; update `POST_PORT_STATUS.md`, append notes to
  `G:\My Drive\Dunch Website\aetherfall_planning_log.txt`, report files, test counts and screenshot paths, then stop and
  ask for `next`.
- Finished port (Steps 0-6): `UNITY_REWRITE_PLAN.md`, `UNITY_REWRITE_STATUS.md`.

## Global Invariants
1. **Read-Only Reference & Asset Vaults:**
   - `G:\My Drive\Dunch Website\Aetherfall Source\` is our 411-test TypeScript reference implementation. Read it freely for rule parity; do not break it.
   - `G:\My Drive\Dunch Website\Assets for Claude\` (including `Assets for Claude\UI\` with our 7 custom painted UI PNG sheets) is **100% READ-ONLY**. Never modify, move, or overwrite raw purchased Unity Asset Store files. Export processed `.fbx` / PBR `_MaskMap` outputs into `Assets/_Aetherfall/Art/`.
2. **Compile-Time Engine Purity:**
   - `Aetherfall.Engine.asmdef` MUST enforce `"noEngineReferences": true`. Zero `UnityEngine`, zero `MonoBehaviour`, zero `UnityEngine.Random`, zero `Time.deltaTime`, and zero unsorted `Dictionary` iteration. All coordinates use `Round2(v) = Math.Round(v * 100.0) / 100.0` (`1 unit = 5 ft = 2.0 m`), with 100% `Store.Replay` hash parity.
3. **Zero Player Flight:**
   - Player characters never gain `flying`, hover or flight from any class, spell, talent, scroll or item (an EditMode data audit enforces this). Gaps are crossed with `Jump` (`STR`-scaled) or repositioning (`Misty Step` needs line of sight and walkable floor).
4. **Credential & AI DM Security:**
   - Host LLM API keys (`Gemini` defaulting to `'gemini-3.5-flash-lite'` with `maxOutputTokens: 1536` and non-`thought` part selection, `OpenAI` `'gpt-4o-mini'`, `Anthropic` `'claude-sonnet-4-5'`, or `Offline`) live **strictly in private static RAM** in `AiProvider.cs`—never written to `PlayerPrefs`, disk, `Debug.Log`, or network messages.
   - Quiet DM rule: narrate **only** player Codex stunt submissions, Parley / Guard Challenges, and Room/Zone Discoveries in `<= 22` plain, grounded words (`GroundedFilter`: zero purple prose, zero invented injuries when `0` damage occurred).
5. **One Room Search Per Chamber:** keep `searchedRooms` (1 room-wide Perception search per room, phantom props rejected with no dice rolled, doorway threshold reach `<= 0.75u` unless `Via.Magic` / `Via.Ranged`).

## Toolchain
- Unity `6000.7.1f1`: `C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe`
- Blender 5.3: `C:\Program Files\Blender Foundation\Blender 5.3\blender.exe`
- Asset forge: `Tools/BlenderForge/` (see its `README.md`)
