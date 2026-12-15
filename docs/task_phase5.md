# Blacktop Syndicate — Phase 5 로드맵 (`task_phase5.md`)

**작성 시점:** 2026-12-16 · **기준 브랜치:** `main` (`3fe0c95` — Phase 3 로드맵 추가, Phase 3 태스크 전부 미착수)  
**선행 조건:** Phase 4 (`T4-1` ~ `T4-12`) 완료 및 `phase4-complete` 하드 게이트 `PASS`  
**정본 문서:**
- AI 에이전트 설계 계약서 (v1.5): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 사람용 기획서 (v1.5): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- 세션 핸드오프: [`docs/HANDOFF.md`](./HANDOFF.md)
- Phase 3 로드맵: [`docs/task_phase3.md`](./task_phase3.md)
- Phase 4 로드맵: [`docs/task_phase4.md`](./task_phase4.md)

> **이 문서의 성격:** Phase 5는 Phase 4보다 더 먼 미래의 **초안 로드맵**이다. 출시 플랫폼·스토어·가격·베타 규모 등 대부분의 사업 판단은 기존 문서에 근거가 없으므로 `[추정]`으로 표시했고, 착수 전에 사용자 확인이 필요하다.

---

## 1. Phase 5 목표 요약

Phase 4까지 온라인 오픈월드 알파(서버 권한 동기화, 협동 하이스트, 신규 구역, 사업·부동산, 레이스 이벤트, 경제 시뮬레이터)를 구축한다. Phase 4가 남기는 것은 다음과 같다:

- 프로토타입/절차적 비주얼을 대체하는 **본판 아트·오디오 자산과 성능 최적화**
- 신규 플레이어를 위한 **온보딩, 접근성, 입력 장치(게임패드/휠) 지원, 현지화**
- 아직 `DEFERRED`로 남은 **보험·랭킹·과금·고의성 판정 수치의 최종 결정 반영**
- **라이브 운영 인프라**(크래시 리포트, 원격 설정, 모더레이션), 세이브 마이그레이션
- **클로즈드 베타 → 릴리스 후보(RC)** 품질 게이트

따라서 **Phase 5 = "베타 & 출시 준비"** `[추정]`로 정의하고, 다음 5개 축으로 구성한다:

1. **성능·자산 본판화 (`Track A`):** 성능 예산, LOD/컬링, 아트·오디오 파이프라인
2. **플레이어 경험 완성 (`Track B`):** 온보딩/튜토리얼, 입력 장치·접근성, 현지화
3. **보류 결정 반영 & 공정성 (`Track C`):** 결정된 `DEFERRED` 수치 반영, 랭킹/안전등급, 고의성 판정·모더레이션, 유료 AI 실연동
4. **라이브 운영 & 배포 (`Track D`):** 세이브 마이그레이션, 운영 관측성, 빌드/배포 파이프라인
5. **베타 & RC 게이트 (`Track E`):** 클로즈드 베타, 밸런스 패치, 릴리스 후보 하드 게이트

> **원칙:**
> - `DEFERRED` 항목은 **사용자 결정이 기록된 것만** 본판 수치로 반영한다. 결정되지 않은 항목은 Phase 5에서도 `[Prototype / Non-Final — ... DEFERRED]` 표기를 유지하며, 출시 전 남은 보류 항목은 `T5-12`에서 목록으로 보고한다 (`AGENT_SPEC.md` §0-2).
> - `core/`의 `noEngineReferences: true`, 단방향 `Fact Event`(`ARCH-01`), 관측 텔레메트리 동일성(`AI-01`)을 유지한다.
> - 플레이어는 총으로 싸우지 않는다(GDD §1). 콘텐츠 확장 시에도 보행 총격전·총기 중심 플레이를 추가하지 않는다.

---

## 2. 착수 전 사용자 결정 게이트

