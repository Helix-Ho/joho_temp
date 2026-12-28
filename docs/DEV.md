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

## 도구 모음의 구조

JOHO는 서로 별개인 도구들의 모음이다. 지금 있는 것은 도면 도구, 대지 도구, 해 도구다.

- **만나는 자리는 Rhino 문서뿐이다.** 도구끼리 부르는 코드는 두지 않는다. 만나는 것은 셋: 평범한 레이어의 모델, 문서의 위치(위도·경도·북쪽), 문서 사용자 텍스트 `JOHO\…`(도구마다 자기 것만 쓴다).
- **패널·명령과 MCP는 같은 서비스 코드를 부른다.**
- **폴더**: 도면은 지금 자리(`Drawing/`, `Export/`, `Services/`, `UI/`, `Commands/`, `Mcp/`) 그대로다. 대지는 `src/Joho.Core/Site/`(Rhino 없는 부분)와 `src/Joho.Rhino/Site/`, 해는 `src/Joho.Core/Sun/`과 `src/Joho.Rhino/Sun/`. 폴더는 넣을 것이 생길 때 만든다.

### 도구를 더하는 법

`JohoPlugin.OnLoad`에서 `McpHost.Restore()` 앞에 등록한다(서버 안내문은 서버를 켤 때 한 번 만들어진다).

1. `McpHost.Registry.Add(new ToolSet("site", "대지", "SITE tool: …"))` — 이것 하나로 셋이 켜진다: 서버 안내문의 그 도구 문단(영어), `joho_guide` 목록의 묶음, `docs/MCP.md`의 묶음. 등록하지 않은 도구는 어디에도 나오지 않는다.
2. MCP 도구의 이름은 `joho_<id>_…`. 앞머리가 없는 것은 도면 도구의 것이다(첫 번째로 등록한 ToolSet).
3. 안내문은 `guide/<순서>-<id>.md` 또는 `guide/<순서>-<id>-<주제>.md`(예: `7-site.md`, `8-site-regulation.md`). 숫자를 뺀 이름의 앞머리가 도구를 정한다. 그 밖의 이름은 도면 도구의 주제다.
   첫 줄은 `# 제목`, 둘째 문단은 한 줄 요약.

**글의 길이.** Claude Code의 문서(code.claude.com/docs/en/mcp, 'Scale with MCP tool search', 2026-12-28에 읽음)에 따르면 Claude Code는 서버 안내문과 바로 싣는 도구의 설명을 4,096자에서,
도구 찾기로 뒤늦게 싣는 도구의 설명을 16,384자에서 자르고, 자른 뒤는 보이지 않는다(v2.1.296 앞에는 2,048자였다). 중요한 것은 앞에 쓴다.
지금 서버 안내문은 3,646자다. `joho_annotate`의 설명은 9,058자라서 바로 싣는 연결에서는 뒤가 잘린다(시험 루프는 명령줄로 불러 전체를 본다. 실제 MCP 연결에서는 확인하지 않았다).

도구를 등록하는 길은 둘이다.

| | 도는 곳 | 쓰는 때 |
|---|---|---|
| `McpHost.Add` | UI 스레드 | 문서만 읽고 쓰는 짧은 일 |
| `McpHost.AddAsync` | UI 스레드 밖. 도는 동안 Rhino 화면과 다른 MCP 호출이 멈추지 않는다 | 네트워크, 긴 계산. 문서를 읽고 쓰는 부분만 `RhinoDispatch.InvokeAsync(() => …)`로 감싼다. 인터넷을 쓰면 `openWorld: true` |

`AddAsync`의 처리기는 취소 토큰을 받는다. 토큰은 **MCP 서버가 꺼질 때**(패널에서 끔, Rhino 종료) 취소된다. 클라이언트가 연결을 끊거나 `notifications/cancelled`를 보내는 것은 처리기에 닿지 않는다.

### 문서의 위치

