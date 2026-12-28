# 이어서 작업하기 (다른 PC용 인수인계)

이 문서는 2026-12-28에 한 PC에서 하던 작업을 다른 PC에서 이어가기 위해 적었다. 계획의 전문은 `docs/PLAN_4.md`(JOHO 4차 — 도구 모음), 루프의 기록은 `docs/E2E.md`의 "시험 루프 T", 개발 메모는 `docs/DEV.md`다.

## 지금 어디까지 왔나

JOHO는 Rhino 8(Mac) 플러그인 하나에 든 **도구 모음**이다: 도면 도구(모델 → 사내 표준 도면), 대지 도구(AHA 지형 + 토지이음), 해 도구(SunMotion + 일조 시간 분석). 사람은 패널과 명령으로, AI는 플러그인 안의 MCP 서버(도구 35개, `docs/MCP.md`)로 같은 기능을 쓴다.

| 계획의 단계 | 상태 |
|---|---|
| 1 남은 결정 정리(도면 도구) | 끝 |
| 2 도구 모음의 틀 | 끝 |
| 3 대지: 데이터(VWorld, 토지이음) | 끝 |
| 4 대지: 엔진과 만들기 | 끝 |
| 5 대지: 패널(지도) | 끝 |
| 6 해: SunMotion 옮기기(그림, 영상) | 끝 |
| 7 해: 일조 시간 분석 | 끝 |
| 8 마무리(안내서, 문서, 검사) | 단계마다 했다. 화면을 사람 눈으로 보는 확인은 남았다 |
| 9 시험 루프(최대 10번) | T1, T2 끝. T3(경사지)는 아래 "하던 일" |

시험 루프에서 고친 것은 `docs/E2E.md`의 루프마다 적혀 있다. 마지막으로 넣은 기능은 **기울어진 치수**다(사용자 요청): `through`로 놓는 치수가 어느 각도로든 잰다(`direction`: 두 점, `across`: 두 점이나 축선 이름. 사람용 `JohoDim`의 Direction 옵션에 TwoPoints, Perpendicular).

## 하던 일 (T3)

경사지 주소(서울특별시 종로구 창의문로 145)로 A 세션의 **첫 결과까지** 받았다(`docs/E2E.md` "루프 T3"). 수정 요청과 B·C 세션은 돌리지 않았다.

- A의 결과물(3dm, 도면 14장)은 원래 PC의 `e2e/T3/A/`에만 있다(git에 없다). 새 PC에서는 T3를 A부터 다시 돌리는 편이 간단하다. 그러면 기울어진 치수가 든 플러그인으로 돌게 된다.
- T3의 A에서 새로 나온 것: 세션이 경사지를 평평하게 만들어 설계했다, 지형 메시의 모서리 선이 배치도에서 필지선처럼 보인다고 했다(확인하지 못함), 짧은 치수의 숫자가 보조선에 닿는다(세 루프째).

## 다음에 할 일

1. T3를 A부터 다시 돌린다. 볼 것: 경사지에서 건물이 지형 위에 놓이는가, 배치도·단면에 지형이 어떻게 나오는가, 기울어진 치수를 스스로 찾아 쓰는가.
2. 여러 필지 주소로 한 번 더(주소는 그 루프에서 고른다). 새로 배울 것이 없으면 루프를 멈춘다(최대 10번).
3. 사용자에게 남은 결정(아래).

## 사용자에게 남은 결정

- 도면 번호 체계, 용지 크기(A4·A2·A1), 상세 상자와 중심선의 레이어·선종류.
- AutoCAD에서 DWG를 열어 보는 확인, 세 도구의 화면을 사람이 눌러 보는 확인, Windows 빌드.
- 큰 대지에서 느린 `JoinEdges`(대지 엔진)를 손댈지. 기본은 그대로 둔다.
- `joho_annotate`의 설명 글이 9천 자를 넘는다. Claude Code가 미리 읽는 도구 설명은 4,096자에서 잘린다(`docs/DEV.md` "글의 길이"). 줄일지 정하지 않았다.
- 토지이음 후보값의 높이·층수: 표의 '제한규정' 칸("4층 이하")과 지역·지구 이름("고도지구(24m이하)")은 후보로 읽지 않는다(원본 AHA의 규칙). T1에서 한 번 걸렸다. 다시 걸리면 읽을지 묻는다.

## 지켜 온 원칙 (사용자가 정한 것)

- 모양은 규칙, 자리와 내용은 판단. 어디를 자를지·축선을 어디에 둘지·도면 구성·축척은 미리 규칙으로 만들지 않는다.
- 사람의 GUI와 MCP는 같은 기능, 같은 결과. 규칙은 단순하게, 예외 처리를 쌓지 않는다. 짐작으로 단정하지 않는다.
- **과하게 자동화하지 않는다.** 보이는 것은 사용자가 정한다(레이어를 끄거나 뷰를 잡는 것). 자동으로 숨기거나 빼지 않는다.
- 어떤 경우에도 오류로 끝나지 않고, 정보가 모자라면 모자란 만큼의 결과를 낸다.
- 모델은 자유롭게 둔다(모델 개체에 데이터를 쓰지 않는다). 도구는 서로 별개이고 Rhino 문서로만 만난다. 한 워크플로로 묶지 않는다.
- 추측한 까닭을 문서에 적지 않는다.
- 시험 루프의 평가: 자른 자리, 축선의 자리, 레벨, 도면 구성, 축척, 이름·번호의 차이는 설계 판단이다. 모양과 표기의 차이만 본다.
- E2E 세션과 구현 세션은 Opus High로 돌린다(가벼운 모델에서도 쓸 수 있는 도구여야 한다).