| 결정 ID | 관련 태스크 | 결정해야 할 내용 | Phase 5 기본 가정 `[추정]` |
|---|---|---|---|
| 출시 범위 (신규) | `T5-1`, `T5-10`, `T5-11` | 대상 플랫폼, 스토어, 최소/권장 사양, 판매 모델 | Windows PC, 권장 사양 GTX 1660급 / 60fps @1080p |
| `INS-FORMULA` / `INS-POLICY` | `T5-6` | `T4-11` 시뮬레이터 비교안 중 채택안, 청구 기준일, 하이스트 자차 보장 | 미결정 시 프로토타입 상수 유지 + 출시 차단 항목으로 보고 |
| `RACE-RANK` | `T5-7` | 공식/불법 레이스 랭킹 알고리즘, `safety_rating` 공식 | 미결정 시 결과 기록·랩타임 순 나열 유지 (MMR/Elo 가정 금지) |
| `ABUSE-DETECTION` / `NETWORK` | `T5-8` | 고의성 판정 임계값, 반복 방해 가중치, 안티치트 범위 | `T4-5` 로그 분석 결과를 근거 자료로 제출 |
| `AI-BILLING` | `T5-9` | 유료 AI 크레딧/토큰 팩 크기, API 토큰 매핑, 가격, LLM 공급자 | 미결정 시 유료 계층 비활성 상태로 출시 |
| `PHYS-MODEL` | `T5-1`, `T5-6` | 최종 프로파일 배율, 타이어 곡선, `PlayerObservableTelemetryBundle` 스키마·샘플링 | 미결정 시 Phase 3/4 튜닝값 유지 |
| `WORLD-CONTENT` | `T5-2` | 출시 시점 맵 규모, 차량 로스터·부품 카탈로그 최종 목록 | Phase 4 범위(6구역, 차량 4종+) 고정 |

---

## 3. Phase 5 태스크 백로그 (`[ ]`)

### Track A — 성능·자산 본판화

#### [ ] `T5-1`: 성능 예산 수립 & 최적화 (LOD · 컬링 · PhysX 예산 · 서버 틱)
- **소유 영역:** `unity/Assets/Scripts/Runtime/`, `unity/Assets/Scenes/`, 서버 빌드 설정
- **연관 규약 / DEFERRED:** `PHYS-01`, `ARCH-01` / `PHYS-MODEL`, `NETWORK`
- **구현 항목:**
  - 목표 사양 `[추정]` 기준 프레임 예산(렌더/PhysX/도메인/오디오/네트워크) 문서화 및 Unity Profiler 기반 측정 자동화
  - 차량·건물 LOD, 오클루전 컬링, 시민 NPC/경찰/데브리 수 동적 상한, `VehicleDamageVisualController` 메시 변형 비용 제한
  - 서버 틱레이트·스냅샷 크기 최적화, 원거리 차량 물리 간소화(관심 영역 기반) — 게임플레이 판정은 서버 권한 유지
- **완료 조건(DoD):**
  - 최대 밀도 시나리오(8인 + 경찰 6 + NPC 10 + 하이스트)에서 목표 프레임 유지, 서버 틱 지연 예산 이내, 프로파일 리포트 제출

#### [ ] `T5-2`: 본판 아트·오디오 자산 파이프라인 & 절차적 프로토타입 교체
- **소유 영역:** `unity/Assets/` (Art/Audio/Prefabs), `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `PRODUCTION-ENGINE` (`Unity 6` URP) / `WORLD-CONTENT`
- **구현 항목:**
  - 절차적 차량 외형·트랙 메시를 정식 모델(파손 6구역·9종 탈락 파츠 분리 구조 유지)로 교체하는 임포트 규약 수립 — 메시 변형/탈락 파츠 앵커 명명 규칙 포함
  - `VehicleProceduralAudioController` 합성음을 녹음/라이선스 샘플 기반으로 단계적 보강(합성 레이어는 폴백으로 유지) `[추정]`
  - 외부 자산 라이선스 목록(`docs/THIRD_PARTY_ASSETS.md` `[추정]`) 관리 — `RESEARCH_OSS_AND_PAPERS.md`의 MIT 출처 표기 규칙과 일관
- **완료 조건(DoD):**
  - 차량 4종 이상이 정식 모델로 교체되고 파손·탈락·수리 복구가 기존과 동일하게 동작, 라이선스 목록 누락 0건

---

### Track B — 플레이어 경험 완성

#### [ ] `T5-3`: 온보딩 튜토리얼 & 신규 플레이어 경제 동선
- **소유 영역:** `core/Runtime/Domain/GameFlow/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `VEHICLE-01`, `AI-01`, `PHYS-01` / `WORLD-CONTENT`
- **구현 항목:**
  - 첫 접속 흐름: 기본 주행 → 2-프로파일 차이 체험(테스트 트랙 `COMPETITIVE` vs 공도 `STREET_ACTION`) → 개러지/정비 → `F9` 텔레메트리 & 무료 NPC 엔지니어 진단 → 첫 레이스/첫 하이스트
  - 보험·악명이 **서로 다른 시스템**임을 설명하는 UI 안내 (`INS-02` 비결합 규칙의 플레이어 이해도 확보)
  - 파산 → 무료 대여차 → `ReliefGrant` 복구 경로 안내 (`VEHICLE-01`)
