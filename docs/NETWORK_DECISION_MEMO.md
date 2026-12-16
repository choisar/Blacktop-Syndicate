# 네트워크 토폴로지 결정 메모 (`T4-1` 문서 부분, `NETWORK` DEFERRED)

**작성:** 2026-12-15 무인 실행 R12 · **상태:** 2026-12-16 사용자 결정으로 핵심 항목 **AGREED** (아래 0절)  
**근거:** R08 `core/Runtime/Network/ServerAuthorityDomainHost.cs` 하네스, 웹 조사(아래 출처·조회일), 저장소의 Unity 버전 `6000.7.0f1` (`unity/ProjectSettings/ProjectVersion.txt`)

> 측정 스파이크(대역폭, 150ms RTT·2% 손실 체감 오차, PhysX 발산량, 서버 CPU)는 Unity 실행이 필요해 이번에 하지 못했다. 이 메모는 **선택지와 질문을 정리**한 것이고, 수치 비교는 PC 세션 후속 작업이다.

---

## 0. 결정 결과 (AGREED, 2026-12-16 사용자 결정)

| 질문 (4절) | 결정 | 남은 DEFERRED |
|---|---|---|
| 1. 토폴로지 | **전용 서버 권한** (A안) | 개발용 호스트 모드 허용 여부 |
| 2. 세션당 인원 | **8인** | — |
| 3. 전송 계층 | **Unity Netcode 7.2 (GhostObject)** 로 스파이크 | 스파이크 결과 후 본판 확정 |
| 4. 호스팅 예산 | **무료 티어로 시작** | 유료 전환 시점·업체 (Multiplay 종료로 Edgegap/GameLift/Agones 등 중 선택) |
| 5. 안티치트 범위 | **서버 권한 + 입력/속도/순간이동 타당성 검사** | 검사 임계값 (`ABUSE-DETECTION`) |

`AGENT_SPEC.md` §5 `NETWORK` 항목에 반영함. 측정 스파이크(`T4-2`)는 Unity가 필요해 사용자 PC 세션에서 진행한다.

## 1. 지금 코드가 이미 정해 둔 것 (토폴로지와 무관)

R08 하네스로 확인된 서버 권한 경계는 어떤 토폴로지를 골라도 그대로 쓸 수 있다.

- 클라이언트는 **입력과 주장만** 보낸다. 보험위험도·악명·경찰 배분·하이스트 보상은 서버의 `FactEventBus`에서만 바뀐다 (`ARCH-01`).
- 위험도는 **가해자 플레이어 계정에만** 부과되고, NPC 가해는 아무에게도 부과되지 않는다 (`INS-01`).
- 위조 피해 주장은 서버 관측 사실이 없으면 거부된다. 서버 물리 충돌은 `ReportServerObservedCollision`으로 들어온다.

남은 질문은 "**그 서버를 누가, 어디서, 어떤 전송 계층으로 돌리느냐**"이다.

## 2. 토폴로지 3안

| | A. 전용 서버 권한 + 클라이언트 예측 | B. 호스트-클라이언트 (리슨 서버) | C. 결정론 롤백(락스텝) |
|---|---|---|---|
| 권한 위치 | 헤드리스 Unity 서버 | 플레이어 1명의 게임 | 모든 클라이언트가 같은 시뮬레이션 |
| 보험·악명 공정성 | 가장 강함 (서버만 판정) | 호스트가 판정을 조작할 수 있음 → 보험/악명 같은 계정 경제와 충돌 | 입력만 교환, 결과는 각자 계산 → 위조는 어렵지만 비결정성이 치명적 |
| PhysX 적합성 | 좋음 (서버 PhysX 결과가 정답, 클라이언트는 보정) | 좋음 | **나쁨** — PhysX는 플랫폼 간 비트 결정론을 보장하지 않음. core 6-DOF는 결정론이지만 v1.5에서 실주행은 PhysX로 옮김 |
| 운영비 | 서버 호스팅 비용 발생 | 거의 0 | 거의 0 (릴레이만) |
| 오픈월드 상시 세션 | 적합 | 호스트가 나가면 세션 종료 | 인원·월드 크기 늘수록 어려움 |
| 구현 난이도 | 중~상 (예측·보정) | 중 | 상 (전부 결정론으로 재작성) |

