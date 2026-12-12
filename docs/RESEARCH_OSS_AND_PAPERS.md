# Blacktop Syndicate — 이식 가능 오픈소스 및 참고 연구 정리

**버전:** 1.0 · **작성일:** 2026-12-13  
**정본 준수 기준:** [`docs/AGENT_SPEC.md`](./AGENT_SPEC.md) v1.4 (`ARCH-01`, `PHYS-01`, `AI-01`, `POLICE-01/02`, `INS-01/02`, `PRODUCTION-ENGINE` = `DEFERRED`)

> [!NOTE]
> 모든 오픈소스 이식은 **`core/` 순수 C#(`.NET Standard 2.1`, `noEngineReferences: true`) 아키텍처 경계(`ARCH-01`)**를 침범하지 않는 방식으로만 적용한다. Unity `Rigidbody` / `WheelCollider` 기반 코드를 그대로 넣지 않고, 힘·타이어·자세 안정화·오디오 DSP 알고리즘만 `core/` 또는 `unity/` 프레젠테이션 레이어에 맞게 분리 포팅한다.

---

## 1. 프로젝트에 이식할 만한 오픈소스 (라이선스·레이어·우선순위)

### 1.1 차량 물리 · 타이어 · 6-DOF 코어 (`core/Runtime/Physics/`)

| 프로젝트 | 라이선스 / 언어 | 핵심 메커니즘 | Blacktop 적용 위치 및 상태 |
|---|---|---|---|
| **`SergeyMakeev/ArcadeCarPhysics`** | MIT / C# | 정규화 횡마찰, 5차 스무더스텝 핸드브레이크 감쇠, 착지 직후 슬립 완충, 공중 롤/피치 자세 안정화(`btKart` 방식) | **기적용 완료** — [`ArcadeCarPhysicsPort.cs`](../core/Runtime/Physics/ArcadeCarPhysicsPort.cs) (`STREET_ACTION` 공중 복원·드리프트 감쇠) |
| **`jrouwe/JoltPhysics`** | MIT / C++ | 멀티코어 친화 강체·충돌 파이프라인 및 `VehicleConstraint` (커스텀 휠/타이어 콜백 지원) | **Phase 2+ / `PRODUCTION-ENGINE` UE5·네이티브 C++ 검토 시 1순위** |
| **`JustInvoke/Randomation-Vehicle-Physics`** | MIT / C# | 세미심 구동계·서스펜션·부품 손상·기어/클러치 구조 | `COMPETITIVE` 프로파일 및 Phase 2 부품별 기계 손상 모델 참고 |
| **`svenlr/car-physics-pacejka`** | Open Source / C++ | Pacejka 복합 슬립 타이어 힘 모델 & 구동계 결합 | `PHYS-MODEL` 확정 시 브러시 타이어 모델 고도화 레퍼런스 |
| **`TUM FTM` (`open-car-dynamics`, `sim_vehicle_dynamics`)** | Open Source / Python·C++ | 뮌헨공대 자동차공학 표준 차량동역학·트랙 데이터베이스 | 6-DOF 동역학 벤치마크 및 언더스티어 구배 검증 기준 |
| **`projectchrono/chrono`** | BSD-3 / C++ | 다물체 차량동역학 및 지면-타이어 상호작용 | 오프로드/비포장(`SurfaceFrictionScale`) 정밀화 시 참고 |

### 1.2 프로시저럴 엔진·배기 오디오 DSP (`unity/Assets/Scripts/Runtime/`)

| 프로젝트 | 라이선스 / 언어 | 핵심 메커니즘 | Blacktop 적용 방향 |
|---|---|---|---|
| **`ange-yaghi/engine-sim`** & **`engine-sim-community-edition`** | Open Source / C++ | 실린더 점화 순서·흡배기 파이프 음향 도파관 기반 실시간 내연기관 음향 합성 | 현재 [`VehicleProceduralAudioController.cs`](../unity/Assets/Scripts/Runtime/VehicleProceduralAudioController.cs)의 배기 공진·오버런 버블을 차기 버전에서 점화 펄스·도파관 공명 모델로 고도화할 때 1순위 레퍼런스 |
| **`NEXSTEAD-GAMES/engine-sim-unity`** | Open Source / C#·Burst | `engine-sim` 엔진 음향 합성기의 Unity UPM·Burst 포팅 | Unity 6 `OnAudioFilterRead` / NativeArray Burst 파이프라인 참고 |
| **`antonio-r1/engine-sound-generator`** | Open Source / C++·Wasm | 경량 흡배기 도파관·반사 계수 기반 합성 | 모바일/저사양에서도 가벼운 배기 음색 필터 설계 참고 |
| **`ATG-Simulator/VehicleNoiseSynthesizer`** | Open Source / C# (Unity) | RPM·부하 연동 변속기·흡배기 합성 애드온 | 단수별 기어 와인·변속 블로우오프 레이어링 참고 |

### 1.3 관측 텔레메트리 분석 · 무료 NPC 진단기 (`AI-01` Pure C#)