`Data/DocLocation.cs`가 읽는다(`joho_context`의 `location`). 북쪽은 모델 +Y에서 시계 방향으로 잰 도다(`joho_refs_set`의 `north`와 같은 방식이지만 다른 값이다: 그것은 도면 도구가 `JOHO\project`에 두는 값).
Rhino 8.38에서 확인한 것:

- 위치는 두 자리에 있다: `RhinoDoc.EarthAnchorPoint`와 `RenderSettings.Sun`. 해 설정의 값을 하나라도 바꾸면 해의 위도·경도·북쪽이 기준점에 함께 적힌다. 기준점만 바꾸면 해 설정은 그대로다. 둘을 같게 두려면 해 설정에 쓴다.
- `joho_context`는 기준점을 먼저 보고, 해 설정이 다르면 `sun_settings`로 함께 알린다.
- 새 문서는 둘 다 위도 0, 경도 0이고 `EarthLocationIsSet()`도 참이다. 그래서 0, 0은 정하지 않은 것으로 본다.
- `Sun.North`는 모델 +X에서 시계 반대 방향으로 잰 값이다(90 = +Y).

적는 것은 둘이다: 대지 도구(정하지 않은 문서에 대지를 만들 때, `DocLocation.Write`)와 해 도구(사용자가 정할 때, `SunLocation.Write`. 해 설정에 적고 기준점의 위도·경도·북쪽을 맞춘다. 모델 기준점과 표고는 두고 간다).

### VWorld 키

사용자마다 자기 키를 넣는다. 키는 이 컴퓨터의 **Rhino 플러그인 설정**에 있다(이름 `VWorldKey`. 다른 설정과 같은 자리라 운영체제를 가리지 않는다). 소스, 3dm, 로그, 명령 기록에는 적지 않는다.
MCP는 있음/없음만 알린다(`joho_context`의 `vworld_key`). 키를 읽는 것은 `VWorldKey.Read()` 하나이고 플러그인 안에서만 부를 수 있다(`internal`).

- Mac의 설정 파일: `~/Library/Application Support/McNeel/Rhinoceros/8.0/Plug-ins/Joho (9ab9d2ac-a494-40f5-8616-c4f02e85ce5c)/settings/settings-Scheme__Default.xml`
- **평문으로 저장된다.** 이 컴퓨터의 같은 사용자로 도는 프로그램과 Rhino 안의 스크립트는 읽을 수 있다. 설정 파일을 남에게 줄 때는 키가 들어 있는지 본다.

넣는 길 둘. 넣으면 Rhino를 다시 켜도 남는다. 저장된 키는 점으로 보이고 'KEY 보기'를 켜면 실제 키가 보인다. 바꾸려면 'KEY 삭제' 뒤에 새로 넣는다(원본과 같다). 'KEY 검증'은 그 키로 서울특별시청의 필지를 한 번 읽어 본다.

1. `JohoSite` 명령 → `JOHO 대지` 패널의 'Setting'.
2. `JohoSiteKey` 명령 → 같은 창. 명령줄로는 키를 받지 않는다(`-JohoSiteKey`는 상태만 적는다).

화면(`KeySection`)은 저장소(`KeyAccess`: 읽기·쓰기·지우기 함수)와 검증 함수를 밖에서 받는다. 사용자의 저장소는 `VWorldKey.Keys` 하나다. **화면의 시험은 메모리 저장소를 준 `KeySection`으로 한다**(`Joho.SiteChecks`의 `SitePanelChecks`).
`VWorldKey.Save`를 바로 부르는 시험은 사용자의 키와 같은 자리에 쓰게 된다. **시험 값을 넣기 전에 매번 키가 없는지 보고, 있으면 하지 않는다. 지울 때는 넣은 시험 값과 같을 때만 지운다.**

확인한 것(Rhino 8.38, Mac, 꾸민 값 `TEST-0000`, 2026-12-28): 넣으면 `vworld_key`가 true, Rhino를 껐다 켜도 남고, 지우면 설정 파일에서 사라진다. 넣은 동안 값이 있던 곳은 위의 설정 파일 하나다(Rhino 설정 폴더 전체, `joho_context`의 답, 명령 기록, 문서 사용자 텍스트, 저장한 3dm을 찾아보았다).
사용자의 키가 있는 상태에서 확인한 것(같은 날): 창에 점으로 보이고, 검증이 성공하고, 패널의 상태 글이 '검증 성공'으로 바뀐다. 넣기, 보기, 지우기는 메모리 저장소로 확인했다.

