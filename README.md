# Blacktop Syndicate

차량 중심 오픈월드 레이싱 · 차량 액션 하이스트 게임 프로젝트 (**MVP Phase 1: Unity 6 + 순수 C# 6-DOF 시뮬레이션 코어**).

## 문서 (Source of Truth — v1.4)

- **사람용 게임 디자인 문서 (GDD v1.4):** [`docs/GDD_human_ko.md`](./docs/GDD_human_ko.md)
- **AI 에이전트 설계 계약서 (Agent Spec v1.4):** [`docs/AGENT_SPEC.md`](./docs/AGENT_SPEC.md)

## 모노레포 디렉터리 구조

| 경로 | 역할 |
|---|---|
| `docs/` | 기획서(`GDD_human_ko.md`) 및 AI 에이전트 아키텍처·도메인 불변식 계약(`AGENT_SPEC.md`) |
| `core/` | 엔진 독립 순수 C#(`.NET Standard 2.1`, C# 9.0) 고정 타임스텝 6-DOF 차량 물리·프로파일·관측 텔레메트리 모듈 (`UnityEngine` 참조 0, `noEngineReferences: true` 강제) |
| `tests/` | Unity 실행 없이 구동되는 헤드리스 `.NET 8` 단위 테스트 (아키텍처 가드레일, 결정론, 하중 이동·동역학, 2-프로파일 비교, JSON/Markdown 텔레메트리 내보내기 검증) |
| `unity/` | Unity 6 (`6000.7.0f1`) 프레젠테이션·입력·지형 쿼리 어댑터 및 절차적 싱글 테스트 트랙(`PrototypeTestTrack`) |

> **빌드 산출물 격리:** 루트의 [`Directory.Build.props`](./Directory.Build.props)가 모든 `.NET` 빌드 산출물(`bin/`, `obj/`)을 `.dotnet-build/` 하위로 격리하므로, `dotnet test`와 Unity 6 로컬 UPM 패키지(`file:../../core`)가 충돌 없이 동일한 `core/` 소스를 공유합니다.

## 헤드리스 빌드 및 테스트 실행 (.NET SDK 8.0+)

```bash
dotnet build BlacktopSyndicate.sln --configuration Release
dotnet test BlacktopSyndicate.sln --configuration Release --verbosity normal
```

## Unity 6 테스트 트랙 실행 가이드

1. **Unity Hub**에서 `unity/` 디렉터리를 프로젝트로 추가하고 **Unity 6 (`6000.7.0f1`)**로 엽니다.
2. `Assets/Scenes/PrototypeTestTrack.unity` 씬을 열고 **Play**를 누릅니다.
3. 기본 조작키:
   - `W` / `S` (또는 `↑` / `↓`): 스로틀 / 브레이크
   - `A` / `D` (또는 `←` / `→`): 조향
   - `Space`: 핸드브레이크
   - `Left Shift`: 니트로(NOS) 부스트 (`AllowNitrous` 활성 시)
   - `Q` / `E`: 수동 기어 다운 / 업 (`M` 키로 자동/수동 변속 보조 전환)
   - `Tab`: 실시간 `PhysicsProfile` 전환 (`COMPETITIVE` ↔ `STREET_ACTION`)
   - `F9`: 현재까지의 관측 주행 텔레메트리(`PlayerObservableTelemetryBundle`)를 `.json` 및 `.md`로 내보내기
   - `R`: 차량 시작 위치 리셋

## 로컬 PC Unity CLI & Antigravity 연동 가이드

`unity/Packages/manifest.json`에 `com.unity.pipeline` 패키지가 이미 포함되어 있어, 로컬 PC에서 [Unity CLI](https://docs.unity.com/en-us/unity-cli/use-unity-cli)를 통해 Unity Editor를 직접 제어할 수 있습니다.

1. **Unity CLI 설치**
   - **Windows (PowerShell)**:
     ```powershell
     winget install Unity.CLI
     ```
   - **macOS / Linux**:
     ```bash
     curl -fsSL https://unity.com/install.sh | bash
     ```
2. **Antigravity용 Unity 공식 스킬 설치**
   ```bash
   unity skill install antigravity
   ```
3. **Unity 계정 로그인 및 라이선스 활성화**
   ```bash
   unity auth login
   unity license activate --personal --accept-eula
   ```
4. **에디터 설치(미설치 시) 및 프로젝트 실행**
   ```bash
   unity install 6000.7.0f1
   unity open ./unity
   ```
5. **연결 상태 점검**
   ```bash
   unity doctor
   ```