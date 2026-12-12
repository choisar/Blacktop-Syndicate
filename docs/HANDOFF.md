# Blacktop Syndicate — 세션 핸드오프 및 현재 진행 현황

**기준 시점:** 2026-12-13 · **기준 브랜치:** `main`  
**정본 문서 (필독):**
- 사람용 기획서 (v1.4): [`docs/GDD_human_ko.md`](./GDD_human_ko.md)
- AI 에이전트 설계 계약서 (v1.4): [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md)
- 이식 가능 오픈소스·연구 레퍼런스: [`docs/RESEARCH_OSS_AND_PAPERS.md`](./RESEARCH_OSS_AND_PAPERS.md)
- 로컬 Unity CLI 및 실행 가이드: [`README.md`](../README.md)

---

## 1. 지금까지 완료된 작업 (MVP Phase 1 완료 & 폴리싱 마감)

1. **기획·설계 인터뷰(`/grill-me`) 완료 및 v1.4 정본 확정**
   - 2-프로파일(`COMPETITIVE` vs `STREET_ACTION`), 순수 C# 6-DOF 물리 소유권(`core/`), `IWorldCollisionQuery`, 단방향 `Fact Event`, `RACE-01` 검차, `POLICE-01/02` (`P >= 2N`), `INS-01/02`, `VEHICLE-01` (`ReliefGrant`), `AI-01` 관측 동일성 확정.
2. **모노레포, 에이전트 가드레일 및 자동 평가 하네스 구축**
   - [`Directory.Build.props`](../Directory.Build.props)로 `.NET` 산출물 `.dotnet-build/` 격리.
   - `.agents/rules/` (`00-blacktop-invariants.md`, `10-orchestrator-guardrails.md`, `20-worker-guardrails.md`), `.agents/skills/hillclimb-eval/SKILL.md`, [`scripts/run_eval.ps1`](../scripts/run_eval.ps1) (아키텍처 가드레일 + `dotnet test` Release + 공식 Unity CLI `com.unity.pipeline` 콘솔/스모크/캡처 게이트).
3. **순수 C# 6-DOF 주행 시뮬레이션 · 입력 보정 · ArcadeCarPhysics (MIT) 포팅 (`core/`)**
   - `netstandard2.1` / C# 9.0 / 외부 NuGet 0개 / `Blacktop.Core.asmdef` `"noEngineReferences": true`.
   - `DriverInputConditioner`(최적 슬립각 기반 속도 감응 조향 제한, `STREET_ACTION` 셀프 얼라이닝 카운터스티어, 빠른 카운터스티어), `ArcadeCarPhysicsPort`(MIT `SergeyMakeev/ArcadeCarPhysics` 기반 공중 자세 안정화·정규화 횡마찰·5차 스무더스텝 핸드브레이크 감쇠·착지 슬립 완충).
   - 7대 주행 손맛 벤치마크 통과: `STREET_ACTION` 기준 `0-100` `4.28 s`, `100-0` `36.16 m`, `Skidpad` `1.21 G`, 핸드브레이크 드리프트 복귀 `14.1° -> 0.00°`.
4. **4개 그룹 관측 텔레메트리 & 3축 세팅 인과성 검증 (`core/`, `tests/`)**
   - `session_id`, `run_id`, `tick`, `timestamp_ms`, `mode`, `vehicle_preset`, `position/forward/velocity/angular_velocity/slip_angle_deg`, 입력·`drift_active`·`gear`, 휠별 `grounded/wheelspin/locked`, `airborne`, `collision_flag` 포함.
   - `dotnet test BlacktopSyndicate.sln --configuration Release` **23 / 23 전체 통과** (ARB, 브레이크 밸런스, 최종 감속비 3축 인과성 스윕 포함).
5. **Unity 6 (`6000.7.0f1`) 계기판·프로시저럴 오디오·시각 피드백·원형 점프 서킷 (`unity/`)**
   - `VehicleProceduralAudioController` (RPM/기어/부하/변속/블로우오프/레브리미터/NOS/타이어 마찰·스퀼/충돌 임팩트 덤프), `VehicleTrackVisualEffects` (풀링 스키드마크·연기), `TelemetryDebugHudAndExporter` (우하단 계기판·`F2` 실시간 세팅·우상단 미션 체크리스트·`F9` 내보내기), `PrototypeTrackBootstrap` (반경 `210 m` 원형 서킷 + `4.8°` 점프대 + `4.5 m` 외벽) & `PrototypeTrackAutopilot` (`F3`).

---

## 2. Phase 1 차후 폴리싱 백로그 (명시적 보류)

- **고속 주행 시 차체 들림(Lift) 완화:** 48분할 박스 트랙 이음매의 미세 단차 및 고속 다운포스/서스펜션 리바운드 댐핑 보정.
- **공중 물리 자연스러움 개선:** `STREET_ACTION` 공중 수평 복원 토크(`flightStabilizationGain`) 세기 조절 및 모든 바퀴가 공중에 떴을 때(`IsAirborne`) 차체 로컬 `-Up` 다운포스 비활성화.

---

## 3. MVP Phase 2 병렬 브랜치 로드맵

| 브랜치 | 분기 기준 | 담당 범위 |
|---|---|---|
| `phase2/tether-gadgets` | `main` | `IExternalForceSource` 기반 하푼/윈치 외부 장력 가젯 + 장착 중량/CoM 페널티 (`PHYS-01`) |
| `phase2/npc-engineer-diagnostics` | `main` | `PlayerObservableTelemetryBundle` 기반 무료 결정론 NPC 엔지니어 진단기 & 통계 비교 리포트 (`AI-01`) |
| `phase2/events-base` | `main` | 공유 불변 `Fact Event` DTO 및 `FactEventBus` 계약 (`ARCH-01`) |
| `phase2/fact-events-and-garage` | `phase2/events-base` | 직전 구간 운동학 버퍼 + 차량 파괴·수리·파산 무료 대여차/`ReliefGrant` 도메인 서비스 (`ARCH-01`, `VEHICLE-01`) |
| `phase2/police-pursuit-and-insurance` | `phase2/events-base` | 경찰 추격·`POLICE-02` (`P >= 2N`) 배분 + `ICollisionIntentEvaluator`·PvP 보험위험도·경고 태그 면책 (`POLICE-01/02`, `INS-01/02`) |