### 대지 도구의 코드

데이터가 어디서 오고 무엇을 돌려주는지, 주의와 이용 조건은 `SITE.md`. `src/Joho.Core/Site/`의 파일은 AHA 0.1.1(`initial_src/Tools/AHA_0.1.1/src/`)에서 옮긴 것이다. 이름공간만 `Joho.Site`로 바꾸고, 고친 곳은 아래가 전부다.

**데이터** — `src/Joho.Core/Site/`

| JOHO | AHA | 고친 곳 |
|---|---|---|
| `VWorldClient.cs` | `topo/api/rhino/Core/` | 필지가 없을 때의 예외를 `ParcelNotFoundException`(원본의 `InvalidOperationException`을 잇는다)으로. 후보에 지번 주소·도로명 주소·건물 이름을 따로 담는다 |
| `VWorldDataCollection.cs`, `VWorldBuildingClassification.cs`, `Terrain.cs` | `topo/api/rhino/Core/` | 없음 |
| `Geo.cs` | `topo/shared/Core/` | `AddressCandidate`에 칸 셋(위) |
| `TerrainData.cs`, `ParcelLandCategory.cs` | `topo/shared/Core/` | 없음 |
| `EumClient.cs` | `eum-crawl/shared/` | `LookupAsync`의 몸을 `Candidates`로 떼고 `ReadAllAsync`를 더했다: 다섯 쪽을 한 번 읽어 후보와 원문을 함께 낸다 |
| `EumParser.cs` | `eum-crawl/shared/` | 글 하나: '미확인 · 기존값 유지' → '미확인'(JOHO에는 기존값이 없다). 필지 화면이 아닐 때 화면의 `var errMsg = "…"`에 글이 있으면 그것을 알림에 옮긴다(`SiteMessage`) |
| `EumEvidence.cs` | `eum-crawl/shared/` | 없음 |
| `HttpsTransport.cs` | `aha/shared/` | 없음 |
| `SiteData.cs`, `SiteResults.cs` | (JOHO에서 새로) | 패널과 MCP가 함께 쓰는 서비스(실패를 상태와 알림으로)와 JSON의 모양 |

**엔진** — `src/Joho.Core/Site/Engine/`과 `src/Joho.Rhino/Site/Engine/`

`topo/shared/Core/`의 나머지 전부와 `topo/shared/Rhino/`의 `BuildingPlacement`·`PlanarPartition`·`PlanarTriangulation`(Rhino를 쓰지 않는다)은 Core에, `topo/shared/Rhino/`의 나머지는 `Joho.Rhino`에 있다. 줄바꿈(LF)과 이름공간만 바꿨고, 그 밖에 고친 파일은 아래가 전부다. 모양을 계산하는 코드는 고치지 않았다.

| 파일 | 고친 곳 |
|---|---|
| `ModelPart.cs` | 새 파일. 개체가 모델에서 무엇인지(역할, 영역, 높이의 근거)를 메모리에만 든다. 원본의 `AHA.*` 사용자 문자열과 `aha.info`(`TopoObjectInfo.cs`) 자리다 |
| `RhinoModel.cs`, `PlanarReferences.cs`, `XYModel.cs` | 꼬리표 사전 대신 `ModelPart`. 개체의 이름은 `SiteNames`에서. 알림 하나의 글(“개체에 상태를 기록했다”는 말을 뺐다) |
| `PreparedModel.cs` | `Commit`에 '같은 되돌리기 안에서 더 할 일'(기록과 위치)을 받는 겹침 하나 |
| `ModelDocumentWriter.cs` | 레이어 이름을 `SiteNames`로 바꿔 적는다(색은 원본 이름으로 고른다), 뿌리 이름의 번호, 되돌리기 이름 `JOHO 대지`. 레이어·개체에 문자열을 적지 않는다 |
| `NearTerrainSolid.cs` | 계산하는 동안만 쓰는 면 표식의 이름 |