## VWorld 키

- 키는 **저장소에 없다.** 사용자마다 자기 키를 JOHO 대지 패널에 넣고, Rhino의 플러그인 설정에 남는다(Mac·Windows 공통, `docs/DEV.md` "VWorld 키").
- **새 PC에서는 패널에 키를 다시 넣어야 대지 도구가 움직인다.** AI는 키를 넣지도 읽지도 않는다. MCP는 키가 있는지만 알려 준다(`joho_context.vworld_key`).
- 커밋·푸시 전에 `python3 tools/check/keyscan.py`(이 PC에 저장된 키가 파일과 지난 커밋에 들어갔는지 센다. 키는 출력하지 않는다).

## 새 PC에서 준비할 것 (Mac)

1. Rhino 8, .NET SDK(`brew install dotnet`), Xcode 명령줄 도구(해 도구의 영상 인코더를 Swift로 빌드한다), Python 3, node(지도 화면 검사).
2. `dotnet build Joho.sln` → `src/Joho.Rhino/bin/Debug/net7.0/Joho.rhp`. NuGet에서 RhinoCommon, Clipper2, NetTopologySuite를 받는다. **Rhino가 켜진 채로 빌드하지 않는다.**
3. Rhino에서 `PlugInManager` → 설치로 `Joho.rhp`를 고른다. 대지 패널(`JohoSite`)에 VWorld 키를 넣는다.
4. `dotnet test Joho.sln`(280개가 통과해야 한다). Rhino 안의 전체 검사 `run_check.py`는 359개, 해 도구 `sun_check.py`는 133개, 대지 `site_check.py` 60개, 지도 `site_map_check.cjs` 39개다. Rhino 안의 검사는 `docs/DEV.md` "검사": 창이 있는 새 문서에 `tools/testmodel/make_testmodel.py`를 돌린 뒤 `python3 tools/check/run_check.py`.
5. 내보낸 도면을 그림으로 볼 때: `python3 -m venv tools/verify/.venv && tools/verify/.venv/bin/pip install -r tools/verify/requirements.txt`.
6. 저장소에 없는 것: `initial_src/`(원본 표준도·샘플 도면·AHA·SunMotion 원본. 참고만 한다, 고치지 않는다), `e2e/`(루프의 결과물), `out/`. 필요하면 원래 PC에서 따로 옮긴다. 없어도 빌드와 검사는 된다.

## 시험 루프를 돌리는 법

- 준비: `mkdir -p ~/Desktop/AX_e2e/{bin,log,run} && cp tools/e2e/joho ~/Desktop/AX_e2e/bin/ && chmod +x ~/Desktop/AX_e2e/bin/joho`. 세션은 이 명령줄 도구로 JOHO의 MCP를 부르고, 부른 것이 `~/Desktop/AX_e2e/log/<이름>.jsonl`에 남는다.
- 세션 하나: `python3 tools/e2e/finish.py <루프> - [--seed] --label <루프>-<세션>` → Rhino를 새로 띄운다(빈 문서) → 하위 세션(Opus, High)에 정해진 지침을 준다 → 끝나면 `python3 tools/e2e/finish.py <루프> <세션> --task <id> [--seed] --label <다음>`. 자세한 것은 `tools/e2e/README.md`.
- 지침의 글은 `docs/E2E.md`의 루프마다 적힌 의뢰문과 같다. 환경 설명은 고정이다: 작업 폴더, Rhino MCP, `~/Desktop/AX_e2e/bin/joho`의 세 가지 쓰임, "API 키나 비밀번호 같은 값은 어디서 보더라도 입력하거나 출력하거나 파일에 옮기지 마세요", 그리고 진행 방식(의뢰인은 자리에 없다, 마지막 보고의 네 항목). JOHO의 기능은 말하지 않는다.
- A 세션에는 첫 결과 뒤 수정 요청 하나를 보낸다(`finish.py <루프> - --snapshot A_v1 --label <루프>-A2`를 먼저). B·C에는 A의 3dm에서 `tools/e2e/strip_model.py`로 도면 데이터를 뺀 모델만 준다.
- Rhino를 켜고 끄기: `tools/e2e/rhino_up.sh`, 문서를 `close_doc`으로 하나씩 닫은 뒤 `tools/e2e/rhino_down.sh`. 세션 사이마다 Rhino를 새로 띄운다. 자기가 띄운 Rhino만 끈다.
- 시험 주소(공공시설): 평지 = 서울특별시 마포구 포은로6길 10(망원1동주민센터), 경사지 = 서울특별시 종로구 창의문로 145(부암동주민센터), 여러 필지 = 그 루프에서 고른다.
