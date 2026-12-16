# Blacktop Syndicate — 세션 핸드오프 및 현재 진행 현황

**기준 시점:** 2026-12-16 · **활성 브랜치:** `main` (`505468c` — Unity 6 PhysX 하이브리드 v1.5 통합 완료)  
**정본 문서 (필독):**
- 사람용 기획서 (v1.5): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- AI 에이전트 설계 계약서 (v1.5): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- Phase 2 완료 기록: [`docs/task_phase2.md`](./task_phase2.md)
- Phase 3 로드맵: [`docs/task_phase3.md`](./task_phase3.md)
- Phase 4 로드맵 (초안): [`docs/task_phase4.md`](./task_phase4.md)
- Phase 5 로드맵 (초안): [`docs/task_phase5.md`](./task_phase5.md)
- 이식 가능 오픈소스·연구 레퍼런스: [`docs/RESEARCH_OSS_AND_PAPERS.md`](./RESEARCH_OSS_AND_PAPERS.md)
- 로컬 Unity CLI 및 실행 가이드: [`README.md`](../README.md)

---

## 1. 완료된 작업 요약

### 1.1 MVP Phase 1 완료 (`main` @ `bb97fd0`)
- 순수 C#(`.NET Standard 2.1`, `"noEngineReferences": true`) 6-DOF 차량 물리, `DriverInputConditioner`, `ArcadeCarPhysicsPort`(MIT 포팅), 2-프로파일(`COMPETITIVE` vs `STREET_ACTION`), 4개 그룹 관측 텔레메트리(`PlayerObservableTelemetryBundle`) + 3축 세팅 인과성 검증.
- Unity 6 프로시저럴 오디오(`VehicleProceduralAudioController`), 풀링 스키드마크·연기(`VehicleTrackVisualEffects`), 계기판·`F2` 세팅·`F9` 내보내기(`TelemetryDebugHudAndExporter`), 원형 점프 서킷(`PrototypeTrackBootstrap`) & 오토파일럿(`F3`).

### 1.2 MVP Phase 2A 완료 (`phase2/integration` @ `8464e10`)
1. **순수 C# 코어 모듈 (`core/`):**
   - `Events/`: `FactEvents.cs`, `PreImpactKinematicsRecorder.cs`, `FactEventBus` (`ARCH-01`)
   - `Gadgets/`: `MountedGadgetSpec.cs`, `GadgetLoadoutComposer.cs`, `HarpoonTetherForceSource.cs`, `WinchPullForceSource.cs`, `VehicleToVehicleTetherSource.cs`, `TacticalGadgetEffects.cs` (EMP/연막/강화 범퍼) (`PHYS-01`)
   - `Diagnostics/`: `NpcEngineerDiagnosticEngine.cs`, `StandardizedTelemetryReportBuilder.cs` (`AI-01`)
   - `Domain/Police/`: `PursuitEncounterService.cs` (`POLICE-01/02`, `P >= 2N`), `PursuitEncounterRuntime.cs` (제압 반경 체포 우선 & 이탈 수색 타이머)
   - `Domain/Insurance/`: `InsuranceDomainService.cs`, `PrototypeCollisionIntentEvaluator` (`INS-01/02`, 구조화 경고 면책)
   - `Domain/Garage/`: `GarageRecoveryAndReliefService.cs` (`VEHICLE-01`, 무료 대여차 & `ReliefGrant`)
   - `Domain/Race/`: `RaceScrutineeringAndResultService.cs` (`RACE-01/02`, 자동 수리 금지 검차 & 불법 레이스 결승 후 추격 지속)
   - `Domain/Heist/`: `HeistMissionRuntime.cs` (`HEIST-01`, 총격전 없는 호송 차량 저지·탈취)
   - `World/`: `VehicleSimulationWorld.cs` (멀티차량 V2V 충돌 해소 + 단방향 `VehicleCollisionFact` 자동 발행), `AiVehicleDriverController.cs`
   - `Persistence/`: `GaragePersistenceSerializer.cs` (무의존 JSON 직렬화/역직렬화 및 실차 마모·손상 복원)
   - `Physics/`: `RigidBody6Dof.cs`, `VehicleSimulation.cs` (`IsAirborne` 시 로컬 `-Up` 공력 다운포스 비활성화 및 V2V 임펄스 훅)
2. **헤드리스 회귀 테스트 (`tests/`):**
   - 총 **83/83 통과 (경고 0, 오류 0, 스킵 0)** (`RaceScrutineeringTests`, `MultiVehicleWorldAndHeistTests`, `VehicleToVehicleTetherTests`, `GaragePersistenceTests` 등 19개 신규 테스트 포함).