**서비스** — 패널과 MCP가 함께 쓴다(JOHO에서 새로. 자료를 읽는 차례와 범위, 연산과 생성을 나누는 것은 원본의 `TopoService`·`TopoWorkflow`를 따랐다)

| 파일 | 하는 일 |
|---|---|
| `Joho.Core/Site/SiteRequest.cs` | 부탁(필지, 범위, 레벨, 옵션)과 JSON 이름, 검사 |
| `Joho.Core/Site/SiteReader.cs` | 자료 읽기(`ISiteSource`). 빠진 것은 `Missing`과 알림으로 |
| `Joho.Core/Site/SiteNames.cs`, `SiteRecords.cs` | 레이어와 개체의 이름, `JOHO\site`의 모양 |
| `Joho.Rhino/Site/SiteBuilder.cs` | 연산(`ComputeAsync`) → `SitePlan` → 생성(`Create`) |
| `Joho.Rhino/Site/SiteBuildResults.cs`, `SiteTools.cs` | MCP 결과의 모양, MCP 도구 |

패널에서 부르는 법:

```csharp
var context = ModelContext.Capture(doc);                 // UI 스레드. 단위가 없는 문서면 InvalidOperationException
var request = new SiteRequest(pnus) { WidthMetres = 400, DepthMetres = 400, Options = options };   // 지도에서 받은 필지가 있으면 Parcels = …(다시 읽지 않는다)
var answer = await SiteTools.Builder.ComputeAsync(context, request, new Progress<string>(ShowStage), cancel.Token);
if (answer.Value is { } plan)                            // 없으면 answer.Status와 answer.Notice
{
    // plan.SiteArea, plan.SiteElevation(), plan.ObjectCount, plan.Warnings를 보이고, '생성'을 누르면(UI 스레드):
    var made = SiteBuilder.Create(doc, plan);            // 레이어·개체·기록·위치. 되돌리기 한 번
}
// 다시 연산하거나 닫을 때 plan.Dispose()
```

- `ComputeAsync`는 문서를 건드리지 않는다. 취소하면 `OperationCanceledException`, 잘못 준 값이면 `ArgumentException`, 그 밖의 실패는 모두 상태와 알림이다. 형상 계산은 한 번에 하나만 돌고 나머지는 기다린다.
- 진행 알림(`IProgress<string>`)은 사람에게 보일 한국어 글이다. 계산하는 스레드에서 온다.
- `Create`는 문서의 단위나 허용오차가 계산한 때와 다르거나 Rhino 명령이 도는 중이면 만들지 않고 알린다. 같은 `plan`으로 두 번 부르면 처음 만든 것을 그대로 돌려준다(되돌린 뒤에도. 원본과 같다). 다시 만들려면 다시 연산한다.
- 만들거나 되돌리면 `JohoDoc`의 변경 알림(`JohoChange.Site`)이 온다.
- 문서 사용자 텍스트와 지구 기준점·해는 Rhino의 되돌리기에 들지 않으므로 `AddCustomUndoEvent`로 함께 되돌린다(`JohoDoc.SetSite`, `DocLocation.Write`).

**패널** — `src/Joho.Rhino/Site/`(화면)와 `src/Joho.Core/Site/`(Rhino 없이 시험하는 부분). 화면에서 달라진 곳은 `SITE.md`의 '패널'.

