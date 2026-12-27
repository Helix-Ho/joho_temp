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
2. **레이어** 탭: 줄마다 있는 드롭다운으로 Rhino 레이어를 도면 분류에 연결한다(`— 해제`로 푼다). 하위 레이어는 물려받는다(`↳`).
   여러 줄을 골라 그중 한 줄을 바꾸면 모두에 적용된다.
   - 분류 이름 앞의 기호: 정사각형 틀의 왼쪽 반 = 절단선의 색, 오른쪽 반원 = 보이는 선의 색(화면의 색 번호 색).
   - 정렬 셋: `레이어 순서`(기본) · `분류`(분류마다 구분 줄, 접을 수 있다. 구분 줄의 드롭다운은 그 묶음을 통째로 옮긴다) · `이름`.
     어느 것도 Rhino의 레이어 순서를 바꾸지 않는다. 고른 정렬은 이 컴퓨터에 기억한다.
   - 정렬 줄 오른쪽의 `미분류`: 분류에 연결되지 않은 레이어를 어떻게 그릴지(`가는선` · `강조선` · `무시`).
   - 아래 정보란: 고른 레이어의 위계, 절단선·보이는 선(레이어 · 색 번호 · 두께), 인쇄 모습 미리보기.
   **분류** 탭: 분류가 쓰는 선을 고친다(이 파일에만 저장). 선은 표현(두께 · 선종류 · 색 번호)으로 고르고, 같은 표현의 J 레이어가 여럿이면
   옆 칸에서 이름을 고른다. 맨 위 '공통 선'은 모든 분류가 함께 쓰는 선이다(외곽선 · 반대편 선 · 미분류).
   '배경'을 켠 분류는 외곽선을 이루는 덩어리에서 빠진다.
   **CTB** 탭: 색 번호별 선두께 · 인쇄 색 · 농도를 고친다(이 파일에만 저장). `.ctb`로 내보내 AutoCAD에서 쓰고, `.ctb`를 불러와 쓸 수 있다.
3. **도면** 탭: '새 단면…'(`JohoSection` 명령)으로 도면이 될 사각형을 만든다. 방식은 셋이고 명령 옵션으로 바꾼다.
   - `Point`(기본): 점 하나. 그 점이 중심이고 크기는 그 축척의 종이에서 띠와 여백을 뺀 크기(종이 위 306×233mm).
   - `TwoPoint`: 사각형의 대각 두 모서리. `ThreePoint`: 왼쪽 아래 → 오른쪽 아래 → 높이(어떤 기울기든, 찍은 그대로).
   - `Plane`(점·2점): 작업 평면의 XY·YZ·ZX 가운데 어느 면에 놓을지.
   - 옵션은 단면의 방향과 상관없이 똑같이 적용된다: `Scale`(기본 200), `Flip`(반대쪽에서 보기),
     `Offset`(찍은 자리에서 보는 사람 쪽으로 띄우기. 평면도라면 바닥을 찍고 1200), `Depth`(보는 방향으로 읽는 거리, 0 = 모델 끝까지),
     `Above`(반대편으로 읽는 거리, 0 = 끔), `Outline`(외곽선: 배경이 아닌 것을 합친 덩어리를 감싸는 선을 굵게. 입면도·배치도에 켠다).
     기본은 `Offset` 0, `Depth` 0, `Above` 0, `Outline` No이고 마지막에 쓴 값을 Rhino를 끌 때까지 기억한다. 만든 뒤에는 도면 탭의 '외곽선 그리기'로 바꾼다.
   - 코드는 단면이 수평인지 수직인지 따지지 않는다. MCP의 `joho_section_create`도 같은 세 방식(`point`·`two_point`·`three_point`)이다.
   '3D 미리보기'로 잘린 모습을 보고, '도면 만들기'로 모델 공간에 1:1 도면과 A3 레이아웃을 만든다. 표제란도 여기서 적는다.
4. **출력** 탭: 선두께표(CTB 탭과 같은 선택)를 고르고 형식과 도면을 골라 내보낸다. AI에서 쓰려면 'MCP 서버 켜기'.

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
| 은선 제거의 재현성 | 같은 모델은 같은 도면을 낸다. 한 스레드로 돌리고(`DrawingEngine.Threads = false`, 아래 '은선 계산의 스레드') 개체를 id 순으로 모은다(파일을 다시 열어도 차례가 같다) |
| 속도 | 시험 모델(개체 85개)에서 도면 한 장 0.3~0.7초. 화면이 꺼져 있으면 macOS가 Rhino를 느리게 돌려 2~3초가 된다 |