- **완료 조건(DoD):**
  - 신규 계정이 튜토리얼을 끝까지 완주 가능, 각 단계 이탈률을 측정할 수 있는 익명 이벤트가 발행됨 (`T5-11` 개인정보 정책 준수)

#### [ ] `T5-4`: 입력 장치(게임패드 · 레이싱 휠) · 키 리바인딩 · 접근성
- **소유 영역:** `unity/Assets/Scripts/Runtime/`, `core/Runtime/` (`DriverInputConditioner`)
- **연관 규약 / DEFERRED:** `PHYS-01` / `PHYS-MODEL`
- **구현 항목:**
  - Unity Input System 기반 게임패드·레이싱 휠(포스 피드백 `[추정]`) 지원 및 전체 키 리바인딩
  - `DriverInputConditioner` 보조 옵션(조향 감도, 데드존, 자동 변속)은 **입력 정규화 단계에서만** 적용하고 물리 코어는 변경하지 않음
  - 접근성: 자막/시각 경고(사이렌·계통 경고음 시각화), 색각 모드, UI 스케일, 화면 흔들림 감소
- **완료 조건(DoD):**
  - 키보드·게임패드·휠 3종으로 튜토리얼 완주, 동일 입력에서 `COMPETITIVE` 결과가 장치 무관하게 공정함(보조 옵션 사용 여부는 공식 레이스 결과에 기록)

#### [ ] `T5-5`: 현지화 (한국어 / 영어) & 텍스트 외부화
- **소유 영역:** `unity/Assets/` (Localization 테이블), `core/Runtime/Diagnostics/`
- **연관 규약 / DEFERRED:** `AI-01`
- **구현 항목:**
  - UI·튜토리얼·NPC 엔지니어 진단·표준 리포트 문구를 문자열 테이블로 외부화 (Unity Localization 패키지 `[추정]`)
  - `core/` 진단 엔진은 **문자열 키 + 파라미터**만 반환하고 실제 문구는 `unity/` 계층에서 해석 — `core/`의 엔진 비의존 유지
  - 출시 언어: 한국어·영어 `[추정]`
- **완료 조건(DoD):**
  - 하드코딩 문자열 0건(개발자 텔레메트리 제외), 두 언어 전환 시 레이아웃 깨짐 0건

---

### Track C — 보류 결정 반영 & 공정성

#### [ ] `T5-6`: 결정된 보험·물리 수치 반영 & 회귀 검증
- **소유 영역:** `core/Runtime/Domain/Insurance/`, `core/Runtime/Profiles/`, `tests/`
- **연관 규약 / DEFERRED:** `INS-01`, `INS-02`, `PHYS-01` / `INS-FORMULA`, `INS-POLICY`, `PHYS-MODEL`
- **구현 항목:**
  - 사용자가 결정한 항목만 `[Prototype / Non-Final]` 표기를 제거하고 본판 값으로 교체, `AGENT_SPEC.md` §5 상태를 `AGREED`로 갱신(결정 일자 포함)
  - 결정되지 않은 항목은 표기 유지 + `T5-12` 출시 차단/비차단 분류 목록에 등재
  - `T4-11` 경제 시뮬레이터를 확정값으로 재실행해 파산율·회복 속도 회귀 기준선 저장
- **완료 조건(DoD):**
  - 확정값 반영 후 xUnit 전부 통과, 시뮬레이터 결과가 사용자 승인 범위 이내

#### [ ] `T5-7`: 레이스 랭킹 & `safety_rating` (결정 시에만)
- **소유 영역:** `core/Runtime/Domain/Race/`, `unity/Assets/Scripts/Runtime/`
- **연관 규약 / DEFERRED:** `RACE-01`, `RACE-02` / `RACE-RANK`
- **구현 항목:**
  - **사용자가 `RACE-RANK` 알고리즘을 결정한 경우에만** 구현. 결정 전에는 이 태스크를 착수하지 않고, `T4-10`의 결과 기록·랩타임 나열을 유지
  - 결정 시: Phase 4에서 축적한 원본 결과 기록으로 랭킹을 재계산할 수 있도록 순수 함수로 구현, 공식/불법 레이스 랭킹 분리
- **완료 조건(DoD):**
  - (결정 시) 동일 결과 기록에 대해 결정론적으로 같은 랭킹이 산출됨을 xUnit으로 검증 / (미결정 시) "보류 유지"로 `T5-12`에 보고

