# Blacktop Syndicate — 세션 핸드오프 및 현재 진행 현황

**기준 시점:** 2026-12-13 · **활성 브랜치:** `phase2/integration` (`main`은 `bb97fd0` Phase 1 기준선 유지)  
**정본 문서 (필독):**
- 사람용 기획서 (v1.4): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- AI 에이전트 설계 계약서 (v1.4): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- Phase 2 완성 태스크 로드맵: [`docs/task_phase2.md`](./task_phase2.md)
- 이식 가능 오픈소스·연구 레퍼런스: [`docs/RESEARCH_OSS_AND_PAPERS.md`](./RESEARCH_OSS_AND_PAPERS.md)
- 로컬 Unity CLI 및 실행 가이드: [`README.md`](../README.md)

---

## 1. 완료된 작업 요약

### 1.1 MVP Phase 1 완료 (`main` @ `bb97fd0`)
- 순수 C#(`.NET Standard 2.1`, `"noEngineReferences": true`) 6-DOF 차량 물리, `DriverInputConditioner`, `ArcadeCarPhysicsPort`(MIT 포팅), 2-프로파일(`COMPETITIVE` vs `STREET_ACTION`), 4개 그룹 관측 텔레메트리(`PlayerObservableTelemetryBundle`) + 3축 세팅 인과성 검증.
- Unity 6 프로시저럴 오디오(`VehicleProceduralAudioController`), 풀링 스키드마크·연기(`VehicleTrackVisualEffects`), 계기판·`F2` 세팅·`F9` 내보내기(`TelemetryDebugHudAndExporter`), 원형 점프 서킷(`PrototypeTrackBootstrap`) & 오토파일럿(`F3`).

### 1.2 MVP Phase 2 완료 (`phase2/integration`)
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

---

## 2. `PRODUCTION-ENGINE` 평가 요약 (`DEFERRED`)

- **현재 아키텍처 이식성 검증:** `core/` 전체(물리 6-DOF, V2V 월드, 가젯, AI, 경찰·보험·차고·레이스·하이스트 도메인, 영속화)가 `.NET Standard 2.1` + `"noEngineReferences": true`를 100% 유지하며 Unity 없이 `dotnet test`에서 **83/83** 독립 검증됨.
- **옵션 A — Unity 6 유지:** 현재 어댑터(`UnityWorldCollisionQueryAdapter`, `VehicleSimulationBridge`, `Phase2WorldEntitiesController`)와 URP 씬·오디오·HUD가 이미 동작하므로 콘텐츠/멀티플레이어(Netcode/Dedicated Server) 확장이 가장 빠름.
- **옵션 B — Unreal Engine 5 C++ 이식:** `core/`가 `UnityEngine`에 의존하지 않으므로 도메인/물리 수학을 UE5 C++(또는 `.NET` 서버 권한 코어 + UE5 클라이언트)로 이전하는 비용이 낮게 격리되어 있음.
- **권고:** MVP Phase 2 검증이 완료된 현 시점에서는 **멀티플레이어 프로토타이핑(`NETWORK`) 전까지 Unity 6 유지**가 가장 효율적이며, 최종 결정은 사용자 승인에 따름(`PRODUCTION-ENGINE` = `DEFERRED`).
