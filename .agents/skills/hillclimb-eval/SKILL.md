---
name: hillclimb-eval
description: >-
  Runs an iterative hill-climbing evaluation loop for Blacktop Syndicate driving
  feel, physics tuning, telemetry, tests, and Unity 6 scene/HUD changes using
  scripts/run_eval.ps1, headless dotnet tests, and official Unity CLI
  (com.unity.pipeline). Use this skill when tuning parameters, polishing the
  test track/HUD, or executing multi-iteration improvements with strict keep/revert
  gates.
---

# Blacktop Syndicate — Hill-Climbing Eval Workflow

Use this workflow to iterate safely with measurable gates: **baseline → single focused change → automated eval → keep or revert**.

## Prerequisites

- Read `docs/AGENT_SPEC.md` and `docs/HANDOFF.md` for active invariants (`ARCH-01`, `PHYS-01`, `AI-01`, `MVP-SCOPE`).
- Ensure a clean restore point (`git status` clean or commit/stash baseline) before starting iterations.
- For Unity Editor checks, ensure Unity `6000.7.0f1` is open for `./unity` (`unity open ./unity --until-ready`) with `com.unity.pipeline` active. If only `core/` or `tests/` are being evaluated, `-SkipUnity` is allowed during intermediate steps, but run a full eval with Unity before finishing any Unity-impacting task.

## Step 1: Capture Baseline

Run the evaluation harness to record a baseline JSON report under `.dotnet-build/eval/`:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label baseline
```

- Headless-only baseline (when Unity Editor is intentionally closed):
  ```powershell
  powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label baseline -SkipUnity
  ```
- Optional Play Mode smoke + Game View screenshot:
  ```powershell
  powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label baseline -Recompile -PlayModeSmoke -CaptureGameView
  ```

Do not start hill-climbing on top of a broken baseline unless the explicit goal of iteration 1 is fixing that failure.

## Step 2: Formulate One Focused Hypothesis

Before editing, record:
- **Target:** What specific behavior or metric is being improved (e.g., `STREET_ACTION` yaw recovery stability, braking distance consistency, telemetry schema clarity, HUD readability).
- **Hypothesis:** Why one small, isolated change should improve the target without violating `AGENT_SPEC.md`.
- **Non-regression invariants:** Which existing tests, profiles (`COMPETITIVE` vs `STREET_ACTION`), and console checks must remain green.

Avoid bundling multiple unrelated changes into a single iteration.

## Step 3: Apply the Candidate Change

- Respect layer boundaries (`core/` pure C# `.NET Standard 2.1` with zero `UnityEngine` references; `unity/` presentation/adapter only; no `ProfileId` branching inside `core/Runtime/Physics/`).
- Keep Phase 1 tuning numbers clearly marked as non-final prototype configs (`AGENT_SPEC.md` §0.5).

## Step 4: Run Automated Evaluation

Run `scripts/run_eval.ps1` with a descriptive iteration label:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label iter-01 -Recompile
```

Add `-PlayModeSmoke` (and `-CaptureGameView` when visually inspecting HUD/track changes) if the change affects runtime Unity behavior:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label iter-01 -Recompile -PlayModeSmoke -CaptureGameView
```

Inspect the console summary and `.dotnet-build/eval/latest.json`.

### Hard Gates (ALL must pass to KEEP)

1. **Architecture & Cleanliness:** `noEngineReferences: true`, zero `UnityEngine`/`MonoBehaviour` in `core/Runtime/`, zero `ProfileId` branching in `core/Runtime/Physics/`, and no `core/bin` or `core/obj`.
2. **Headless `.NET` Build & Tests:** `dotnet build --configuration Release` succeeds with 0 warnings/errors and `dotnet test` passes 100% of tests (including determinism, dynamics, 2-profile comparison, and telemetry export).
3. **Unity CLI Console Gate (when Unity is enabled):** `editor status` is healthy (not `blocked_by_dialog`), `script recompile` completes without failure, and `console status` reports `consoleErrors == 0` and `compilationFailed == false`.

## Step 5: Keep or Revert Decision

- **KEEP** the candidate ONLY when:
  - All Hard Gates pass, AND
  - The target metric or verified behavior improved with zero regressions.
  - Record the iteration outcome (label, hypothesis, diff summary, report path, decision = `KEEP`).
- **REVERT** immediately when:
  - Any Hard Gate fails and cannot be fixed cleanly within the same focused hypothesis, OR
  - Target behavior regresses or shows no meaningful improvement.
  - Revert modified files (`git checkout -- <changed-files>`) before starting the next hypothesis so failed edits never accumulate.

## Step 6: Stop & Final Report

Stop iterating when the target goal is satisfied, the iteration budget is reached, or improvements plateau.

Before reporting completion:
1. Run one final `scripts/run_eval.ps1 -Label final` (with `-Recompile` if Unity scripts changed).
2. Confirm Play Mode is stopped (`editor.playmode stop`) and no temporary verification scripts remain in `unity/Assets/`.
3. Summarize baseline vs final report metrics, kept vs reverted iterations, modified files, and any side effects.
