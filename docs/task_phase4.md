# Blacktop Syndicate — Phase 4 로드맵 (`task_phase4.md`)

**작성 시점:** 2026-12-16 · **기준 브랜치:** `main` (`3fe0c95` — Phase 3 로드맵 추가, Phase 3 태스크 전부 미착수)  
**선행 조건:** Phase 3 (`T3-1` ~ `T3-11`) 완료 및 `phase3-complete` 3단계 하드 게이트 `PASS`  
**정본 문서:**
- AI 에이전트 설계 계약서 (v1.5): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 사람용 기획서 (v1.5): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- 세션 핸드오프: [`docs/HANDOFF.md`](./HANDOFF.md)
- Phase 3 로드맵: [`docs/task_phase3.md`](./task_phase3.md)
- 다음 단계: [`docs/task_phase5.md`](./task_phase5.md)

**검증 기준선 (작성 시점 `main`):**
- **본판 엔진 (`PRODUCTION-ENGINE`):** **AGREED (`Unity 6`)** — PhysX 하이브리드(v1.5), 도메인 규칙·파손 모델은 `core/` 유지
- **Stage 1 정적 아키텍처 가드레일:** **PASS**
- **Stage 2 헤드리스 `.NET` Release 빌드 + xUnit:** **PASS (`102/102`)**
- **Stage 3 Unity CLI (`com.unity.pipeline`) 게이트:** **PASS**

> **이 문서의 성격:** Phase 4/5는 아직 사용자와 범위가 합의되지 않은 **초안 로드맵**이다. `[추정]` 표시는 기존 문서에 근거가 없고 작성자가 추론한 범위·수치·기술 선택이다. 착수 전에 사용자 확인을 받아 확정한다.

---

## 1. Phase 4 목표 요약

Phase 3는 싱글 플레이 오픈월드(4구역 맵·트래픽·로스터 4종·상점·경찰 전술·다단계 하이스트 2종·정식 UI)와 **멀티플레이어 권한 프로토타입(`T3-9`)**까지를 다룬다. Phase 3이 의도적으로 남겨 두는 것은 다음과 같다:

- 프로토타입(2클라이언트/루프백)을 넘어서는 **실제 온라인 세션**, 서버 권한 동기화, 서버 측 영속화
- **협동(2~4인) 차량 액션 하이스트**와 오픈월드 PvP 보험위험도의 실시간 운영
- 4구역을 넘는 **월드 콘텐츠**(산길·외곽, 날씨/낮밤, 사업·부동산)
- 공식/불법 레이스의 **이벤트·시즌 구조** (랭킹 알고리즘은 여전히 보류)
- 보험·경제 수치를 사용자가 결정할 수 있게 해 주는 **밸런스 시뮬레이션 근거 자료**

따라서 **Phase 4 = "온라인 오픈월드 알파"** `[추정]`로 정의하고, 다음 5개 축으로 구성한다:

1. **네트워크 본구현 (`Track A`, `NETWORK`):** 토폴로지 결정 자료 → 서버 권한 차량 동기화 → 서버 측 도메인 호스트·영속화 → 세션/로비
2. **협동·PvP 온라인 플레이 (`Track B`, `HEIST-01`, `INS-01`, `POLICE-02`):** 협동 하이스트, 실시간 PvP 보험위험도, 다인 경찰 배분
3. **월드 콘텐츠 확장 (`Track C`, `WORLD-CONTENT`):** 신규 구역·날씨/낮밤·사업/부동산
4. **레이스 이벤트 & 경제 밸런스 근거 (`Track D`, `RACE-01/02`, `INS-02`):** 레이스 이벤트 캘린더, 헤드리스 경제/보험 시뮬레이터
5. **통합 검증 (`Track E`):** 다중 클라이언트 자동화 E2E 및 하드 게이트

