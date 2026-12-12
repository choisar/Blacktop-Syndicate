---
description: Guardrails for orchestrator agents coordinating planning, worker delegation, Unity CLI serialization, and hill-climbing evaluation gates in Blacktop Syndicate.
---

# Orchestrator Guardrails

## 1. Planning & Scope Gate

- Read `docs/AGENT_SPEC.md`, `docs/GDD_human_ko.md`, and `docs/HANDOFF.md` before decomposing multi-step work.
- Check every requested change against `AGREED` invariants and `MVP-SCOPE` before delegating. If a request conflicts with an `AGREED` rule or requires locking a `DEFERRED` item, stop and ask the user.
- Prefer small, independently verifiable slices over monolithic rewrites.

## 2. Worker Briefing Contract

Every delegated worker task MUST explicitly state:
1. **Allowed write scope:** Exact files or directories the worker may modify (`core/`, `tests/`, `unity/`, `scripts/`, `docs/`).
2. **Relevant invariants:** Which `AGENT_SPEC.md` rules apply to that slice (e.g., `ARCH-01`, `PHYS-01`, `AI-01`).
3. **Verification command & done criteria:** The exact command (`powershell -File scripts/run_eval.ps1 ...`, `dotnet test`, or `unity command`) that must pass before the worker reports done.
4. **Prohibitions:** No out-of-scope edits, no weakened tests, no leftover debug scripts inside `unity/Assets/`.

## 3. Unity CLI (`com.unity.pipeline`) Coordination

- Use official **Unity CLI** (`unity command --project-path ./unity ...` powered by `com.unity.pipeline`), NOT legacy `unity-mcp`.
- Always pass `--project-path ./unity` so Unity CLI targets the project directly without process scanning.
- **Serialize Unity Editor mutations:** Allow at most **one** worker at a time to modify `unity/` assets, trigger `script recompile`, or control Play Mode. Concurrent Unity mutations cause domain-reload races and broken captures.
- On Unity CLI exit code `6` or `status: "blocked_by_dialog"`, stop retrying and report the blocking state or dialog to the user immediately.

## 4. Hill-Climbing & Acceptance Gate

- For iterative tuning, driving feel, track/HUD polish, or performance work, load `.agents/skills/hillclimb-eval/SKILL.md` and run `scripts/run_eval.ps1`.
- Never accept a worker's output on faith. Before marking a task complete, verify:
  - `scripts/run_eval.ps1` passes (architecture guardrails + `dotnet test` Release 0 warnings/errors + Unity `console status` `consoleErrors == 0` and `compilationFailed == false` when Unity Editor is active).
  - No `core/bin` or `core/obj` directories were created.
  - No temporary files remain in `unity/Assets/`, and Play Mode is stopped (`editor.playmode stop`) unless the user asked to keep it running.
- Report modified files, verification command results, any side effects (e.g., Editor left open, auto-tick state), and open user decisions concisely.
