# Blacktop Syndicate — AI Agent Design Contract

version: 1.5  
updated: 2026-12-16  
source_of_truth: `docs/GDD_human_ko.md` v1.5 and explicit subsequent user decisions  
status_vocabulary: AGREED | DIRECTION | DEFERRED | PROPOSED

## 0. Agent instructions

1. Treat `AGREED` as strict design and architectural constraints, not necessarily already-implemented features outside the active MVP phase.
2. Never promote `PROPOSED`, `DIRECTION`, illustrative examples, or `DEFERRED` items to locked `AGREED` requirements without an explicit user decision.
3. Never infer an MMR or Elo implementation from the phrase “race-result-based ranking.”
4. Do not equate `insurance_risk_score` with `street_notoriety`. They have completely independent causes, effects, and storage.
5. Never hardcode final telemetry sensor lists, sampling frequencies, automotive failure equations, insurance coefficients, `PhysicsProfile` final production multipliers, collision-intent thresholds, or multiplayer server caps without explicit user approval and validation. (Phase 1 MVP prototypes must clearly label placeholder tuning parameters as non-final prototype configs.)
6. When a request conflicts with an `AGREED` rule, surface the conflict and ask for a decision rather than silently altering the design.
7. Keep race rankings (`official_race_ranking`, `illegal_race_ranking`) independent from insurance risk and street notoriety.
8. **Strict Architecture Guardrail:** Never couple physics simulation with rendering/UI, never judge collision intent/fault inside the physics solver, never mutate domain states (`InsuranceRiskState`, `StreetNotorietyState`, `RaceCompetitionState`) inside physics/collision handlers, and never branch on game mode (`if (session == heist)`) inside the physics core (use injected `PhysicsProfile` and session capability flags).
9. **Engine Ownership & Hybrid Monorepo Guardrail (`PRODUCTION-ENGINE` = `AGREED (Unity 6)`):** `Unity 6` is the locked production engine. Live runtime vehicle rigid-body motion (`Rigidbody`), 4-wheel raycast suspension/tire forces, 3D V2V & barrier collisions (`OnCollisionEnter`), physical tether joints (`SpringJoint`), and `Rigidbody` detached parts are owned by Unity 6 PhysX (`unity/`). Pure C# `core/` (`.NET Standard 2.1`, `"noEngineReferences": true`, zero `UnityEngine`/`MonoBehaviour` imports) owns all domain rules (`Police`, `Insurance`, `Garage`, `Race`, `Heist`, `GameFlow`, `Diagnostics`, `Persistence`), unidirectional `FactEventBus` & `PreImpactKinematicsRecorder`, `PhysicsProfile` / `VehicleSpec` / `VehicleSetup` / `PowertrainAndBrakeSolver` / `VehicleDamageModel`, observable telemetry (`PlayerObservableTelemetryBundle`), and headless reference simulation for `dotnet test`.

---

## 1. Canonical terminology

| Korean UI term | Suggested code identifier | Definition | Status |
|---|---|---|---|
| 보험위험도 | `insurance_risk_score` | Account-wide insurance risk metric driven by deliberate PvP player harm, aggravated illegal-race disruption, and insurance history | AGREED concept; exact formula DEFERRED |
| 보험 위험등급 | `insurance_risk_tier` | Account-wide tier derived from `insurance_risk_score`; scales per-vehicle premium and deductible cap | AGREED |
| 불법 레이싱 악명 | `street_notoriety` | Individual notoriety driven strictly by police-pursuit outcomes (escape vs arrest) across open world, illegal races, and heists | AGREED |
| 불법 레이스 랭킹 | `illegal_race_ranking` | Competitive ordering based on illegal-race finish results | AGREED concept; algorithm DEFERRED |
| 공식 레이스 랭킹 | `official_race_ranking` | Official competitive results/ranking governed by technical scrutineering and safety rules | AGREED concept; algorithm DEFERRED |
| 안전 등급 | `safety_rating` | Official-race conduct/safety classification | AGREED concept; formula DEFERRED |
| 물리 프로파일 | `PhysicsProfile` | Spatial/session-injected physics parameter set (`COMPETITIVE` vs `STREET_ACTION`) for the single physics core | AGREED architecture (2 profiles); final numeric values DEFERRED |
| 관측 텔레메트리 번들 | `PlayerObservableTelemetryBundle` | Measurable sensor, dyno, and setup data exported identically to players and in-game AI (excludes private solver constants) | AGREED boundary; exact schema DEFERRED |
| 무상 구제 태그 | `ReliefGrant` | Non-liquidatable tag (`0` resale/scrap payout, stock parts non-transferable) on bankruptcy fallback vehicles | AGREED |

