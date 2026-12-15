---
description: Blacktop Syndicate core design invariants, monorepo architecture boundaries, and domain rules derived from docs/AGENT_SPEC.md v1.4 and docs/GDD_human_ko.md v1.4. Applies to all agents (orchestrator and workers).
---

# Blacktop Syndicate — Core Invariants (All Agents)

**Source of Truth:** `docs/AGENT_SPEC.md` (v1.4), `docs/GDD_human_ko.md` (v1.4), `docs/HANDOFF.md`.

## 1. Decision Discipline (`AGREED` vs `DEFERRED`)

- Treat `AGREED` items as strict, non-negotiable constraints.
- Never silently promote `DIRECTION`, `PROPOSED`, illustrative examples, or `DEFERRED` items (`PRODUCTION-ENGINE`, `INS-FORMULA`, `INS-POLICY`, `RACE-RANK`, `PHYS-MODEL`, `POLICE-EDGE`, `ABUSE-DETECTION`, `NETWORK`, `WORLD-CONTENT`, `AI-BILLING`) to locked requirements without explicit user approval.
- Clearly mark Phase 1 prototype tuning numbers as non-final placeholder configs.
- If a user request conflicts with an `AGREED` invariant, surface the conflict and ask for an explicit decision before editing.

## 2. Architecture & Physics Guardrails (`ARCH-01`, `PHYS-01`)

- **Monorepo Layout:** `docs/` (specs), `core/` (pure C# `.NET Standard 2.1`, C# 9.0), `tests/` (headless `dotnet test`), `unity/` (Unity 6 presentation/input/audio/HUD/scene adapter).
- **Zero Unity References in `core/`:** `core/Runtime/Blacktop.Core.asmdef` MUST keep `"noEngineReferences": true`. Never import `UnityEngine`, `UnityEditor`, or `MonoBehaviour` in `core/`.
- **Build Artifact Isolation:** Never leave `core/bin/` or `core/obj/` on disk (`Directory.Build.props` isolates `.NET` outputs to `.dotnet-build/`).
- **Hybrid Ownership (`PRODUCTION-ENGINE` = `AGREED (Unity 6)`):** `unity/` (`UnityPhysxVehicleController`) owns live runtime vehicle rigid-body motion (`Rigidbody`), 4-wheel `Physics.RaycastNonAlloc` suspension/tire forces, 3D collisions (`OnCollisionEnter`), physical `SpringJoint` tethers, and `Rigidbody` detached debris. Pure C# `core/` (`"noEngineReferences": true`) owns all domain rules, `FactEventBus`, `VehicleSpec`/`VehicleSetup`/`PhysicsProfile`/`PowertrainAndBrakeSolver`/`VehicleDamageModel`, observable telemetry, and reference simulation for `dotnet test`.
- **Single Physics Core, 2 Profiles:** Use one physics core with injected `PhysicsProfile` (`COMPETITIVE` for isolated Official Races / Dedicated Test Tracks vs `STREET_ACTION` for Shared Open World, Illegal Races, Vehicle-Action Heists, Open-World PvP, and Police Pursuits). Never split into 3 profiles or branch on `ProfileId` strings / game modes (`if (session == heist)`) inside `core/Runtime/Physics/`.
- **Unidirectional Fact Events:** Physics emits immutable Fact Events (instantaneous impact + pre-impact kinematics/input summary + paired `SourceActorContext` / `TargetActorContext`) and NEVER judges fault/intent or mutates `InsuranceRiskState`, `StreetNotorietyState`, or `RaceCompetitionState`.

## 3. Domain Non-Conflations & Invariants

- `insurance_risk_score` != `street_notoriety` != `illegal_race_ranking`. Never couple race rankings with insurance risk or street notoriety.
- Never assume or implement MMR/Elo for `official_race_ranking` or `illegal_race_ranking` (`RACE-RANK` is `DEFERRED`).
- `RACE-01`: Official races use `COMPETITIVE` + technical scrutineering; never auto-heal or reset garage wear/damage on the grid.
- `POLICE-01` / `POLICE-02`: `street_notoriety` updates per driver only on official `PursuitAbandoned` (increase) or `PlayerArrested` (decrease); wrecking inside police capture range prioritizes `PlayerArrested` over hospital respawn; zero-remainder `-1/+1` police shift applies ONLY when `P >= 2N` (minimum 1 unit per active fugitive).
- `INS-01` / `INS-02`: Account-wide risk driven by deliberate PvP harm and aggravated illegal-race disruption (not civilian NPC traffic bumps); mechanical neglect exclusion applies ONLY when a structured `MechanicalWarningRecord(SubsystemId, FailureMode)` matches `MechanicalFailureFact(SubsystemId, FailureCause)` on that subsystem.
- `VEHICLE-01`: Bankrupt players (0 operable vehicles) get a free stock loaner car for lowest-tier PvE; `ReliefGrant` cars/stock parts have `0` resale/scrap value and cannot be stripped onto other vehicles.
- `AI-01`: `PlayerObservableTelemetryBundle` exports identical observable sensor/dyno/setup data to players and Paid AI (never internal solver magic constants). Free NPC Engineer and in-game-currency reports MUST be zero-LLM-cost deterministic Pure C#.
- `MVP-SCOPE`: Do not creep Phase 1 work into Phase 2+ systems (full destruction/repair domain services, active harpoon gameplay, police AI, insurance services, multiplayer) unless explicitly requested.
