# Blacktop Syndicate — MVP Phase 2 완성 태스크 로드맵 (`task_phase2.md`)

**기준 시점:** 2026-12-13 · **기준 브랜치:** `phase2/integration` · **`main` 기준점:** `bb97fd0`  
**정본 문서:**
- AI 에이전트 설계 계약서 (v1.4): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 사람용 기획서 (v1.4): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- 세션 핸드오프: [`docs/HANDOFF.md`](./HANDOFF.md)

**현재 검증 기준선 (`phase2/integration` — Phase 2A + Phase 2B 구현 완료):**
- Stage 1 정적 아키텍처 가드레일: **PASS** (`noEngineReferences: true`, `core/` 내 `UnityEngine` 참조 0건, `Physics/` 내 `ProfileId` 분기 0건)
- Stage 2 헤드리스 `.NET` Release 빌드 + xUnit: **PASS (`102/102 passed`, `0 failed`, `0 skipped`, warnings 0)**
- Stage 3 Unity CLI (`com.unity.pipeline`) 재컴파일 & Play Mode E2E 검증: **PASS (`compilationFailed=False`, `consoleErrors=0`, `playModeSmoke=true`)**

> **사용자 피드백 반영 요약 (Phase 2B 추가 배경):**  
> Phase 2A(`8464e10`)까지는 코어 도메인·가젯·AI 차량·디버그 패널 기반만 갖춰진 상태였으나, 실제 플레이어가 **시작 → 플레이 → 승리/패배 판정 → 결과 화면 → 보상/파손 정산 → 개러지/재도전**으로 완주하는 **작은 게임 루프**와 **`JustInvoke/Randomation-Vehicle-Physics` (MIT License)** 수준의 **차량 부위별 파손·메시 변형·파츠 탈락·전손 시스템**이 필요했다. 아래 **Track E(`T2-13`~`T2-14`)**와 **Track F(`T2-15`~`T2-18`)** 구현 및 검증이 완료되어 MVP Phase 2가 완성되었다.

---

## 1. 완료된 Phase 2 기반 작업 (`[x]`)

### 1.1 순수 C# 코어 모듈 통합 (`core/`, `tests/`)
- [x] **공유 불변 `Fact Event` 계약 (`phase2/events-base` @ `41f2bba`):** `core/Runtime/Events/FactEvents.cs` (`VehicleCollisionFact`, `VehicleDestroyedFact`, `VehicleRecoveredFact`, `MechanicalWarningRecord`, `MechanicalFailureFact`, `PursuitAbandonedFact`, `PlayerArrestedFact`, `IFactEventBus`, `FactEventBus`)
- [x] **전술 가젯·장력 슬롯 (`phase2/tether-gadgets` @ `b73e585`):** `core/Runtime/Gadgets/` (`MountedGadgetSpec`, `GadgetLoadoutComposer`, `HarpoonTetherForceSource`, `WinchPullForceSource`) + `tests/TetherGadgetsTests.cs` (+7 tests)
- [x] **무료 결정론 NPC 엔지니어 진단기 (`phase2/npc-engineer-diagnostics` @ `e3b8813`):** `core/Runtime/Diagnostics/` (`NpcEngineerDiagnosticEngine`, `StandardizedTelemetryReportBuilder`) + `tests/NpcEngineerDiagnosticsTests.cs` (+10 tests)
- [x] **직전 구간 운동학 버퍼 & 차고/구제차량 도메인 (`phase2/fact-events-and-garage` @ `d731439`):** `core/Runtime/Events/PreImpactKinematicsRecorder.cs`, `core/Runtime/Domain/Garage/GarageRecoveryAndReliefService.cs` (`ReliefGrant`, 무료 대여차 조건) + `tests/FactEventsAndGarageDomainTests.cs` (+6 tests)
- [x] **경찰 추격 배분 & 보험 도메인 (`phase2/police-pursuit-and-insurance` @ `3594fc2`):** `core/Runtime/Domain/Police/PursuitEncounterService.cs` (`POLICE-01/02`, `P >= 2N`), `core/Runtime/Domain/Insurance/InsuranceDomainService.cs` (`INS-01/02`, `ICollisionIntentEvaluator`, 구조화 경고 면책) + `tests/PoliceAndInsuranceDomainTests.cs` (+18 tests)

