# Blacktop Syndicate — 무인 실행 명세 (`RUN_SPEC.md`)

**작성:** 2026-12-15 (UTC) · **기준 커밋:** `main` `3fe0c95` · **실행 브랜치:** `claude/project-thread-585f1t`  
**로드맵 출처:** [`docs/task_phase3.md`](./task_phase3.md) (main), Phase 4/5 초안은 PR #2 (`claude/project-thread-nynvat`, 미병합)  
**결과 기록:** [`docs/RUN_LOG.md`](./RUN_LOG.md) — 사용자는 실행이 끝난 뒤 이 로그 하나만 읽으면 된다.

---

## 0. 실행 규칙 (모든 task 공통)

1. **순서대로 실행:** 아래 표의 `R01 → R12` 순서. 앞 task가 실패하면 의존하는 task만 건너뛰고 나머지는 계속한다.
2. **클라우드에서 할 수 있는 것만 한다:** 순수 C# `core/` (`netstandard2.1`, `noEngineReferences: true`)와 `tests/` xUnit, `tools/` 콘솔, `docs/`.
   - **Unity 스크립트(`unity/Assets/...`)는 이번 실행에서 수정하지 않는다.** 클라우드에는 Unity 에디터·`UnityEngine` 어셈블리가 없어 컴파일 검증이 불가능하고, 깨진 스크립트는 프로젝트 전체 컴파일을 막는다. 각 task의 Unity 측 작업은 `U-xx` 후속 항목으로 명세만 남긴다.
3. **검증 기준 (task마다):** `dotnet test -c Release -warnaserror` 전부 통과 + 기존 102개 회귀 0건 + `ArchitectureGuardrailTests` 통과(`core/`에 `UnityEngine` 0건).
4. **Unity `.meta`:** `core/`는 Unity UPM 로컬 패키지이므로 새 `.cs`·새 폴더마다 `.meta`(무작위 GUID)를 함께 커밋한다 (기존 Phase 2 커밋 관례).
5. **`DEFERRED` 항목은 승격하지 않는다.** 새 상수는 모두 `[Prototype / Non-Final — <ID> DEFERRED]` 주석. 결정이 필요한 task는 건너뛰고 RUN_LOG의 "결정 대기"에 적는다.
6. **브랜치·PR:** 이 세션은 지정 브랜치 하나(`claude/project-thread-585f1t`)에만 push할 수 있으므로, task마다 **커밋 1개(필요 시 2개)** 를 쌓고 PR 하나(초안)로 묶는다. 커밋 메시지 머리에 `[R0x]`를 붙여 task 단위로 리뷰·cherry-pick 할 수 있게 한다. **`main`에는 아무것도 병합하지 않는다.**
7. **기록:** task가 끝날 때마다 RUN_LOG에 상태(✅ 완료 / ⏭ 건너뜀 / ❌ 실패), 커밋, 추가 테스트 수, 검증한 것, 검증 못 한 것(Unity), 결정 대기 사항을 적는다.

---

## 1. 실행 순서 요약

