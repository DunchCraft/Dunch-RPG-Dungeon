# Aetherfall: The Living Codex (Unity 6.7 LTS rewrite)

- Full specification: `UNITY_REWRITE_PLAN.md` (verbatim). Progress: `UNITY_REWRITE_STATUS.md`.
- Run **one numbered step per turn**. Re-read that step from `UNITY_REWRITE_PLAN.md` first, pass its gate, update the
  status file, append notes to `G:\My Drive\Dunch Website\aetherfall_planning_log.txt`, then stop for approval.

## Global Invariants
1. **Read-Only Reference & Asset Vaults:**
   - `G:\My Drive\Dunch Website\Aetherfall Source\` is our 411-test TypeScript reference implementation. Read it freely for 1:1 rule parity; do not break it.
   - `G:\My Drive\Dunch Website\Assets for Claude\` (including `Assets for Claude\UI\` with our 7 custom painted UI PNG sheets) is **100% READ-ONLY**. Never modify, move, or overwrite raw purchased Unity Asset Store files.
2. **Compile-Time Engine Purity:**
   - `Aetherfall.Engine.asmdef` MUST enforce `"noEngineReferences": true`. Zero `UnityEngine`, zero `MonoBehaviour`, zero `UnityEngine.Random`, zero `Time.deltaTime`, and zero unsorted `Dictionary` iteration. All coordinates use `Round2(v) = Math.Round(v * 100.0) / 100.0`.
3. **Credential & AI DM Security:**
   - Host LLM API keys (`Gemini` defaulting to `'gemini-3.5-flash-lite'` with `maxOutputTokens: 1536` and non-`thought` part selection, `OpenAI` `'gpt-4o-mini'`, `Anthropic` `'claude-sonnet-4-5'`, or `Offline`) live **strictly in private static RAM** in `AiProvider.cs`—never written to `PlayerPrefs`, disk, `Debug.Log`, or network messages.
   - Quiet DM rule: narrate **only** player Codex stunt submissions, Parley / Guard Challenges, and Room Discoveries in `<= 22` plain, grounded words (`GroundedFilter`: zero purple prose, zero invented injuries when `0` damage occurred).

## Toolchain
- Unity `6000.7.1f1`: `C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe`
- Blender 5.3: `C:\Program Files\Blender Foundation\Blender 5.3\blender.exe`
- Asset forge: `Tools/BlenderForge/` (see its `README.md`)