> **원칙:**
> - 모든 `DEFERRED` 항목(`INS-FORMULA`, `INS-POLICY`, `RACE-RANK`, `PHYS-MODEL`, `POLICE-EDGE`, `ABUSE-DETECTION`, `NETWORK`, `WORLD-CONTENT`, `AI-BILLING`)은 Phase 4에서도 **사용자의 명시적 결정 없이 `AGREED`로 승격하지 않는다** (`AGENT_SPEC.md` §0-2). 프로토타입 상수는 `[Prototype / Non-Final — ... DEFERRED]`로 표기한다.
> - `core/`의 `noEngineReferences: true` 및 단방향 `Fact Event` 원칙(`ARCH-01`)을 유지한다. 서버 측 도메인 판정도 동일한 `core/` 서비스를 재사용한다.
> - `PRODUCTION-ENGINE`은 `Unity 6` PhysX 하이브리드로 확정되어 있으며 재논의하지 않는다.

---

## 2. 착수 전 사용자 결정 게이트 (`DEFERRED` → 결정 필요)

아래 항목은 Phase 4 태스크가 **프로토타입 가정으로는 진행 가능하지만, 알파 출시 품질로 마감하려면 사용자 결정이 필요한** 보류 사항이다. 각 태스크는 결정 전까지 가정값을 `[Prototype / Non-Final — ... DEFERRED]`로 표기하고, 결정을 돕는 비교 자료(메모·벤치마크·시뮬레이션 결과)를 산출물로 남긴다.

| 결정 ID | 관련 태스크 | 결정해야 할 내용 | 상태 (2026-12-16 사용자 결정) |
|---|---|---|---|
| `NETWORK` | `T4-1` ~ `T4-5` | 동시 접속 인원, 서버 권한/동기화 토폴로지(전용 서버 vs 호스트), 안티치트 범위 | **AGREED 2026-12-16:** 전용 서버 권한, 세션당 8인, 스파이크 전송 계층 Unity Netcode 7.2, 무료 티어 호스팅으로 시작, 서버 권한 + 입력/속도/순간이동 타당성 검사. 검사 임계값·유료 호스팅 업체는 DEFERRED |
| `ABUSE-DETECTION` | `T4-5`, `T4-7` | 충돌 직전 윈도우 길이, `ICollisionIntentEvaluator` 임계값, 반복 방해 가중치 | DEFERRED — Phase 2 `PrototypeCollisionIntentEvaluator` 상수 유지 (R05: NPC 가해는 PvP로 분류하지 않음, 유지) |
| `POLICE-EDGE` | `T4-7` | 동률 악명, `P < N` 배분, 추격 합류/분리 반경, 수색 타이머 | 일부 AGREED 2026-12-16: 악명 상한·감쇠 도입, 체포 벌금·압류비 상향 (수치는 프로토타입). 나머지 DEFERRED |
| `INS-FORMULA` / `INS-POLICY` | `T4-7`, `T4-11` | 위험도 가중치, 회복 공식, 청구 기준일, 하이스트 자차 보장 | 방향 AGREED 2026-12-16: 게임 내 1일 단위 청구, 하이스트 자차 부분 보장, 누적 무사고 거리 기반 회복, 가격대 배율 폭 축소, PvP +15/+30 유지 + 회복 가속/감쇠. 수치는 DEFERRED (`docs/economy_sim_report.md` 채택안 C) |
| `RACE-RANK` | `T4-10` | 공식/불법 레이스 랭킹 알고리즘, `safety_rating` 공식 | **AGREED 2026-12-16 (Phase 4):** 결과·랩타임 **나열만**, 순위 산정 없음. 알고리즘 자체는 DEFERRED |
| `WORLD-CONTENT` | `T4-8`, `T4-9` | 맵 규모, 구역 수, 사업/부동산 종류, 하이스트 스크립트 | **AGREED 2026-12-16 (Phase 4):** 구역 2개 추가, 사업 1종, 안전가옥 부동산 1종 |

