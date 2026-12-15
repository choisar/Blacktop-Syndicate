# Blacktop Syndicate — Phase 3 로드맵 (`task_phase3.md`)

**기준 시점:** 2026-12-16 · **기준 브랜치:** `main` (`505468c` — Unity 6 PhysX 하이브리드 v1.5 통합 완료)  
**정본 문서:**
- AI 에이전트 설계 계약서 (v1.5): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 사람용 기획서 (v1.5): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- 세션 핸드오프: [`docs/HANDOFF.md`](./HANDOFF.md)
- Phase 2 완료 기록: [`docs/task_phase2.md`](./task_phase2.md)

**현재 검증 기준선 (`main` — Unity 6 PhysX 하이브리드 v1.5):**
- **본판 엔진 (`PRODUCTION-ENGINE`):** **AGREED (`Unity 6`)**
- **Stage 1 정적 아키텍처 가드레일:** **PASS** (`noEngineReferences: true`, `core/` 내 `UnityEngine` 참조 0건, `Physics/` 내 `ProfileId` 분기 0건)
- **Stage 2 헤드리스 `.NET` Release 빌드 + xUnit:** **PASS (`102/102 passed`, `0 failed`)**
- **Stage 3 Unity CLI (`com.unity.pipeline`) 게이트:** **PASS (`compilationFailed=False`, `consoleErrors=0`)**

---

## 0. 진행 현황 (2026-12-15 무인 실행 · PR #3, 미병합)

`[~]` = **`core/` 도메인 부분 완료 + xUnit 검증**, Unity 연동·Play Mode 검증은 남음. 상세는 [`RUN_LOG.md`](./RUN_LOG.md).

| 태스크 | core 상태 | 남은 Unity 작업 (RUN_LOG) |
|---|---|---|
| `T3-1` | `[~]` 구역 레지스트리·그립 표·프로파일 전환 | U-04 |
| `T3-2` | `[~]` 시민 트래픽 스케줄러·NPC 가해 분류 | U-05 |
| `T3-3` | `[~]` 차량 4종·FWD/RWD/AWD | U-01 |
| `T3-4` | `[~]` 부품 상점·인벤토리·세이브 | U-02 |
| `T3-5` | `[~]` 악명 3단계 전술·스파이크 펑처 | U-06 |
| `T3-6` | `[~]` 다단계 하이스트 2종 | U-07 |
| `T3-7` | `[ ]` Unity 전용 (미착수) | — |
| `T3-8` | `[ ]` 실주행 튜닝 필요 (미착수) | — |
| `T3-9` | `[~]` 루프백 서버 권한 하네스 | U-08 |
| `T3-10` | `[~]` 진단 3계층·유료 AI 스텁 | U-03 |
| `T3-11` | `[~]` core 통합 테스트 (159/159) | `run_eval.ps1` 3단계 게이트 |

---

## 1. Phase 3 목표 요약

Phase 2까지는 단일 원형 점프 트랙 위에서 차량 1종(`RS-30T`)으로 **주행·RVP 스타일 파손·전술 가젯·승패 게임 루프·도메인 규칙**을 검증했다.  
**Phase 3**는 확정된 **Unity 6 PhysX 하이브리드(v1.5)** 아키텍처 위에서 다음 5대 축을 확장하는 것을 목표로 한다:

1. **오픈월드 지구 맵 & 시민 트래픽 (`Track A`):** 도심·고속도로·항만/창고·서킷이 공존하는 멀티 구역 맵과 시민 NPC 교통 흐름
2. **차량 로스터 · 부품 상점 · 실차 정비 경제 (`Track B`):** 구동방식/가격대가 다른 차량 4종 및 상점 구매·장착·이식·검차 경제 연결
3. **경찰 전술 & 다단계 차량 액션 하이스트 (`Track C`):** 스파이크 스트립·차단벽·PIT 기동과 호송 탈취→도주→안전가옥 복귀 다단계 미션
4. **URP 비주얼 · 정식 UI · PhysX 주행감 폴리싱 (`Track D`):** uGUI/UI Toolkit 기반 정식 화면 전환, 라이트/오디오/노면별 물리 튜닝
5. **멀티플레이어 권한 프로토타입 & AI 서비스 경계 (`Track E`):** 순수 C# `core/` 도메인 서버 경계 + 게임머니/선택적 유료 AI 리포트 경계