**Prohibited conflations:**
- `insurance_risk_score != street_notoriety`
- `insurance_risk_tier != insurance_risk_score`
- `illegal_race_ranking != street_notoriety`
- No `illegal_race_mmr` field as an agreed requirement. An MMR/Elo algorithm was NOT selected.
- `street_notoriety` never changes because of a race victory or placement.
- `PlayerObservableTelemetryBundle` != internal private physics-solver constants/equations.

---

## 2. Core invariants

### ARCH-01: Unity 6 PhysX hybrid runtime, pure C# domain core & unidirectional Fact Events (FUNDAMENTAL)
- **Monorepo & Tech Stack (`PRODUCTION-ENGINE` = `AGREED (Unity 6)`):** Repository layout is `docs/` (specs), `core/` (`.NET Standard 2.1` pure C# domain, powertrain, damage, telemetry & reference simulation library with `"noEngineReferences": true`), `tests/` (headless `dotnet test` suite), and `unity/` (Unity 6 PhysX vehicle physics, `Rigidbody`, `BoxCollider`, `SpringJoint` tethers, rendering, input, audio & HUD).
- **Hybrid Physics & Domain Ownership:**
  - `unity/` PhysX (`UnityPhysxVehicleController`) owns live runtime vehicle rigid-body motion (`Rigidbody`), 4-wheel `Physics.RaycastNonAlloc` suspension/tire forces, 3D V2V & barrier collisions (`OnCollisionEnter`), physical `SpringJoint` tether constraints, and `Rigidbody` detached flying parts.
  - `core/` owns `VehicleSpec`, `VehicleSetup`, `PhysicsProfile`, `PowertrainAndBrakeSolver`, `VehicleDamageModel`, observable telemetry (`PlayerObservableTelemetryBundle`), all domain services (`Police`, `Insurance`, `Garage`, `Race`, `Heist`, `GameFlow`, `Diagnostics`, `Persistence`), and a pure C# reference `VehicleSimulation` for deterministic headless `dotnet test` verification.
- **Unidirectional Fact Events & Per-Actor Context:** The physics/collision layer (`UnityPhysxVehicleController` / `VehicleSimulationWorld`) emits immutable **Fact Events** only and NEVER judges fault/intent or mutates domain states. Collision fact events carry instantaneous impact physics **plus pure pre-impact kinematic/input facts** (`PreImpactKinematicsSummary`) and **paired per-party context metadata** (`SourceActorContext`, `TargetActorContext`).
- **Domain Intent Evaluation:** Downstream `ICollisionIntentEvaluator` (exact thresholds/formula `DEFERRED`) interprets `VehicleCollision` fact payloads to classify accidental contact vs deliberate harm/disruption before notifying `InsuranceRiskState`.

### PHYS-01: single physics core & unified 2-profile (`COMPETITIVE` vs `STREET_ACTION`) architecture
- **Single Core Mandate:** Never split into two physics engines. One causal vehicle dynamics core preserves vehicle identity, weight distribution, torque curve, and gearing across every mode.
- **2-Profile Injection (No Asymmetric Shared-World Collisions):**
  1. `COMPETITIVE` (*F1 25*-oriented; applied ONLY to isolated **Official Races** and **Dedicated Test Tracks**): 100% active thermal/wear simulation, strict realistic tire/drivetrain grip limits, strict collision durability, minimal driving assists.
  2. `STREET_ACTION` (*GTA Online / Fast & Furious*-oriented; applied uniformly across **Shared Open World, Illegal Street Races, Vehicle-Action Heists, Open-World PvP, and Police Pursuits**): preserves causal tuning/powertrain identity while boosting lateral grip/stability recovery, relaxing everyday thermal/wear fatigue, and applying cinematic collision durability (resists one-hit disabling damage from action rubbing while still permitting full vehicle destruction under sustained attack). Unifying Open World, Illegal Races, and Heists onto `STREET_ACTION` eliminates bystander durability asymmetry and prevents physics-feel jolts when an illegal race transitions across the finish line into an open-world police pursuit.
- **Powertrain Boost vs Tactical Gadgets:**
  - **Powertrain Performance Boosts** (e.g., Nitrous/NOS) belong to causal drivetrain/thermal subsystems.
  - **Tactical Action Gadgets** (harpoon, winch, EMP, smoke, ramming bumper) use external-force/gadget slots and impose causal physical penalties (mass, center-of-gravity shift, aero drag) when mounted. Even in MVP Phase 1, the 6-DOF integrator MUST keep a lightweight external-force hook (`IExternalForceSource` / point-force accumulator) so Phase 2 tether gadgets require zero core integrator rewrite.
  - **Mode Gadget Matrix (`DIRECTION` — configurable via session capability flags, not 100% locked):** Official Race = no gadgets; Illegal Race = Nitrous allowed, tactical gadgets disabled/unmounted; Open World & Heist = tactical gadgets mounted (with mass penalty) and active.

### RACE-01: official racing & technical scrutineering
- Uses `COMPETITIVE` physics profile; external nonparticipant interference is blocked.
- Official race rankings are unaffected by `insurance_risk_score` or `street_notoriety`; `safety_rating` and conduct penalties apply.
- **Technical Scrutineering (No Auto-Heal/Auto-Reset):** Do NOT automatically reset or repair tire wear, temperatures, or mechanical damage at the starting grid. Players enter with the **actual physical condition and tuning setup maintained in their garage**, subject to pre-race **technical inspection (scrutineering)** verifying class limits (power/weight/part tier), banned gadget absence, and minimum safety roadworthiness.

### RACE-02: illegal racing
- Runs in shared open-world space under `STREET_ACTION` physics profile; ranking algorithm remains `DEFERRED` (no MMR/Elo assumed).
- No official `safety_rating`; platform abuse enforcement remains possible.
- Police may intervene mid-race or post-race; crossing the finish line locks race placement while open-world pursuit continues seamlessly under `STREET_ACTION`.
- Participant-vs-participant racing contact is distinguished from ordinary open-world PvP aggression.
- Deliberate disruption by a **nonparticipant** causes an **aggravated `insurance_risk_score` increase** (no retroactive race-result correction). Conversely, if a race participant **deliberately** attacks an uninvolved bystander player, `insurance_risk_score` increases for the attacker.

### HEIST-01: vehicle-action heists
- Vehicle-centric criminal missions (e.g., fuel tanker or armored truck hijacking) executed via driving skill and tactical vehicle gadgets without on-foot gunfights, running under `STREET_ACTION`.
- Police pursuit outcomes during/after heists update `street_notoriety` **individually per driver** under `POLICE-01`.
- Collisions/attacks against **heist target/escort NPCs** do NOT increase `insurance_risk_score`; deliberate attacks against uninvolved bystander players DO increase `insurance_risk_score`.
- Self-vehicle damage during heists is **partially covered** by insurance (`AGREED` 2026-12-16, user decision). The coverage ratio remains `DEFERRED` (prototype `0.5`, `InsuranceDomainService.DefaultHeistSelfDamageCoverageRatio`).

### POLICE-01: street notoriety & pursuit termination priority
- `street_notoriety` increases ONLY when police officially abandon pursuit of that driver (`PursuitAbandoned`); line-of-sight loss alone is insufficient.
- `street_notoriety` decreases upon arrest (`PlayerArrested`).
- `street_notoriety` has an upper cap and decays per in-game day; arrest fines/impound fees are raised (`AGREED` direction 2026-12-16, user decision). Cap, decay rate and fine amounts remain `DEFERRED` (prototype: cap `150`, `12`/day, fine `3,000 + 30 × notoriety`, impound `1,500`).
- Escape, arrest, and `street_notoriety` updates are evaluated **independently per individual driver** across open world, illegal races, and heists.
- **Pursuit Wreck/Disablement Priority:** If an actively pursued vehicle becomes inoperable or destroyed **within police capture/containment range**, **`PlayerArrested` takes priority** over hospital respawn (applying notoriety decrease, legal fine, and impound release fee in addition to separate vehicle repair costs) so players cannot suicide-crash to evade arrest. Exact capture radius/far-wreck thresholds remain `DEFERRED`.

### POLICE-02: per-encounter police allocation
- Scoped per **Active Pursuit Encounter/Incident group** (NOT a global map-wide pool across distant unrelated chases).
- Given `P` police units and `N` active pursued targets in the encounter:
  1. Start with `floor(P / N)` units per target.
  2. Distribute `P mod N` remainder (`1` unit each) in descending `street_notoriety`.
  3. **Zero-Remainder Exception (`Minimum 1 Unit Guaranteed`):** If `P mod N == 0`, notoriety differs among targets (`N >= 2`), and **`P >= 2N` (`floor(P / N) >= 2`)**, transfer `1` unit from the lowest-notoriety target to the highest-notoriety target so the highest-notoriety target receives `>= 1` more unit than the lowest-notoriety target without dropping any active target to `0` units.
- Grounded examples (`N = 3`, distinct notoriety): `P = 3` => `1:1:1` (stays `1:1:1` since `P < 2N`); `P = 6` => `3:2:1`; `P = 10` => `4:3:3`; `P = 12` => `5:4:3`.
- When an individual target escapes or is arrested, active targets become `N - 1` and units may reallocate. Ties, `P < N`, spatial encounter merge/split radii, and search timers are `DEFERRED`.

### INS-01: PvP-focused account risk scope and pricing
- `insurance_risk_score` and `insurance_risk_tier` are **ACCOUNT-WIDE**.
- Each owned vehicle has its own absolute premium and deductible cap derived from vehicle economics and account `insurance_risk_tier`.
- **Harm Target Scope:** `insurance_risk_score` increases on **deliberate harm against other players** (open-world PvP attacks, or race/heist participants deliberately attacking uninvolved bystander players) and **aggravated deliberate nonparticipant disruption of illegal races**. Collisions with civilian NPC traffic or police belong to repair/pursuit consequences and do NOT directly increase `insurance_risk_score` (though crashes may interrupt clean-driving recovery mileage). Civilian/police collisions **reset the clean-driving distance** and never raise the score (`AGREED` 2026-12-16, user decision: "defensive driving failure").
- Premiums are billed **per in-game day** (`AGREED` 2026-12-16, user decision), including non-payment handling and storage insurance; grace period, late fee, storage rate, in-game day length and low-mileage discount/refund brackets remain `DEFERRED` (prototype values in `InsuranceBillingService`).
- Deliberate PvP weights stay `+15` (PvP harm) / `+30` (aggravated race disruption); recovery is made faster and/or time decay is added so reformed aggressive players can leave `Extreme` (`AGREED` direction 2026-12-16). Exact recovery/decay values remain `DEFERRED`.
- Insurance score/tier never modifies any race ranking.

### INS-02: recovery and structured causal warning exclusion
- Clean driving reduces `insurance_risk_score`, scaled by vehicle price band (cheap-car recovery strategy is permitted). Recovery uses the **cumulative** clean-driving distance, so a reset really slows recovery (`AGREED` 2026-12-16). The price-band multiplier spread is **narrowed** from `1.6/1.0/0.75/0.5` (`AGREED` direction 2026-12-16; prototype `1.3/1.0/0.85/0.7`, values `DEFERRED`).
- Repeated rise/fall cycles of **insurance-specific** risk may slow future recovery; exact formula/coefficients `DEFERRED`. Never input `street_notoriety` into insurance recovery.
- **Structured Causal Engineering Warning Exclusion:** Conversational NPC/AI text never directly determines insurance coverage. Coverage exclusion for mechanical neglect applies ONLY when a structured **`MechanicalWarningRecord(SubsystemId, FailureMode)`** causally matches a **`MechanicalFailureFact(SubsystemId, FailureCause)`** on that subsystem—covering both **ignored pre-departure garage warnings** and **sustained high load (e.g., full throttle/Nitrous) after a critical in-drive subsystem warning**. Unrelated external collision damage on the same vehicle is evaluated independently.
- Legal arrest fines and impound release fees are separate from repair coverage.

### VEHICLE-01: damage, hospital/impound loop & bankruptcy safety net
- Players can damage/destroy one another's cars in the open world.
- Outside police capture arrest (`POLICE-01`), vehicle disablement/destruction sends the character through hospital respawn and the vehicle through tow/storage back to the personal garage (owner chooses repair vs salvage viable parts & scrap).
- **Bankruptcy Deadlock Prevention & `ReliefGrant` Anti-Exploit (`AGREED`):**
  - When a player has **zero operable vehicles**, lowest-tier PvE races provide a **free stock loaner car** so recovery is never deadlocked.
  - Clearing lowest-tier PvE races repeatedly awards a basic cheap relief car **only when the player has no operable owned vehicle**, flagged with **`ReliefGrant`** (`0` resale/scrap payout and stock parts non-transferable to other vehicles; only player-purchased aftermarket parts later installed on it may be recovered).

### AI-01: observable telemetry parity & deterministic NPC vs paid LLM boundary
- **Observable Parity:** Every player can export `PlayerObservableTelemetryBundle` (JSON/Markdown; exact schema `DEFERRED`) containing measurable sensor, dyno, and setup data—never internal private physics-solver constants/equations. In-game Paid AI receives the **exact same `PlayerObservableTelemetryBundle`** with zero hidden physics authority or exclusive stat bonuses.
- **Cost & Service Tiers:**
  - **Free:** Raw observable telemetry export, manual tuning, and **zero-LLM-cost deterministic Pure C# rule/heuristic NPC Engineer diagnostics** (with explicit uncertainty awareness).
  - **In-Game Currency:** Deterministic Pure C# standardized statistical/comparison reports (zero LLM API cost).
  - **Optional Paid Credits:** LLM-powered conversational deep analysis and convenience workflows (e.g., draft setup recommendations). Billing/token packs remain `DEFERRED`.

### MVP-SCOPE: phased validation roadmap
- **Phase 1 (`AGREED` — Ultralight Driving Feel & Telemetry Core):**
  1. `core/` Pure C# fixed-timestep 6-DOF vehicle dynamics (`IWorldCollisionQuery` + lightweight empty external-force hook on the rigid-body step) for **1 vehicle** with causal drivetrain/tire/basic tuning behavior.
  2. Live/session switching between the **2 `PhysicsProfile`s (`COMPETITIVE` vs `STREET_ACTION`)** to validate driving feel and vehicle identity continuity.
  3. Initial `PlayerObservableTelemetryBundle` export to JSON and Markdown + headless `tests/` (`dotnet test`) determinism verification.
  4. `unity/` Unity 6 single-player test track adapter & profile/telemetry debug HUD.
- **Phase 2+ (Sequenced Post-Phase-1):** Unidirectional Fact Event destruction/repair/loaner domain loop, active harpoon/winch external-tether mechanics, rule-based NPC diagnostics, police pursuit & `POLICE-02` allocation AI, heist missions, insurance services, multiplayer networking, and post-MVP `PRODUCTION-ENGINE` decision.

---

## 3. Conceptual architecture & domain boundaries (NOT a finalized DB migration)

```text
Repository Monorepo:
  ├── docs/   (GDD_human_ko.md v1.4, AGENT_SPEC.md v1.4)
  ├── core/   (Pure C# .NET Standard 2.1 + Blacktop.Core.asmdef [noEngineReferences: true])
  ├── tests/  (Headless .NET unit tests via `dotnet test` + analytic IWorldCollisionQuery)
  └── unity/  (Unity 6 Presentation, Input, Audio, Debug HUD & UnityWorldCollisionQueryAdapter)

Runtime Flow:
[Unity 6 Presentation Layer (`unity/`)]
   │  feeds normalized InputFrame & implements IWorldCollisionQuery (Raycast/Sweep)
   ▼
[Pure C# Simulation Core (`core/` — Fixed Timestep, Zero UnityEngine References)]
   ├── ActivePhysicsProfile (COMPETITIVE | STREET_ACTION) + SessionCapabilityFlags
   └── VehicleSimulationWorld (6-DOF RigidBody + Drivetrain/Tire/Thermal/Damage + IExternalForceSource[])
         │  emits unidirectional Fact Events (with PreImpactKinematics & Source/Target ActorContext)
         ▼
      EventBus ──> [Pure C# Domain Services (`core/` — Phase 2+)]
                     ├── ICollisionIntentEvaluator (formula DEFERRED) ──> InsuranceRiskState
                     ├── PursuitEncounterService (POLICE-01/02, P >= 2N zero-remainder rule) ──> StreetNotorietyState
                     ├── RaceScrutineeringAndResultService (RACE-01/02) ──> RaceCompetitionState
                     └── GarageRecoveryAndReliefService (VEHICLE-01 Loaner + ReliefGrant)
```

---

## 4. Event-to-system effect matrix

| Event (with Paired `SourceActorContext` / `TargetActorContext`) | `street_notoriety` (Per Driver) | `insurance_risk_score` (Account-Wide) | Race Result / Ranking |
|---|---|---|---|
| Official race entry (`COMPETITIVE`) | No change | No change | Scrutineering checks specs; **no auto-heal/reset** of garage condition |
| Illegal race victory (`STREET_ACTION`) | No direct change | No automatic change | Finish locks placement; pursuit may continue seamlessly |
| Police officially abandon pursuit of driver (Open/Race/Heist) | Increase (that driver only) | No direct change | No retroactive change |
| Police arrest (including wreck/disablement inside police capture range) | Decrease (that driver only) | No direct change (fine & impound fee apply) | No retroactive change |
| Deliberate attack on uninvolved player (Open World, or bystander during Race/Heist) | No direct change | Increase | No direct change |
| Deliberate illegal-race disruption by nonparticipant player | No direct change | **Aggravated increase** | No result correction |
| Illegal-race participant-vs-participant racing collision | No direct change | Distinguished from PvP aggression | Physical race consequences |
| Heist target/escort NPC collision or takedown | No direct change (pursuit separate) | No increase (self-damage partially covered, ratio `DEFERRED`) | No direct change |
| Civilian NPC traffic collision | No direct change (may trigger police) | No direct increase (resets clean-driving distance) | Physical consequences |
| Clean driving | No change | Eligible for price-band-scaled recovery | No change |
| Mechanical failure matching active `MechanicalWarningRecord(Subsystem, Mode)` | No change | **That subsystem excluded from coverage** (unrelated crash parts still evaluated separately) | Physical consequences |
| Low-tier PvE clears while operable owned vehicles == 0 | No change | No change | Free loaner car usable; awards `ReliefGrant` basic car (`0` scrap/resale) |

---

## 5. Deferred decision registry

- `PRODUCTION-ENGINE`: **AGREED (`Unity 6`)** — locked on `arch/unity-physx-hybrid` (v1.5) to leverage Unity PhysX `Rigidbody`, `OnCollisionEnter`, `SpringJoint`, and `Rigidbody` debris while retaining Pure C# `core/` domain/telemetry/rules.
- `INS-FORMULA`: Rise/fall cycle recovery penalty equation, exact time-decay and recovery values, final price-band multiplier values, tier thresholds. *(AGREED 2026-12-16: PvP weights `+15/+30` kept; faster recovery/time decay added; recovery uses cumulative clean distance; price-band spread narrowed; civilian collisions reset distance only.)*
- `INS-POLICY`: Low-mileage brackets, mode-by-mode coverage tables, heist self-damage coverage **ratio**, absolute premiums/deductibles, grace/late-fee/storage values, in-game day length. *(AGREED 2026-12-16: billing per in-game day; heist self-damage partially covered.)*
- `RACE-RANK`: Official and illegal race ranking algorithms (**MMR/Elo NOT agreed**), official `safety_rating` formula. *(AGREED 2026-12-16 for Phase 4: race results/lap times are listed only, no ranking.)*
- `PHYS-MODEL`: Final automotive dynamics equations, tire curves, exact `COMPETITIVE` vs `STREET_ACTION` production multipliers, finalized `PlayerObservableTelemetryBundle` schema & sampling rate.
- `POLICE-EDGE`: Equal-notoriety tie-breaking, `P < N` allocation, spatial encounter merge/split radius, police capture radius on wreck, search/cooldown timers, notoriety cap/decay values and fine amounts. *(AGREED 2026-12-16: notoriety cap + decay exist; arrest fines/impound fees raised.)*
- `ABUSE-DETECTION`: Pre-impact kinematic window duration, `ICollisionIntentEvaluator` formulas/thresholds, repeated/organized disruption detection.
- `NETWORK`: Validity-check thresholds, final production transport after the spike, paid hosting provider. *(AGREED 2026-12-16: **dedicated server authority**; **8 players per session**; **Unity Netcode 7.2** (GhostObject) for the transport spike; start on **free-tier hosting**; anti-cheat = server authority + server-side input/speed/teleport validity checks. See `docs/NETWORK_DECISION_MEMO.md`.)*
- `WORLD-CONTENT`: Release map scale, full heist mission scripts, final vehicle roster, tuning part catalog, reward amounts. *(AGREED 2026-12-16 for Phase 4: add **2 districts**, **1 business type**, **1 safehouse property type**.)*
- `AI-BILLING`: Paid AI credit/token pack sizing, API-token mapping, pricing.

---

## 6. Acceptance checks for future agent work

- If `core/` imports `UnityEngine`, `MonoBehaviour`, or lacks `"noEngineReferences": true` in its `.asmdef`, **reject**: violates `ARCH-01`.
- If `UnityPhysxVehicleController` or `VehicleSimulation` judges collision malice/intent directly or mutates domain state instead of emitting unidirectional Fact Events with pre-impact kinematics and paired `ActorContext`, **reject**: violates `ARCH-01`.
- If `POLICE-02` applies the zero-remainder `-1/+1` shift when `P < 2N` (e.g., turning `P=3, N=3` into `2:1:0` and leaving an active fugitive with `0` police units), **reject**: violates `POLICE-02` (`P >= 2N` required).
- If wrecking a car within police capture range during an active pursuit sends the player to hospital respawn without `PlayerArrested`, **reject**: violates `POLICE-01`.
- If civilian NPC traffic bumps directly spike `insurance_risk_score` like PvP player attacks, **reject**: violates `INS-01`.
- If an active engineering warning on one subsystem (e.g., cooling) automatically voids insurance coverage for unrelated external collision damage, **reject**: violates `INS-02`.
- If a bankrupt player with 0 operable cars cannot enter lowest-tier PvE via a free stock loaner car, or if `ReliefGrant` cars/parts can be sold/scrapped for cash or stripped onto other vehicles, **reject**: violates `VEHICLE-01`.
- If `PlayerObservableTelemetryBundle` leaks internal private solver magic constants, or if Free NPC Engineer / Game-Money Reports invoke paid LLM APIs, **reject**: violates `AI-01`.
- If MVP Phase 1 scope creeps into full destruction/repair domain services, active harpoon gameplay, police AI, or multiplayer before validating 1-car 6-DOF driving feel + 2-profile switching + telemetry export, **flag**: violates `MVP-SCOPE` Phase 1.