#### [ ] `T5-8`: 고의성 판정 확정 · 반복 방해 감지 · 신고/모더레이션 도구
- **소유 영역:** `core/Runtime/Domain/Insurance/`, `core/Runtime/Network/`, 운영 도구
- **연관 규약 / DEFERRED:** `INS-01`, `ARCH-01` / `ABUSE-DETECTION`, `NETWORK`
- **구현 항목:**
  - `T4-5` 충돌 판정 로그와 베타 데이터를 근거로 `ICollisionIntentEvaluator` 임계값 후보를 제시하고, 사용자 결정 후 반영
  - 조직적·반복 방해(같은 대상 반복 공격, 불법 레이스 반복 방해) 감지 — 판정은 서버에서만
  - 플레이어 신고 → 운영자가 충돌 재현 로그(직전 운동학 + 판정 근거)를 열람하는 최소 모더레이션 도구 `[추정]`
- **완료 조건(DoD):**
  - 정상 레이싱 접촉(`AccidentalOrMutualRacing`)의 오탐률이 사용자 승인 기준 이하, 신고 건 재현 로그 열람 가능

#### [ ] `T5-9`: 선택적 유료 LLM 심층 분석 실연동 (결정 시에만)
- **소유 영역:** `core/Runtime/Diagnostics/`, 서버 측 AI 게이트웨이 `[추정]`
- **연관 규약 / DEFERRED:** `AI-01` / `AI-BILLING`
- **구현 항목:**
  - **`AI-BILLING`이 결정된 경우에만** `T3-10` 스텁(`IPaidAiEngineerAdvisor`)을 실제 LLM 호출로 연결. 결정 전에는 유료 계층 비활성 상태로 출시
  - 입력은 오직 `PlayerObservableTelemetryBundle` — 비공개 솔버 상수 노출 0건, 유료 사용자에게 숨은 물리 권한·전용 스탯 보너스 0건 (`AI-01`)
  - API 키는 서버에만 보관, 클라이언트 직접 호출 금지, 크레딧 차감은 서버 권한
- **완료 조건(DoD):**
  - 무료 NPC 진단·게임머니 리포트가 LLM API를 호출하지 않음을 테스트로 확인, 유료 호출 입력 페이로드가 관측 번들과 바이트 단위로 일치

---

### Track D — 라이브 운영 & 배포

#### [ ] `T5-10`: 세이브/계정 데이터 마이그레이션 & 빌드·배포 파이프라인
- **소유 영역:** `core/Runtime/Persistence/`, `scripts/`, CI 설정
- **연관 규약 / DEFERRED:** `VEHICLE-01`, `RACE-01` / `NETWORK`
- **구현 항목:**
  - 계정 데이터 스키마 버전별 마이그레이션 함수와 역호환 테스트(알파/베타 세이브 → RC 스키마), 실차 마모·손상·`ReliefGrant` 플래그 보존
  - 클라이언트·서버 빌드 자동화(CI에서 `.NET` 테스트 + Unity 배치 빌드), 버전 태깅 및 패치 노트 생성 `[추정]`
  - 대상 스토어 업로드 스크립트 (스토어 미정 — 출시 범위 결정 후)
- **완료 조건(DoD):**
  - 모든 이전 스키마 샘플이 손실 없이 마이그레이션되고, 태그 1회로 클라이언트·서버 빌드 산출물이 재현 가능하게 생성됨

#### [ ] `T5-11`: 운영 관측성 (크래시 리포트 · 원격 설정 · 개인정보)
- **소유 영역:** `unity/Assets/Scripts/Runtime/`, 서버 운영 설정, `docs/`
- **연관 규약 / DEFERRED:** `AI-01` / `NETWORK`
- **구현 항목:**
  - 클라이언트/서버 크래시 리포트 수집, 서버 상태 대시보드, 밸런스 수치 원격 설정(코드 배포 없이 프로토타입 상수 조정)
  - 게임 분석 이벤트는 익명·최소 수집, 개인정보 처리 방침 초안 및 데이터 보관 기간 정의 `[추정]`
  - 원격 설정으로 바꿀 수 있는 값과 바꿀 수 없는 값(`AGREED` 불변식) 구분 — 불변식 위반 값은 서버가 거부
- **완료 조건(DoD):**
  - 의도적 크래시가 리포트로 수집되고, 원격 설정 변경이 재시작 없이 반영되며, 불변식 위반 설정이 거부됨