| 순번 | 로드맵 | 제목 | 범위 | 의존 | 판정 |
|---|---|---|---|---|---|
| R00 | — | 명세·로그 작성 | `docs/` | — | 실행 |
| R01 | T3-3 | 차량 로스터 4종 + 구동방식(FWD/RWD/AWD) | `core/Physics`, `core/Domain/Garage` | — | 실행 |
| R02 | T3-4 | 부품 상점·인벤토리·장착/해제·영속화 | `core/Domain/Garage`, `core/Persistence` | R01 | 실행 |
| R03 | T3-10 | 진단 3계층(무료/게임머니/유료 AI 인터페이스) 경계 | `core/Diagnostics` | — | 실행 (`AI-BILLING`은 스텁만) |
| R04 | T3-1 | 오픈월드 구역 레지스트리·노면 그립·프로파일 전환 | `core/World` | — | 실행 (`WORLD-CONTENT` 상수 표기) |
| R05 | T3-2 | 시민 NPC 트래픽 레인 스케줄러 + 보험 불변식 | `core/World`, `tests/` | R04 | 실행 |
| R06 | T3-5 | 악명 단계별 경찰 전술 계획 + 스파이크 스트립 휠 손상 | `core/Domain/Police`, `core/Physics` | R04 | 실행 (`POLICE-EDGE` 상수 표기) |
| R07 | T3-6 | 다단계 하이스트 2종 상태기계 | `core/Domain/Heist` | R05, R06 | 실행 |
| R08 | T3-9 | 루프백 서버 권한 도메인 하네스 | `core/Network` (신규) | — | 실행 (`NETWORK` 상수 표기, 전송 계층 없음) |
| R09 | T3-11 | Phase 3 core 통합 테스트 + 문서 상태 갱신 | `tests/`, `docs/` | R01–R08 | 실행 (Unity 게이트 제외) |
| R10 | T4-11 | 헤드리스 경제·보험 밸런스 시뮬레이터 | `tools/EconomySim` (신규) | R01, R02 | 실행 (결정 근거 자료만) |
| R11 | T4-10 | 레이스 결과 기록 (랭킹 산정 없음) | `core/Domain/Race` | — | 조건부 (아래 참고) |
| R12 | T4-1 | 네트워크 토폴로지 결정 메모 | `docs/` | R08 | 실행 (문서만, 결정은 사용자) |
| — | T3-7 | 정식 UI·URP 라이트·노면 오디오 | Unity 전용 | — | **건너뜀** (Unity 전용) |
| — | T3-8 | 2-프로파일 PhysX 정밀 튜닝 | Unity 전용 | — | **건너뜀** (실주행 피드백 필요) |
| — | T4-2 ~ T4-9, T4-12 | 네트워크 본구현·협동/PvP·월드 확장 | — | `NETWORK` 등 | **건너뜀** (Phase 4 결정 게이트 미결) |
| — | T5-1 ~ T5-12 | 베타·출시 준비 | — | Phase 4 | **건너뜀** (Phase 4 미완 + 결정 게이트) |

---

## 2. Task 상세

### R01 — 차량 로스터 4종 + 구동방식 (`T3-3` core 부분)
- **범위**
  - `DrivetrainLayout { FrontWheelDrive, RearWheelDrive, AllWheelDrive }`와 `FrontTorqueShare`(AWD 전륜 배분)를 `VehicleSpec`에 **선택 인자**로 추가 (기본값 RWD → 기존 `RS-30T`·테스트 동작 불변).
  - `PowertrainAndBrakeSolver`가 구동방식에 따라 구동 토크·반사 관성을 전/후 액슬에 배분 (FWD=전륜, AWD=배분비, RWD=기존 경로 그대로).
  - `PrototypeVehicleCatalog`에 3종 추가: 저가 FWD 입문 쿠페, 중량 AWD 하이스트 SUV, 고출력 RWD 트랙 GT. 기존 `RS-30T` 유지.
  - `VehicleRosterCatalog`: 차량별 가격대(`VehiclePriceBand`), 기준가, 무사고 회복 배율(`VehiclePriceBandRecoveryScale`), 스펙 팩토리 매핑. 수치는 `[Prototype / Non-Final — PHYS-MODEL / WORLD-CONTENT / INS-FORMULA DEFERRED]`.
- **수락 검사 (xUnit)**
  - 4종 모두 생성 가능, ID 고유, 구동방식이 FWD/RWD/AWD를 모두 포함.
  - FWD 차량은 가속 시 전륜만 구동 토크, RWD는 후륜만, AWD는 양 액슬 모두 > 0.
  - 4종을 각각 같은 직선 시뮬레이션으로 굴렸을 때 결정론적이고 전진함.
  - 같은 위험도 계정에서 차량별 보험료/자기부담 상한이 기준가에 비례해 달라짐.
  - 저가 차량의 무사고 회복량 > 고가 차량 (같은 거리).
  - 기존 102개 테스트 회귀 0건.
