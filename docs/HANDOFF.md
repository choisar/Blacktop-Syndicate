# Blacktop Syndicate — 세션 핸드오프 및 현재 진행 현황

**기준 시점:** 2026-12-12 · **기준 브랜치:** `main`  
**정본 문서 (필독):**
- 사람용 기획서 (v1.4): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- AI 에이전트 설계 계약서 (v1.4): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 로컬 Unity CLI 및 실행 가이드: [`README.md`](../README.md)

---

## 1. 지금까지 완료된 작업 (MVP Phase 1 완료)

1. **기획·설계 인터뷰(`/grill-me`) 완료 및 v1.4 문서 확정**
   - 2-프로파일 체제 통합: `COMPETITIVE`(공식 레이스·전용 테스트 트랙) vs `STREET_ACTION`(공유 오픈월드·불법 레이스·하이스트·경찰 추격 통합).
   - 순수 C# 6-DOF 물리 소유권(`core/`) + 정적 지형 쿼리 추상화(`IWorldCollisionQuery`) 확정.
   - 공식 레이스 검차(`RACE-01` 자동 수리/초기화 금지), 경찰 배분 `P >= 2N` 최소 1대 보장(`POLICE-02`), 추격 중 전손 시 체포 우선(`POLICE-01`), PvP 중심 보험위험도(`INS-01`) 및 구조화된 경고 태그 면책(`INS-02`), 파산 무료 대여차 + `ReliefGrant` 악용 방지(`VEHICLE-01`), 관측 가능 텔레메트리 동일성 및 무료 규칙 NPC vs 유료 LLM 분리(`AI-01`) 확정.
2. **모노레포 및 빌드 격리 구축 (`docs/`, `core/`, `tests/`, `unity/`)**
   - [`Directory.Build.props`](../Directory.Build.props)가 모든 `.NET` 빌드 산출물(`bin/`, `obj/`)을 `.dotnet-build/`로 격리해 `dotnet test`와 Unity 로컬 UPM 패키지(`com.blacktop.core` → `file:../../core`)가 충돌 없이 공존.
3. **순수 C# 6-DOF 주행 시뮬레이션 및 텔레메트리 코어 (`core/`)**
   - `netstandard2.1` / C# 9.0 / 외부 NuGet 0개 / `Blacktop.Core.asmdef` `"noEngineReferences": true`.
   - `RigidBody6Dof`, `SuspensionAndTireSolver`(4륜 레이캐스트 서스펜션, ARB, 하중 민감도, 브러시 복합 슬립, 열/마모), `PowertrainAndBrakeSolver`(토크 곡선, 발진 슬립 클러치, 등가 회전관성, 6단 기어 + LSD, 니트로 + 냉각수 열 부하, 브레이크 밸런스/페이드/ABS/TCS), `IExternalForceSource`(Phase 2 하푼/윈치 확장용 빈 훅), `TelemetryRecorder` + `TelemetryJsonExporter` / `TelemetryMarkdownExporter`.
4. **헤드리스 자동 검증 (`tests/`)**
   - `dotnet test BlacktopSyndicate.sln --configuration Release` **13 / 13 전체 통과** (경고·오류 0건: 아키텍처 가드레일 4건, 결정론·동역학 6건, 2-프로파일 비교·실시간 전환 2건, 텔레메트리 JSON/MD 내보내기 1건).
5. **Unity `6000.7.0f1` 테스트 트랙 연동 및 실주행 확인 (`unity/`)**
   - `unity-plugin-setup` 브랜치(Unity `6000.7.0f1` `ProjectSettings`, `.meta`, Unity AI 플러그인, `README.md` Unity CLI 가이드)를 `main`에 통합 완료하고 잔여 원격 브랜치 정리 완료.
   - 로컬 PC Unity `6000.7.0f1` 에디터에서 `PrototypeTestTrack.unity` Play Mode 진입 및 차량 주행 확인 완료.

---

## 2. 새 세션(로컬 Unity CLI 포함) 작업 시 필수 가드레일

1. **절대 금지 (`AGENT_SPEC.md` 0장 & 6장):**
   - `core/` 내부에 `UnityEngine` / `MonoBehaviour`를 절대 import하지 않는다 (`noEngineReferences: true` 유지).
   - 차량 이동에 Unity `Rigidbody` / `WheelCollider`를 쓰지 않는다 (6-DOF 적분 소유권은 `core/`).
   - 물리 솔버(`core/Runtime/Physics/`) 내부에 `ProfileId` 문자열이나 게임 모드 분기(`if (isHeist)`)를 넣지 않는다.
   - `DEFERRED` 항목(최종 본판 엔진, MMR/Elo, 보험 회복 수식, 고의성 판정 임계값, 최종 물리 파라미터, 멀티 인원 등)을 사용자 합의 없이 확정하지 않는다.
2. **코드 변경 후 검증 루틴:**
   - `core/` 또는 `tests/` 수정 시 반드시 `dotnet test BlacktopSyndicate.sln --configuration Release` 실행(13/13+ 통과, 경고 0건) 및 `core/bin`, `core/obj` 미생성 확인.
   - 로컬 PC에서는 Unity CLI / Unity Editor로 씬 컴파일 및 Play Mode 주행·HUD·`F9` 텔레메트리 추출을 병행 검증.

---

## 3. 다음 작업 후보 (우선순위 제안)

1. **MVP Phase 1 주행 손맛·테스트 트랙 폴리싱 (로컬 Unity CLI 활용):**
   - 실제 주행 체감 피드백을 바탕으로 `COMPETITIVE` vs `STREET_ACTION` 프로토타입 계수(조향 감응, 오버스티어 복원감, 기어비·브레이크 감각, 카메라 추적감) 미세 조정.
   - 테스트 트랙 레이아웃·시각 피드백(스키드마크, 타이어 연기, 계기판/HUD 시인성, 실시간 세팅 조정 UI) 개선.
   - `F9`로 추출한 JSON/Markdown 주행 로그를 직접 분석하며 세팅 변화(ARB, 브레이크 밸런스, 기어비)의 인과성 체감 검증.
2. **MVP Phase 2 착수 (Phase 1 손맛 검증 완료 후):**
   - 단방향 `Fact Event` 파이프라인(`VehicleCollision` + 직전 구간 운동학 요약 + 당사자별 `ActorContext`, `VehicleDestroyed`, `VehicleRecovered`) 구현.
   - 차량 파괴·수리·파산 무료 대여차/`ReliefGrant` 도메인 서비스 구현.
   - `IExternalForceSource`를 활용한 실제 하푼/윈치 외부 장력 가젯 및 규칙 기반 무료 NPC 진단기 구현.
   - 경찰 추격·`POLICE-02` (`P >= 2N` 최소 1대 보장) 배분 AI 및 보험 시스템 연결.