### 1.2 Unity 6 프로토타입 씬·HUD·3D 시각화 연동 (`unity/` @ `00517ff`)
- [x] `VehicleSimulationBridge.cs`: `OnSimulationStepped`, `OnProfileSwitched`, `OnSetupReset` 라이프사이클 훅 추가
- [x] `VehicleGadgetController.cs`: `GadgetLoadoutComposer` 연동 질량/CG 반영, `COMPETITIVE` 잠금 처리, `[G]` 작살/`[H]` 윈치/`[X]` 해제, 16세그먼트 장력 색상 변화 `LineRenderer` 현수선 케이블, 타깃 파일런 락온 마커
- [x] `Phase2DomainSessionController.cs`: `FactEventBus`, `PreImpactKinematicsRecorder`, 경찰·보험·차고 도메인 라이브 호스트 및 벽 충돌/과열 경고 자동 연동
- [x] `Phase2HudOverlay.cs` + `PrototypeTrackBootstrap.cs`: 18개 시안 앵커 파일런, 차량 장착 하드웨어 비주얼, 좌하단 Phase 2 Dock, 상단 추격/테더 스트립, `[F4]` 엔지니어 / `[F5]` 경찰·보험·차고 / `[F6]` 가젯 패널

---

## 2. Phase 2 완성을 위한 잔여 태스크 백로그 (`[ ]`)

> **원칙:** 모든 태스크는 `docs/AGENT_SPEC.md` v1.4의 `AGREED` 불변식을 준수해야 하며, `DEFERRED` 항목(`PRODUCTION-ENGINE`, `INS-FORMULA`, `INS-POLICY`, `RACE-RANK`, `PHYS-MODEL`, `POLICE-EDGE`, `ABUSE-DETECTION`, `NETWORK`, `WORLD-CONTENT`, `AI-BILLING`)의 프로토타입 상수는 반드시 `[Prototype / Non-Final — ... DEFERRED]` 주석으로 표기한다.

### Track A — `core/` 미구현 도메인 · 멀티차량 물리 · 영속화

#### [x] `T2-1`: 레이스 사전 검차 및 공식/불법 레이스 결과 서비스 (`RaceScrutineeringAndResultService`)
- **소유 영역:** `core/Runtime/Domain/Race/`
- **연관 규약 / DEFERRED:** `RACE-01`, `RACE-02`, `PHYS-01` / `RACE-RANK` (랭킹 알고리즘·`safety_rating` 공식은 `DEFERRED`, MMR/Elo 금지)
- **구현 항목:**
  - `RaceScrutineeringAndResultService`: 공식 레이스 출전 시 개러지 실차 상태(타이어 마모·온도·누적 손상)를 **절대 자동 수리/초기화하지 않고** 클래스 출력/중량/부품 등급 상한, 금지 전술 가젯 미장착 여부, 최소 주행 안전 기준만 검차(`ScrutineeringResult`)
  - 불법 레이스(`STREET_ACTION`): 결승선 통과 즉시 순위 확정(`IllegalRaceResult`), 이후 경찰 추격이 이어져도 결승 순위 사후 보정 금지, `insurance_risk_score`·`street_notoriety`와 랭킹 완전 분리
  - `[Prototype / Non-Final — RACE-RANK DEFERRED]` 태그가 명시된 프로토타입 순위/안전등급 기록 DTO
- **완료 조건(DoD):**
  - 마모·손상된 차량이 검차에서 거절되거나 실차 상태 그대로 그리드에 진입하고 자동 초기화되지 않음이 xUnit으로 검증됨

#### [x] `T2-2`: 순수 C# 멀티차량 시뮬레이션 월드(`VehicleSimulationWorld`) & V2V `VehicleCollisionFact` 자동 발행
- **소유 영역:** `core/Runtime/Physics/` (또는 `core/Runtime/World/` — `Physics/` 내 `ProfileId` 분기 금지 준수)
- **연관 규약 / DEFERRED:** `ARCH-01`, `PHYS-01` / `ABUSE-DETECTION`
- **구현 항목:**
  - 복수의 `VehicleSimulation` 인스턴스(플레이어 + AI 경찰/라이벌/하이스트 NPC)를 동일 고정 타임스텝(`120 Hz`)으로 스텝하는 `VehicleSimulationWorld` 구현
  - 차량 간(V2V) 바운딩/임펄스 충돌 해소 및 각 차량별 `PreImpactKinematicsRecorder` 자동 기록
  - 충돌 발생 시 고의성·과실 판단 없이 양측 `ActorContext`(`SourceActor`, `TargetActor`)와 `PreImpactKinematicsSummary`를 담은 불변 `VehicleCollisionFact`를 `IFactEventBus`로 단방향 발행
- **완료 조건(DoD):**
  - 2대 이상 차량 충돌 시 물리 코어가 도메인 상태를 직접 수정하지 않고 `FactEventBus`를 통해 `InsuranceDomainService`로 사실 이벤트가 전달됨

#### [x] `T2-3`: V2V 양방향 작용-반작용 테더 & EMP/연막/강화 범퍼 전술 가젯 확장
- **소유 영역:** `core/Runtime/Gadgets/`
- **연관 규약 / DEFERRED:** `PHYS-01`, `HEIST-01` / `PHYS-MODEL`, `WORLD-CONTENT`
- **구현 항목:**
  - `VehicleToVehicleTetherSource`: 고정 앵커뿐 아니라 타 차량(하이스트 목표/경찰차)에 작살·윈치를 걸었을 때 양쪽 차량에 반대 방향(`+F`, `-F`)의 작용-반작용 점힘을 인가
  - `PrototypeGadgetCatalog`에 정의된 `RammingBumper`(전면 충돌 내구도/충격 전달 보정), `EmpEmitter`(쿨다운·전력 소모 기반 일시 전자 제어 교란, 즉사 마법 정지 금지), `SmokeDispenser`(시야 차단 상태/지속시간) 프로토타입 상태 모델 추가