- **Unity 후속 (`U-01`)**: `UnityPhysxVehicleController` 구동방식별 토크 배분, 4종 절차적 외형 프리셋, 차량 전환 UI → Play Mode 주행 확인.

### R02 — 부품 상점·인벤토리·장착/해제·영속화 (`T3-4` core 부분)
- **범위**
  - `AftermarketPartCatalog`: 터보 키트, 브레이크, 세미슬릭 타이어, 경량 플라이휠, (가젯 마운트) — 가격, 장착 슬롯, 스펙/세팅 보정치, 검차 영향(공식 레이스 허용 여부/등급 영향).
  - `PartsShopService`: 구매(크레딧 차감·잔액 부족 거부), 인벤토리, 장착(슬롯 중복 교체 규칙), 해제(인벤토리로 반환), 압류 차량 거부.
  - `PartEffectComposer`: 장착 부품 목록 → 유효 `VehicleSpec`/`VehicleSetup` (토크·브레이크·마찰·관성 보정). 원본 불변.
  - 폐차 시 애프터마켓 부품 → 인벤토리 복귀, 순정은 회수 불가 (`ReliefGrant`는 순정 이식 차단) — 기존 `GarageRecoveryAndReliefService` 규칙 재사용.
  - `GaragePersistenceSerializer`에 인벤토리 직렬화 추가 (**구 포맷 세이브도 읽을 수 있어야 함**).
- **수락 검사**: 구매→장착→유효 스펙 변화→해제→재장착 루프, 잔액 부족 거부, 압류 차량 장착 거부, 폐차 시 애프터마켓만 회수, `ReliefGrant` 순정 이식 불가 유지, 영속화 왕복 + 구 포맷 호환, 검차 영향이 `RaceScrutineeringAndResultService` 규칙과 충돌하지 않음.
- **Unity 후속 (`U-02`)**: 개러지 상점/장착 UI, 장착 결과를 `UnityPhysxVehicleController`에 반영.

### R03 — 진단 3계층 경계 (`T3-10` core 부분)
- **범위**
  - `DiagnosticsTierService`: ① 무료 NPC 진단(비용 0) ② 게임머니 비교 보고서(`PlayerGarageState.Credits` 차감, 잔액 부족 거부) ③ 유료 AI 상담 요청.
  - `IPaidAiEngineerAdvisor` 인터페이스: 입력은 **오직 `PlayerObservableTelemetryBundle`** (타입 시그니처로 강제). `OfflinePaidAiEngineerAdvisorStub`: 항상 "비활성(AI-BILLING DEFERRED)" 응답, 과금 없음.
- **수락 검사**: 무료 진단 크레딧 불변, 비교 보고서 크레딧 차감, 유료 인터페이스의 공개 메서드 파라미터 타입이 번들 외에는 원시 문자열/옵션뿐임을 리플렉션 테스트로 확인, 스텁이 비공개 물리 상수를 내보내지 않음.
- **결정 대기**: `AI-BILLING` (가격·토큰 팩·공급자) — 손대지 않음.

### R04 — 오픈월드 구역 레지스트리 (`T3-1` core 부분)
- **범위**
  - `WorldZoneKind { UrbanGrid, HighwayInterchange, PortContainerYard, OfficialCircuit }`, `WorldZoneDefinition`(경계 AABB, 기본 노면 그립, 세션 타입, 물리 프로파일 ID).
  - `SurfaceGripTable`: 아스팔트 1.0, 항만 콘크리트/자갈 0.82, 잔디 0.65 (`[Prototype — WORLD-CONTENT / PHYS-MODEL DEFERRED]`).
  - `WorldZoneTracker`: 차량 위치 → 현재 구역, 구역 전환 시 `ZoneTransition`(이전/다음 구역, 프로파일 전환 필요 여부) 반환. 서킷 진입 → `COMPETITIVE`, 복귀 → `STREET_ACTION`. 경계 히스테리시스로 떨림 방지.
