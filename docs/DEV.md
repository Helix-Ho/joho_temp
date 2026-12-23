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