---

## 3. Phase 4 태스크 백로그 (`[ ]`)

### Track A — 네트워크 본구현 (`NETWORK`, `ARCH-01`)

#### [ ] `T4-1`: 네트워크 토폴로지 비교 스파이크 & 결정 메모
- **소유 영역:** `docs/` (신규 `docs/NETWORK_DECISION_MEMO.md`), `unity/Assets/Scripts/Runtime/Network/` (스파이크 전용)
- **연관 규약 / DEFERRED:** `ARCH-01` / `NETWORK`
- **구현 항목:**
  - `T3-9` 프로토타입을 기반으로 **전용 서버 권한 vs 호스트-클라이언트 vs (옵션) 결정론 롤백** 3안을 동일 시나리오(8대 주행 + V2V 충돌 + `SpringJoint` 테더 1쌍)로 측정 `[추정]`
  - 측정 항목: 대역폭(kbps/클라이언트), 150ms RTT·2% 패킷 손실에서 체감 위치 오차, PhysX 비결정성으로 인한 서버-클라이언트 발산량, 서버 CPU 비용
  - 후보 전송 계층(`Unity Netcode for GameObjects` / `Netcode for Entities` / 서드파티) 라이선스·호스팅 비용 비교 — 웹 조사 결과는 출처와 날짜를 함께 기록
- **완료 조건(DoD):**
  - 결정 메모가 PR로 제출되고, 사용자가 `NETWORK` 토폴로지를 선택(또는 보류 유지)한 결과가 `AGENT_SPEC.md` §5에 반영됨. **사용자 결정 전에는 `T4-2` 이후 작업이 가정값 표기로만 진행됨**

#### [ ] `T4-2`: 서버 권한 PhysX 차량 동기화 & 클라이언트 예측/보정
- **소유 영역:** `unity/Assets/Scripts/Runtime/Network/`, `unity/Assets/Scripts/Runtime/UnityPhysxVehicleController.cs`
- **연관 규약 / DEFERRED:** `ARCH-01`, `PHYS-01` / `NETWORK`, `PHYS-MODEL`
- **구현 항목:**
  - 서버가 `UnityPhysxVehicleController`의 권한 상태(위치·자세·속도·휠 상태·`VehicleDamageSnapshot` 요약)를 소유하고, 클라이언트는 입력(`InputFrame`)만 전송
  - 로컬 플레이어 차량 예측 + 서버 스냅샷 기반 부드러운 보정, 원격 차량 보간(스냅샷 버퍼 100~150ms `[추정]`)
  - 탈락 파츠·데브리(`VehicleDebrisMarker`)는 **시각 전용 로컬 시뮬레이션**으로 유지하고 서버는 탈락 이벤트만 복제 (게임플레이 판정에 영향 없음)
  - `SpringJoint` 테더 연결/해제·장력 상태 서버 권한 복제
- **완료 조건(DoD):**
  - 150ms RTT·2% 손실 조건에서 8대 주행·충돌·테더 견인 시 로컬 체감 텔레포트 없이 동작, 서버 판정 결과가 모든 클라이언트에서 일치

#### [ ] `T4-3`: 서버 측 도메인 호스트 & 서버 영속화 (`FactEventBus` 서버 이전)
- **소유 영역:** `core/Runtime/Network/`, `core/Runtime/Persistence/`, 신규 서버 빌드 타깃(헤드리스 Unity 서버 또는 `.NET` 도메인 서비스 `[추정]`)
- **연관 규약 / DEFERRED:** `ARCH-01`, `INS-01`, `POLICE-01/02`, `VEHICLE-01` / `NETWORK`
- **구현 항목:**
  - `FactEventBus`, `ICollisionIntentEvaluator`, `PursuitEncounterService`, `InsuranceDomainService`, `GarageRecoveryAndReliefService`, `RaceScrutineeringAndResultService`, `HeistMissionRuntime`을 **서버에서만** 실행하고, 클라이언트는 결과 상태만 수신
  - `GaragePersistenceSerializer` JSON을 플레이어 계정 단위 서버 저장소로 이전(저장소 기술은 `T4-1` 결정 메모에서 비교) — 스키마 버전 필드 추가, 로컬 `garage_save.json` → 서버 계정 1회 이관 경로 제공
  - 클라이언트가 보험위험도·악명·크레딧·부품 인벤토리를 직접 변경하는 경로 0건