- **수락 검사**: 4구역 판정, 서킷 진입/이탈 시 프로파일 전환 1회씩, 경계 진동 시 중복 전환 없음, 구역 밖 위치는 기본(오픈월드) 처리.
- **Unity 후속 (`U-04`)**: 멀티 구역 씬·도로 타일, `UnitySurfaceGripTag` 연결, 미니맵/웨이포인트, 구역 전환 시 프로파일 주입.

### R05 — 시민 NPC 트래픽 (`T3-2` core 부분)
- **범위**
  - `CivilianTrafficScheduler`: 레인 폴리라인 목록 + 목표 대수(6~10) → 스폰 슬롯, 플레이어에서 멀어진 차량 재활용(리사이클) 계획. 결정론적(시드).
  - 시민 NPC 충돌 불변식 테스트: `ActorRole.CivilianNpc` 대상 충돌을 여러 번 적용해도 `InsuranceRiskScore == 0`, 무사고 거리 초기화는 발생.
- **수락 검사**: 목표 대수 유지, 재활용 거리 규칙, 같은 시드 → 같은 결과, 보험 불변식.
- **Unity 후속 (`U-05`)**: 경량 PhysX 시민 차량 프리팹·스폰, Play Mode `consoleErrors=0`.

### R06 — 경찰 전술 & 스파이크 스트립 (`T3-5` core 부분)
- **범위**
  - `PoliceTacticsPlanner`: `street_notoriety` → 1~3단계, 단계별 투입 대수 상한·추격 속도 배율·허용 전술(`Roadblock`, `SpikeStrip`, `PitManeuver`). 모두 `POLICE-EDGE DEFERRED` 표기.
  - `VehicleDamageModel.ApplyWheelPuncture(wheel, severity)` (또는 동등 API): 해당 휠 손상 즉시 누적 → 임계 초과 시 기존 탈락 규칙 연계. 기존 충격 경로는 변경하지 않음.
  - `SpikeStripContactResolver`: 스트립 선분과 휠 접지점 교차 → 펑처 대상 휠 목록.
- **수락 검사**: 단계 경계값, 단계별 전술 집합 단조 증가, 스파이크 통과 시 해당 휠만 손상, 반복 통과 시 휠 탈락, 해당 휠 그립/거동 변화가 시뮬레이션에서 관측됨.
- **Unity 후속 (`U-06`)**: 차단벽·스트립 프리팹, PIT AI, 휠 탈락 시각화 확인.

### R07 — 다단계 하이스트 2종 (`T3-6` core 부분)
- **범위**
  - `MultiStageHeistRuntime`: 단계 목록(`Intercept`, `Immobilize/Hook`, `Escape`, `Deliver`) 상태기계, 단계별 성공/실패 조건, 완료 시 보상·악명 정산(`PursuitEncounterService`/`StreetNotorietyState` 연계).
  - 미션 정의 2종: 현금수송차 탈취, 유조 트레일러 견인 납품(테더 연결 상태를 입력으로 받음).
  - 하이스트 NPC 타격 → 보험 위험도 변화 0 (테스트).
- **수락 검사**: 정상 완주 단계 전이, 각 단계 실패 경로, 견인 해제 시 견인 단계 실패/재시도 규칙, 보상 1회만 지급, 보험 불변식.
- **결정 대기**: 하이스트 중 자차 보험 보장(`INS-POLICY`) — 적용하지 않음.
- **Unity 후속 (`U-07`)**: 미션 씬 배치, 안전가옥 트리거, Play Mode 완주.