3. **Unity 6 (`6000.7.0f1`) 런타임 & HUD (`unity/`):**
   - `Phase2WorldEntitiesController.cs`: 실시간 AI 경찰차(최대 6대, 경광등 포함) & 하이스트 무장 호송 차량/호위 SUV 스폰 및 V2V 물리/추격/하이스트 루프 구동.
   - `VehicleGadgetController.cs`: 18개 앵커 파일런 + AI 차량 V2V 테더 우선 락온(`[G]`/`[H]`/`[X]`), `[V]` EMP 펄스 링, `[B]` 후방 연막(무 `ParticleSystem`).
   - `Phase2DomainSessionController.cs` & `Phase2HudOverlay.cs`: `[F4]` NPC 엔지니어, `[F5]` 경찰/하이스트·레이스/보험/차고·영속화/Fact Log, `[F6]` 가젯 패널 및 1280×720 HUD 레이아웃 정렬.
   - `VehicleProceduralAudioController.cs`: 작살 장력/스냅음, 윈치 모터음, 경찰 사이렌, 계통 경고음 프로시저럴 합성 추가.

### 1.3 MVP Phase 2B 완료 (`phase2/integration` — RVP 파괴 모델 & 플레이어블 게임 루프)
1. **`JustInvoke/Randomation-Vehicle-Physics` (MIT) 영감 부위별 파손 · 메시 변형 · 탈락 파츠 · 오디오:**
   - `core/Runtime/Physics/VehicleDamageModel.cs`: 6구역(`Front`, `Rear`, `Left`, `Right`, `Roof`, `Underbody`) 차체 손상 + 엔진/조향/냉각/4륜 개별 손상 + 9종 탈락 파츠(`FrontBumper`, `Hood`, `RearSpoiler`, `LeftDoor`, `RightDoor`, `WheelFL/FR/RL/RR`) 상태(`VehicleDamageSnapshot`)를 추적하고, `VehicleSimulation.cs` · `RigidBody6Dof.cs` · `PowertrainAndBrakeSolver.cs` · `SuspensionAndTireSolver.cs`와 연동해 구동력/조향 저하, 휠 상실 편측 그립 손실, `IsWrecked` 전손 판정 시 구동 정지 및 `VehicleDestroyedFact` 단방향 발행을 수행.
   - `unity/Assets/Scripts/Runtime/VehicleDamageVisualController.cs`: 프레젠테이션 전용 비주얼 컨트롤러. 충돌 지점/법선/임펄스 기반 방사형 버텍스 찌그러짐(Crumple Deformation), 분리 파츠·휠 낙하 데브리(시각 전용 `IgnoreRaycastLayer = 2`), `ParticleSystem` 없이 풀링 빌보드 쿼드(64 슬롯)로 후드 연기 및 전손 화염 연출, 개러지 수리/리셋 시 원본 메시·파츠 복구(플레이어 + AI 차량 공용).
   - `unity/Assets/Scripts/Runtime/VehicleProceduralAudioController.cs`: 엔진 손상 부조/스퍼터링(`EngineDamage`), 파츠 탈락·금속 찌그러짐 크런치 사운드(`PartDetachmentEventCounter`), 전손 시 연소 정지(`IsWrecked`) 합성 추가.
2. **소규모 플레이어블 게임 루프 (`GameSessionFlowController` + `GameModeSessionState`):**
   - `core/Runtime/Domain/GameFlow/GameModeSessionState.cs` (`PlayableGameMode`, `GameFlowPhase`, `RunOutcomeKind`, `GameRunResultSummary`, `CircuitLapTracker`, `GameModeSessionEvaluator`) & `unity/Assets/Scripts/Runtime/GameSessionFlowController.cs`: `GarageHub -> Countdown (3-2-1-GO!) -> ActiveRun -> ResultScreen` 4단계 상태 머신 구현(활성 주행 시 개발자 텔레메트리 `[F1]`/`[F4]~[F6]` 기본 접힘 분리).
   - **명확한 승패가 있는 3종 게임 모드 + 파산 대여차 PvE:**
     - **Armored Convoy Heist (`ArmoredConvoyHeist`):** 호송 트럭 정지/파괴 후 경찰 제압 반경 이탈 시 `MissionSuccess`, 시간 초과/전손/체포 시 실패.
     - **Official / Illegal 2-Lap Circuit Race (`OfficialCircuitRace` / `IllegalStreetRace`):** 8개 3D 체크포인트 게이트 기반 `CircuitLapTracker` 2랩 경쟁 vs AI 라이벌 3대 + 실시간 순위 표시(공식 레이스 실차 검차 필수, 불법 레이스 결승 후 추격 지속).
     - **Pursuit Escape (`PursuitEscape`):** AI 경찰 추격 포위를 피해 시야 이탈 + 수색 타이머 완주 시 `Escaped`, 제압 반경 내 전손/정지 시 `Busted`(체포·벌금·압류).
     - **파산 무료 대여차 PvE (`BankruptcyLoanerPve`):** 운행 가능 보유 차량 0대일 때 무료 스톡 대여차 1랩 완주 시 `ReliefGrant` 지급.
   - `Phase2HudOverlay.cs` 부위별 미니 데미지 다이어그램, `Phase2WorldEntitiesController.cs` 3D 체크포인트 게이트/목표 마커, `EnterResultScreen()` 시 `SaveGarageSnapshot()`(`garage_save.json`) 개러지 상태 자동 영속 반영.
