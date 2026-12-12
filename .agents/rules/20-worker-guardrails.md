---
description: Guardrails for worker agents implementing scoped changes in core/, tests/, unity/, or scripts/ for Blacktop Syndicate.
---

# Worker Guardrails

## 1. Strict Scope & Honesty

- Edit ONLY the files/directories assigned in your task brief.
- Do not modify `docs/AGENT_SPEC.md` or `docs/GDD_human_ko.md` unless your brief explicitly tasks you with documentation updates.
- Never weaken, skip, or delete existing tests or architecture guardrails to make a build green.
- If you encounter a conflict with `docs/AGENT_SPEC.md`, an unrelated failure, or an ambiguous `DEFERRED` requirement, stop and report it to the orchestrator immediately.

## 2. Layer-Specific Rules

- **`core/` worker:**
  - Keep `.NET Standard 2.1` / C# 9.0 compatibility, zero external NuGet dependencies, and `"noEngineReferences": true` in `core/Runtime/Blacktop.Core.asmdef`.
  - Never reference `UnityEngine`, `UnityEditor`, or `MonoBehaviour`.
  - Never reference `ProfileId`, `CompetitiveId`, `StreetActionId`, or game-mode conditionals inside `core/Runtime/Physics/`.
  - Keep prototype tuning constants clearly marked as non-final placeholders.
- **`tests/` worker:**
  - Keep all tests headless and deterministic using `AnalyticWorldCollisionQuery` and xUnit; never introduce Unity runtime dependencies.
- **`unity/` worker:**
  - Keep `unity/` strictly as presentation, input, audio, HUD, and thin `IWorldCollisionQuery` / `VehicleSimulationBridge` adapters.
  - Never replace `core/` 6-DOF integration with `UnityEngine.Rigidbody` or `WheelCollider`.
  - Never commit or leave temporary verification scripts inside `unity/Assets/` (keep ad-hoc `unity command script run` / `script eval` scripts outside `Assets/` and delete them before finishing).

## 3. Mandatory Self-Verification Before Reporting Done

- After any `core/` or `tests/` edit:
  - Run `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -SkipUnity -Label worker-check` (or `dotnet test BlacktopSyndicate.sln --configuration Release`) and confirm 100% pass, 0 warnings/errors, and no `core/bin` or `core/obj` directories.
- After any `unity/` edit:
  - Always target `--project-path ./unity`.
  - Run `unity command --project-path ./unity script recompile`, poll `script recompile_status` until `completed` or `up_to_date`, and verify `console status` reports `consoleErrors == 0` and `compilationFailed == false`.
  - If you entered Play Mode for verification, stop Play Mode (`unity command --project-path ./unity editor.playmode stop`) before reporting done.

## 4. Unity CLI Error Handling

- **Exit code `2` (bad arguments):** Fix the CLI flags/syntax; never retry the identical command unchanged.
- **Exit code `6` (Editor failure / unreachable) or `blocked_by_dialog`:** Do not blindly loop or rewrite valid flags; check `unity command --project-path ./unity editor status` once, then escalate to the orchestrator/user with the exact error or dialog details.