### R08 — 루프백 서버 권한 도메인 하네스 (`T3-9` core 부분)
- **범위**
  - `core/Runtime/Network/`: `ClientInputCommand`, `ServerAuthorityDomainHost`(클라이언트는 입력/주장만 보냄, 서버가 `FactEventBus`에 사실을 발행하고 `ICollisionIntentEvaluator`·`InsuranceDomainService`·`PursuitEncounterService`로 판정), `LoopbackTransport`(메모리 큐, 인위적 지연 틱).
  - 클라이언트가 보낸 "피해 주장"은 서버가 관측한 충돌 사실 없이는 무시.
  - 시나리오: 비참가자 고의 방해(`AggravatedIllegalRaceDisruption`) 가중, 참가자 간 레이싱 접촉(`AccidentalOrMutualRacing`) 무가중, 다인 경찰 배분.
- **수락 검사**: 위 3시나리오 + 위조 주장 거부 + 지연 순서 보장.
- **결정 대기**: `NETWORK` (토폴로지·전송 계층·인원) — R12 메모로 제출만.

### R09 — Phase 3 core 통합 (`T3-11` core 부분)
- **범위**: R01–R08을 한 시나리오로 엮는 통합 테스트 1~3개(구매→장착→구역 이동→경찰 단계→하이스트 완주→정산→세이브 왕복), `docs/HANDOFF.md`와 `docs/task_phase3.md`에 core 부분 완료/Unity 잔여를 표시 (체크박스는 Unity 검증 전이므로 `[~]` 부분 완료 표기).
- **검증 못 함**: `scripts/run_eval.ps1 -PlayModeSmoke -CaptureGameView` (PC 필요).

### R10 — 경제·보험 밸런스 시뮬레이터 (`T4-11`)
- **범위**: `tools/EconomySim/` .NET 8 콘솔(`core/` 참조, 솔루션 추가). 플레이어 페르소나(안전 운전/공격적 PvP/하이스트 중심) × 차량 4종 × N일 시뮬레이션 → 크레딧·위험도·보험료 추이 CSV/Markdown. 결과 리포트 `docs/economy_sim_report.md`.
- **수락 검사**: 빌드 경고 0, 같은 시드 → 같은 출력, 스모크 xUnit 1개.
- **주의**: **공식을 바꾸지 않는다.** 현재 프로토타입 상수의 결과만 보여 주는 결정 근거 자료.

### R11 — 레이스 결과 기록 (`T4-10`, 조건부)
- **실행 조건**: 기존 `RaceScrutineeringAndResultService`에 결과 기록이 이미 없을 때만. 순위·레이팅 계산은 넣지 않는다(`RACE-RANK` DEFERRED). 결과 이력 저장 + 랩타임 원자료만.
- **수락 검사**: 기록 추가·조회·영속화 왕복, 정렬/점수 API가 존재하지 않음.

### R12 — 네트워크 토폴로지 결정 메모 (`T4-1` 문서 부분)
- **범위**: `docs/NETWORK_DECISION_MEMO.md` — 전용 서버 권한 / 호스트-클라이언트 / 결정론 롤백 3안 비교표, 후보 전송 계층(NGO, Netcode for Entities, 서드파티) 라이선스·호스팅 비용(웹 조사, 출처·날짜), R08 하네스로 확인된 점, **사용자가 골라야 할 질문 목록**. 측정 스파이크(대역폭·RTT)는 Unity 필요 → 후속.

---

## 3. 이번 실행에서 하지 않는 것

- `main` 병합, PR #2 수정, 기존 브랜치 삭제.
- Unity 스크립트·씬·프리팹 수정, Unity CLI 실행.
- `DEFERRED` 항목(`INS-FORMULA`, `INS-POLICY`, `RACE-RANK`, `PHYS-MODEL`, `POLICE-EDGE`, `ABUSE-DETECTION`, `NETWORK`, `WORLD-CONTENT`, `AI-BILLING`)의 확정.