> **원칙:** 모든 `DEFERRED` 항목(`INS-FORMULA`, `INS-POLICY`, `RACE-RANK`, `PHYS-MODEL`, `POLICE-EDGE`, `ABUSE-DETECTION`, `NETWORK`, `WORLD-CONTENT`, `AI-BILLING`)의 프로토타입 상수는 `[Prototype / Non-Final — ... DEFERRED]`로 표기하며, `core/` 도메인 계층의 `noEngineReferences: true` 및 단방향 `Fact Event` 원칙(`ARCH-01`)을 유지한다.

---

## 2. Phase 3 태스크 백로그 (`[ ]`)

### Track A — 오픈월드 지구 맵 & 시민 트래픽 (`WORLD-CONTENT`, `INS-01`)

#### [~] `T3-1`: 다중 구역 오픈월드 테스트 맵 & 미니맵/웨이포인트 내비게이션
- **소유 영역:** `unity/Assets/Scripts/Runtime/`, `unity/Assets/Scenes/`
- **연관 규약 / DEFERRED:** `WORLD-CONTENT`, `PHYS-01`
- **구현 항목:**
  - 기존 210m 원형 서킷을 확장/연결해 **4개 기능 구역**(도심 교차로 블록, 고속도로 인터체인지/점프 램프, 항만/컨테이너 야드 하이스트 구역, 전용 서킷/테스트 트랙)을 절차적/모듈형 도로 타일로 구성
  - 구역별 노면 그립 태그(`UnitySurfaceGripTag`: 아스팔트 `1.0`, 항만 콘크리트/자갈 `0.82`, 잔디 `0.65`) 및 3D 미니맵·목적지 웨이포인트 마커 구현
  - 기존 Phase 2B 게임 모드(서킷 레이스, 하이스트, 추격전)가 새 맵에서도 정상 동작하도록 호환
- **완료 조건(DoD):**
  - 4개 구역 간 심리스 주행 가능, 공식 서킷 진입 시 `COMPETITIVE` 전환 및 오픈월드 복귀 시 `STREET_ACTION` 전환 무결성 확인

#### [~] `T3-2`: 시민 NPC 트래픽 AI & 비가중 충돌 규약 검증
- **소유 영역:** `core/Runtime/World/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `INS-01`, `ARCH-01` / `WORLD-CONTENT`
- **구현 항목:**
  - 도로 레인을 순환하는 경량 `UnityPhysxVehicleController` 기반 시민 NPC 차량(`ActorRole.CivilianNpc`) 6~10대 스폰·리사이클링
  - 시민 NPC 충돌 시 `VehicleCollisionFact`가 `FactEventBus`로 발행되어 무사고 회복 주행 거리(`CleanDrivingDistanceMeters`)는 초기화되되 **`insurance_risk_score`는 절대 직접 상승하지 않음**을 런타임·단위 테스트로 검증
- **완료 조건(DoD):**
  - 시민 NPC와 다수 충돌해도 `AccountRisk.InsuranceRiskScore == 0` 유지 및 Unity Play Mode `consoleErrors=0`

---

### Track B — 차량 로스터 · 부품 상점 · 실차 정비 경제 (`WORLD-CONTENT`, `RACE-01`, `VEHICLE-01`)

#### [~] `T3-3`: 차량 로스터 4종 확장 (FWD/RWD/AWD & 가격대별 보험 회복 스케일)
- **소유 영역:** `core/Runtime/Physics/PrototypeVehicleCatalog.cs`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `PHYS-01`, `INS-02`, `VEHICLE-01` / `PHYS-MODEL`, `WORLD-CONTENT`
- **구현 항목:**
  - 구동계·중량·가격대 회복 스케일(`VehiclePriceBandRecoveryScale`)이 다른 4종 차량 스펙 및 절차적 외형 프리셋 추가:
    1. 저가 소형 FWD 구제/입문 쿠페 (`ReliefGrant` 및 저가 회복 전략용)
    2. `RS-30T` 중형 RWD 터보 쿠페 (밸런스 드리프트/레이스)
    3. 중량 AWD 하이스트 SUV/머슬 (높은 관성·가젯 적재 유리)
    4. 고출력 트랙 GT (`COMPETITIVE` 공식 레이스 상위 클래스)
  - `UnityPhysxVehicleController`에서 구동방식(전륜/후륜/사륜 토크 배분) 지원
- **완료 조건(DoD):**
  - 4종 차량 전환 주행, 개러지 보유 차량별 개별 보험료/자기부담 상한 산출, 저가 차량 무사고 회복률 차이가 xUnit 및 Play Mode에서 확인됨

#### [~] `T3-4`: 부품 상점 · 개러지 구매/장착/이식/정비 UX
- **소유 영역:** `core/Runtime/Domain/Garage/`, `core/Runtime/Persistence/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `VEHICLE-01`, `RACE-01`, `INS-02` / `WORLD-CONTENT`
- **구현 항목:**
  - 플레이어가 벌어들인 크레딧으로 애프터마켓 부품(터보 키트, 브레이크, 세미슬릭 타이어, 경량 플라이휠, 전술 가젯)을 구매·장착·해제하고, `VehicleSpec`/`VehicleSetup` 및 검차 티어에 인과적으로 반영
  - `ReliefGrant` 차량의 순정 부품 이식 차단 및 애프터마켓 부품만 회수 가능 규칙(`TryTransferAftermarketPart` vs `TryTransferStockPart`)을 개러지 UI에서 직접 조작 가능하게 연결
