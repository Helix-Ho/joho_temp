# JOHO 개발 메모

## 빌드와 실행 (Mac)

```bash
dotnet build Joho.sln          # src/Joho.Rhino/bin/Debug/net7.0/Joho.rhp
dotnet test Joho.sln           # Rhino 없이 도는 Core 테스트
```

- .NET SDK는 Homebrew의 `dotnet`(11.x). 플러그인 타깃은 `net7.0`(Rhino 8의 RhinoCommon 기준), Rhino 8.38의 내장 런타임은 .NET 10.
- RhinoCommon·Eto·Rhino.UI는 NuGet `RhinoCommon` 패키지로 참조한다(`Directory.Build.props`의 `RhinoCommonVersion`).
- Rhino에 올리기: Rhino에서 `PlugInManager` → 설치로 `Joho.rhp` 선택, 또는 스크립트에서 `Rhino.PlugIns.PlugIn.LoadPlugIn(path)`. 이미 올라간 .rhp는 그 Rhino에서 다시 읽을 수 없으므로 새로 빌드하면 Rhino를 다시 띄운다.
- `initial_src/`는 참고 자료로, git에 넣지 않는다. 표준은 여기서 뽑아 `standard/`에 둔다.

## 쓰는 순서

1. Rhino에서 `Joho` 명령으로 패널을 연다.
2. **레이어** 탭: Rhino 레이어를 골라 도면 분류에 '연결'한다. 하위 레이어는 물려받는다. 분류 자체는 '분류 편집…'에서 고친다(이 파일에만 저장).
3. **도면** 탭: '새 단면…'(`JohoSection` 명령)으로 도면이 될 사각형을 만든다. 방식은 셋이고 명령 옵션으로 바꾼다.
   - `Point`(기본): 점 하나. 그 점이 중심이고 크기는 그 축척의 종이에 맞는 크기(종이 위 280×210mm).
   - `TwoPoint`: 사각형의 대각 두 모서리. `ThreePoint`: 왼쪽 아래 → 오른쪽 아래 → 높이(어떤 기울기든, 찍은 그대로).
   - `Plane`(점·2점): 작업 평면의 XY·YZ·ZX 가운데 어느 면에 놓을지.
   - 옵션은 단면의 방향과 상관없이 똑같이 적용된다: `Scale`(기본 200), `Flip`(반대쪽에서 보기),
     `Offset`(찍은 자리에서 보는 사람 쪽으로 띄우기. 평면도라면 바닥을 찍고 1200), `Depth`(보는 방향으로 읽는 거리, 0 = 모델 끝까지),
     `Above`(반대편으로 읽는 거리, 0 = 끔). 기본은 `Offset` 0, `Depth` 0, `Above` 0이고 마지막에 쓴 값을 Rhino를 끌 때까지 기억한다.
   - 코드는 단면이 수평인지 수직인지 따지지 않는다. MCP의 `joho_section_create`도 같은 세 방식(`point`·`two_point`·`three_point`)이다.
   '3D 미리보기'로 잘린 모습을 보고, '도면 만들기'로 모델 공간에 1:1 도면과 A3 레이아웃을 만든다. 표제란도 여기서 적는다.
4. **출력** 탭: 선두께 프리셋을 고르고 형식과 도면을 골라 내보낸다. AI에서 쓰려면 'MCP 서버 켜기'.

## M0에서 실제로 확인한 동작 (Rhino 8.38, macOS)

| 항목 | 결과 |
|---|---|
| 플러그인 로드, `Joho` 명령, 패널 | 동작 |
| 문서 사용자 텍스트·레이어 사용자 문자열 | 3dm 저장 후 다시 열어도 유지(한글 포함) |
| `FileDwg.Write` (헤드리스 문서, `.dwg`/`.dxf`) | `ColorMethod=ACI`, `FullLayerPath=false`로 평평한 레이어 이름, ACI 색(2·4·6·8·30·250 확인), 선종류 정의, LWPOLYLINE, 해치, 블록, 전부 ByLayer, `$INSUNITS=4`(mm). ezdxf 감사 오류 0 |
| 빈 상위 레이어 | DWG에 기록되지 않음. Rhino의 `Default` 레이어는 `0`과 별도로 남지 않음 |
| 레이아웃(A3) → PDF | 벡터, 종이 420×297, 선두께가 레이어 인쇄폭 그대로(0.05/0.13/0.20/0.30mm), 1:100에서 20m → 200mm |
| 레이아웃 → SVG | 레이어별 `<g>`, 선두께·색 반영 |
| 레이아웃 → PNG·JPG | `ViewCapture.CaptureToBitmap` + `Bitmap.Save` 동작 |
| `HiddenLineDrawing` 좌표 | `Flatten`과 무관하게 결과는 **카메라 좌표**(x=오른쪽, y=위). 카메라를 `단면 원점 − 시선×D`에 두고 위 방향을 단면 Y로 주면 결과 XY가 곧 단면 좌표다. `Flatten=false`면 z = −(D + 단면에서의 깊이) |

알려진 차이: DWG의 글꼴 스타일은 Rhino의 현재 주석 스타일 글꼴이 들어간다(표준 글꼴은 도곽 작업 때 맞춘다).

## M2~M5에서 더 확인한 동작