## 수정 2차에서 확인한 동작 (패널의 표, CTB)

| 항목 | 결과 |
|---|---|
| Eto `Label`의 정렬 | 이 Rhino의 Eto에서는 정렬을 주지 않은 `Label`이 오른쪽에 붙어 그려진다. 만든 직후에 `Left`를 줘도 화면에 올라올 때 다시 풀린다 → 패널의 `OnLoadComplete`에서 모든 `Label`에 `TextAlignment.Left`를 준다(`UiFix.LeftAlignLabels`) |
| 표 칸의 드롭다운·그림 | `TreeGridView`·`GridView`에서 `ComboBoxCell`(항목은 `ListItem`의 Key/Text, 값은 Key)과 `ImageViewCell`이 Mac에서 줄마다 그려진다. 고르면 `CellEdited`가 오고 값은 `item.GetValue(열)`의 Key |
| Eto 그리기의 채움과 선 | 기본값(`PixelOffsetMode.None`)에서는 선(펜)만 반 픽셀 오른쪽 아래로 밀려 그려진다. 채운 도형에 테두리나 안쪽 고리를 겹치면 한쪽으로 치우쳐 보인다 → 기호·미리보기는 `PixelOffsetMode.Half`로 그리고 좌표를 반 픽셀 자리에 둔다(`ClassGlyph.Align`). `RectangleF.Inflate`는 대칭으로 줄어든다(원인이 아니었다) |
| `SegmentedButton` | `SelectionMode = Single`, `SelectedIndexChanged`로 토글처럼 쓸 수 있다 |
| `namespace Joho.UI` 안의 `Pen` | `Joho.Pen`(선두께표의 펜)으로 읽힌다. Eto의 펜을 쓰려면 `using Pen = Eto.Drawing.Pen;`을 namespace 줄 **뒤**에 둔다 |
| 패널을 그림으로 뽑기 | Eto 컨트롤의 `NSView`에서 `BitmapImageRepForCachingDisplayInRect` + `CacheDisplay`로 PNG를 만든다. 바탕이 투명하므로 어두운 바탕에 얹어서 본다 |
| 표 다시 채우기 | `DataStore`를 새로 주면 스크롤과 선택이 풀린다. 줄 구성이 같으면 값만 바꾸고 `ReloadData(범위)` |
| CTB 파일 | 머리말 `PIAFILEVERSION_2.0,CTBVER1,compress\r\npmzlibcodec` + 숫자 셋(검사합, 원래 길이, 압축 길이) + zlib으로 압축한 글. 검사합은 **압축한 데이터의 adler32**(회사 CTB `JOHO(A3)`·`JOHO_DTL`에서 확인. `J_CTB_100`·`SD용`의 값은 이 식과 다르다) |
| CTB의 색 | `color=-1`이 개체 색. `0xC3RRGGBB`가 지정 색인데, `0xC3FFFFFF`는 "지정 색" 표시(`color_policy`의 4)가 없으면 개체 색으로 읽는다. 선두께는 `custom_lineweight_table`의 칸 번호 + 1 (0 = 개체 선두께). 표는 27칸 |
| CTB 쓰기 검증 | 쓴 파일을 `standard/extract/ctb_to_presets.py`의 읽기와 ezdxf(`acadctb`)로 다시 읽어 회사 원본과 255색 모두 같음을 확인. **AutoCAD에서 여는 것은 이 컴퓨터에서 확인하지 못했다** |

## 3차(주기, 안내문, E2E)에서 확인한 동작