3. **최종 검증 결과 (`phase2/integration`):**
   - **헤드리스 `.NET` Release (`/warnaserror`, 경고 0) + xUnit:** **`102/102` PASS (`0 failed`, `0 skipped`)** (`VehicleDamageModelTests.cs` 8 tests, `GameModeWinLoseFlowTests.cs` 7 tests 등 Phase 2B 신규 테스트 포함).
   - **Unity CLI (`com.unity.pipeline`) & `scripts/run_eval.ps1` (`phase2b-game-complete` / `phase2b-recheck`):** Stage 1 정적 가드레일 **PASS**, Stage 2 `.NET` **`102/102` PASS**, Stage 3 재컴파일 & Play Mode 스모크 **`compilationFailed=false`, `consoleErrors=0`**.
   - **남은 작업:** 사용자 최종 확인 후 `phase2/integration` → `main` (`bb97fd0`) 병합.

---

## 2. `PRODUCTION-ENGINE` 결정 (`AGREED: Unity 6` — v1.5 하이브리드 아키텍처)

- **엔진 확정:** `arch/unity-physx-hybrid` 브랜치에서 `PRODUCTION-ENGINE`을 **`Unity 6`**로 확정(`AGENT_SPEC.md` v1.5).
- **역할 분담 (`ARCH-01` v1.5):**
  - **Unity 6 PhysX (`unity/`):** `UnityPhysxVehicleController` (`Rigidbody` + `BoxCollider` + 4륜 `Physics.RaycastNonAlloc` 서스펜션 + `OnCollisionEnter`), `SpringJoint` 기반 V2V/앵커 작살·윈치 테더(`VehicleGadgetController`), `Rigidbody` + `BoxCollider` 탈락 파츠 물리(`VehicleDamageVisualController` + `VehicleDebrisMarker`).
  - **순수 C# 코어 (`core/`, `"noEngineReferences": true`):** 모든 도메인 규칙(`Police`, `Insurance`, `Garage`, `Race`, `Heist`, `GameFlow`, `Diagnostics`, `Persistence`), `FactEventBus`, `PowertrainAndBrakeSolver`, `VehicleDamageModel`, 관측 텔레메트리(`PlayerObservableTelemetryBundle`), 헤드리스 `dotnet test` (**102/102 통과**).
- **비교 방법:** `main` (`9f1af21`)은 순수 C# 6-DOF 기준선, `arch/unity-physx-hybrid`는 Unity PhysX 하이브리드 전환 브랜치로 분리되어 있어 Unity Play Mode에서 직접 주행·충돌·파츠 낙하·`SpringJoint` 체감을 비교할 수 있음.

---

## 3. Phase 3 core 무인 실행 (2026-12-15, 브랜치 `claude/project-thread-585f1t`, PR #3 — 미병합)

- **명세 / 로그:** [`RUN_SPEC.md`](./RUN_SPEC.md) · [`RUN_LOG.md`](./RUN_LOG.md)
- **헤드리스 `.NET` Release (`-warnaserror`) + xUnit:** **`159/159` PASS** (기준선 102 + 신규 57). Unity 스크립트는 수정하지 않음.
- **새 core 모듈:** `Domain/Garage/VehicleRosterCatalog.cs`(+`VehicleDealerService`), `Domain/Garage/AftermarketPartsShop.cs`, `Diagnostics/DiagnosticsTierService.cs`, `World/WorldZones.cs`, `World/CivilianTrafficScheduler.cs`, `Domain/Police/PoliceTactics.cs`, `Domain/Heist/MultiStageHeistRuntime.cs`, `Network/ServerAuthorityDomainHost.cs`.
- **기존 동작 변경 (리뷰 필요):** `PrototypeCollisionIntentEvaluator`가 가해자(source)가 NPC면 PvP로 분류하지 않음(INS-01). `VehicleSpec`에 구동방식 선택 인자(기본 RWD, 기존 경로 불변). `PlayerGarageState.PartInventory` + 세이브 키 `partInventory`(구 세이브 호환).
- **다음 PC 세션:** RUN_LOG의 `U-01`~`U-08` Unity 연동 → `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase3-core -Recompile -PlayModeSmoke -CaptureGameView`.