- **완료 조건(DoD):**
  - 클라이언트 변조(로컬 크레딧/부품 수정) 시도가 서버에서 무시됨을 테스트로 확인, `core/` `noEngineReferences: true` 유지, 기존 xUnit 전부 통과

#### [ ] `T4-4`: 세션·로비·오픈월드 인스턴스 & 매치 진입 흐름
- **소유 영역:** `unity/Assets/Scripts/Runtime/Network/`, `unity/Assets/Scripts/Runtime/GameSessionFlowController.cs`
- **연관 규약 / DEFERRED:** `PHYS-01`, `RACE-01/02` / `NETWORK`
- **구현 항목:**
  - 오픈월드 인스턴스(공유 `STREET_ACTION`) 접속, 친구/크루 초대, 공식 레이스(`COMPETITIVE`) 로비·검차 대기열, 불법 레이스 즉석 개최 흐름
  - 공식 레이스 진입 시 세션 단위 `COMPETITIVE` 프로파일 주입·복귀 시 `STREET_ACTION` 복원이 **서버 권한**으로 일관되게 적용
  - 접속 끊김·재접속 시 차량/미션/추격 상태 복구 규칙 (추격 중 이탈 처리는 `POLICE-EDGE` 가정값으로 표기)
- **완료 조건(DoD):**
  - 4클라이언트가 오픈월드 합류 → 공식 레이스 로비 → 레이스 → 오픈월드 복귀를 끊김 없이 완료, 재접속 후 개러지 상태 일치

#### [ ] `T4-5`: 서버 검증 기반 기초 안티치트 & 충돌 고의성 로그
- **소유 영역:** `core/Runtime/Network/`, `core/Runtime/Domain/Insurance/`
- **연관 규약 / DEFERRED:** `ARCH-01`, `INS-01` / `NETWORK`, `ABUSE-DETECTION`
- **구현 항목:**
  - 입력·속도·위치 변화량 서버 측 타당성 검사(물리적으로 불가능한 가속/순간이동 감지) — 임계값은 `[Prototype / Non-Final — NETWORK DEFERRED]`
  - 모든 V2V 충돌 판정(`AccidentalOrMutualRacing`, PvP 고의 공격, `AggravatedIllegalRaceDisruption`)에 대해 직전 운동학 윈도우·판정 근거를 서버 로그로 남겨 `ABUSE-DETECTION` 결정 자료로 활용
- **완료 조건(DoD):**
  - 속도 핵/텔레포트 시뮬레이션 입력이 서버에서 거부되고, 충돌 판정 로그가 재현 가능한 형식으로 내보내짐

---

### Track B — 협동·PvP 온라인 플레이 (`HEIST-01`, `INS-01`, `POLICE-01/02`)