- **완료 조건(DoD):**
  - 부품 구매→장착→성능/검차 반영→폐차 시 애프터마켓 부품만 개러지 인벤토리로 회수되는 전체 루프가 xUnit·Play Mode에서 검증됨

---

### Track C — 경찰 전술 & 다단계 하이스트 고도화 (`POLICE-01/02`, `HEIST-01`)

#### [~] `T3-5`: 경찰 대응 전술 (차단벽 · 스파이크 스트립 · PIT 기동 · 악명 단계별 대응)
- **소유 영역:** `core/Runtime/Domain/Police/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `POLICE-01`, `POLICE-02`, `PHYS-01` / `POLICE-EDGE`
- **구현 항목:**
  - `street_notoriety` 구간별(1~3단계) AI 경찰 투입 대수(`P`)·추격 속도·전술(차단벽 배치, 도로 스파이크 스트립, 후측면 PIT 기동) 차등화
  - 스파이크 스트립 통과 시 `VehicleDamageModel`의 해당 휠 손상 즉시 누적 → 휠 탈락/그립 상실 연계
- **완료 조건(DoD):**
  - 스파이크 스트립 피격 시 실제 해당 코너 타이어/휠 탈락 및 주행 거동 변화 확인 (`POLICE-EDGE` 상수는 `[Prototype / Non-Final — POLICE-EDGE DEFERRED]` 표기)

#### [~] `T3-6`: 다단계 차량 액션 하이스트 2종 (탈취 → 추격 돌파 → 안전가옥 복귀)
- **소유 영역:** `core/Runtime/Domain/Heist/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `HEIST-01`, `POLICE-01`, `INS-01` / `WORLD-CONTENT`
- **구현 항목:**
  - 미션 1 (**무장 현금수송차 탈취**): 호위 차량 돌파 → 수송차 저지/화물 회수 → 증가된 경찰 추격 따돌리고 안전가옥 도달
  - 미션 2 (**유조차 `SpringJoint` 견인 하이스트**): 윈치/작살 `SpringJoint`로 목표 트레일러/차량을 직접 견인해 도주 경로 통과 후 안전가옥 납품
  - 모든 하이스트 NPC 타격 시 `insurance_risk_score` 0 변화 유지
- **완료 조건(DoD):**
  - 다단계 하이스트 시작→단계 전이→안전가옥 완수→보상/악명 정산까지 Play Mode 완주 가능

---

### Track D — Unity 6 URP 비주얼 · 정식 UI · PhysX 튜닝 (`PHYS-MODEL`)