| 항목 | 결과 |
|---|---|
| Mac의 Rhino는 프로세스 하나 | 파일을 열면 같은 프로세스 안에 문서가 하나 더 생긴다. Rhino MCP의 슬롯도 문서마다 하나씩 생기고 이름이 바뀔 수 있다 |
| 활성 문서 | 문서 창을 닫으면 `RhinoDoc.ActiveDoc`이 null인 채로 남는다(`ActiveDoc = doc`으로도 바뀌지 않는다). JOHO는 그때 열린 문서가 하나뿐이면 그 문서를 쓴다(`CoreTools.DefaultDoc`) |
| 자동 저장 | 파일에서 연 문서는 저장 명령 없이도 제자리에 저장된다(연 지 1분 안에 덮어쓴 것을 확인). 받은 모델은 사본을 열어야 한다 |
| 창 없이 끝내기 | 문서마다 Rhino MCP의 `close_doc`(저장 안 함) → AppleScript `quit`. 저장 안 한 문서가 있으면 저장 시트가 뜨고, 그냥 죽이면 다음 실행 때 복구 창이 뜬다. `tools/e2e/README.md` |
| 치수 스타일 | `JOHO 1:<축척>`. 글자와 같은 규칙으로 레이아웃 주석 축척이 켜져 있으면 크기는 종이 mm + `DimensionScale = 축척`. 1,000 단위 쉼표는 스타일에 없어 치수 글자를 직접 적는다(`PlainText`) |
| DWG의 치수 | 치수·지시선은 치수 스타일에 묶여 있어, CAD용 임시 문서에 스타일(개체가 고쳐 쓴 값 포함)을 실제 크기로 구워 넣어야 한다. 화살촉 블록 `_Dot`은 0번 레이어·ByBlock으로 나간다(CAD 관례) |
| DXF의 선종류 축척 | 개체마다 도면 축척(100 등)이 들어가고 `$LTSCALE`은 1이다 |
| 명령 기록 창 | 스크립트가 수백 줄을 출력하면 Rhino가 10분 넘게 멈춘 일이 있다(NSTextView 배치). 긴 결과는 파일로 받는다 |
| 축선과 레벨 | `RefStore`. 3D의 개체에서 읽어 도면마다 `joho_annotate`의 grid·level 항목으로 바꿔 '축선·레벨' 묶음으로 놓는다(모양은 주기와 같은 코드). 기준 개체의 변화는 `AutoUpdater`가 따로 표시해 두었다가 묶음만 다시 놓는다. 명령 `JohoGrid`, `JohoLevel` |
| 기호 모음 | 기호의 모양은 표준의 데이터(`annotation.symbols`)이고 `Annotator.Context.Symbol`이 그린다. 축선·레벨·단면 표시·방위와 `symbol`·`level_mark` 항목이 모두 이것을 쓴다 |
| 사람용 주기 명령 | `JohoDim`, `JohoSymbol`, `JohoDetail`, `JohoNotes`, `JohoTable`, `JohoRevision`(`Commands/JohoAnnotateCommands.cs`). 찍은 점을 모델 좌표로 바꿔 `joho_annotate`와 같은 JSON 항목을 만들고 `Annotator.Apply`에 넘긴다. 바깥에 찍은 치수는 `Annotator.BandAt`으로 가까운 단(side·tier)에 붙는다 |
| 대지경계선 | `ClassDef.Vertical`. 곡선을 수직면으로 보고 `DrawingEngine.CutVertical`이 단면 평면과 만나는 선만 그린다. 보이는 선·반대편 선 계산에는 넣지 않는다 |
| 치수 숫자의 자리 | `Dimension.TextPosition`은 치수 평면의 좌표다. 세로 치수는 평면의 X축이 아래를 향하므로 잰 방향과 부호를 맞춘다. `GetTextRectangle`은 종이 크기의 사각형을 돌려주고(× `DimensionScale`), 문서에 넣기 전에는 쓸 수 없다 |
| 글자 가림(`DrawTextMask`) | 화면과 그림(PNG)에서는 뒤의 선을 가리지만 벡터 PDF에서는 가리지 않는다. 쓰지 않는다 |
| 용지 테두리 | 도곽 블록의 바깥 사각형(420×297)이 인쇄되면 PDF의 가장자리에 가는 선이 걸려 찍힌다(도면 자리에 따라 나왔다 안 나왔다 한다). 그 개체만 인쇄 안 함(`PlotWeight = -1`)으로 둔다 |
| 빈 도면 | `SectionData.Blank`. 단면은 클리핑 평면 개체가 데이터를 지니지만 빈 도면은 지닐 개체가 없어 문서 사용자 텍스트(`JOHO\sheets`)에 목록으로 둔다. `SectionStore.All`이 둘을 한 목록으로 돌려주고(`SectionFrame.OfBlank`: 크기 0, `ObjectId` 없음), 도곽·표제란·주기·내보내기·지우기는 단면과 같은 코드를 탄다. 엔진은 빈 입력을 돌려주고, 3D의 틀 표시(`PreviewConduit`)와 축선·레벨(`RefStore.Items`)은 건너뛴다. 모델 좌표와 축선·레벨 이름은 거절한다(놓일 자리를 짐작하지 않는다) |
| 빈 도면의 실행 취소 | 문서 사용자 텍스트는 Rhino의 실행 취소에 들지 않는다. `JohoDoc.SetBlankSheet`가 `AddCustomUndoEvent`로 그 도면 하나의 앞 상태를 적어 둔다(되돌릴 때 반대 방향을 다시 적는다). 확인한 것: 만들기를 되돌리면 목록에서 빠지고 만든 선은 다음 자동 갱신 때 지워진다. 지우기를 되돌리면 장과 주기가 돌아온다. 확인한 한계: 만들기를 되돌려도 레이아웃 페이지는 남는다(단면도 같다) |
| 지운 도면을 되돌릴 때 | 만든 선은 실행 취소 기록에 없다. `SectionStore.Delete`가 그 도면의 지문을 잊게 해서(`DrawingService.Forget`), 실행 취소로 단면이나 빈 도면이 돌아오면 자동 갱신이 선과 레이아웃을 다시 만든다(단면 199개, 빈 도면 84개가 다시 생기는 것을 확인. 자동 갱신이 꺼져 있으면 갱신 단추로) |
| 은선 계산의 스레드 | `HiddenLineDrawing.Compute(parameters, multipleThreads)`를 여러 스레드로 돌리면 같은 입력에서도 결과가 달라진다: 선을 끊는 자리, 겹친 모서리의 주인(`Visible` ↔ `Duplicate`), 장면 윤곽(`IsSceneSilhouette`)까지. 한 스레드로 돌리면 같다(280번 확인, 시간 차이 없음). `DrawingEngine.Threads = false`. `Duplicate`는 화면에서 겹치는 조각에 붙고 깊이가 다른 것(뒤에 가려진 모서리)에도 붙는다 |
| 축선을 비키는 치수 숫자 | `Annotator.Context.ClearNumbers`(계산은 `NumberSpread.Clear`). 요청의 항목을 다 놓고 옛 묶음을 지운 뒤에 한 번 돈다: 축선이 치수보다 나중에 놓이거나 옮겨질 수 있어서다. 이번에 놓은 치수를 보고, 이번에 축선을 놓았으면 그 도면의 모든 치수를 본다. 지금 자리에서 축선이 지나는 숫자만 옮긴다 |
| 검사 | `CheckService`. 출력 탭의 '검사', `JohoCheck`, `joho_drawing_check`가 함께 쓴다. 뒤처졌는지는 도면을 만들 때 3dm에 적어 둔 지문(`JOHO\drawings`)과 지금의 `DrawingService.Signature`를 견주어 안다. 지문은 Rhino를 다시 켜도 같아야 하므로 `GetHashCode`와 `RuntimeSerialNumber`를 쓰지 않고 개체의 id와 형상의 `DataCRC`로 낸다. 적힌 것이 없는 옛 파일의 도면만 `unknown`이다. 빈 도면은 보지 않는다. 자동 갱신과 내보내기는 전처럼 메모리의 지문을 쓴다: 파일을 연 뒤 처음에는 다시 만든다(다른 버전의 JOHO가 만든 도면일 수 있다) |
| 내보낸 장의 지문 | `ExportLog`. 같은 모델을 다시 열어 만들면 같은 선이 다른 방향·시작점으로 나오거나 다르게 나뉘었다(문서가 주는 개체의 차례가 바뀐다). 그래서 `DrawingEngine.Collect`가 개체를 id 순으로 모으고, 지문은 선을 마디로 나누어 방향과 차례를 보지 않고 적는다 |
| 안내문 | `guide/*.md`가 플러그인에 포함된다(`Joho.Guide.<파일>.md`). 파일 이름 앞의 숫자는 순서, 첫 줄은 제목, 둘째 문단은 한 줄 요약 |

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

