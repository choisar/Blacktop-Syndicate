# Blacktop Syndicate — 무인 실행 로그 (`RUN_LOG.md`)

**명세:** [`docs/RUN_SPEC.md`](./RUN_SPEC.md) · **브랜치:** `claude/project-thread-585f1t` · **시작:** 2026-12-15 17:45 UTC  
**기준선:** `main` `3fe0c95`, `dotnet test -c Release -warnaserror` = **102/102 통과** (클라우드, .NET SDK 8.0.134)  
**종료 결과:** 실행 task 13개(R00~R12) 모두 완료, **164/164 통과** (신규 테스트 62개), 경고 0. `main` 병합 없음. PR: [#3](https://github.com/choisar/Blacktop-Syndicate/pull/3) (초안)

> **2026-12-16 추가 (R13, 브랜치 `claude/project-thread-z8r63d`):** 사용자 결정 반영 — 보험·경제 규칙 수정, 비교 시뮬레이션, 문서 AGREED 기록. **179/179 통과** (+15). 상세는 아래 R13과 [`economy_sim_report.md`](./economy_sim_report.md).

## 먼저 보실 것 (5분 요약)

1. **리뷰가 필요한 기존 동작 변경 3건**
   - R05: `PrototypeCollisionIntentEvaluator` — 가해자가 시민/경찰/하이스트 NPC면 PvP로 분류하지 않음 (INS-01 맞춤).
   - R01: `VehicleSpec`에 구동방식 선택 인자 추가(기본 RWD, 기존 RS-30T 연산 경로 그대로).
   - R02/R11: 세이브 JSON에 `partInventory`, `raceState.history` 키 추가. 구 세이브는 그대로 로드됨(테스트로 확인).
2. **기존 테스트 수정 1건:** R03에서 `Diagnostics/` 파일 개수를 2개로 고정하던 단언을 `>= 2`로 완화 (금지 토큰 스캔은 그대로).
3. **Unity 스크립트는 하나도 안 건드림.** 대신 PC에서 할 일 `U-01`~`U-09`와 게이트 실행을 아래에 정리. 가장 먼저 할 일은 U-01(FWD/AWD 토크가 아직 Unity에서 후륜으로만 감).
4. **결정 대기:** 아래 "사용자 결정 대기" — 특히 [`economy_sim_report.md`](./economy_sim_report.md)의 관찰 5개와 [`NETWORK_DECISION_MEMO.md`](./NETWORK_DECISION_MEMO.md)의 질문 5개.
5. **건너뛴 로드맵:** T3-7(정식 UI·URP, Unity 전용), T3-8(실주행 튜닝), T4-2~T4-9·T4-12(NETWORK 등 결정 게이트 미결), T5 전체(Phase 4 미완 + 결정 게이트). 사유는 표 아래.

## 한눈에 보기

| 순번 | 로드맵 | 상태 | 커밋 | 테스트 | 비고 |
|---|---|---|---|---|---|
| R00 | — | ✅ | `[R00]` | 102/102 | 명세·로그 작성 |
| R01 | T3-3 | ✅ | `[R01]` | 112/112 (+10) | 차량 4종 + FWD/RWD/AWD 토크 배분 |
| R02 | T3-4 | ✅ | `[R02]` | 121/121 (+9) | 부품 6종·상점·슬롯 교체·인벤토리 세이브 |
| R03 | T3-10 | ✅ | `[R03]` | 126/126 (+5) | 진단 3계층 + 유료 AI 인터페이스 스텁 |
| R04 | T3-1 | ✅ | `[R04]` | 132/132 (+6) | 4구역·노면 그립·프로파일 전환(히스테리시스) |
| R05 | T3-2 | ✅ | `[R05]` | 138/138 (+6) | 시민 트래픽 풀 + NPC 가해 분류 수정 |
| R06 | T3-5 | ✅ | `[R06]` | 146/146 (+8) | 악명 3단계 전술 + 스파이크 펑처·휠 탈락 |
| R07 | T3-6 | ✅ | `[R07]` | 151/151 (+5) | 현금수송차·유조 견인 하이스트 상태기계 |
| R08 | T3-9 | ✅ | `[R08]` | 158/158 (+7) | 루프백 서버 권한 하네스 (전송 계층 없음) |
| R09 | T3-11 | ✅ (core) | `[R09]` | 159/159 (+1) | R01~R08 통합 테스트, task_phase3·HANDOFF 갱신 |
| R10 | T4-11 | ✅ | `[R10]` | 161/161 (+2) | 헤드리스 경제·보험 시뮬레이터 + 리포트 |
| R11 | T4-10 | ✅ (축소) | `[R11]` | 164/164 (+3) | 레이스 결과 기록 세이브 누락 수정 (랭킹 없음) |
| R12 | T4-1 | ✅ (문서) | `[R12]` | 164/164 | 네트워크 결정 메모 (3안·전송 계층·질문 5개) |
| R13 | 결정 반영 | ✅ (core·문서) | `R13` | 179/179 (+15) | 누적 거리 회복, 하이스트 부분 보장, 악명 상한·감쇠, 체포 비용, 가격대 배율, 일 청구, 비교 보고서 |
| — | T3-7 | ⏭ 건너뜀 | — | — | Unity 전용 (uGUI/UI Toolkit·URP 라이트·노면 오디오) |
| — | T3-8 | ⏭ 건너뜀 | — | — | 실주행 피드백 기반 PhysX 튜닝 → PC 필요 |
| — | T4-2~T4-9, T4-12 | ⏭ 건너뜀 | — | — | `NETWORK`·`WORLD-CONTENT`·`INS-POLICY` 등 Phase 4 결정 게이트 미결 (PR #2 초안 기준) |
| — | T5-1~T5-12 | ⏭ 건너뜀 | — | — | Phase 4 선행 + 결정 게이트 |

## 사용자 결정 대기

> **2026-12-16 결정됨 (R13에서 반영):** NETWORK(전용 서버·8인·Netcode 7.2 스파이크·무료 티어·서버 권한+타당성 검사), 하이스트 자차 부분 보장, 일 단위 청구, 누적 거리 회복, 가격대 배율 축소, 체포 비용 상향·악명 상한/감쇠, PvP 가중치 유지+회복 가속, 레이스 결과 나열만(Phase 4), Phase 4 구역 2·사업 1·안전가옥 1. 아래 목록 중 이 항목들은 **방향은 확정, 수치만 남음**.
> **아직 남은 것:** 경찰 수치(POLICE-EDGE 단계 경계·대수 등), 출시 범위·AI 과금·물리 최종값, 그리고 R13 프로토타입 수치(하이스트 보장 비율 0.5, 게임 내 하루 길이, 유예·연체료·보관 요율).

- **AI-BILLING (R03):** 유료 AI 가격·토큰 팩·LLM 공급자. 지금은 오프라인 스텁만 있고 과금 0. 결정 전까지 손대지 않음.
- **WORLD-CONTENT (R04):** 프로토타입 맵은 400m 블록 4개 가정. 실제 맵 규모·구역 배치는 결정 필요(지금은 표기만).
- **POLICE-EDGE (R06):** 악명 단계 경계(40/100), 단계별 대수·속도, 펑처 강도(0.6/회)·그립 손실(55%)은 전부 프로토타입 값. 확정 필요.
- **INS-POLICY (R07):** 하이스트 중 자차 손상 보험 보장 여부. 이번 구현은 보험 쪽을 건드리지 않음.
- **WORLD-CONTENT (R07):** 하이스트 보상(9,000/12,000)·제한 시간·안전가옥 위치는 프로토타입 값.
- **NETWORK (R08/R12):** 토폴로지(전용 서버 vs 호스트), 전송 계층, 세션당 인원, 틱레이트. 하네스는 전송 계층 없는 메모리 루프백만 제공.
- **INS-FORMULA / INS-POLICY (R10):** [`economy_sim_report.md`](./economy_sim_report.md) §3 관찰 5개 — PvP 처벌 강도, 보험료 청구 주기, 사고 후 회복 초기화 여부, 가격대 배율 폭. 숫자는 현재 프로토타입 상수 그대로.
- **WORLD-CONTENT / POLICE-EDGE (R10):** 하이스트 보상 대비 체포 비용, 악명 상한·감쇠 유무.
- **RACE-RANK (R11):** 공식/불법 레이스 랭킹·`safety_rating` 공식. 결과 원자료만 저장하고 산정은 하지 않음. 레이스 이벤트 캘린더도 `WORLD-CONTENT` 결정 후로 미룸.
- **NETWORK 결정 질문 5개 (R12):** [`NETWORK_DECISION_MEMO.md`](./NETWORK_DECISION_MEMO.md) §4 — 토폴로지, 세션 인원, 전송 계층, 호스팅 예산, 안티치트 범위.

## Unity(PC)에서만 확인 가능한 항목

- **U-01 (R01):** `UnityPhysxVehicleController`가 아직 `StepExternalPowertrain(..., out totalRearDriveTorqueNm, ...)`의 **후륜 합계만** 사용함 → FWD/AWD 차량은 Unity에서 여전히 후륜구동으로 달림. 새 `VehicleSimulation.GetLastDriveTorqueNm(WheelIndex)`로 4륜 각각의 토크를 읽어 PhysX 휠에 적용하도록 바꿔야 함. 이어서 4종 절차적 외형 프리셋, 차량 전환 UI, Play Mode 4종 주행 확인.
- **U-02 (R02):** 개러지 상점/장착 UI(`PartsShopService` 호출), 장착 후 `PartEffectComposer.ComposeSpec/ComposeSetup` 결과를 `UnityPhysxVehicleController`·`VehicleSimulationBridge`에 다시 주입, 검차 화면에 `PartLoadoutSummary` 표시.
- **U-03 (R03):** 개러지/결과 화면에 진단 3계층 메뉴 연결 (무료 NPC 진단, 크레딧 비교 보고서 구매, 유료 AI 버튼은 비활성 표시).
- **U-04 (R04):** 4구역 씬/도로 타일 배치(**주의:** 기존 원형 서킷은 원점 중심 반경 210m라 프로토타입 2×2 블록 네 곳에 모두 걸침 → 서킷을 서킷 블록(+X, −Z)으로 옮기거나 `CreatePrototypeDistrict` 좌표를 씬에 맞게 조정), `WorldZoneTracker.Update` 결과로 `VehicleSimulation.SwitchPhysicsProfile` 호출, `UnitySurfaceGripTag`에 `SurfaceGripTable` 값 연결, 미니맵·웨이포인트, 기존 게임 모드 3종이 새 맵에서 동작하는지 Play Mode 확인.
- **U-05 (R05):** `CivilianTrafficScheduler.Step` 이벤트로 경량 PhysX 시민 차량 6~10대 풀을 스폰/재배치(`ActorRole.CivilianNpc` 컨텍스트로 `VehicleCollisionFact` 발행), `AiVehicleDriverController`로 레인 추종, Play Mode에서 다수 충돌 후 보험위험도 0 표시 확인.
- **U-06 (R06):** 차단벽·스파이크 스트립 프리팹 배치(`PoliceTacticsPlanner` 단계에 따라), `SpikeStripInstance.ResolveContacts` 호출, `UnityPhysxVehicleController` 타이어 마찰에 `GetWheelPunctureSeverity` 반영(현재 PhysX 측은 펑처를 모름), PIT 유닛에 `SelectPursuitLateralOffsetMeters` 적용, 휠 탈락 시각화 확인.
- **U-07 (R07):** 현금수송차(호위 차량 포함)·유조 트레일러 스폰, 안전가옥 위치를 실제 맵에 배치(현재 (-300, -300) 가정), 매 FixedUpdate에 `HeistTickObservation` 구성(테더 연결은 `SpringJoint` 상태, 추격 이탈은 `PursuitEncounterRuntime` 결과)해서 `MultiStageHeistRuntime.Step` 호출, HUD에 현재 단계·유지 시간 표시, Play Mode 두 미션 완주.
- **U-08 (R08):** 실제 전송 계층 선택 후(R12 메모 참고) 호스트+더미 클라이언트 2개로 V2V 충돌·다인 경찰 배분·PvP 가중을 Play Mode에서 확인. 서버 측 PhysX 충돌은 `ReportServerObservedCollision`으로 연결.
- **Gate (R09):** 위 U-01~U-08 반영 후 `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase3-core -Recompile -PlayModeSmoke -CaptureGameView` 실행 → Stage 1~3 PASS·`consoleErrors=0` 확인. 새 core 파일의 `.meta`는 무작위 GUID로 커밋했으므로 Unity가 재생성하지 않는지도 같이 확인.
- **U-10 (R13):** `Phase2DomainSessionController`가 아직 고정 벌금 오버로드(`HandlePlayerArrested(fact, state, fine, fee)`)와 회복 배율 1.0을 씀 → `ArrestPenaltySchedule` 오버로드, `VehicleRosterCatalog.ResolveRecoveryScale`, 게임 내 하루 경계마다 `ApplyDailyRiskDecay`·`ApplyDailyNotorietyDecay`·`InsuranceBillingService.BillGameDay` 호출, 하이스트 중 손상은 `heistSelfDamageRepairCredits`로 청구, HUD에 정책 상태(연체/실효) 표시. 컴파일 호환은 유지됨(기존 시그니처 그대로).
- **U-09 (R12):** 고른 전송 계층으로 8대 주행 + V2V 충돌 + 테더 1쌍 측정 스파이크(대역폭, 150ms RTT·2% 손실 오차, 서버 CPU).

## Task별 상세

### R00 — 명세·로그 작성
- 상태: ✅ 완료
- 검증: 기준선 102/102 통과 확인.
- 메모: 이 세션은 지정 브랜치 하나에만 push 가능 → task별 브랜치 대신 **task별 커밋**(`[R0x]` 접두) + 초안 PR 1개로 묶음.

### R01 — 차량 로스터 4종 + 구동방식 (`T3-3` core)
- 상태: ✅ 완료 · 테스트 112/112 (신규 10: `tests/VehicleRosterAndDrivetrainTests.cs`)
- 변경:
  - `VehicleSpec`에 `DrivetrainLayout`(RWD/FWD/AWD)·`FrontTorqueShare` **선택 인자** 추가. 기본값 RWD라 기존 `RS-30T` 경로는 연산 순서까지 그대로 (기존 102개 회귀 0).
  - `PowertrainAndBrakeSolver`: FWD/AWD일 때 구동 휠 평균 속도·반사 관성·TCS 슬립 감시를 구동 액슬 기준으로, 토크는 정적 센터 배분 후 액슬별 동일 LSD 모델.
  - `PrototypeVehicleCatalog`: `C-16` 저가 FWD 쿠페, `H-45` 중량 AWD(전륜 42%), `GT-50` RWD 트랙 GT 추가.
  - `Domain/Garage/VehicleRosterCatalog`: 가격대(`Budget/Mid/Premium/Exotic`), 기준가·폐차가·수리비, 무사고 회복 배율(1.6/1.0/0.75/0.5), 가젯 적재 여유, 구매 레코드 생성. `ReliefGrant`는 Budget 회복 배율 사용.
  - `VehicleSimulation.GetLastDriveTorqueNm(WheelIndex)` 조회 API (Unity 연동용, 기존 시그니처 불변).
- 검증함: 4종 고유·3개 구동방식 모두 존재, FWD는 후륜 토크 0 / RWD는 전륜 토크 0 / AWD는 배분비 정확히 42%, 4종 모두 3초 직선 가속 결정론·횡 드리프트 < 1.5m, 차량별 보험료·자기부담 상한이 기준가 따라 증가, 같은 거리 무사고 회복량 저가 > 고가.
- 검증 못 함: Unity 주행감(U-01). 참고로 클라우드 스모크에서 `C-16`은 3초에 약 10m/s, `GT-50`은 1단 휠스핀이 큼 → 실주행 튜닝은 T3-8 영역.
- 결정 대기: 없음 (모든 수치 `[Prototype / Non-Final — PHYS-MODEL / WORLD-CONTENT / INS-FORMULA DEFERRED]`).

### R02 — 부품 상점·인벤토리·장착/해제·영속화 (`T3-4` core)
- 상태: ✅ 완료 · 테스트 121/121 (신규 9: `tests/PartsShopAndGarageLoopTests.cs`)
- 변경 (`core/Runtime/Domain/Garage/AftermarketPartsShop.cs` 신규):
  - `AftermarketPartCatalog` 6종: Stage1/2 터보(토크 ×1.12/×1.25, 티어 2/3), 빅브레이크(×1.18), 세미슬릭(μ +0.10), 경량 플라이휠(엔진 관성 ×0.75), 전술 가젯 랙(티어 1, 공식 검차 금지 하드웨어). 가격·효과는 전부 `[Prototype — WORLD-CONTENT / PHYS-MODEL DEFERRED]`.
  - `PartsShopService`: 구매(잔액 부족 거부) → 인벤토리, 장착(슬롯당 1개, 기존 부품은 인벤토리로 교체), 해제, 압류 차량 거부, 폐차 시 애프터마켓만 인벤토리로 회수.
  - `PartEffectComposer`: 장착 부품 → 유효 `VehicleSpec`/`VehicleSetup` (원본 불변), 검차용 `PartLoadoutSummary`(최고 티어·가젯 하드웨어 여부·추가 질량).
  - `PlayerGarageState.PartInventory` 추가, `GaragePersistenceSerializer`에 `partInventory` 직렬화. **키가 없는 구 세이브도 빈 인벤토리로 로드**.
- 검증함: 구매·잔액 부족·미등록 부품, 슬롯 교체, 압류 거부, 유효 스펙 수치(토크·브레이크·μ·관성·질량), Stage2 터보 장착 시 10초 후 속도 증가(시뮬레이션), 티어 3 부품이 티어 2 클래스 검차에서 실패, 폐차 시 애프터마켓만 회수, `ReliefGrant`에 애프터마켓 장착 가능하지만 순정 이식은 여전히 불가·폐차 지급 0, 세이브 왕복과 구 포맷 호환.
- 검증 못 함: 개러지 상점 UI(U-02).
- 참고: 시뮬레이션에서 RS-30T는 출발 구간이 트랙션 한계라 터보 효과가 초반 3~5초에는 거의 안 보이고 10초 구간에서 드러남.

### R03 — 진단 3계층 경계 (`T3-10` core)
- 상태: ✅ 완료 · 테스트 126/126 (신규 5: `tests/DiagnosticsTierBoundaryTests.cs`)
- 변경 (`core/Runtime/Diagnostics/DiagnosticsTierService.cs` 신규):
  - `DiagnosticsTierService`: ① 무료 NPC 진단(크레딧 불변) ② 게임머니 비교 보고서(기본 750 크레딧, 잔액 부족 시 거부·미차감, 보고서 생성 실패 시 미차감) ③ 유료 AI 상담 요청(게임 크레딧과 무관).
  - `IPaidAiEngineerAdvisor.RequestAdvice(PlayerObservableTelemetryBundle, string)` — 입력 타입을 번들 + 질문 텍스트로 고정(AI-01).
  - `OfflinePaidAiEngineerAdvisorStub`: 네트워크 호출 없음, 과금 0, 항상 "AI-BILLING DEFERRED" 비활성 응답.
- 검증함: 3계층 크레딧 동작, 리플렉션으로 인터페이스 파라미터가 번들·문자열뿐인지, 스텁 출력에 비공개 솔버 상수 이름이 없음, 유료 계층이 게임 크레딧을 건드리지 않음.
- 기존 테스트 1건 수정: `NpcEngineerDiagnosticsTests.DiagnosticsSourceFiles_NeverReferencePrivateSolverConstants`가 `Diagnostics/` 파일 수를 **정확히 2개**로 고정하고 있어 `>= 2`로 완화. 새 파일도 동일하게 금지 토큰 스캔을 통과함 (가드 자체는 약화되지 않음).
- 검증 못 함: 진단 메뉴 UI(U-03).

### R04 — 오픈월드 구역 레지스트리 (`T3-1` core)
- 상태: ✅ 완료 · 테스트 132/132 (신규 6: `tests/WorldZoneTransitionTests.cs`)
- 변경 (`core/Runtime/World/WorldZones.cs` 신규):
  - `WorldZoneKind`(도심/고속도로/항만/서킷), `RoadSurfaceKind` + `SurfaceGripTable`(1.0 / 0.82 / 0.65).
  - `WorldZoneLayout.CreatePrototypeDistrict()`: 원점 기준 400m 블록 2×2. 서킷 블록만 `COMPETITIVE` + `OfficialRace` + 니트로/가젯 금지, 나머지와 구역 밖은 `STREET_ACTION` 오픈월드. 배치는 `[Prototype — WORLD-CONTENT DEFERRED]`.
  - `WorldZoneTracker`: 위치 → 현재 구역, 바뀔 때만 `ZoneTransition`(이전/다음 구역·프로파일, 다음 세션 플래그·기본 그립) 반환. 경계 히스테리시스 6m로 떨림 방지.
- 검증함: 4구역 판정과 바인딩, 그립 표, 고속도로→서킷→고속도로 왕복 시 전환 정확히 2회(STREET_ACTION↔COMPETITIVE), 경계 ±2m 200회 떨림에도 전환 1회, 같은 프로파일 구역 간 이동은 스왑 불필요, 구역 밖은 STREET_ACTION 복귀.
- 검증 못 함: 실제 씬 배치·심리스 주행·미니맵(U-04).

### R05 — 시민 NPC 트래픽 + 보험 불변식 (`T3-2` core)
- 상태: ✅ 완료 · 테스트 138/138 (신규 6: `tests/CivilianTrafficTests.cs`)
- 변경:
  - `core/Runtime/World/CivilianTrafficScheduler.cs` 신규: `TrafficLane`(닫힌 폴리라인, 호 길이 → 위치/방향), `CivilianTrafficScheduler`(목표 대수 풀, 레인 따라 전진, 플레이어에서 260m 넘게 멀어지면 90~220m 링 안 레인 위치로 재활용, 시드 xorshift라 .NET/Unity 동일 결과). 이벤트(`Spawned`/`Recycled`)만 내보내고 실제 차량 풀은 Unity가 소유.
  - **동작 변경 1건 (리뷰 필요):** `PrototypeCollisionIntentEvaluator`가 이제 **가해자(source)** 가 시민/경찰이면 `CivilianNpcTraffic`, 하이스트 NPC면 `HeistNpcAction`으로 분류. 이전에는 시민 NPC가 플레이어를 향해 빠르게 들이받으면 대상 역할만 보고 `DeliberatePvpHarm`으로 분류될 수 있었음. INS-01("시민·하이스트 NPC 행동은 보험위험도를 직접 올리지 않음")에 맞춘 수정이며 임계값(ABUSE-DETECTION)은 건드리지 않음.
- 검증함: 풀 1회 채움·대수 유지·ID 고유, 같은 시드 결정론, 맵 횡단 시 재활용 발생·모든 차량이 항상 260m 안, 레인 위 위치·속도 범위, 플레이어가 시민 NPC를 고의로 25회 들이받아도 위험도 0·무사고 거리 초기화, NPC 가해 3종 분류, 플레이어 간 고의 PvP는 그대로 `DeliberatePvpHarm`.
- 검증 못 함: PhysX 시민 차량 스폰·주행, Play Mode `consoleErrors=0`(U-05).

### R06 — 경찰 전술 & 스파이크 스트립 (`T3-5` core)
- 상태: ✅ 완료 · 테스트 146/146 (신규 8: `tests/PoliceTacticsAndSpikeStripTests.cs`)
- 변경:
  - `core/Runtime/Domain/Police/PoliceTactics.cs` 신규: `PoliceTacticsPlanner` — `street_notoriety` 40/100 기준 3단계, 단계별 투입 상한 2/4/6대·추격 최고속 165/185/205 km/h·전술(1단계 추격만, 2단계 +차단벽·스파이크, 3단계 +PIT). 다중 표적은 최고 악명 기준 단계로 총 대수를 정하고 분배는 기존 `AllocatePoliceUnits`(POLICE-02) 그대로. PIT 유닛은 표적 후측면 ±1.3m 조준 오프셋.
  - `SpikeStripInstance`: XZ 선분 스트립, 접지 휠 접점 판정, **한 번 지나갈 때 휠당 1회만** 펑처(틱 수 무관). Unity용으로 휠 상태 + 콜백을 받는 오버로드 포함.
  - `VehicleDamageModel.ApplyWheelPuncture`: 해당 코너만 펑처 누적(그립 최대 55% 감소) + 구조 손상 가산 → 3회 통과 시 기존 0.85 임계로 휠 탈락. `VehicleSimulation.ApplyWheelPuncture`/`GetWheelPunctureSeverity` 추가. 펑처가 없으면 기존 연산 경로 불변.
  - 모든 수치 `[Prototype / Non-Final — POLICE-EDGE DEFERRED]`.
- 검증함: 단계 경계·단조 증가·상위 단계 전술이 하위의 상위집합, 다중 표적 배분 합계, PIT 오프셋, 전폭 스트립 통과 시 4륜 각 1회 펑처, 반폭 스트립은 왼쪽 두 바퀴만·해당 휠 그립 감소, 3회 펑처 시 해당 휠만 탈락·차체 손상 없음, 왼쪽 펑처 후 제동 시 횡 편차 발생.
- 검증 못 함: 차단벽·스트립 프리팹, PIT AI 실주행, PhysX 휠 마찰에 펑처 반영(U-06).

### R07 — 다단계 하이스트 2종 (`T3-6` core)
- 상태: ✅ 완료 · 테스트 151/151 (신규 5: `tests/MultiStageHeistTests.cs`)
- 변경 (`core/Runtime/Domain/Heist/MultiStageHeistRuntime.cs` 신규, 기존 Phase 2 `HeistMissionRuntime`은 그대로):
  - 단계 종류 `Intercept / Immobilize / Hook / Escape / Deliver`, 엔진 무관 `HeistTickObservation`(플레이어·목표 위치/속도, 목표 손상, 테더 연결, 추격 이탈, 체포, 자차 파괴)을 매 틱 입력.
  - 미션 2종(`PrototypeHeistCatalog`): **현금수송차 탈취**(접근 25m → 15m 안에서 12km/h 이하 2.5초 저지 → 추격 이탈 → 안전가옥 12m·15km/h 이하, 보상 9,000) / **유조 트레일러 견인**(접근 → 테더 1초 유지 → 테더 유지한 채 추격 이탈 → **트레일러가** 안전가옥 15m·10km/h 이하, 보상 12,000).
  - 실패: 체포, 자차 파괴, 화물 파괴(목표 손상 ≥ 0.95), 제한 시간, 견인 중 테더 해제 시 Hook 단계로 복귀하고 4번째 해제에서 실패.
  - 보상은 완료 시 1회만 지급. **악명은 하이스트 런타임이 건드리지 않음** — AGENT_SPEC POLICE-01("악명은 경찰이 추격을 공식 포기할 때만 상승")을 따르기 위해 Escape 단계는 기존 추격 런타임 결과만 입력으로 받음.
- 검증함: 두 미션 정상 완주와 단계별 전이, 저지 유지 시간 미달 시 정체, 과속 납품 거부, 견인 미션은 플레이어가 아니라 트레일러 위치로 납품 판정, 실패 5종, 보상 1회, 하이스트 목표/호위 NPC 20회 충돌에도 보험위험도 0·무사고 거리 유지.
- 검증 못 함: 미션 씬 배치·안전가옥 트리거·Play Mode 완주(U-07).

### R08 — 루프백 서버 권한 도메인 하네스 (`T3-9` core)
- 상태: ✅ 완료 · 테스트 158/158 (신규 7: `tests/ServerAuthorityLoopbackTests.cs`)
- 변경 (`core/Runtime/Network/` 신규 폴더, `ServerAuthorityDomainHost.cs`):
  - `LoopbackTransport<T>`: 고정 지연(틱) 메모리 전송, 보낸 순서대로 수신.
  - 클라이언트 → 서버는 **입력(`ClientInputCommand`)과 주장(`ClientCollisionClaim`)만**. 서버는 시퀀스가 뒤처지거나 중복된 입력을 버림.
  - `ServerAuthorityDomainHost`: 서버가 `VehicleSimulationWorld` + `FactEventBus`를 소유, V2V 충돌 사실은 서버 물리에서만 발생. 보험위험도는 **가해자(source) 플레이어 계정**에만 `ICollisionIntentEvaluator`로 반영, NPC 가해는 아무 계정에도 부과 안 함. 수배 플레이어 경찰 배분은 R06 단계 상한 + 기존 `AllocatePoliceUnits`. 클라이언트 주장은 서버 사실과 대조해 "확인/거부" 카운트만 하고 도메인 상태는 바꾸지 않음. 서버 → 클라이언트 `ServerDomainSnapshot`.
  - 외부 서버 물리(헤드리스 Unity 등)용 `ReportServerObservedCollision` 진입점.
- 검증함: 전송 지연·순서, 오래된/중복 입력 폐기, 비참가자 고의 방해 시 비참가자 계정만 가중(15×2=30), 참가자끼리 실제 물리 충돌(지연 6틱 입력)은 사실이 발생해도 위험도 0, 위조 주장 거부·사후 확인돼도 이중 부과 없음, 경찰 배분(악명 120/20 → 6대 분배, 비수배자 제외)이 4틱 지연 후 클라이언트에 도달, NPC 가해 사실은 미부과.
- 검증 못 함: Unity Netcode/실제 2클라이언트 동기화·PhysX 비결정성(U-08). 전송 계층·토폴로지는 R12 메모로 결정 요청.

### R09 — Phase 3 core 통합 + 문서 갱신 (`T3-11` core)
- 상태: ✅ 완료 (core 범위) · 테스트 159/159 (신규 1: `tests/Phase3CoreIntegrationTests.cs`)
- 변경:
  - `VehicleDealerService`(로스터 차량을 기준가로 구매, 중복 ID·잔액 부족 거부) — 통합 루프와 R10 시뮬레이터에 필요해서 추가.
  - 통합 테스트 1개가 R01~R08을 한 세션으로 엮음: 차량 구매 → 부품 구매·장착 → 고속도로→도심→항만 이동(그립 0.82) → 악명 55(2단계) 스파이크 펑처 → 하이스트 NPC 충돌 무부과 → 현금수송차 하이스트 → 경찰 추격 포기로만 악명 +25 → 완주 보상 → 가격대 배율 회복 → 크레딧 비교 보고서 → 세이브 왕복 → 서킷 진입 시 COMPETITIVE 전환·가젯 비허용(장착된 가젯 랙은 검차 전 탈거 대상).
  - `docs/task_phase3.md`: 상단에 진행 현황 표, core 완료 태스크를 `[~]`(부분 완료)로 표시. `[x]`는 Unity 검증 후에.
  - `docs/HANDOFF.md`: §3 Phase 3 core 무인 실행 요약 추가.
- 검증 못 함: `scripts/run_eval.ps1 -Recompile -PlayModeSmoke -CaptureGameView` 3단계 게이트, 1280×720/1920×1080 스크린샷 (PC 필요).

### R10 — 경제·보험 밸런스 시뮬레이터 (`T4-11`, Phase 4 초안)
- 상태: ✅ 완료 · 테스트 161/161 (신규 2: `tests/EconomySimSmokeTests.cs`)
- 변경:
  - `tools/EconomySim/` .NET 8 콘솔 신규(솔루션에 추가, `core/` 참조). 실제 core 서비스(보험·고의성 판정·추격/악명)를 페르소나 3종 × 차량 4종 × N일로 돌려 `summary.md`·`daily.csv` 출력. 시드 xorshift라 결정론.
  - **공식은 하나도 바꾸지 않음.** 보험료는 청구 주기(INS-POLICY) 미정이라 견적만 표시.
  - 결과 리포트: [`docs/economy_sim_report.md`](./economy_sim_report.md)
- 결과 요약 (결정 참고용, 자세한 표는 리포트):
  1. 공격적 PvP 페르소나는 30일 내내 Extreme 등급 유지.
  2. 하이스트 중심이 가장 많이 벌고(같은 차량 기준 안전 운전의 1.6~2.8배), 체포 비용(2,300)이 보상(9,000)에 비해 작음.
  3. 악명에 상한·감쇠가 없어 하이스트 중심은 4~9일차에 경찰 3단계(100) 도달.
  4. 시민 접촉으로 무사고 거리 카운터는 0이 되지만 **회복량 계산은 누적 거리를 쓰지 않아 영향이 없음** — 의도 확인 필요.
- 검증함: 같은 시드 동일 CSV·다른 시드 상이, 12조합 모두 실행, 안전 운전(시민 접촉만)은 위험도 항상 0, PvP는 위험도 상승.
- 참고: 테스트 프로젝트가 `tools/EconomySim`을 참조하도록 csproj에 1줄 추가.

### R11 — 레이스 결과 기록 (`T4-10`, 축소 실행)
- 상태: ✅ 완료 (범위 축소) · 테스트 164/164 (신규 3: `tests/RaceHistoryPersistenceTests.cs`)
- 실행 조건 확인 결과: `RaceCompetitionState.History`로 결과 기록 자체는 이미 있음. 그러나 **세이브 파일에 기록이 저장되지 않아 로드하면 사라졌음** → 이 부분만 고침.
- 변경: `GaragePersistenceSerializer`의 `raceState`에 `history` 배열(레이스 ID·드라이버·차량·순위·기록·공식 여부·순위 확정·결승 후 추격 지속) 저장/로드. 키가 없는 구 세이브는 빈 기록으로 로드.
- 하지 않은 것: 이벤트 캘린더(맵·콘텐츠 결정 필요, `WORLD-CONTENT`), 순위/레이팅 산정(`RACE-RANK` DEFERRED). 리플렉션 테스트로 레이스 도메인에 `Rank/Elo/Mmr/Leaderboard` 이름의 공개 API가 없음을 고정.
- 검증함: 공식·불법 결과 2건 모든 필드 왕복, 구 세이브 호환, 랭킹 API 부재.

### R12 — 네트워크 토폴로지 결정 메모 (`T4-1` 문서 부분)
- 상태: ✅ 완료 (문서만) · 코드 변경 없음
- 결과: [`docs/NETWORK_DECISION_MEMO.md`](./NETWORK_DECISION_MEMO.md) — 전용 서버/호스트/결정론 롤백 3안 비교, 전송 계층 후보 3개(Unity Netcode 7.2 GhostObject, NGO, Photon Fusion 2), 호스팅 주의, 결정 질문 5개. 웹 조사 출처·조회일 포함.
- 눈여겨볼 점: Unity가 2026-11-05에 공개한 GameObject 예측(GhostObject, Unity Netcode 7.2)은 **Unity 6000.7 이상**이 필요한데 이 저장소가 정확히 `6000.7.0f1`. Unity의 Multiplay 호스팅은 2026-04-01 지원 종료.
- 추천(결정은 사용자): 계정 경제(보험·악명)가 핵심이라 전용 서버 권한(A안) 기본, 호스트 모드는 개발용.
- 검증 못 함: 대역폭·RTT·PhysX 발산 측정 스파이크(Unity 필요).

### R13 — 2026-12-16 사용자 결정 반영 (보험·경제 규칙 + 문서)
- 상태: ✅ 완료 (core·도구·문서) · 테스트 **179/179** (신규 15: `tests/DecidedInsuranceEconomyRulesTests.cs`), 경고 0 · Unity 스크립트 변경 없음 (PC 꺼짐, U-10으로 미룸)
- 기준: PR #3 브랜치(`claude/project-thread-585f1t`, 미병합) 위에서 작업, PR #2(`task_phase4/5` 초안)를 병합해 게이트 표 갱신.
- 코드 변경:
  - **결정 9 — 누적 거리 회복:** `ApplyCleanDrivingRecovery`가 누적 무사고 거리 위의 회복률 경사(0km 25% → 10km 100%)를 적분. 구간을 잘게 나눠도 결과 동일(경로 독립). 시민 충돌로 거리 초기화되면 다음 회복이 실제로 느려짐.
  - **결정 1 — 유지 확인:** 시민·경찰 충돌은 점수 불변, 무사고 거리만 0.
  - **R05 검토 — 유지:** 가해자가 시민/경찰/하이스트 NPC면 PvP가 아님. 4개 역할 모두 테스트로 고정.
  - **결정 6 — 하이스트 자차 부분 보장:** `EvaluateRepairClaim(..., heistSelfDamageRepairCredits)` 추가(기본 0이라 기존 호출 동일). 보장 비율 **0.5** `[Prototype]`, 보장분만 일반 자기부담/상한, 나머지 전액 본인 부담(`HeistUncoveredCredits`).
  - **결정 7 — 체포 비용·악명:** `ArrestPenaltySchedule`(벌금 3,000 + 30×악명, 압류비 1,500; 이전 시뮬 1,500/800), 악명 상한 150(경찰 3단계 100보다 위), 일 12 감쇠(`ApplyDailyNotorietyDecay`).
  - **결정 8 — PvP:** +15/+30 그대로. 기본 회복 1.5 → 2.0/km, 일 10점 시간 감쇠(`ApplyDailyRiskDecay`, 사이클 감쇠 동일 적용).
  - **결정 10 — 가격대 배율:** 1.6/1.0/0.75/0.5 → **1.3/1.0/0.85/0.7**.
  - **결정 11 — 일 단위 청구:** 새 `InsuranceBillingService` — 일 청구 = 견적÷7일, 보관 25%, 미납 → 연체(보장 유지, 연체금 10%/일) → 3일 초과 실효(보장 0, 신규 청구 중단) → 완납 시 복구. 같은 날 중복 청구 없음.
  - `tools/EconomySim`: 후보 A(기존)/B/C(채택)/D, 페르소나 "20일차부터 자제" 추가, 비교표·회복 속도표 출력.
  - **PR #3 결함 수정:** `tools/EconomySim/EconomySim.csproj`가 Unity용 `.gitignore`(`*.csproj`)에 걸려 커밋되지 않아 새로 받은 저장소에서 빌드가 깨졌음 → csproj 추가 + `.gitignore` 예외 `!/tools/*/*.csproj`.
- 비교 결과(채택 C, 자세히는 보고서): 하이스트÷안전 수익 1.69 → 1.15, 하이스트 악명 최고 535 → 138, 체포 1회 2,300 → 약 5,300, 위험도 200에서 GT-50 Extreme 탈출 7일 → 3일. 계속 공격하는 PvP는 여전히 Extreme(가중치 유지 결정대로).
- 문서: `AGENT_SPEC.md`(HEIST-01·POLICE-01·INS-01/02·이벤트 표·§5 레지스트리에 AGREED 2026-12-16 표기, 수치는 DEFERRED 유지), `NETWORK_DECISION_MEMO.md` §0 결정 결과, `task_phase4.md`/`task_phase5.md` 게이트 표, `economy_sim_report.md` 전면 갱신.
- 하지 않은 것: 보험 정책 상태(연체·실효)의 세이브 저장, Unity 연결(U-10), 경찰 수치(미결정).


---

## Unity 후속 작업 (U-xx) — 2026-12-19 PC 연결 후

### U-01 — FWD/AWD 토크 PhysX 적용 + 4종 전환 + 외형 프리셋
- 상태: ✅ 완료 · PC 검증 `run_eval.ps1 -Label u01 -PlayModeSmoke` Stage 1~3 PASS(179/179, `consoleErrors=0`, `compilationFailed=False`) · Play Mode 로스터 스모크 **4/4 PASS**
- 코드 변경:
  - `UnityPhysxVehicleController`: 후륜 합계로 LSD를 다시 계산하던 부분을 없애고, core 솔버가 나눈 4륜 토크(`GetLastDriveTorqueNm`)를 그대로 PhysX 휠에 적용. 반사 엔진 관성도 `FrontTorqueShare`로 앞/뒤 분배(core와 동일). RWD는 같은 식이라 동작 동일.
  - `VehicleSimulationBridge.SwitchVehicleSpec / CycleRosterVehicle`: 새 `VehicleSimulation`을 만들고 PhysX 컨트롤러를 재초기화(콜라이더·질량·휠 위치가 새 스펙을 따름). 현재 프로필 유지, 손상·텔레메트리는 새로 시작. **시승 전환일 뿐 개러지 소유 기록은 바꾸지 않음**(구매·소유 연결은 U-02).
  - 전환 UI: `C` 키, 텔레메트리 HUD `Car [C]` 버튼, 개러지 허브 `< Prev Car / Next Car >` 줄(이름·구동방식·가격 표시).
  - `VehicleRosterVisualPreset`(신규): 차체 메시를 새 `BodyShell` 하위로 옮겨 스펙 치수 비율로 스케일, 휠 반지름 비율로 휠 스케일, 차종별 도색. `[Prototype / Non-Final — WORLD-CONTENT DEFERRED]`. 물리는 이 트랜스폼을 읽지 않음.
  - `RosterDriveSmokeTest`(신규, 에디터 전용·옵트인): `unity/Temp/blacktop_roster_smoke.flag`가 있으면 Play 시작 시 1회 실행(플래그 삭제) → Free Roam 진입 → 4대를 차례로 스폰 지점에서 4초 풀스로틀 → `[U-01 RosterSmoke]` 로그.
- PC 측정(4초 풀스로틀, 스트리트 프로필):

  | 차량 | 구동 | 속도 | 앞 토크 최대 | 뒤 토크 최대 |
  |---|---|---|---|---|
  | C-16 | FWD | 46.8 km/h | 1,740 Nm | 0 |
  | RS-30T | RWD | 88.6 km/h | 0 | 5,781 Nm |
  | H-45 | AWD | 77.1 km/h | 3,122 Nm | 4,312 Nm |
  | GT-50 | RWD | 105.2 km/h | 0 | 6,546 Nm |

- 참고: `-Recompile`과 `-PlayModeSmoke`를 같이 쓰면 재컴파일 직후 Play 요청에서 에디터 연결이 끊길 수 있음(EDITOR_CONNECTION_LOST, 코드 오류 아님). 다시 실행하면 PASS.
- 검증 못 함: 사람이 직접 운전한 주행감(C-16 출발이 느린 편 → T3-8 튜닝 영역).

### U-02 — 개러지 부품 상점·장착 UI + 실시간 반영 + 검차 연동
- 상태: ✅ 완료 · PC 검증 `run_eval.ps1 -Label u02 -PlayModeSmoke` Stage 1~3 PASS(**180/180**, `consoleErrors=0`) · Play Mode 부품 스모크 **6/6 PASS**
- 코드 변경:
  - F5 드로어에 `Parts Shop` 하위 탭(카탈로그 6종 구매 / 인벤토리 장착 / 장착품 해제, 효과 문구, `PartLoadoutSummary`). 장착·해제는 개러지 허브에서만(주행 중 차량 재구성 방지), 구매는 언제나 가능. 개러지 허브에 `Parts Shop` 버튼과 "검차 로드아웃" 줄 추가.
  - `Phase2DomainSessionController`: `PurchasePart / InstallPart / UninstallPart`(core `PartsShopService`), 초기화·세이브 로드·장착 변경 때 `SyncPartLoadoutToVehicle`. 검차가 장착 부품 최고 티어를 쓰고, 전술 가젯 랙이 있으면 불합격 사유 추가.
  - **결함 수정:** 초기 보유 차량 기록의 spec id가 `proto_rs30t_coupe`(로스터에 없는 id)였음 → 로스터 id `proto_coupe_rwd_30t`로 수정.
  - `VehicleSimulationBridge.ApplyOwnedPartLoadout`: `PartEffectComposer.ComposeSpec`로 차량을 제자리에서 재구성, 손상·타이어 마모는 세이브 로드와 같은 방식(`RestorePersistedCondition`, 균일 손상)으로 유지 → 부품 교체로 수리되지 않음. 시승 중인 다른 차에는 적용 안 함.
  - core: `ComposeSpec(..., includePartMassInBaseMass)` 옵션 추가(기본 false = 기존 동작). 셋업의 장착 질량 칸은 가젯 조합기가 매번 덮어쓰기 때문에 부품 질량은 스펙 질량에 넣음. 테스트 +1.
- PC 측정: Stage 2 터보 장착 시 최대 토크 510 → 638 Nm(×1.25), 로드아웃 티어 3, 10초 풀스로틀 155.1 → 162.9 km/h, 가젯 랙 장착 시 검차 불합격 사유에 랙 표시, 해제 후 510 Nm 복귀.
- 알려진 한계: 부품 변경 후 손상 시각 효과는 초기화되어 보임(수치 손상은 유지). 세이브 로드와 같은 기존 한계.

### U-03 — 진단 3계층 메뉴 (엔지니어 탭·개러지 허브·결과 화면)
- 상태: ✅ 완료 · PC 검증 `run_eval.ps1 -Label u03 -PlayModeSmoke` Stage 1~3 PASS(180/180, `consoleErrors=0`) · Play Mode 진단 스모크 **4/4 PASS**
- 코드 변경:
  - 엔지니어 탭(F4)이 core `DiagnosticsTierService`를 거침: ① 무료 NPC 진단(0 Cr) ② 비교 보고서(게임 크레딧 750 Cr, 잔액 부족이면 거부·미차감, 기준 스틴트 저장 전엔 버튼 비활성) ③ 유료 AI 엔지니어 버튼은 회색 "DISABLED (AI-BILLING DEFERRED)" — 누르면 오프라인 스텁 응답만 표시, 과금 0.
  - **결함 수정:** 이전에는 "Analyze Live Stint"가 기준 스틴트가 있으면 비교 보고서를 공짜로 같이 만들어 유료 계층을 우회했음 → 제거.
  - 결과 화면에 `ENGINEER DIAGNOSIS [F4]` 버튼, 개러지 허브 버튼 이름을 `Diagnosis [F4]`로 변경.
- PC 측정: 무료 진단 후 크레딧 2,000 그대로, 보고서 구매 후 1,250(−750, 지표 11개), 749 Cr에서 거부·미차감, 유료 AI `DisabledBillingDeferred`·billed 0.

### U-04 — 4구역 배치 + 구역별 프로필 전환 + 그립 표 + 미니맵·웨이포인트
- 상태: ✅ 완료 · PC 검증 `run_eval.ps1 -Label u04 -PlayModeSmoke` Stage 1~3 PASS(**181/181**, `consoleErrors=0`) · Play Mode 월드 스모크 **8/8 PASS**(2회 실행 모두)
- 배치 결정(프로토타입): 기존 원형 서킷을 옮기면 레이스·하이스트·경찰 좌표를 전부 바꿔야 해서, **서킷은 원점에 그대로 두고 구역 좌표를 씬에 맞춤**.
  - core `WorldZoneLayout.CreateRingCircuitPrototypeDistrict()`(신규, 기존 `CreatePrototypeDistrict`는 그대로): 서킷 블록 X·Z −240~240, 도심 북쪽(Z 240~640), 고속도로 동쪽(X 240~1040), 항만 남쪽(Z −640~−240), 나머지는 STREET_ACTION 오픈월드. 테스트 +1(링 전체가 서킷 블록 안, 북쪽 출구로 나가면 프로필 전환 정확히 1회).
- 씬(`PrototypeTrackBootstrap`): 지면 1800×1400m로 확장, 바깥 벽을 북·동·남 한 칸씩 열고 출구 도로 연결, 도심 6×5 블록(30m 도로, x=0 중앙 대로), 고속도로 800m 직선 + 교차로 + 가드레일, 항만 자갈 바닥(그립 0.82) + 컨테이너 더미. 그립 태그는 `SurfaceGripTable` 값을 씀(잔디 0.65, 항만 0.82, 아스팔트 1.0).
- `WorldZoneRuntime`(신규): 매 물리 스텝 `WorldZoneTracker.Update`, **자유 주행일 때만** 프로필이 바뀌는 전환에서 `SwitchToZoneProfile` 호출. 게임 모드 중에는 모드가 정한 프로필 유지(불법 레이스·하이스트는 링 위에서 STREET_ACTION). Tab 수동 전환은 다음 구역 전환까지 유지. 오른쪽 아래 미니맵(구역·차량·웨이포인트), `N` 키로 구역 중심 웨이포인트 순환·거리 표시.
- PC 측정: 순간이동으로 4구역 판정·프로필 모두 일치(서킷만 COMPETITIVE·니트로 금지), 항만 바퀴 그립 0.82, 링(0,200)에서 북쪽으로 7초 주행 → (−8, 333) 도심 진입·STREET_ACTION 전환, 새 맵에서 불법 레이스·하이스트·공식 레이스 모두 시작·진행 확인, Play Mode 시작 2.3초(추가 지오메트리로 인한 지연 없음).
- 참고: 에디터가 백그라운드이고 "Run In Background"가 꺼져 있으면 Play Mode 루프가 멈춰 자동 확인·캡처가 멈출 수 있음. 에디터/프로젝트 설정 변경이라 손대지 않음(켜면 무인 확인이 안정적).
- 알려진 한계: 자유 주행을 링 위 스폰에서 시작하면 처음엔 STREET_ACTION 그대로(전환은 구역이 바뀔 때만). 블록아웃이라 건물·컨테이너는 단순 박스.