| JOHO | AHA | 고친 곳 |
|---|---|---|
| `SitePanel.cs` | `topo/api/rhino/TopoPanel.cs` | 구성, 글, 조건은 그대로. 읽기는 `SiteData`, 연산과 생성은 `SiteWork` |
| `TopoMap.html` | `topo/api/rhino/TopoMap.html` | 줄바꿈(LF)만. 플러그인에 심는다(`Joho.Site.TopoMap.html`). 밖을 부르지 않는다(CSP `default-src 'none'`) |
| `ModelRangeInput.cs` | 같은 이름 | 범위의 상수를 `SiteRequest`에서 |
| `SiteMapView.cs` | `WindowsMapView.cs`(WebView2) | Eto의 `WebView`로 새로 |
| `SiteWork.cs` | `aha/`의 `Jobs`, `TopoService` | 새로. 문서마다 연산 하나의 상태(연산 → 준비 → 생성). 대기열과 `job_id`가 없다. 계산과 만들기는 `SiteBuilder`를 부르기만 한다 |
| `RegulationSection.cs`, Core의 `RegulationView.cs` | `eum-crawl/rhino/EumPanel.cs` | 조회만. 구역별 표를 더했다 |
| `KeySection.cs`, Core의 `VWorldKeyState.cs` | `setting/rhino/`의 `SettingPanel`(키 부분), `KeyControlState`, `VWorldKeyState`, `CredentialAccess`(→ `KeyAccess`) | 운영체제의 저장소를 쓰는 부분을 뺐다 |
| Core의 `SitePanelText.cs` | `TopoPanel.cs`의 글 | 요약, 준비, 완료, 키 상태의 글만 떼었다 |

지도 창의 통로(Rhino 8.38, Mac에서 확인. Windows에서는 돌려 보지 않았다):

- JS → C#: `window.eto.postMessage(글)` → `WebView.MessageReceived`. C# → JS: `ExecuteScriptAsync(본문)`. Eto가 본문을 함수로 싸므로 값을 받으려면 `return`이 있어야 한다. 메시지(`ready`·`tiles`·`pick`·`remove`와 `generation`)와 함수(`aha.center`·`fit`·`overlay`·`tile`·`refresh`)는 원본 그대로다.
- 네트워크는 C#만 쓴다. 지도 조각은 `SiteData.TileAsync`가 받아 `data:` 그림으로 넘긴다. 키와 키가 든 주소는 HTML과 JS에 없다. 조각은 메모리에만 있다.
- `LoadHtml`은 `about:blank`로 가는 것으로 보인다. 넣은 화면 하나에 한 번만 허락하고(`DocumentLoading`) 새로 고침, 다른 주소, 새 창은 막는다. 15초 안에 `ready`가 없으면 알림을 보이고, 늦게라도 오면 지도로 돌아온다.
- 연산하는 동안 온 `tiles`는 버린다. 그래서 끝나면 `aha.refresh()`로 다시 부르게 한다. 빠뜨리면 조각이 빈 채로 남는다.
- 패널의 Label에 직접 준 글꼴은 화면에 올라올 때 Rhino의 기본 모양으로 돌아간다. 이름 붙인 모양(`Label.Style`)은 남는다. 글꼴은 `UiFix`의 이름으로 준다.
- 되돌리기의 시험에는 `doc.Undo()`를 쓴다. 타이머에서 부른 `RhinoApp.RunScript("_Undo")`는 아무 일도 하지 않았다.

**패키지**: `Clipper2` 2.0.0, `NetTopologySuite` 2.6.0(`Joho.Core.csproj`. 원본과 같은 버전). 따라오는 패키지는 없다. DLL은 `Joho.rhp` 옆에 놓이고 Rhino(Mac)가 거기서 올린다. Rhino 8.38에는 같은 이름의 어셈블리가 없었다.

