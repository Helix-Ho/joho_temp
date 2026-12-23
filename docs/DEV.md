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
3. **도면** 탭: '새 단면…'(`JohoSection` 명령)으로 사각형과 깊이를 정한다. 수평·수직·3점 어느 것이든 된다.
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
| 은선 제거의 재현성 | 같은 입력에서도 선 조각 수가 한두 개 달라질 수 있다(다중 스레드). 모양은 같다 |
| 속도 | 시험 모델(개체 85개)에서 도면 한 장 0.3~0.7초. 화면이 꺼져 있으면 macOS가 Rhino를 느리게 돌려 2~3초가 된다 |

## 검사

```
dotnet test Joho.sln                                    Rhino 없이 도는 단위 테스트
python3 tools/check/run_check.py                        Rhino 안의 JOHO를 MCP로 검사(시험 모델 + MCP 서버 켜기)
tools/verify/.venv/bin/python tools/verify/verify_export.py <내보낸 폴더> --preset standard --ctb <J_CTB_100.ctb>
```

`verify_export.py`는 AutoCAD 없이 DXF 감사, 표준 대조, PDF 선두께, CTB를 입힌 CAD 그림과 Rhino PDF의 겹침을 본다.
DWG는 내보낼 때 플러그인이 스스로 다시 읽어 견준다(`joho_export` 결과의 `check`).

## 패키지

```
tools/package/build_yak.sh        out/ 아래에 Mac용 yak 패키지를 만든다
```

