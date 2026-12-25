# JOHO 데이터 스키마 (버전 1)

JOHO는 외부 파일을 만들지 않는다. 모든 데이터는 3dm 안에 있고, 플러그인이 없는 Rhino에서도 파일은 그대로 열린다
(단면은 평범한 클리핑 평면으로, 도면은 일반 선·해치·글자로 보인다).

모델 개체에는 아무것도 쓰지 않는다. Rhino 레이어의 이름·색·재질·단면 스타일도 건드리지 않는다.

## 어디에 무엇을 두는가

| 위치 | 키 | 내용 |
|---|---|---|
| 문서 사용자 텍스트 | `JOHO\schema` | 스키마 버전(`1`) |
| | `JOHO\standard` | 이 파일에서 고친 표준 전체(JSON). 없으면 플러그인에 내장된 사내 표준을 쓴다 |
| | `JOHO\project` | 표제란 공통 항목 `{project1, project2, project3, contact}`. `contact`는 회사 연락처 줄 목록(위→아래). 없으면 아직 정하지 않은 것이고, 도면을 처음 만들 때 그때 쓰인 값이 적힌다 |
| | `JOHO\settings` | `{preset, autoUpdate, unclassified, showAdditions}` |
| 모델 레이어의 사용자 문자열 | `joho.class` | 연결된 도면 분류 id. 없으면 가장 가까운 상위 레이어의 분류를 물려받는다 |
| | `joho.note` | 짧은 메모 |
| 단면 개체(클리핑 평면)의 사용자 문자열 | `joho.section` | 아래 SectionData(JSON) |
| 생성된 2D 개체의 사용자 문자열 | `joho.gen` | 속한 단면의 id. 갱신 때 이 표식이 있는 것만 지우고 다시 쓴다 |
| | `joho.part` | `title` = 도곽(틀과 고정 글자), `pattern` = 무늬 채움을 이루는 선. CAD로 내보낼 때 각각 블록 하나, 해치 하나로 바꾼다 |
| 주기 요소(덧그린 것)의 사용자 문자열 | `joho.anno` | `단면 id:묶음 이름`. `joho_annotate`가 놓은 것. 같은 묶음을 다시 보내면 이 표식이 같은 것을 지우고 새로 놓는다. 표식을 지우면 평범한 덧그린 것이 된다 |
| | `joho.anno.item` | `순번:항목 JSON`. 그 개체가 나온 요청 항목(보낸 그대로). `joho_annotate_read`가 이것으로 묶음을 다시 돌려준다. 한 항목에서 나온 개체들은 값이 같다 |
| | `joho.anno.around` | 그 묶음을 놓을 때 준 `around`(JSON). 주지 않았으면 없다 |

Rhino 플러그인 설정(이 컴퓨터에만 저장, 프로젝트 데이터 아님): MCP 서버 켬/끔, 사용자가 고친 회사 연락처(`TitleContact`, 새 파일의 기본값으로만 쓴다), 레이어 탭의 정렬(`LayerSort`: `Class`·`Name`, 없으면 레이어 순서).
회사 연락처가 정해지는 순서: 이 파일의 `contact` → 이 컴퓨터가 기억한 값 → 표준의 기본값.

## 설정 (`JOHO\settings`)

| 항목 | 값 | 기본 |
|---|---|---|
| `preset` | 선두께표 id. 내장 `standard`(J_CTB_100) · `thin`(JOHO(A3)) · `thick`(JOHO_DTL), 또는 이 파일에 불러오거나 복제한 표의 id. 없는 id면 `standard` | `standard` |
| `autoUpdate` | 모델이 바뀌면 도면을 다시 만든다 | `true` |
| `unclassified` | `Thin`(가는 중립선) · `Exclude`(그리지 않음) · `Highlight`(한 가지 강조색) | `Thin` |
| `showAdditions` | 덧그린 것을 보인다 | `true` |

## 단면 (`joho.section`)