#### [ ] `T4-6`: 협동 차량 액션 하이스트 (2~4인 역할 분담)
- **소유 영역:** `core/Runtime/Domain/Heist/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `HEIST-01`, `POLICE-02`, `INS-01` / `WORLD-CONTENT`, `INS-POLICY`
- **구현 항목:**
  - `T3-6` 하이스트 2종을 협동 버전으로 확장: 역할 예시 — 저지(블로커), 견인(윈치/작살 테더), 교란(EMP/연막), 운반 `[추정]`
  - 보상 분배 규칙과 하이스트 중 자차 손상 비용 처리 — **부분 보장 AGREED (2026-12-16)**, 비율은 `INS-POLICY DEFERRED` (프로토타입 0.5, `EvaluateRepairClaim(heistSelfDamageRepairCredits)`)
  - 하이스트 목표/호위 NPC 충돌은 어떤 참가자에게도 `insurance_risk_score`를 올리지 않음 (`HEIST-01`)
- **완료 조건(DoD):**
  - 2인 및 4인 구성으로 하이스트 시작 → 단계 전이 → 안전가옥 완수 → 보상 분배까지 온라인 완주, 보험위험도 변화 0 확인

#### [ ] `T4-7`: 온라인 다인 추격(`POLICE-02`) & 실시간 PvP 보험위험도 운영
- **소유 영역:** `core/Runtime/Domain/Police/`, `core/Runtime/Domain/Insurance/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `POLICE-01`, `POLICE-02`, `INS-01`, `INS-02` / `POLICE-EDGE`, `ABUSE-DETECTION`, `INS-FORMULA`
- **구현 항목:**
  - 실제 다수 플레이어(`N >= 2`)를 대상으로 `P >= 2N` 균등 배분 및 0-나머지 `-1/+1` 이동 규칙을 서버 권한으로 적용, 개별 도주/체포 시 `N - 1` 재배분
  - 제압 반경 내 전손 시 `PlayerArrested` 우선(`POLICE-01`) 규칙의 온라인 검증 — 자살 충돌 회피 불가
  - 무관 플레이어 고의 공격·비참가자 레이스 방해에 대한 계정 단위 `insurance_risk_score` 가중이 실시간으로 반영되고 개러지 UI에 표시
- **완료 조건(DoD):**
  - 3인 동시 추격 시나리오에서 `P < 2N`일 때 `-1/+1` 미적용(`AGENT_SPEC.md` §6) 및 체포 우선 규칙이 서버 테스트로 검증됨

---

### Track C — 월드 콘텐츠 확장 (`WORLD-CONTENT`)

#### [ ] `T4-8`: 신규 구역 2개 (산길 와인딩 · 외곽 산업지대) & 날씨/낮밤 노면 영향
- **소유 영역:** `unity/Assets/Scenes/`, `unity/Assets/Scripts/Runtime/`, `core/Runtime/Profiles/`
- **연관 규약 / DEFERRED:** `PHYS-01` / `WORLD-CONTENT`, `PHYS-MODEL`
- **구현 항목:**
  - GDD §2 방향(도시·항만·고속도로·**산길**)에 따라 산길 와인딩 구역과 외곽 산업지대 구역 추가 `[추정]`
  - 비/젖은 노면 그립 계수와 야간 시야(헤드라이트 의존) — 그립 수치는 `[Prototype / Non-Final — PHYS-MODEL DEFERRED]`
  - 날씨·시간대 상태를 `PlayerObservableTelemetryBundle`의 관측 항목(노면 상태, 기온)으로 노출 (`AI-01` 관측 동일성 유지)
- **완료 조건(DoD):**
  - 6개 구역 심리스 주행, 젖은 노면에서 제동거리 증가가 텔레메트리로 관측됨, 콘솔 에러 0