- 가져오지 않은 것: `TopoObjectInfo`, `EumApply`(AHA의 개체 정보), 작업 대기열(`Jobs`, `TopoService`), Setting의 Info와 MCP 부분, 운영체제의 키 저장소.
- net7.0과 LangVersion 12에서 원본 그대로 빌드된다. EUC-KR(CP949)은 .NET에 들어 있는 `CodePagesEncodingProvider`로 읽는다(새 패키지 없음). Rhino 8.38 안에서도 된다.
- 시험: `src/Joho.Tests/Site/`. AHA의 `DataChecks`·`TerrainChecks`(데이터 부분)·`BuildingSourceChecks`·`BuildingClassificationChecks`·EumCrawl의 검사를 옮겼고, 응답은 모두 꾸민 것이다. 네트워크를 쓰지 않는다. 엔진의 Rhino 없는 검사(`topo/checks/core/`)는 `Site/Engine/`에 원본의 묶음 그대로 있고 `EngineTests`가 부른다. 서비스의 읽기는 `SiteReaderTests`.
- Rhino 안의 시험: `src/Joho.SiteChecks`. `topo/checks/native/`를 옮긴 것과 서비스 시험(`SiteBuilderChecks`), 패널 시험(`SitePanelChecks`, 이름 "Panel". 원본의 `TopoPanelChecks`·`SettingNativeChecks`·`EumPanelChecks`에서 남은 것)이다. 꾸민 자료로 창 없는 문서에서 돈다. 돌리는 법은 `tools/check/site_check.py`(`run_python`으로 부른다. 전부에 5분쯤, 그동안 Rhino 화면이 자주 멈춘다). `run_check.py`에는 들지 않는다.
  꼬리표를 읽던 검사는 만들 때의 `ModelPart`를 개체 id로 찾아 읽는다(`Parts.cs`). 옮기지 않은 것 둘: `RecordedContourGeometryChecks`와 `RegionalFixtures`. 저장소에 없는 기록 자료가 있어야 돈다.
- `McpHost.AddAsync`로 등록한 도구가 도는 동안 `joho_context`가 바로 답한다(가장 늦은 답 0.024초, 토지이음을 읽는 0.34초 사이에 11번).

### 해 도구의 코드

무엇을 하고 원본과 어디가 다른지는 `SUN.md`. SunMotion 0.1.1(`initial_src/Tools/SunMotion_0.1.1/src/`)에서 옮겼다. 이름공간은 `Joho.Sun`. 이 이름공간 안에서 Rhino의 해는 `Rhino.Render.Sun`으로 온전히 적는다.

| JOHO | SunMotion | 고친 곳 |
|---|---|---|
| Core `Sun/Timeline.cs` | 같은 이름 | 없음(시간표, 절기) |
| Core `Sun/OutputSettings.cs` | 같은 이름 | 자동 이름 `JohoSun_`. 이름에 쓸 수 없는 글자를 운영체제와 상관없이 Windows의 것까지 거절한다(Mac의 목록은 `/`뿐이다) |
| Core `Sun/SunText.cs` | (새로) | 옵션의 저장 모양(JSON), 날짜 읽기, 북쪽의 두 표기, `info.txt`의 시간표 |
| `Sun/SunPosition.cs` | `LocationDialog.cs`의 `Apply` | 새로. 문서를 건드리지 않는 해의 계산(`SunPosition`), 위치 쓰기(`SunLocation`, 되돌리기 포함) |
| `Sun/SunSession.cs` | `Export.cs`의 `SunState` | 기준점도 되돌린다. 빌리는 동안의 규칙(저장, 닫기, 되돌리기 기록)과 앞뒤 견주기(`SunFootprint`)는 새로 |
| `Sun/DisplayScope.cs` | 같은 이름 | 끝나면 표시 모드를 지운다. 외곽선 배율 |
| `Sun/NeutralSun.cs` | 같은 이름 | 조명의 이름. 활성 문서가 아니어도 따라간다. 타이머에서 예외가 빠져나가지 않는다 |
| `Sun/FrameCrop.cs` | 같은 이름 | Mac의 System.Drawing에 `ImageAttributes.SetWrapMode`가 없어 Windows에서만 부른다 |
| `Sun/ViewportFrames.cs` | 같은 이름 | `FrameBuffer` 대신 `ViewCapture`. 어느 표시 모드로 그려졌는지 확인한다 |
| `Sun/FramePainter.cs`, `PreviewOverlay.cs` | `Export.cs`, `Preview.cs`의 그 부분 | 띠의 글꼴(Mac) |
| `Sun/PreviewPlayer.cs`, `ExportJob.cs` | `Preview.cs`, `Export.cs`의 그 부분 | `SunSession`을 쓴다. 영상은 뷰 하나만 보고, 한 걸음을 다른 스레드에서 잰다(창의 타이머는 Rhino가 뒤에 있으면 Mac이 늦춘다). 도우미가 없으면 프레임까지 |
| `Sun/SunService.cs` | `Preview.cs`의 `MotionApi` | 패널과 MCP가 함께 쓰는 하나. 한 장 그림, 기본값, 위치 없음과 바쁨 |
| `Sun/SunPanel.cs` | `Window.cs` | 창 → 문서별 패널. 좁은 폭 |
| `Sun/ClockInput.cs`, `LocationDialog.cs`, `PlaybackControls.cs` | 같은 이름 | 글자색과 정렬(Mac) |
| `Sun/SunEncoder.cs`, `tools/sun-encoder/` | `encoder/Encoder.cs` | Mac은 Swift로 새로 썼다. Windows의 것은 옮기지 않았다 |
| `Sun/SunSettings.cs`, `SunTools.cs`, `SunCommands.cs` | (새로) | 옵션의 기억(플러그인 설정 `SunOptions`), MCP 도구, `JohoSun` |