#### [ ] `T3-7`: 정식 UI(uGUI / UI Toolkit) 전환 & URP 차량 라이트·노면별 오디오 폴리싱
- **소유 영역:** `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `PRODUCTION-ENGINE` (`Unity 6`)
- **구현 항목:**
  - 프로토타입 `OnGUI` 중심 개러지 허브/결과 화면/계기판을 해상도 독립적인 `uGUI` 또는 `UI Toolkit` 프리팹/코드 빌더로 단계적 이전(개발자 텔레메트리 `[F1]`/`[F4]~[F6]`는 토글 유지)
  - 차량 헤드라이트/브레이크등/경광등 URP 포인트·스포트 라이트 및 노면 재질별(아스팔트 vs 자갈/잔디) 타이어 노면음·스키드 피치 차등화
- **완료 조건(DoD):**
  - 1280×720 및 1920×1080 해상도에서 UI 스케일 깨짐 0건, 콘솔 에러 0건

#### [ ] `T3-8`: 2-프로파일(`COMPETITIVE` vs `STREET_ACTION`) PhysX 정밀 튜닝 & 회귀 벤치마크
- **소유 영역:** `unity/Assets/Scripts/Runtime/UnityPhysxVehicleController.cs`, `core/Runtime/Profiles/`
- **연관 규약 / DEFERRED:** `PHYS-01` / `PHYS-MODEL`
- **구현 항목:**
  - 실플레이 주행 피드백 기반 `UnityPhysxVehicleController` 서스펜션 범프/리바운드, 카운터스티어 복원, 핸드브레이크 슬립 각도, 벽면 슬라이드 마찰, `SpringJoint` 장력·감쇠 세밀 튜닝
  - `COMPETITIVE` vs `STREET_ACTION` 차이(타이어 마모/열 피로, 그립 한계, 충돌 내구도)가 `F9` 텔레메트리와 NPC 엔지니어 리포트에 명확히 드러나도록 검증
- **완료 조건(DoD):**
  - 기존 `102+` xUnit 테스트 통과 + Unity Play Mode `F9` 텔레메트리 인과성 확인

---

### Track E — 멀티플레이어 권한 프로토타입 & AI 서비스 경계 (`NETWORK`, `AI-01`)

#### [~] `T3-9`: 멀티플레이어 서버 권한 도메인 프로토타입 (`FactEventBus` → 서버 검증)
- **소유 영역:** `core/Runtime/Network/` (신규) + `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `ARCH-01`, `INS-01`, `POLICE-02`, `RACE-02` / `NETWORK`
- **구현 항목:**
  - `Unity Netcode for GameObjects` 또는 경량 로컬 루프백 서버-클라이언트 하네스를 연결해 2인 이상 플레이어 차량 동기화 및 서버 측 `FactEventBus` → `ICollisionIntentEvaluator` / `PursuitEncounterService` (`POLICE-02` 다인 배분) 권한 판정 검증
  - 비참가자의 불법 레이스 고의 방해(`AggravatedIllegalRaceDisruption`) 및 참가자 간 레이싱 접촉(`AccidentalOrMutualRacing`) 멀티 시나리오 검증
- **완료 조건(DoD):**
  - 2클라이언트(또는 호스트+더미 클라이언트) 간 V2V 충돌·다인 경찰 배분·PvP 보험위험도 가중이 서버 권한으로 동작