- **완료 조건(DoD):**
  - 질량 비율이 다른 두 차량 간 테더 연결 시 운동량 보존 방향의 힘 분배가 단위 테스트로 검증됨

#### [x] `T2-4`: 개러지·실차 컨디션·사전 경고 기록 영속화 DTO (`GaragePersistenceSnapshot`)
- **소유 영역:** `core/Runtime/Persistence/`
- **연관 규약 / DEFERRED:** `RACE-01`, `VEHICLE-01`, `INS-02`, `INS-01` / `INS-POLICY`
- **구현 항목:**
  - `PlayerGarageState`, 차량별 `WheelDynamicState` 마모/손상 상태, `StreetNotorietyState`, `InsuranceRiskState`, `MechanicalWarningRecord` 목록을 JSON/DTO로 직렬화·역직렬화하는 순수 C# 스냅샷 어댑터
  - 세션 재시작 후에도 `ReliefGrant` 태그, 압류 상태, 출고 전 개러지 경고 태그가 유실되지 않고 검차·보험 면책에 인과 반영되도록 연결
- **완료 조건(DoD):**
  - Round-trip 직렬화/역직렬화 후 `ReliefGrant`, 마모도, 사전 경고 태그가 100% 보존됨이 xUnit으로 검증됨

#### [x] `T2-5`: Phase 1 보류 주행 물리 폴리싱 (`HANDOFF.md` 2절 백로그)
- **소유 영역:** `core/Runtime/Physics/` (`ArcadeCarPhysicsPort.cs`, `VehicleSimulation.cs`)
- **연관 규약 / DEFERRED:** `PHYS-01` / `PHYS-MODEL`
- **구현 항목:**
  - `IsAirborne`(4륜 모두 비접지)일 때 차체 로컬 `-Up` 공력 다운포스 비활성화 및 공중 수평 복원 토크(`flightStabilizationGain`) 자연스러움 조정
  - 고속 주행 시 48분할 박스 트랙 이음매 미세 단차에 의한 차체 들림(Lift) 완화 및 서스펜션 리바운드 댐핑 보정
- **완료 조건(DoD):**
  - 기존 Phase 1 주행 벤치마크(7종) 및 `SetupCausalityReportTests` 회귀 없이 점프대 착지·고속 안정성이 개선됨

---

### Track B — 플레이어블 Phase 2 수직 슬라이스 (`core/` AI + `unity/` 씬/루프)

#### [x] `T2-6`: 실시간 AI 경찰 추격 · 제압 반경 · 수색 타이머 루프
- **소유 영역:** `core/Runtime/Domain/Police/` + `unity/Assets/Scripts/Runtime/` (신규 AI 경찰 스폰/스티어링 어댑터)
- **연관 규약 / DEFERRED:** `POLICE-01`, `POLICE-02` / `POLICE-EDGE` (동률/`P < N`, 합류 반경, 제압 반경, 수색 타이머 수치는 `DEFERRED`)
- **구현 항목:**
  - `PursuitEncounterService.AllocatePoliceUnits` 결과에 따라 씬 내 실제 AI 경찰차(3~6대)가 플레이어·라이벌 타깃에 분배되어 추격/차단 기동 수행
  - 활성 추격 중 **경찰 제압 반경 내에서 차량 전손·운행 불능 시** 자동으로 `PlayerArrestedFact` 우선 적용(압류 + 벌금 + 악명 감소)
  - 시야 이탈 후 수색 타이머 만료 시 공식 추격 종료(`PursuitAbandonedFact`) → `street_notoriety` 상승
- **완료 조건(DoD):**
  - Unity Play Mode에서 추격 중 반경 내 전손 → 체포/압류, 반경 외 이탈 → 도주 성공/악명 상승 양 경로가 버튼 모의가 아닌 실제 주행으로 동작