일조 시간 분석은 SunMotion에 없던 것이고 새로 썼다. 규칙과 확인한 것은 `SUN.md`의 '일조 시간 분석'.

| 자리 | 하는 일 |
|---|---|
| Core `Sun/SunHoursTime.cs` | 시간 칸(`SunHoursTime`), 점 하나의 총 시간과 가장 긴 연속 시간(`SunTally`), 넓이로 가중한 요약(`SunFigures`), 색띠(`SunColors`) |
| Core `Sun/SunCells.cs` | 메시의 면 → 격자보다 길지 않은 칸. 칸의 한계 |
| Core `Sun/SunShade.cs` | 광선이 막히는가(BVH), 칸마다 세기(여러 스레드) |
| Core `Sun/SunRecords.cs` | `JOHO\sun`의 모양, 패널에 보이는 표 |
| `Sun/SunModel.cs` | 문서에서 대상과 가리는 것 고르기(JOHO와 앞선 분석은 뺀다), 블록 풀기, 메시 만들기 |
| `Sun/SunHours.cs` | 서비스: 읽기(UI) → 계산(뒤) → 만들기(UI, 되돌리기 한 번). 범례 |
| `Sun/AwakeScope.cs` | 계산하는 동안 macOS가 뒤에 있는 Rhino를 재우지 않게 한다 |
| `Sun/HoursSection.cs` | 패널의 접힌 구역. MCP는 `SunTools.cs`의 `HoursAsync` |

```csharp
var request = new SunHoursRequest(new SunPick(objectIds, layerNames), gridMetres) { Date = day, StepMinutes = 10 };
var answer = await SunHours.RunAsync(doc, request, cancel);   // 아무 스레드에서나. 한 번에 하나. 진행은 SunHours.Current
if (answer.Result is { } made) { /* made.Total, made.Longest, made.Cells[i], made.Hours[i] */ } else { /* answer.Status, answer.Notice */ }
```

옮긴 파일 가운데 원본의 모양을 지킨 것은 `#nullable disable`로 시작한다.

**해의 위치를 쓰는 코드**(일조 시간 분석이 그렇게 한다)는 이것을 부른다. 문서를 읽지도 바꾸지도 않고, UI 스레드가 아니어도 된다(200번에 약 22 ms):

```csharp
var site = SunSite.Read(doc);                       // UI 스레드. site.IsSet이 거짓이면 위치가 없다(SunService.LocationProblem(doc)이 할 말을 준다)
SunAngle sun = SunPosition.At(site, localTime);     // 현지 시각. 여러 시각이면 IEnumerable<DateTime>을 준다(해 하나로 계산한다)
// sun.Altitude, sun.Azimuth(도), sun.IsUp, sun.Direction(빛이 나아가는 방향, 모델 좌표, 길이 1). 해를 보는 방향은 -sun.Direction
```