#### [ ] `T4-9`: 사업·부동산 1차 (안전가옥/개러지 부동산 + 운반형 사업 1종)
- **소유 영역:** `core/Runtime/Domain/` (신규 `Property/`), `core/Runtime/Persistence/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `VEHICLE-01`, `HEIST-01` / `WORLD-CONTENT`
- **구현 항목:**
  - GDD §9 방향(*GTA Online*식 사업·부동산 참조)에 따라 안전가옥 겸 개러지 부동산 구매(차량 보관 슬롯 확장, 하이스트 시작 지점)와 차량 운반형 사업 1종(예: 부품 밀수 배달) 추가 `[추정]`
  - 부동산·사업 수익이 크레딧 경제에 미치는 영향은 `T4-11` 시뮬레이터로 측정
  - `ReliefGrant` 차량은 사업 납품 대상/담보로 사용할 수 없음 (`VEHICLE-01` 매각·폐차 0원 규칙과 일관)
- **완료 조건(DoD):**
  - 부동산 구매 → 보관 슬롯 증가 → 사업 미션 완수 → 수익 정산 루프가 xUnit·Play Mode에서 검증됨

---

### Track D — 레이스 이벤트 & 경제 밸런스 근거 (`RACE-01/02`, `INS-01/02`)

#### [ ] `T4-10`: 공식/불법 레이스 이벤트 캘린더 & 결과 기록 (랭킹 산정 없음)
- **소유 영역:** `core/Runtime/Domain/Race/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `RACE-01`, `RACE-02` / `RACE-RANK`
- **구현 항목:**
  - 공식 레이스 이벤트(클래스별 검차 규정·주간 일정 `[추정]`)와 불법 레이스 즉석/정기 이벤트 구조
  - 레이스 결과·랩타임·충돌/안전 이벤트를 **원본 기록으로만 저장**하고, 순위표는 단순 결과 나열(랩타임 순)로 표시 — **`RACE-RANK` 알고리즘(MMR/Elo 포함)과 `safety_rating` 공식은 구현하지 않음**
  - 공식 검차가 실차 마모·손상을 자동 초기화하지 않는 규칙(`RACE-01`) 온라인 유지
- **완료 조건(DoD):**
  - 이벤트 참가 → 검차 → 레이스 → 결과 기록이 온라인에서 동작, 코드 내 랭킹 점수 산정 로직 0건

#### [ ] `T4-11`: 헤드리스 경제·보험 밸런스 시뮬레이터 (결정 근거 자료)
- **소유 영역:** `tests/` 또는 신규 `tools/EconomySim/` (`.NET` 콘솔, `core/` 참조), `docs/` (결과 리포트)
- **연관 규약 / DEFERRED:** `INS-01`, `INS-02`, `VEHICLE-01` / `INS-FORMULA`, `INS-POLICY`, `WORLD-CONTENT`
- **구현 항목:**
  - 가상 플레이어 성향(안전 운전 / PvP 공격형 / 하이스트 중심 / 파산 직전) 별 수천 세션을 몬테카를로로 돌려 크레딧 흐름, 보험료, 회복 속도, 파산·`ReliefGrant` 발생률을 측정 `[추정]`
  - `insurance_risk_score`와 `street_notoriety`가 결합되지 않음(`INS-02`)을 시뮬레이터에서도 강제 검사
  - 2~3개 후보 수식/계수 세트를 비교한 리포트를 제출 — **어느 세트도 사용자 결정 전에는 `AGREED`로 기록하지 않음**
- **완료 조건(DoD):**
  - 시뮬레이터가 결정론 시드로 재현 가능하고, 비교 리포트(`docs/ECONOMY_SIM_REPORT.md` `[추정]`)가 사용자 검토용으로 제출됨

---

### Track E — 통합 검증 (`T4-12`)

#### [ ] `T4-12`: Phase 4 다중 클라이언트 자동화 E2E · 3단계 하드 게이트 · 핸드오프
- **소유 영역:** `tests/`, `scripts/`, `.dotnet-build/eval/`, `docs/HANDOFF.md`
- **연관 규약 / DEFERRED:** 전체 `AGREED` 불변식
- **구현 항목:**
  - 신규 네트워크·서버 도메인·협동 하이스트·부동산·레이스 기록·경제 시뮬레이터 xUnit 테스트 추가
  - `scripts/run_eval.ps1`에 헤드리스 서버 + 더미 클라이언트 N개를 띄우는 멀티 클라이언트 스모크 단계 추가 (`-NetworkSmoke -Clients 4` 옵션 `[추정]`)
  - `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase4-complete -Recompile -PlayModeSmoke -CaptureGameView` 통과