#### [x] `T2-7`: 차량 액션 하이스트 프로토타입 미션 (총격전 없는 유조차/현금수송차 탈취)
- **소유 영역:** `core/Runtime/Domain/Heist/` (또는 `Events/`) + `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `HEIST-01`, `PHYS-01`, `INS-01`, `POLICE-01` / `WORLD-CONTENT`
- **구현 항목:**
  - `STREET_ACTION` 위에서 이동 중인 목표 NPC(현금수송차/유조차) + 호위 NPC 차량을 주행 차단, 강화 범퍼, 작살/윈치(`T2-3`)로 저지·정차시키는 단일 프로토타입 하이스트 미션
  - 목표/호위 NPC 충돌 시 `insurance_risk_score` 증가 0, 하이스트 중 추격 결과만 개인 `street_notoriety`에 반영, 보상 크레딧 지급
- **완료 조건(DoD):**
  - 총격전 없이 주행+가젯만으로 하이스트 완료 가능하며, NPC 타격 후 `AccountRisk.InsuranceRiskScore == 0` 유지 확인

#### [x] `T2-8`: 공식 레이스(검차) ↔ 불법 레이스(결승 후 추격 지속) 세션 전환 UX
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`Phase2HudOverlay.cs`, `Phase2DomainSessionController.cs`)
- **연관 규약 / DEFERRED:** `RACE-01`, `RACE-02`, `PHYS-01` / `RACE-RANK`
- **구현 항목:**
  - `T2-1` 검차 서비스를 Unity 세션 시작 흐름에 연결: 공식 레이스 진입 시 금지 가젯 장착/안전 기준 미달이면 출전 차단 사유 표시, 통과 시 `COMPETITIVE`로 전환(실차 마모·손상 유지)
  - 불법 레이스(`STREET_ACTION`) 결승 통과 후 순위 확정 배너 표시와 동시에 활성 경찰 추격이 물리 이질감 없이 계속 이어지는 전환 루프 구현
- **완료 조건(DoD):**
  - 가젯 장착 상태에서 공식 레이스 검차 거절 확인 → 가젯 해제 후 출전 성공 → 불법 레이스 결승 후 추격 유지까지 콘솔 에러 0으로 동작

#### [x] `T2-9`: 파산 → 무료 스톡 대여차 PvE → `ReliefGrant` 수령 인게임 루프 연결
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`Phase2DomainSessionController.cs`, `Phase2HudOverlay.cs`)
- **연관 규약 / DEFERRED:** `VEHICLE-01` / `WORLD-CONTENT`
- **구현 항목:**
  - 개러지 내 운행 가능 차량이 `0`대일 때 무료 스톡 대여차로 최저 수준 PvE(원형 트랙 1랩 완주)를 주행·클리어할 수 있는 인게임 플로우 연결
  - 클리어 시 `ReliefGrant` 차량 지급, 해당 차량 스크랩 시 환급금 `0 Cr` 및 순정 부품 타 차량 이식 불가 UI 피드백 확인
- **완료 조건(DoD):**
  - 보유 차량 전손/압류 후에도 무료 대여차로 PvE 클리어 → `ReliefGrant` 수령까지 데드락 없이 완주 가능

---

### Track C — `unity/` 오디오 · 시각 피드백 · HUD 마감

#### [x] `T2-10`: Phase 2 프로시저럴 오디오 & HUD 레이아웃 마감
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`VehicleProceduralAudioController.cs`, `TelemetryDebugHudAndExporter.cs`, `Phase2HudOverlay.cs`)
- **연관 규약 / DEFERRED:** `PHYS-01` (`ParticleSystem` 모듈 미설치 환경 준수 — `LineRenderer`/메시/프로시저럴 오디오만 사용)
- **구현 항목:**
  - `VehicleProceduralAudioController` 확장: 하푼 발사/케이블 장력 윙윙거림/파단 스냅음, 윈치 모터 권선음, 경찰 추격 사이렌, 과열/브레이크 경고 비프음 추가
  - `TelemetryDebugHudAndExporter.cs`: 1280×720 해상도에서 좌상단 패널의 `Setup [F2]` 버튼이 잘리지 않도록 버튼 폭/패널 폭 보정
  - `Phase2HudOverlay.cs`에 `T2-6~T2-9` 제어(하이스트 시작/레이스 검차/파산 대여차 진입) 통합
- **완료 조건(DoD):**
  - 1280×720 스크린샷 검수 시 모든 버튼·텍스트 잘림/겹침 0건, Unity 콘솔 에러 0건

---

### Track E — 차량 부위별 파손 · 메시 변형 · 파츠 탈락 · 전손 시스템 (`JustInvoke/Randomation-Vehicle-Physics` MIT 참조)

> **라이선스 및 아키텍처 원칙 (`ARCH-01`):** `JustInvoke/Randomation-Vehicle-Physics` (RVP, Justin Couch, **MIT License**)의 메시 변형·파츠 탈락·파손 감쇠 구조를 참조하되, 순수 C# 부위별 손상 상태·구동계 저하·전손(`IsWrecked`) 판정은 `core/`가 소유하고, 3D 메시 버텍스 찌그러짐·탈락 파츠 낙하·연기/화염 연출은 `unity/`가 담당한다.

#### [x] `T2-13`: 순수 C# 부위별 차량 손상 · 구동 저하 · 파츠 탈락 모델 (`VehicleDamageModel`)
- **소유 영역:** `core/Runtime/Physics/` (`VehicleDamageModel.cs`, `VehicleSimulation.cs`, `RigidBody6Dof.cs`, `PowertrainAndBrakeSolver.cs`) + `core/Runtime/Events/`
- **연관 규약 / DEFERRED:** `ARCH-01`, `PHYS-01`, `POLICE-01`, `VEHICLE-01` / `PHYS-MODEL` (`[Prototype / Non-Final — PHYS-MODEL DEFERRED]`)
- **구현 항목:**
  - **6구역 차체 손상 + 계통 손상 모델:** 전면(Front), 후면(Rear), 좌측(Left), 우측(Right), 지붕(Roof), 하부(Underbody) 내구도 및 엔진/조향/냉각/4륜 개별 손상 상태 추적 (벽 충돌·V2V 충돌·전복 충격 방향과 임펄스에 따라 해당 구역 집중 손상)
  - **물리적 인과 저하:** 엔진 손상 시 최대 토크 감소·과열 가속, 조향/전륜 축 손상 시 좌우 쏠림(Steering Pull) 및 최대 조향각 감소, 특정 휠 파손/탈락 시 해당 코너 서스펜션/그립 상실(3륜 파행 주행 가능)
  - **탈락 파츠 상태 플래그:** 앞범퍼, 후드, 리어 스포일러, 좌/우 도어, 4개 휠의 `Attached / Detached` 상태 및 탈락 임계치 관리
  - **전손(`IsWrecked`) & `Fact Event` 자동 발행:** 핵심 구역 또는 종합 내구도 `100%` 파손 시 전손 판정(`IsWrecked = true`) → 엔진/구동 완전 정지(이동 불가) 및 단방향 `VehicleDestroyedFact` 자동 발행 (`POLICE-01` 제압 반경 내 체포 우선 / `VEHICLE-01` 견인·병원 연동)
- **완료 조건(DoD):**
  - 정면·측면·후면 충돌 방향별 구역 손상 누적, 휠 탈락 시 편측 그립 상실, 전손 시 구동 차단 및 `VehicleDestroyedFact` 자동 발행이 xUnit으로 검증됨

#### [x] `T2-14`: RVP(MIT) 스타일 Unity 3D 메시 변형 · 탈락 파츠 연출 · 파손 비주얼/오디오
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`VehicleDamageVisualController.cs`, `VehicleProceduralAudioController.cs`, `PrototypeTrackBootstrap.cs`)
- **연관 규약 / DEFERRED:** `ARCH-01` (`ParticleSystem` 모듈 미설치 환경 준수 — 절차적 `Mesh`/풀링 빌보드 쿼드/프로시저럴 오디오만 사용, 차량 6-DOF 물리는 `core/` 소유 유지; MIT 저작권 고지 주석 포함)
- **구현 항목:**
  - **절차적 메시 버텍스 찌그러짐(Crumple Deformation):** RVP(MIT) `VehicleDamage` 방식을 참고해 충돌 월드 지점·법선·임펄스 세기에 비례하여 차체 3D 메시(`LowerBody`, `CabinGreenhouse` 등 분할 가능 메시)의 국부 버텍스를 영구 변형하고 노멀 재계산
  - **탈락 파츠 물리 연출:** `core/`에서 파츠 탈락(`Detached`) 이벤트가 발생하면 차량에 붙어 있던 3D 파츠(앞범퍼/후드/스포일러/도어/휠)를 분리 스폰해 초기 속도+회전을 부여해 바닥에 튕기며 떨어지도록 연출 (시각 전용 `IgnoreRaycastLayer`, 일정 시간 후 정리)
  - **손상 단계별 연기/스파크/화염 & 사운드:** 엔진 손상 50%+ 백색/회색 연기, 80%+ 검은 연기+화염 글로우 쿼드(무 `ParticleSystem`), `VehicleProceduralAudioController`에 금속 찌그러짐/파츠 탈락 파열음/손상 엔진 스퍼터링(부조) 사운드 추가
  - **수리/리셋 원복:** 플레이어 및 AI 차량(경찰차·하이스트 트럭) 모두에 적용되며, 개러지 수리 또는 리셋 시 버텍스 및 탈락 파츠가 원본으로 깔끔히 복구됨
- **완료 조건(DoD):**
  - Unity Play Mode에서 고충격 충돌 시 차체가 실제로 찌그러지고 파츠가 날아가며, 전손 시 연기와 함께 멈추고 수리/리셋 시 원복됨 (`consoleErrors=0`)

---

### Track F — 승리 · 패배 · 결과 화면이 존재하는 완성된 소규모 게임 루프

#### [x] `T2-15`: 최소 게임 플로우 컨트롤러 & 개러지/모드 선택 허브 (`GameSessionFlowController`)
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`GameSessionFlowController.cs`, `Phase2HudOverlay.cs`, `TelemetryDebugHudAndExporter.cs`)
- **연관 규약 / DEFERRED:** `MVP-SCOPE`, `RACE-01`, `VEHICLE-01`
- **구현 항목:**
  - **명확한 4단계 게임 상태 머신:**
    1. `GarageHub` (모드 선택, 차량 내구도/마모/크레딧/악명/보험 등급 확인, 수리·정비·세팅·파산 대여차 진입)
    2. `Countdown` (`3 - 2 - 1 - GO!` 출발 대기)
    3. `ActiveRun` (게임 HUD 중심: 모드 목표·남은 시간/랩·순위·미니 데미지 다이어그램·계기판; 개발자용 `[F1]` 상세 텔레메트리 및 `[F4]~[F6]` 도메인 패널은 기본 접힘 상태로 깔끔히 분리)
    4. `ResultScreen` (**VICTORY / MISSION SUCCESS / ESCAPED / BUSTED / WRECKED / TIME UP** 대형 결과 배너 + 완주 기록/순위 + 크레딧 정산·수리비/벌금·악명/보험 변화 요약 + `다시 도전` / `개러지로 복귀` 버튼)
- **완료 조건(DoD):**
  - Play Mode 진입 시 개발용 디버그 창이 화면을 가리지 않고, 모드 선택 → 카운트다운 → 주행 → 승패 결과 화면 → 개러지 복귀까지 마우스/키보드만으로 완주 가능

#### [x] `T2-16`: 명확한 승패가 존재하는 플레이어블 게임 모드 3종 완성
- **소유 영역:** `core/Runtime/Domain/Race/` + `unity/Assets/Scripts/Runtime/` (`Phase2WorldEntitiesController.cs`, `GameSessionFlowController.cs`)
- **연관 규약 / DEFERRED:** `HEIST-01`, `RACE-01`, `RACE-02`, `POLICE-01/02`, `INS-01` / `RACE-RANK`, `POLICE-EDGE`, `WORLD-CONTENT`
- **구현 항목:**
  1. **하이스트 미션 (`Armored Convoy Hijack`, `HEIST-01`):** 호송 트럭 + 호위 SUV + 추격 경찰이 있는 상태에서 제한 시간(`120 s`) 내 호송 트럭 정지/파괴 후 경찰 제압 반경 이탈 → **`MISSION SUCCESS (+3,500 Cr)`** vs 제한 시간 초과/전손/체포 → **`FAILED (CONVOY ESCAPED / WRECKED / BUSTED)`**
  2. **서킷 레이스 (`Official Race` / `Illegal Street Race`, `RACE-01/02`):** 원형 서킷 2랩(체크포인트 게이트 통과 판정) + AI 라이벌 2~3대와 동시 출발·실시간 순위(`1st / 4`) 표시. 공식 레이스는 사전 검차 통과 필수(실차 손상/마모 유지), 불법 레이스는 결승선 통과 즉시 순위 확정 후 원하면 추격 도주 연계 → **`1st VICTORY / PODIUM / FINISH`** (+순위별 상금) vs **`WRECKED / BUSTED`**
  3. **경찰 추격 도주전 (`Pursuit Escape`, `POLICE-01/02`):** AI 경찰차 3~6대의 포위·충돌 공격을 피해 시야 이탈 + 수색 타이머(`8 s`) 완주 → **`ESCAPED (+25 악명, +1,500 Cr)`** vs 제압 반경 내 전손/정지 → **`BUSTED (체포·벌금·차량 압류)`**
- **완료 조건(DoD):**
  - 3종 모드 모두 실제 주행·충돌·가젯·AI 경쟁을 통해 승리 및 패배 조건이 자동으로 판정되고 결과 화면과 경제/도메인 상태에 반영됨

#### [x] `T2-17`: 3D 월드 목표 인디케이터 · 차량 부위별 데미지 HUD · 개러지/파산 순환 연결
- **소유 영역:** `unity/Assets/Scripts/Runtime/` (`Phase2HudOverlay.cs`, `Phase2WorldEntitiesController.cs`, `Phase2DomainSessionController.cs`)
- **연관 규약 / DEFERRED:** `VEHICLE-01`, `INS-02`, `RACE-01`
- **구현 항목:**
  - **3D 목표·방향 안내:** 레이스 체크포인트 게이트(빛나는 아치/비콘), 결승선 배너, 하이스트 목표 차량 상단 마커, 화면 상단 목표 거리/방향 나침반
  - **부위별 미니 데미지 다이어그램 HUD:** 좌하단 또는 계기판 옆에 차량 상면도(앞/뒤/좌/우/엔진/4륜)를 색상(녹→황→적→탈락)으로 표시
  - **게임 루프-개러지 영속 순환:** 판 종료 시 차체 손상·타이어 마모·압류 상태·크레딧이 `garage_save.json`에 자동 반영되며, 전손/압류로 운행 가능 차량이 0대가 되면 개러지에서 즉시 무료 스톡 대여차로 PvE 레이스를 뛰어 `ReliefGrant` 구제 차량을 획득해 복귀 가능
- **완료 조건(DoD):**
  - 전손 → 결과 화면(`WRECKED`/`BUSTED`) → 개러지 복귀 → 수리 또는 무료 대여차 PvE 승리 → `ReliefGrant` 획득 후 재출전까지 끊김 없이 순환됨

#### [x] `T2-18`: Phase 2B 통합 xUnit 테스트 & Play Mode 승패/파괴 E2E 검증
- **소유 영역:** `tests/` (`VehicleDamageModelTests.cs`, `GameModeWinLoseFlowTests.cs`) + `.dotnet-build/eval/`
- **연관 규약 / DEFERRED:** 전체 `AGREED` 불변식
- **구현 항목:**
  - `tests/VehicleDamageModelTests.cs`: 부위별 손상, 구동/조향 저하, 휠/파츠 탈락, 전손 시 구동 차단 및 `VehicleDestroyedFact` 발행 검증
  - `tests/GameModeWinLoseFlowTests.cs`: 하이스트/레이스/추격전 승패 상태 전이 및 보상/벌금/압류/보험 격리 검증
  - `.dotnet-build/eval/verify_phase2b_game.cs`: Unity Play Mode에서 차체 충돌 변형·파츠 탈락, 모드 시작 카운트다운→승리/패배 결과 화면 전환, 개러지 복귀 및 콘솔 에러 0 검증 + 1280×720 HUD/게임 화면 스크린샷 검수
- **완료 조건(DoD):**
  - `dotnet test` 신규 테스트 포함 100% 통과(경고 0, 실패 0) 및 Play Mode E2E + 스크린샷 검수 통과

---

### Track D — 통합 검증 · 문서 마감 · `main` 병합 게이트

#### [x] `T2-11`: Phase 2A 엔드투엔드 xUnit 테스트 & Unity Play Mode 통합 검증 스크립트
- **소유 영역:** `tests/` + `.dotnet-build/eval/`
- **연관 규약 / DEFERRED:** 전체 `AGREED` 불변식
- **구현 항목:**
  - xUnit 테스트 추가: `RaceScrutineeringTests.cs`, `MultiVehicleWorldAndHeistTests.cs`, `VehicleToVehicleTetherTests.cs`, `GaragePersistenceTests.cs`
  - `.dotnet-build/eval/verify_phase2_complete.cs`: Unity Play Mode에서 멀티차량 V2V 충돌, 경찰 추격/체포/도주, 하이스트 완료, 공식 레이스 검차, `ReliefGrant` 루프를 일괄 검증
- **완료 조건(DoD):**
  - `dotnet test` 신규 테스트 포함 100% 통과(경고 0, 스킵 0) 및 Play Mode 통합 스크립트 `PASS`

#### [ ] `T2-12`: 최종 3단계 하드 게이트 · `HANDOFF.md` 갱신 · `main` 병합 및 `PRODUCTION-ENGINE` 결정 자료
- **소유 영역:** `docs/HANDOFF.md`, 브랜치 관리 (`phase2/integration` → `main`)
- **연관 규약 / DEFERRED:** `PRODUCTION-ENGINE` (`DEFERRED` — 최종 결정은 사용자 승인 후)
- **구현 항목:**
  - [x] `T2-13` ~ `T2-18` 완료 후 `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase2b-game-complete -Recompile -PlayModeSmoke -CaptureGameView` 통과 및 캡처 이미지 육안 검수
  - [x] `docs/HANDOFF.md` 갱신 및 `PRODUCTION-ENGINE` (Unity 6 유지 vs Unreal Engine 5 C++ 이식) 평가 요약 정리 (Phase 2B 최종 수치 반영 완료)
  - [ ] 사용자 최종 확인 후 `phase2/integration`을 `main`으로 병합 (`main` `bb97fd0`은 사용자 승인 대기 중)
- **완료 조건(DoD):**
  - `run_eval.ps1` 3단계 모두 `PASS`, `consoleErrors=0`, 워킹 트리 클린 상태 확인

---

## 3. 병렬 워커 실행 순서 및 의존성 그래프

파일 소유권 충돌을 피하기 위해 아래 4단계 Wave로 브랜치를 분기·통합한다.

```mermaid
flowchart LR
    subgraph W1["Wave 1: Core 도메인·물리 (병렬)"]
        T21["T2-1 레이스 검차/결과"]
        T22["T2-2 멀티차량 V2V 월드"]
        T24["T2-4 개러지/상태 영속화"]
        T25["T2-5 Phase 1 물리 폴리싱"]
    end

    subgraph W2["Wave 2: V2V 가젯·AI 경찰·오디오 (병렬)"]
        T23["T2-3 V2V 테더/EMP/연막"]
        T26["T2-6 AI 경찰 추격 루프"]
        T210["T2-10 오디오/HUD 마감"]
    end

    subgraph W3["Wave 3: 플레이어블 수직 슬라이스"]
        T27["T2-7 하이스트 미션"]
        T28["T2-8 공식/불법 레이스 UX"]
        T29["T2-9 파산 대여차/ReliefGrant"]
    end

    subgraph W4["Wave 4: Phase 2A 통합 검증 (완료)"]
        T211["T2-11 Phase 2A E2E & CLI"]
    end

    subgraph W5["Wave 5: RVP 파괴 & 게임 플로우 기반 (병렬)"]
        T213["T2-13 순수 C# 부위별 손상/파츠/전손"]
        T214["T2-14 RVP 메시 변형/탈락 파츠/오디오"]
        T215["T2-15 개러지 허브/카운트다운/결과 화면"]
    end

    subgraph W6["Wave 6: 승패 게임 모드 3종 & 순환 연결"]
        T216["T2-16 하이스트/레이스/추격 승패 루프"]
        T217["T2-17 3D 목표 마커/데미지 HUD/개러지 순환"]
    end

    subgraph W7["Wave 7: Phase 2B 최종 검증 & main 병합"]
        T218["T2-18 파괴/승패 E2E 테스트 & 검수"]
        T212["T2-12 최종 게이트 & main 병합"]
    end

    T22 --> T23
    T22 --> T26
    T21 --> T28
    T23 --> T27
    T26 --> T27
    T24 --> T29
    T25 --> T28
    T27 --> T211
    T28 --> T211
    T29 --> T211
    T210 --> T211
    T211 --> T213
    T211 --> T215
    T213 --> T214
    T213 --> T216
    T214 --> T217
    T215 --> T216
    T216 --> T217
    T217 --> T218
    T218 --> T212