- 문서 밖에서 만든 `Rhino.Render.Sun`은 정확도가 `Minimum`으로 시작하고 문서의 해는 `Maximum`이다. 다른 값보다 **먼저** `Accuracy = Maximum`을 넣어야 같은 답이 나온다(아니면 고도 0.4°, 방위 3°까지 다르다). 정적 함수 `Sun.SunDirection`도 간이 계산이라 쓰지 않는다.
- 절기의 날짜는 `Seasons.LocalDate(해, 0~3, site.UtcOffset, site.Latitude)`(0 춘분, 1 하지, 2 추분, 3 동지).

**패널에 구역을 더하기**: `SunPanel`의 생성자에서 `root.AddRow(…)`로 차례대로 쌓는다. 구역 사이는 `Divider()`, 이름표가 있는 줄은 `Row("이름", 칸)`, 폭을 따라가는 칸은 `Stretch(칸, w => …)`(w는 412~640), 좁으면 아래로 접히는 것은 `Fold`. 만드는 동안 잠글 칸은 `editControls`에 넣는다. 이벤트의 몸은 `Safe(() => …)` 안에 둔다. **화면 이벤트와 타이머에서 빠져나간 예외는 Rhino(Mac)를 끝낸다.**

**문서의 해나 표시를 빌리는 일을 더하기**: `SunSession`을 만들고 끝나면 `Dispose`한다. 한 번에 하나만 한다(`SunService.Busy`). 계산만 하는 일은 이것이 필요 없다.

Rhino 8.38(Mac)에서 확인한 것:

- 해 설정의 어떤 값(시각, 켜짐)을 바꿔도 지구 기준점이 해의 위도·경도로 덮인다.
- `doc.Modified = false`를 넣어도 참으로 읽힌다. 문서를 저장하면 거짓이 된다.
- 표시 모드를 바꾸거나 그 설정을 고친 같은 걸음에 찍은 그림은 앞의 모드로 그려질 수 있다. 다음 걸음부터 바뀐다. 해를 옮긴 것은 같은 걸음에서도 맞게 나온다.
- 명령 밖에서 부른 `doc.Undo()`·`Redo()`와 Rhino MCP의 `run_python`은 되돌리기 기록을 열어 둔 채 끝난다. 시험에서는 `EndUndoRecord`로 닫고 이어 간다.
- 코드로 넣은 `Slider.Value`는 `ValueChanged`를 부르지 않는다(시험에서 사람을 흉내 낼 때).
- `Button.BackgroundColor`는 어둡게 섞여 흰색이 회색으로 보인다.

## 도면 도구를 쓰는 순서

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
| 안내문 | `guide/*.md`가 플러그인에 포함된다(`Joho.Guide.<파일>.md`). 파일 이름 앞의 숫자는 순서, 첫 줄은 제목, 둘째 문단은 한 줄 요약. 도구별로 묶는 규칙은 위 '도구를 더하는 법' |

- `LinearDimension.Create(AnnotationType.Rotated, …, rotationInPlane)`의 회전은 부호가 반대다(시계 방향이 +). 잰 방향의 각도가 θ면 −θ를 준다. +θ를 주면 치수선이 거울 각도로 그려지고 `NumericValue`도 그 방향으로 잰 값이 된다(0°와 90°에서는 차이가 없어 오래 드러나지 않았다). 세로 치수는 전과 같은 평면(+90°)으로 둔다.

## 검사

```
dotnet test Joho.sln                                    Rhino 없이 도는 단위 테스트
python3 tools/check/run_check.py                        Rhino 안의 JOHO를 MCP로 검사(시험 모델 + MCP 서버 켜기)
tools/check/site_map_check.cjs                          대지 패널의 지도 화면만 시험(node로 부른다, Rhino 없음)
tools/check/site_check.py                               대지 도구의 엔진과 서비스를 Rhino 안에서 시험(run_python으로 부른다, 네트워크 없음)
tools/check/sun_check.py                                해 도구의 미리보기·취소·실패·저장·되돌리기·패널·일조 시간을 Rhino 안에서 시험(비어 있는 새 문서에서 run_python으로 부른다)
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