**추천 (결정은 사용자):** 계정 단위 보험위험도·악명·경찰 배분이 게임의 핵심 규칙이라, 호스트 조작 여지가 있는 B는 오픈월드 본판에 맞지 않는다. C는 v1.5에서 PhysX로 옮긴 결정과 충돌한다. **A안(전용 서버 권한)** 을 기본으로 하고, 초기 개발·친구 세션용으로만 B를 같은 코드로 허용하는 구성을 제안한다.

## 3. 전송 계층 후보 (조회일 2026-12-15)

| 후보 | 상태 (출처 기준) | 장점 | 주의 |
|---|---|---|---|
| **Unity Netcode (구 Netcode for Entities) 7.2 + GhostObject** | 2026-11-05 GhostObject API 첫 반복 공개. GameObject에서도 예측/롤백 사용. **Unity 6000.7 이상 필요** — 이 저장소가 바로 `6000.7.0f1`. 6000.7에 Rigidbody 예측/롤백을 위한 물리 개선 포함, `PredictionPhysicsUpdate()`에서 Netcode가 `Physics.Simulate()` 호출 | 서버 권한 + 클라이언트 예측이 공식 경로, PhysX 차량과 직접 맞물림 | "첫 반복"이라 오브젝트 풀링·예측 오차 스무딩·씬 배치 오브젝트 등이 아직 할 일 목록에 있음 |
| **Netcode for GameObjects (NGO) 2.9.x / 3.2** | 2.x에 `NetworkRigidbody`, `AnticipatedNetworkTransform`(클라이언트 예측 보조). 3.2.0은 Unity Netcode와 하이브리드 세션 지원 | 성숙, 자료 많음 | 본격 롤백 예측은 직접 구현해야 함 |
| **Photon Fusion 2** | 100 CCU 무료, 500 CCU $125/월, 1,000 CCU $250/월, 2,000 CCU $500/월 (페이지 "Last verified 2026-09-12"). Dedicated Server/Server Mode 지원, 호스팅은 별도 | 예측/롤백 내장, 빠른 프로토타입 | 서드파티 종속, CCU 과금 + 서버 호스팅 비용 별도 |

**호스팅 주의:** Unity의 Multiplay Game Server Hosting은 **2026-04-01부로 지원 종료**(새 서버 확장·할당 불가). 기존 고객은 "Multiplay by Rocket Science"로 이전. A안을 고르면 Edgegap·GameLift·Agones 등 외부 호스팅을 따로 정해야 한다.

## 4. 사용자가 정해 주셔야 할 것

1. **토폴로지:** A(전용 서버) / B(호스트) / A 기본 + B 개발용 — 중 무엇으로 할지
2. **세션당 인원:** Phase 4 초안 가정은 8인 `[추정]`. 4 / 8 / 16 중 목표
3. **전송 계층:** Unity Netcode 7.2(GhostObject) / NGO / Photon Fusion 2 — 위 표 기준으로 1개를 골라 스파이크
4. **호스팅 예산 범위:** 무료 티어로 시작할지, 월 고정비 상한이 있는지
5. **안티치트 범위:** 서버 권한 판정 외에 입력 검증(속도·텔레포트) 수준 (`ABUSE-DETECTION`과 함께)

결정되면 `AGENT_SPEC.md` §5의 `NETWORK`를 갱신하고, `T4-2` 이후는 고른 스택으로 측정 스파이크부터 진행한다.

## 출처 (조회일 2026-12-15)

- [Prediction in GameObject Netcode – GhostObjects Released (Unity Discussions)](https://discussions.unity.com/t/prediction-in-gameobject-netcode-ghostobjects-released/1741239/1)
- [Unity Netcode 6.6 manual](https://docs.unity3d.com/Packages/com.unity.netcode@6.6/manual/index.html)
- [Netcode for GameObjects 2.9 changelog](https://docs.unity3d.com/Packages/com.unity.netcode.gameobjects@2.9/changelog/CHANGELOG.html)
- [Netcode for GameObjects authority concepts](https://docs.unity3d.com/Packages/com.unity.netcode.gameobjects@2.6/manual/terms-concepts/authority.html)
- [Multiplay Deprecation notice (Unity Status)](https://status.unity.com/info_notices/362941)
- [Photon Fusion Pricing (2026)](https://crux.supercraft.host/blog/photon-fusion-pricing-2026/) · [Photon pricing blog](https://blog.photonengine.com/multiplayer-pricing-made-simple/)