---

### Track E — 베타 & 릴리스 후보 게이트

#### [ ] `T5-12`: 클로즈드 베타 · 밸런스 패치 · 릴리스 후보(RC) 하드 게이트
- **소유 영역:** `tests/`, `scripts/`, `.dotnet-build/eval/`, `docs/HANDOFF.md`, `docs/AGENT_SPEC.md`
- **연관 규약 / DEFERRED:** 전체 `AGREED` 불변식 / 남은 모든 `DEFERRED`
- **구현 항목:**
  - 클로즈드 베타 운영(규모·기간 `[추정]`: 수십~수백 명, 2~4주), 피드백·크래시·밸런스 데이터를 반영한 패치 1~2회
  - **남은 `DEFERRED` 항목 보고서:** 각 항목을 "결정 완료 / 출시 차단 / 출시 후 결정 가능"으로 분류해 사용자에게 제출
  - `powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label phase5-rc -Recompile -PlayModeSmoke -CaptureGameView` + 네트워크 스모크 + 성능 벤치 통과
- **완료 조건(DoD):**
  - RC 빌드에서 3단계 게이트·네트워크 스모크·성능 예산 모두 `PASS`, 출시 차단 `DEFERRED` 0건(또는 사용자가 명시적으로 수용), `docs/HANDOFF.md` 갱신

---

## 4. 병렬 워커 실행 순서 및 의존성 그래프

```mermaid
flowchart LR
    subgraph W0["Wave 0: 결정 반영 & 기반"]
        T56["T5-6 결정된 보험·물리 수치 반영"]
        T510["T5-10 세이브 마이그레이션 & 빌드 파이프라인"]
        T511["T5-11 운영 관측성"]
    end

    subgraph W1["Wave 1: 자산 & 성능"]
        T52["T5-2 본판 아트·오디오 파이프라인"]
        T51["T5-1 성능 예산 & 최적화"]
    end

    subgraph W2["Wave 2: 플레이어 경험"]
        T53["T5-3 온보딩 튜토리얼"]
        T54["T5-4 입력 장치·접근성"]
        T55["T5-5 현지화"]
    end

    subgraph W3["Wave 3: 공정성 & 결정 의존 기능"]
        T57["T5-7 레이스 랭킹 (결정 시)"]
        T58["T5-8 고의성 판정 & 모더레이션"]
        T59["T5-9 유료 LLM 실연동 (결정 시)"]
    end

    subgraph W4["Wave 4: 베타 & RC"]
        T512["T5-12 클로즈드 베타 & RC 게이트"]
    end

    T52 --> T51
    T56 --> T53
    T55 --> T53
    T54 --> T53
    T511 --> T58
    T510 --> T512
    T51 --> T512
    T53 --> T512
    T57 --> T512
    T58 --> T512
    T59 --> T512
```

---

## 5. Phase 5 수락 체크리스트 (`AGENT_SPEC.md` v1.5 기준)

- [ ] `core/`가 `.NET Standard 2.1` + `"noEngineReferences": true`를 유지하며, 현지화 문구·자산 참조가 `core/`에 들어가지 않았는가? (`ARCH-01`)
- [ ] 본판 수치로 바뀐 `DEFERRED` 항목은 모두 사용자 결정 기록과 함께 `AGENT_SPEC.md` §5에 반영되었고, 나머지는 `[Prototype / Non-Final]` 표기가 유지되는가? (`AGENT_SPEC.md` §0-2)
- [ ] 무료 NPC 진단·게임머니 리포트가 LLM API를 호출하지 않고, 유료 AI 입력이 `PlayerObservableTelemetryBundle`과 동일한가? (`AI-01`)
- [ ] 원격 설정·운영 도구로 `AGREED` 불변식(예: `P >= 2N` 규칙, 체포 우선, 시민 NPC 충돌 보험위험도 비증가, `ReliefGrant` 0원)을 바꿀 수 없는가?
- [ ] 세이브 마이그레이션 후에도 실차 마모·손상과 `ReliefGrant` 플래그가 보존되고, 공식 검차가 자동 수리하지 않는가? (`VEHICLE-01`, `RACE-01`)
- [ ] 보행 총격전·총기 중심 플레이가 추가되지 않았는가? (GDD §1)
- [ ] `scripts/run_eval.ps1 -Label phase5-rc` + 네트워크 스모크 + 성능 벤치가 경고 0, 실패 0, `consoleErrors=0`으로 통과했는가? (`T5-12`)