| 항목 | 결과 |
|---|---|
| 플러그인 다시 올리기 | 떠 있는 Rhino에서는 .rhp를 다시 올릴 수 없다. Rhino를 다시 띄운다 |
| `AddClippingPlane` | 뷰포트 id가 하나 이상 있어야 만들어진다. 만든 뒤 대상을 비우면 어느 뷰도 자르지 않는 개체가 된다 |
| `Linetypes.FindName(없는 이름)` | Continuous를 돌려준다. `Find`(색인)로 찾는다 |
| 레이아웃 → PNG·JPG | `ViewCapture.CaptureToBitmap`은 화면 표시색과 회색 종이가 나온다. `RhinoPageView.GetPreviewImage`가 인쇄 미리보기(흰 종이, 인쇄색·인쇄폭)를 준다. 가장자리 테두리 한 줄은 지운다 |
| 레이아웃의 주석 축척 | 디테일 안의 글자는 `TextHeight × DimensionScale`로 보인다. 축척된 블록 안의 글자는 한 번 더 커진다 → 도곽은 풀어서 놓는다 |
| 레이아웃의 해치 축척 | 무늬 해치는 디테일 축척만큼 다시 커진다(솔리드는 무관) → 무늬는 선으로 놓는다 |
| 레이아웃의 선종류 | 기본 선종류는 디테일 축척만큼 다시 커져 점선이 실선처럼 나온다. `Linetype.AlwaysModelDistances = true`면 모델 공간 그대로 나온다 |
| DWG 쓰기: 이어진 직선+호 | `SplitPolycurves = true`면 LINE·ARC로 나뉜다. false면 스플라인이 된다 |
| DWG 쓰기: 선종류 축척 | 개체의 `LinetypePatternScale`이 엔티티 ltscale로 나간다. `$LTSCALE`은 1 |
| DWG 글꼴 | 글자의 Font 개체 이름이 스타일의 트루타입 이름으로 나간다(컴퓨터에 그 글꼴이 없어도) |

## 수정 1차에서 확인한 동작 (단면 표현, 표제란)

| 항목 | 결과 |
|---|---|
| 클리핑 평면의 그림 숨기기 | `DisplayConduit.PreDrawObject`에서 그 개체만 `e.DrawObject = false`로 하면 Rhino의 클리핑 평면 그림이 사라진다. 개체는 그대로 선택·이동되고 자르기도 계속된다 |
| `DrawPatternedLine` | Mac에서는 무늬를 그리지 않고 실선이 된다. `DrawDottedLine`은 된다 → 점선은 화면 픽셀 크기에 맞춰 토막을 직접 나눈다(`SectionGlyph.Dashed`) |
| `DrawArrowHead` | 화면에서 너무 가늘다 → 화면을 향하는 채운 세모를 직접 그린다(`SectionGlyph.Head`) |
| 컨듀잇의 범위 | `CalculateBoundingBox`에 넣지 않은 것은 뷰를 움직일 때 화면 앞뒤에서 잘린다. 그리는 것 전부의 범위를 넣는다(`SectionGlyph.Bounds`) |
| 레이어 색 | `ObjectAttributes.DrawColor(doc, viewportId)`를 그릴 때마다 읽으면 레이어 색 변경이 바로 반영된다 |
| DXF·DWG의 글자 폭 | Rhino는 MTEXT의 폭(group 41)을 실제 글자보다 두 배쯤 넓게 쓴다(줄바꿈용 상자). 글자 범위를 볼 때 이 값을 쓰면 안 된다 → `verify_export.py`는 표준 글꼴로 직접 잰다 |
| 플러그인 설정 | `PlugIn.Settings`에 쓴 뒤 `SaveSettings()`를 부르면 Rhino를 껐다 켜도 남는다(회사 연락처 기억에 쓴다) |
| 화면 캡처 | 표시 모드를 바꾼 직후의 `CaptureToBitmap`은 이전 모드로 찍힐 수 있다(`RhinoApp.Wait()` 뒤에 찍는다) |
| 은선 제거의 재현성 | 같은 입력에서도 선 조각 수가 한두 개 달라질 수 있다(다중 스레드). 모양은 같다 |
| 속도 | 시험 모델(개체 85개)에서 도면 한 장 0.3~0.7초. 화면이 꺼져 있으면 macOS가 Rhino를 느리게 돌려 2~3초가 된다 |

## 검사

```
dotnet test Joho.sln                                    Rhino 없이 도는 단위 테스트
python3 tools/check/run_check.py                        Rhino 안의 JOHO를 MCP로 검사(시험 모델 + MCP 서버 켜기)
tools/verify/.venv/bin/python tools/verify/verify_export.py <내보낸 폴더> --preset standard --ctb <J_CTB_100.ctb>
```

`run_check.py`는 회사 연락처를 바꿔 보고 끝에 기본값으로 되돌린다(이 컴퓨터가 기억한 연락처도 지워진다).
다른 포트의 서버를 볼 때는 `JOHO_MCP_URL=http://127.0.0.1:<포트>/mcp/`.

`verify_export.py`는 AutoCAD 없이 DXF 감사, 표준 대조, PDF 선두께, CTB를 입힌 CAD 그림과 Rhino PDF의 겹침을 본다.
DWG는 내보낼 때 플러그인이 스스로 다시 읽어 견준다(`joho_export` 결과의 `check`).

## 패키지

```
tools/package/build_yak.sh        out/ 아래에 Mac용 yak 패키지를 만든다
```