#### [~] `T3-10`: 게임머니 비교 리포트 구매 & 선택적 유료 LLM 어댑터 경계 스텁
- **소유 영역:** `core/Runtime/Diagnostics/`, `core/Runtime/Domain/Garage/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `AI-01` / `AI-BILLING`
- **구현 항목:**
  - `StandardizedTelemetryReportBuilder` 기반 정형 통계/스틴트 비교 보고서를 게임머니(`PlayerGarageState.Credits`)로 해금·열람하는 무료/인게임머니 계층 완성
  - 선택적 유료 LLM 심층 상담 어댑터 인터페이스(`IPaidAiEngineerAdvisor`) 정의 — **입력으로 오직 `PlayerObservableTelemetryBundle`만 전달**해 관측 동일성(`AI-01`) 강제, 오프라인 스텁 포함 (`AI-BILLING DEFERRED`)
- **완료 조건(DoD):**
  - 무료 NPC 진단(비용 0), 게임머니 비교 보고서(크레딧 차감), 유료 AI 인터페이스(비공개 물리 상수 미노출) 3계층 경계가 xUnit으로 검증됨

---

### Track F — 통합 검증 (`T3-11`)

#### [~] `T3-11`: Phase 3 통합 xUnit 테스트 · Play Mode E2E · 3단계 하드 게이트
- **소유 영역:** `tests/`, `.dotnet-build/eval/`, `docs/HANDOFF.md`
- **연관 규약 / DEFERRED:** 전체 `AGREED` 불변식
- **구현 항목:**
  - 신규 도메인/로스터/상점/트래픽/다단계 하이스트/AI 3계층 경계 xUnit 테스트 추가
  - `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase3-complete -Recompile -PlayModeSmoke -CaptureGameView` 통과 및 1280×720 / 1920×1080 스크린샷 검수
- **완료 조건(DoD):**
  - `scripts/run_eval.ps1` 3단계 모두 `PASS`, `consoleErrors=0`, `docs/HANDOFF.md` 갱신 완료

---

## 3. 병렬 워커 실행 순서 및 의존성 그래프

```mermaid
flowchart LR
    subgraph W1["Wave 1: 맵·로스터·상점·경찰 기반"]
        T31["T3-1 다중 구역 오픈월드 맵"]
        T33["T3-3 차량 로스터 4종 (FWD/RWD/AWD)"]
        T34["T3-4 부품 상점 & 정비 경제"]
        T310["T3-10 AI 3계층 경계 스텁"]
    end

    subgraph W2["Wave 2: 트래픽·전술·다단계 하이스트"]
        T32["T3-2 시민 NPC 트래픽"]
        T35["T3-5 경찰 차단벽/스파이크/PIT"]
        T36["T3-6 다단계 차량 하이스트 2종"]
    end

    subgraph W3["Wave 3: URP/UI 현대화 & PhysX 튜닝"]
        T37["T3-7 정식 UI & URP 라이트/오디오"]
        T38["T3-8 2-프로파일 PhysX 정밀 튜닝"]
    end

    subgraph W4["Wave 4: 멀티플레이어 권한 프로토타입"]
        T39["T3-9 서버 권한 도메인/FactEventBus"]
    end

    subgraph W5["Wave 5: 통합 검증"]
        T311["T3-11 Phase 3 E2E & 하드 게이트"]
    end

    T31 --> T32
    T31 --> T35
    T31 --> T36
    T33 --> T34
    T33 --> T38
    T34 --> T37
    T35 --> T36
    T36 --> T37
    T37 --> T311
    T38 --> T311
    T39 --> T311
    T310 --> T311
```

---

## 4. Phase 3 수락 체크리스트 (`AGENT_SPEC.md` v1.5 기준)

- [ ] `core/`가 `.NET Standard 2.1` + `"noEngineReferences": true`를 유지하며 `UnityEngine`/`MonoBehaviour` 참조가 0건인가? (`ARCH-01`)
- [ ] 차량 물리는 `UnityPhysxVehicleController`(`Rigidbody`/`BoxCollider`/`SpringJoint`)가 담당하고, 도메인 규칙·단방향 `Fact Event` 처리는 `core/`가 독립 소유하는가? (`ARCH-01`, `PRODUCTION-ENGINE = Unity 6`)
- [ ] 시민 NPC 트래픽 및 하이스트 목표/호위 NPC 충돌이 `insurance_risk_score`를 직접 올리지 않는가? (`INS-01`, `HEIST-01`)
- [ ] `ReliefGrant` 차량은 매각/폐차 `0`원 및 순정 부품 이식 불가 규칙이 상점·개러지 UI에서도 유지되는가? (`VEHICLE-01`)
- [ ] 공식 레이스(`COMPETITIVE`) 검차는 실차 마모·손상을 자동 초기화하지 않는가? (`RACE-01`)
- [ ] 무료 NPC 진단·게임머니 비교 보고서·선택적 유료 LLM 인터페이스가 모두 동일한 `PlayerObservableTelemetryBundle`만 입력받는가? (`AI-01`)
- [ ] `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase3-complete -Recompile -PlayModeSmoke -CaptureGameView`가 경고 0, 실패 0, `consoleErrors=0`으로 통과했는가? (`T3-11`)