```

---

## 4. Phase 2 완료 최종 수락 체크리스트 (`AGENT_SPEC.md` 6절 기준)

- [x] `core/`가 `.NET Standard 2.1` + `"noEngineReferences": true`를 유지하며 `UnityEngine`/`MonoBehaviour` 참조가 0건인가? (`ARCH-01`)
- [x] 차량 운동이 `UnityEngine.Rigidbody`/`WheelCollider`가 아닌 `core/` 6-DOF + `IWorldCollisionQuery`로만 구동되는가? (`ARCH-01`)
- [x] 물리 코어가 고의성/과실 판단이나 도메인 상태 변경 없이 단방향 `Fact Event`만 발행하는가? (`ARCH-01`)
- [x] `core/Runtime/Physics/` 내부에 `ProfileId` 또는 게임 모드 분기문이 0건인가? (`PHYS-01`)
- [x] 공식 레이스(`COMPETITIVE`) 진입 시 타이어 마모·손상이 자동 초기화되지 않고 검차만 수행하는가? (`RACE-01`)
- [x] `POLICE-02` 나머지 0 재배분 예외가 `P >= 2N`일 때만 적용되어 어떤 도주자도 `0`대가 되지 않는가? (`POLICE-02`)
- [x] 추격 중 경찰 제압 반경 내 전손 시 병원 복귀 대신 `PlayerArrested`가 우선 적용되는가? (`POLICE-01`)
- [x] `insurance_risk_score`와 `street_notoriety`가 완전히 분리되어 있고, 시민 NPC/하이스트 목표 NPC 충돌이 `insurance_risk_score`를 올리지 않는가? (`INS-01`, `HEIST-01`)
- [x] 구조화 경고(`MechanicalWarningRecord`) 면책이 일치하는 기계 계통에만 적용되고 무관한 외부 충돌 수리는 정상 보장되는가? (`INS-02`)
- [x] 파산(운행 가능 0대) 시 무료 스톡 대여차로 최저 PvE 진입이 가능하며, `ReliefGrant`는 매각·폐차 `0`원 및 순정부품 이식 불가인가? (`VEHICLE-01`)
- [x] `PlayerObservableTelemetryBundle`에 비공개 물리 상수가 누출되지 않고 무료 NPC 엔지니어가 LLM 호출 없이 동작하는가? (`AI-01`)
- [x] `JustInvoke/Randomation-Vehicle-Physics` (MIT) 참조 부위별 차량 손상, 3D 메시 버텍스 변형, 파츠 탈락, 전손 시 구동 차단 및 `VehicleDestroyedFact` 자동 발행이 동작하는가? (`T2-13`, `T2-14`)
- [x] 하이스트/레이스(공식·불법)/경찰 추격 3종 모드에서 시작(개러지 허브) → 카운트다운 → 주행 → 승리/패배 판정 → 결과 화면 → 보상·손상 영속 반영 → 재도전/개러지 순환이 완결되는가? (`T2-15` ~ `T2-17`)
- [x] `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase2b-game-complete -Recompile -PlayModeSmoke -CaptureGameView`가 경고 0, 실패 0, `consoleErrors=0`으로 통과했는가? (`T2-18`, `T2-12`)