절단 평면·사각형(도면 범위)·깊이는 클리핑 평면 개체의 형상 자체다. 그 밖의 것만 JSON으로 둔다.

| 항목 | 뜻 |
|---|---|
| `id` | 8자리 id |
| `name` | 도면명(표제란 DRAWING TITLE) |
| `scale` | 축척의 분모(100 = 1/100) |
| `opposite`, `oppositeDepth` | 절단면 반대편도 그리는지, 그 깊이(mm) |
| `number`, `fileNumber`, `date` | DWG NO., DWG FILE NO., DATE(비면 도면을 만든 달 `yyyy.MM`) |
| `origin` | 모델 공간에서 이 도면 도곽의 왼쪽 아래 `[x, y]`. 없으면 아직 도면을 만들지 않은 것 |
| `sheetScale` | 도면을 마지막으로 쓴 때의 축척(축척이 바뀌면 덧그린 것을 함께 옮긴다) |
| `layout` | 이 도면의 레이아웃(A3 한 장) id |

## JOHO가 만드는 레이어

- `JOHO::단면` — 단면 개체(클리핑 평면). 3D 뷰에서는 Rhino의 클리핑 평면 그림 대신 JOHO의 모습(굵은 사각형, 꼭짓점 화살표,
  점선 깊이 상자)으로 보이고, **이 레이어의 색**으로 그려진다. 처음 색은 먹색(뷰 바탕이 어두우면 밝은 회색)이다.
- `JOHO::도면::J-…` — 모든 도면이 J 레이어 한 벌을 함께 쓴다. 쓰인 것만 만든다. 표시색 = ACI 색, 선종류 = 표준,
  인쇄색·인쇄폭 = 지금 고른 프리셋의 값. `JOHO::도면` 자체는 인쇄하지 않는 레이어이고 레이아웃의 디테일 틀이 여기에 있다.

## 덧그린 것

`JOHO::도면` 아래 레이어에 있으면서 `joho.gen`이 없는 개체다. 도면을 다시 만들어도 남는다. 어느 도면의 것인지는
그 도면의 도곽 범위 안에 있는지로 정한다(도면이 옮겨지거나 축척이 바뀌면 함께 옮긴다). 내보낼 때는 보이는 것만 나간다.

주기 요소(`joho.anno`)도 덧그린 것이다. 치수는 Rhino 치수 개체이고 치수 스타일 `JOHO 1:<축척>`을 쓴다. 이 스타일은 표준의 `annotation` 값으로
플러그인이 만들고 맞춘다(주기를 놓을 때마다 표준 값으로 되돌린다). 축선 기호처럼 여러 개체로 된 요소는 Rhino 그룹 하나다.

## 표준 (`standard/joho-standard.json`, 파일별 사본은 `JOHO\standard`)

`layers`(J 레이어: 이름, ACI, 선종류, 용도, 인쇄 여부) · `linetypes` · `classes`(도면 분류) · `rules`(공통 규칙) ·
`presets`(선두께 프리셋: ACI → 인쇄색·두께) · `paper`(도곽 블록, 도면 칸, 표제란 항목 좌표) ·
`annotation`(주기 요소의 모양: 문자 스타일, 치수, 축선 기호, 레벨 표시, 지시선, 단면 표시, 화살표, 파단선, 방위. 길이는 종이 mm). 내용과 결정 근거는 `STANDARD.md`.

선두께표 하나: `{id, name, source, default: 펜, pens: {"색 번호": 펜}}`. 펜은 `{mm, color, screen}` —
`mm`은 선두께(없으면 개체 선두께), `color`는 `"#rrggbb"`(없으면 개체 색), `screen`은 농도 %(기본 100).
`default`는 가장 흔한 펜이고 `pens`에는 그것과 다른 색 번호만 적는다. `source`는 가져온 `.ctb`의 파일 이름.
CTB 탭에서 고치거나 불러온 표는 파일별 사본(`JOHO\standard`)의 `presets`에 들어간다. 고친 결과가 사내 표준과 똑같아지면 사본을 두지 않는다.