| 프로젝트 / 데이터셋 | 라이선스 / 언어 | 핵심 메커니즘 | Blacktop 적용 방향 |
|---|---|---|---|
| **`theOehrly/Fast-F1`** | MIT / Python | 섹터 델타, 속도/스로틀/브레이크 트레이스, 타이어 열화·세팅 비교 분석 | 오프라인 `F9` JSON 분석 스크립트 및 `core/` 무료 결정론 NPC 진단기(`AI-01`) 규칙 설계 참고 |
| **`SpeedHQ/RaceIQ`** & **`LarsLaskowski/F1-Telemetry`** | Open Source / C# | .NET 기반 실시간 텔레메트리 수집·랩 비교·세팅 카탈로그 | Phase 2 C# 통계 리포트(게임머니 판매용, LLM 비용 0원) 구조 참고 |
| **`AssettoCorsaGym`** | Open Source / Python | 한계 주행 인간 드라이버 공개 텔레메트리 데이터셋 | `COMPETITIVE` 프로파일 슬립각·코너링 한계 검증용 외부 기준 데이터 |

---

## 2. 참고할 만한 연구 · 교과서 · GDC 기술 강연

### 2.1 심케이드 주행 손맛 · 조향 보조 (`PHYS-01`, `DriverInputConditioner`)
1. **Matthew Harris (Criterion Games — *Need for Speed / Burnout*), *"Vehicle Feel Masterclass: Balancing Arcade Accessibility with Simulation Depth"* (GDC):**
   - 슬립각 허용 창을 넓히고 조향 보조가 운전자 입력을 방해하지 않으면서 드리프트를 영웅적·직관적으로 느끼게 만드는 설계 원칙 (`STREET_ACTION` `YawStabilityDeadzoneDeg` 및 `OptimalSlipSteerLimitGain` 설계 근거).
2. **Hamish Young (Avalanche Studios), *"Vehicle Physics and Tire Dynamics in Just Cause 4"* (GDC Vault):**
   - 실차 MF-Tire 모델이 오픈월드 게임패드 환경에서 왜 갑작스러운 스냅(weight-transfer snap)을 유발하는지 분석하고, 마찰 클램프·하중 보정·보이지 않는 카운터스티어 보조를 결합하는 실전 기법 제시.
3. **IEEE / SAE *Steer-by-Wire (SbW) Self-Aligning Torque (SAT) Synthesis* & Chalmers Univ. 10-DOF DIL 시뮬레이터 연구:**
   - 횡가속도·슬립각으로부터 인공 복원 모멘트와 조향 저항감을 수학적으로 합성해 키보드/게임패드/FFB 휠의 조향감을 일관되게 조율하는 이론 근거.

### 2.2 타이어 모델 · 세팅 인과성 · 레이스 엔지니어링 (`PHYS-MODEL`, `AI-01`)
1. **Hans B. Pacejka, *"Tire and Vehicle Dynamics"* (Butterworth-Heinemann):**
   - Magic Formula($F_x/F_y$ 복합 슬립), 수직 하중 민감도(Load Sensitivity), 뉴매틱 트레일 기반 셀프 얼라이닝 토크(SAT) 정본.
2. **Milliken & Milliken, *"Race Car Vehicle Dynamics"*:**
   - **언더스티어 구배($K = d\delta / da_y$):** ARB 강성 배분($\%K_\phi$) 변화가 전후륜 하중 이동과 코너링 스티프니스 효율을 어떻게 바꾸는지 정량화.
   - **브레이크 마찰 타원($F_x$ vs $F_y$):** 브레이크 밸런스 전/후 이동이 제동거리, 락업 순서, 트레일 브레이킹 요 모멘트에 미치는 인과 관계.
   - **기어비 & 파워밴드 매칭:** 최종 감속비/단수별 비가 구동륜 종방향 힘($F_x$)과 휠스핀·가속 구간을 결정하는 원리.

### 2.3 Phase 2+ 도메인 AI 연구 (`POLICE-01/02`, `ICollisionIntentEvaluator`)
1. **다중 에이전트 추격-회피 · 포위(Encirclement) & 역할 배분 연구 (MATD3/MADDPG, GNN 포위망):**
   - 요격자(Interceptor) vs 차단자(Blocker) 동적 역할 할당 및 도주자 주변 기하학적 포위 링 형성 → `POLICE-02` `Encounter` 단위 경찰 유닛 배분(`P >= 2N`) 이후의 공간 전술 AI 설계에 활용.
2. **Responsibility-Sensitive Safety (RSS) 및 다중 에이전트 충돌 과실·고의성 분류 연구:**
   - 충돌 직전 짧은 구간의 운동학·입력 시계열을 바탕으로 우발적 과실과 고의적 가해를 판별하는 프레임워크 → `ARCH-01` `PreImpactKinematics` 기반 `ICollisionIntentEvaluator` (`ABUSE-DETECTION`은 현재 `DEFERRED`) 설계 시 참고.