- **완료 조건(DoD):**
  - 3단계 + 네트워크 스모크 모두 `PASS`, `consoleErrors=0`, `docs/HANDOFF.md` 및 `AGENT_SPEC.md` §5 결정 상태 갱신 완료

---

## 4. 병렬 워커 실행 순서 및 의존성 그래프

```mermaid
flowchart LR
    subgraph W0["Wave 0: 결정 자료"]
        T41["T4-1 네트워크 토폴로지 결정 메모"]
        T411["T4-11 경제·보험 시뮬레이터"]
    end

    subgraph W1["Wave 1: 네트워크 기반 & 월드 확장"]
        T42["T4-2 서버 권한 차량 동기화"]
        T43["T4-3 서버 도메인 호스트 & 영속화"]
        T48["T4-8 신규 구역 2개 & 날씨/낮밤"]
    end

    subgraph W2["Wave 2: 온라인 세션 & 보호"]
        T44["T4-4 세션·로비·인스턴스"]
        T45["T4-5 기초 안티치트 & 고의성 로그"]
        T49["T4-9 사업·부동산 1차"]
    end

    subgraph W3["Wave 3: 온라인 게임플레이"]
        T46["T4-6 협동 하이스트"]
        T47["T4-7 다인 추격 & PvP 보험위험도"]
        T410["T4-10 레이스 이벤트 & 결과 기록"]
    end

    subgraph W4["Wave 4: 통합 검증"]
        T412["T4-12 Phase 4 E2E & 하드 게이트"]
    end

    T41 --> T42
    T41 --> T43
    T42 --> T44
    T43 --> T44
    T43 --> T45
    T43 --> T49
    T44 --> T46
    T44 --> T47
    T44 --> T410
    T45 --> T47
    T48 --> T46
    T49 --> T46
    T411 --> T412
    T46 --> T412
    T47 --> T412
    T410 --> T412
```

---

## 5. Phase 4 수락 체크리스트 (`AGENT_SPEC.md` v1.5 기준)

- [ ] `core/`가 `.NET Standard 2.1` + `"noEngineReferences": true`를 유지하며, 서버 측 도메인 판정도 동일한 `core/` 서비스를 재사용하는가? (`ARCH-01`)
- [ ] 클라이언트가 `insurance_risk_score`, `street_notoriety`, 크레딧, 부품 인벤토리를 직접 변경할 수 있는 경로가 0건인가? (`ARCH-01`, `NETWORK`)
- [ ] 다인 추격에서 `P >= 2N`일 때만 0-나머지 `-1/+1` 이동을 적용하고, 제압 반경 내 전손은 `PlayerArrested`가 우선하는가? (`POLICE-01/02`)
- [ ] 시민 NPC·하이스트 목표/호위 NPC 충돌이 어떤 참가자의 `insurance_risk_score`도 직접 올리지 않는가? (`INS-01`, `HEIST-01`)
- [ ] `street_notoriety`가 보험 회복 계산에 입력되지 않는가? (`INS-02`)
- [ ] 레이스 이벤트가 결과를 기록만 하고, `RACE-RANK`/`safety_rating` 산정 로직이 없는가? (`RACE-RANK DEFERRED`)
- [ ] `ReliefGrant` 차량·부품이 사업 납품·매각·이식에 쓰이지 않는가? (`VEHICLE-01`)
- [ ] 이번 Phase에서 `DEFERRED` → `AGREED`로 바뀐 항목은 모두 사용자 결정 기록(날짜·결정 내용)과 함께 `AGENT_SPEC.md` §5에 반영되었는가? (`AGENT_SPEC.md` §0-2)
- [ ] `scripts/run_eval.ps1 -Label phase4-complete` 3단계 + 네트워크 스모크가 경고 0, 실패 0, `consoleErrors=0`으로 통과했는가? (`T4-12`)
