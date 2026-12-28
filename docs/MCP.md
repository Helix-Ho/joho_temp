# JOHO MCP 도구

JOHO는 서로 별개인 도구들의 모음이다. 필요한 것만 쓴다. 도구끼리는 Rhino 문서로만 만난다.
MCP 도구의 이름 앞머리가 어느 도구의 것인지 말한다(`joho_<도구>_…`). 앞머리가 없는 것은 도면 도구의 것이고,
그 가운데 `joho_guide`와 `joho_context`는 모든 도구가 함께 쓴다.

패널에서 할 수 있는 일은 모두 MCP 도구로도 할 수 있다. 예외는 VWorld 키다: 있는지 없는지만 `joho_context`가 알려 주고, 넣고 지우는 것은 사람이 한다
(`JohoSite` 패널, `JohoSiteKey` 명령. `docs/DEV.md`). 서버는 플러그인 안에 있고 기본은 꺼져 있다.
JOHO 패널 → 출력 → 'MCP 서버 켜기'로 켠다(이 컴퓨터 안에서만 접속 가능, 켠 상태는 기억된다).

- 주소: `http://127.0.0.1:18941/mcp/` (Streamable HTTP, 상태 없음)
- 데이터는 레이어 단위다. 모델 개체 하나하나에 쓰는 도구는 없다.
- 여러 문서가 열려 있으면 `document_id`로 고른다(없으면 활성 문서). `joho_context`가 목록을 준다.
- 명령줄에서 불러 보기: `python3 tools/mcp_call.py joho_context`

이 문서는 `python3 tools/mcp_doc.py`로 서버에서 뽑아 만든다.

| 도구 | 패널에서 같은 일 |
|---|---|
| `joho_context` | (전체 상태 보기) |
| `joho_standard_read` / `joho_standard_update` | 레이어 탭 → 분류 편집… |
| `joho_layers_read` / `joho_layers_update` | 레이어 탭: 연결·해제, 메모 |
| `joho_section_list` / `_create` / `_update` / `_delete` | 도면 탭: 단면 목록, 새 단면(JohoSection), 이름·축척·깊이·반대편·뒤집기, 삭제 |
| `joho_section_preview` | 도면 탭: 3D 미리보기 |
| `joho_drawing_update` | 도면 탭: 도면 만들기, 모든 도면 갱신 |
| `joho_sheet_update` | 도면 탭: 표제란 |
| `joho_settings_update` | 출력 탭: 선두께 프리셋 / 도면 탭: 자동 갱신, 덧그린 것 보이기 / 레이어 탭: 미분류 레이어 |
| `joho_export` | 출력 탭: 내보내기, PDF 한 파일로도 묶기 |
| `joho_drawing_image` | (도면을 그림으로 보기) |
| `joho_drawing_check` | 출력 탭: 검사, `JohoCheck` 명령 |
| `joho_refs_read` / `joho_refs_set` | `JohoGrid`, `JohoLevel` 명령: 축선과 레벨(3D의 기준). 패널의 표는 아직 없다 |
| `joho_annotate` / `joho_annotate_read` | `JohoDim`(치수), `JohoSymbol`(기호·레벨 표시), `JohoDetail`(상세 표시), `JohoNotes`(여러 줄 주기), `JohoTable`(표), `JohoRevision`(변경 구름) 명령: 같은 항목을 같은 코드로 놓는다. 다른 요소의 명령과 패널은 아직 없다 |
| `joho_guide` | (방법 안내문 읽기. 저장소의 `guide/*.md`) |
| `joho_site_search` / `_parcel` / `_regulation` | 대지 도구: 주소 찾기, 필지 경계, 토지이용계획 읽기(`docs/SITE.md`). 패널에는 아직 없다 |
| `joho_sun_read` | 해 도구: `JOHO 해` 패널(`JohoSun` 명령)의 위치 줄. 한 시각의 고도와 방위, 일조 분석의 목록은 패널에 없다 |
| `joho_sun_set` | `JOHO 해` 패널: 위치 · 북쪽 설정 |
| `joho_sun_image` | (한 시각의 그림 한 장. 패널에서는 '뷰에 임시 적용'으로 뷰에서 본다) |
| `joho_sun_movie` | `JOHO 해` 패널: MP4 만들기. 같은 옵션, 같은 기본값(`docs/SUN.md`) |
| `joho_sun_hours` | `JOHO 해` 패널: 일조 시간 분석. 같은 옵션, 같은 기본값(`docs/SUN.md`) |


# 도면 도구

## `joho_guide`

How to use JOHO's tools, in short texts (Korean). Without 'topic' it lists the topics grouped by tool; read those of the tool you are using. Drawing tool: how to go from a model to finished sheets, what the classes mean, how to place sections, how to annotate, how to draw things JOHO does not automate, what to check before exporting. Read 'workflow' before making drawings; read the others when you reach that step.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `topic` | string |  | Topic id from the list. Omit to list topics. |

## `joho_context`

Start here. Lists open Rhino documents (document_id is runtime-only) with file path, units, model_bounds (world-axis box of the model, for placing sections), location (where on earth the model stands: latitude, longitude in degrees and north in degrees clockwise from model +Y, read from Rhino's own earth anchor point or sun settings; null = not set), layer-link summary, JohoSections and settings, plus the drawing classes available for linking. active=true marks the document JOHO uses when document_id is omitted; rhino_pid is the Rhino process this server lives in (to match it with other Rhino tools). vworld_key: whether the user's own VWorld key (Korean map and parcel service) is stored on this computer. No tool can read or set the key: the user enters it in Rhino with the JohoSiteKey command.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | Only this document. Omit to list every open document. |

## `joho_layers_read`

Read the user's Rhino layers and the drawing class each one is linked to. A layer without its own link inherits the nearest linked ancestor (inherited=true). class=null means unclassified. JOHO's own output layers are not listed.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `unclassified_only` | boolean |  | Only layers with no class (own or inherited). Default false. |

## `joho_layers_update`

Link Rhino layers to drawing classes and/or set a short note per layer. Stored on the layer inside the 3dm; objects are never touched. One Undo step. Link the highest layer that is uniformly one class and let children inherit.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `links` | array of object | 예 | Changes to apply. |

## `joho_standard_read`

Read the drawing standard in effect for the document: classes (class → cut layer, fill, seen layer), J layers (ACI colour, linetype, use), rules (outline layer, opposite side, unclassified), lineweight presets, paper. custom=true means this file carries its own edited copy. Each class also carries 'lines': its cut / seen / fill lines resolved to J layer, ACI colour number, linetype and pen width (mm) under the preset in use. Every class has one seen layer. The outline (rules.outline) is one global rule: the outer edge of everything that is not a backdrop class, merged into one mass; it is drawn only on drawings whose section has outline=true, and replaces the seen line where they coincide.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `part` | string (classes, layers, rules, annotation, presets, paper) |  | Which part to return. Default classes. annotation = shapes of annotation elements (text styles, dimension, grid bubble, level mark …; paper mm). |
| `preset` | string |  | With part=presets: a preset id to get its full pen table (default pen + the colours that differ). Omit for the list. |

## `joho_standard_update`

Edit this file's copy of the standard (saved only in this 3dm). Upsert classes or J layers by id/name, merge rules, remove classes, or reset to the built-in company standard. Rejected if the result is inconsistent (e.g. a class pointing at a missing layer).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `classes` | array of object |  | Classes to add or change, matched by id. |
| `remove_classes` | array of string |  | Classes to delete. |
| `layers` | array of object |  | J layers to add or change, matched by name. |
| `rules` | object |  | Partial rules object to merge: outline, opposite, unclassified, highlightAci, frame. |
| `annotation` | object |  | Partial annotation object to merge (same shape as joho_standard_read part=annotation), e.g. {"dimension": {"textHeight": 1.8}} or {"text": {"room": {"height": 2.5, "layer": "J-ANNO-TEXT1"}}}. Lengths are paper mm. |
| `reset` | boolean |  | true discards this file's copy and returns to the built-in standard (other arguments are ignored). |

## `joho_settings_update`

Change this file's drawing settings (saved in the 3dm). preset = lineweight preset applied to every drawing at once (ids from joho_standard_read part=presets; 'standard' is the company default). unclassified = how layers without a class are drawn. Existing drawings follow the change.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `preset` | string |  | Lineweight preset id: standard, thin, thick, or one imported/duplicated in this file. |
| `auto_update` | boolean |  | Regenerate drawings automatically when the model changes. |
| `unclassified` | string (thin, exclude, highlight) |  | thin = thin neutral lines (default), exclude = not drawn, highlight = one distinct colour. |
| `show_additions` | boolean |  | Show or hide what the user drew on top of the drawings. |

## `joho_preset_update`

Edit a lineweight preset (the plugin's form of an AutoCAD CTB: per ACI colour number 1–255 a pen width in mm, a print colour and a screening %). Saved only in this 3dm; use joho_ctb_export / joho_ctb_import to move it to AutoCAD or another file. Existing drawings follow the change. action: edit (default) changes pens and/or the name; duplicate makes a copy (name = the copy's name) and returns its id; delete removes an imported or duplicated preset; reset restores a built-in preset (standard, thin, thick) to the company values.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `preset` | string |  | Preset id from joho_standard_read part=presets. Omit for the preset in use. |
| `action` | string (edit, duplicate, delete, reset) |  | What to do. Default edit. |
| `name` | string |  | New display name (edit), or the name of the copy (duplicate). |
| `pens` | array of object |  | Pens to change (action edit). |
| `use` | boolean |  | duplicate only: switch the drawings to the copy. Default true. |

## `joho_ctb_import`

Load an AutoCAD plot style file (.ctb) as a lineweight preset of this 3dm. Reads pen width, print colour and screening per colour number. A file name imported before replaces that earlier import; built-in presets are never replaced.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `path` | string | 예 | Absolute path of the .ctb file. |
| `name` | string |  | Display name. Default: the file name. |
| `use` | boolean |  | Switch the drawings to this preset. Default true. |

## `joho_ctb_export`

Write a lineweight preset as an AutoCAD plot style file (.ctb) so the exported DWG/DXF prints the same in AutoCAD. An existing file at the path is overwritten. Everything except pen width, print colour and screening is written with the company CTB's values.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `preset` | string |  | Preset id. Omit for the preset in use. |
| `path` | string | 예 | Absolute path of the file to write, or of a folder (the file is then named after the preset). Ask the user where to save if they have not said. |

## `joho_sheet_update`

Fill in the title block. project1..3 are the three project-name lines shared by every sheet of this file. With 'section', also sets that sheet's own fields. The scale and the date (yyyy.MM, when 'date' is empty) are filled in automatically. 'contact' replaces the company contact lines under the company name (the name itself is fixed); it is saved in the file and also remembered on this computer as the default for new files.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `project1` | string |  | Project name, line 1. Empty string clears it. |
| `project2` | string |  | Project name, line 2. |
| `project3` | string |  | Project name, line 3. |
| `contact` | array of string |  | Company contact lines, top to bottom (address, website, e-mail, phone …), at most 5. They are right-aligned and stack upward from the bottom-right corner. An empty array restores the company default. |
| `section` | string |  | Section id or name whose sheet fields to set. |
| `title` | string |  | DRAWING TITLE (also the section's name). |
| `number` | string |  | DWG NO. |
| `file_number` | string |  | DWG FILE NO. |
| `date` | string |  | DATE. Empty string = automatic. |
| `revisions` | array of object |  | The sheet's REVISION rows, oldest first; replaces the whole list (an empty array clears it). The title block has 5 rows, filled from the top one down toward the NO./NOTE/DATE/APP. header; with more, only the last 5 are written. A row without a date keeps the diagonal stroke in its DATE cell, which marks the cell as empty. |

## `joho_export`

Export drawings to files, one file per drawing and format, named '<DWG NO.> <title>.<ext>'; existing files with the same name are overwritten. combined_pdf adds one PDF with all the sheets (a drawing set). pdf/png/jpg/svg = the A3 sheet with title block, printed with the preset's lineweights. dxf/dwg = the 1:1 drawing plus the title block scaled by the drawing scale in model space, flat layer names J-…, ACI colours, everything ByLayer (for the company CTB); each is read back and compared (check.ok; objects_read may be larger than objects_written, only fewer is reported as a problem). Drawings that are missing or out of date are regenerated first. Each file's warnings are checked at the time of the export: the drawing's own, plus the annotations as they are placed now (outside the drawing area, dimension numbers, overlapping text).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `folder` | string | 예 | Absolute path of the folder to write to (created if missing). Ask the user where to save if they have not said. |
| `formats` | array of string | 예 | One or more formats. |
| `sections` | array of string |  | Which drawings. Default: every section that has a drawing. |
| `dpi` | integer |  | Resolution for png/jpg, 50–1200. Default 300. |
| `combined_pdf` | string |  | File name (no folder; '.pdf' optional) of one extra PDF that holds all the exported sheets as pages, ordered by DWG NO. Omit for none. |

## `joho_drawing_image`

Look at a drawing: returns the A3 sheet as a PNG image (printed colours and lineweights), without writing any file. Use it to check the result after joho_drawing_update.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name. |
| `dpi` | integer |  | 50–300. Default 110 (about 1800 px wide). |

## `joho_drawing_check`

List facts worth knowing before an export; nothing is judged, changed or regenerated, and every list is empty when there is nothing to report. unclassified: model layers that hold objects but are not linked to a class. stale: drawings not regenerated since the model or a setting changed (reason 'changed'); 'unknown' = made by an older JOHO that left no record to compare. Blank sheets are never listed. auto_update: this file's setting (joho_settings_update). While true, drawings are regenerated by themselves shortly after the model changes, so stale is normally empty and the sheets that changed show under not_exported. not_exported: sheets whose content (linework and annotations; the title block is not compared) differs from the last export ('changed'), or that were never exported ('never'). marks: section_mark and detail_mark items whose 'sheet' is not the DWG NO. of any drawing in this file.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_section_list`

List the JohoSections of a document. A JohoSection is a rectangle that is both the cut plane and the view direction, plus a depth: laid level it gives a plan, upright a section, outside the building an elevation (the code makes no such distinction). Frame: origin = lower-left corner of the drawing, x_axis = drawing right, y_axis = drawing up, view_direction = what the viewer looks toward. rect_fits_a3 only says whether the rectangle itself is within the A3 drawing area at that scale; a larger rectangle is fine as long as what is drawn stays inside (fits_a3 of joho_drawing_update). For a section that has a drawing: sheet_origin = lower-left corner of its sheet in model space, model_to_sheet = row-major 4×4 matrix taking a model point to its place on the drawing (for drawing by hand; joho_annotate does this for you), annotation_sets = annotation sets on it with object counts. An entry with blank = true is a blank drawing (joho_section_create kind=blank): a sheet without a cut plane, so it has no frame, size or depth, only the sheet fields; its scale 0 means no scale (NONE).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_section_create`

Create a JohoSection the same three ways the JohoSection command does. kind=point: a rectangle centred on 'center', sized to the part of the A3 drawing area that is left inside the band for grid bubbles and grid dimensions (296×233 mm on paper; scale defaults to 200). kind=two_point: the rectangle whose diagonal corners are corner_a and corner_b, on the plane through corner_a. kind=three_point: lower-left 'origin', lower-right 'right', and a point 'up' that sets the height (only its component perpendicular to the base is used); any orientation, taken exactly as given, and the view looks along −(right × up). For point and two_point, 'plane' picks the face in world axes: xy is seen from +Z (a plan: X right, Y up), zx from −Y (like the Front view: X right, Z up), yz from +X (like the Right view: Y right, Z up). flip, offset, depth, opposite, outline and stair_fill apply the same way to every section, whatever its orientation. Only what lies inside the rectangle and within depth behind it is drawn. joho_context gives model_bounds for choosing points. Does not create the drawing; call joho_drawing_update. kind=blank is a drawing without a section: a sheet with only the frame and the title block, for what is not cut from the model — tables (building summary, area schedule, drawing list), legends, notes. It takes only name and scale, has no rectangle, and its sheet is made at once (has_drawing is true in the result). Everything else works as on any drawing: joho_annotate (give points in paper mm [x, y]; there is no model on it, so model points and grid/level names are refused), joho_sheet_update, joho_export, joho_section_delete. Whether a table gets a sheet of its own or sits beside a drawing is yours to choose.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `kind` | string (point, two_point, three_point, blank) | 예 | How the rectangle is given. blank = no rectangle (a sheet with only the frame and title block). |
| `name` | string |  | Drawing title, e.g. '1층 평면도'. Default '도면 N'. |
| `scale` | integer |  | Scale denominator (100 = 1/100). Default: 200 for kind=point; otherwise the largest common scale at which the rectangle fits the A3 drawing area. kind=blank: default 0 = no scale: the SCALE cell reads NONE, as the office's drawing list writes it for a cover, a drawing list or a building summary (the sheet then lies in model space as large as a 1/100 sheet; what prints is in paper mm either way). Give a scale only when things drawn to that scale go on the sheet. |
| `plane` | string (xy, yz, zx) |  | point, two_point: face of the world axes the rectangle lies on. Default xy. |
| `center` | array of number |  | point: centre of the rectangle [x, y, z]. |
| `corner_a` | array of number |  | two_point: one corner [x, y, z]. The rectangle's plane passes through this point. |
| `corner_b` | array of number |  | two_point: the diagonally opposite corner [x, y, z] (projected onto that plane). |
| `origin` | array of number |  | three_point: lower-left corner of the drawing [x, y, z]. |
| `right` | array of number |  | three_point: lower-right corner [x, y, z]. |
| `up` | array of number |  | three_point: a point on the upper side [x, y, z]; its distance from the base line is the height. |
| `flip` | boolean |  | Look at the same rectangle from the other side (drawing-up stays, left and right swap). Default false. |
| `offset` | number |  | Move the cut plane this far toward the viewer (after flip), mm. E.g. give floor-level points and offset 1200 for a plan. Default 0. |
| `depth` | number |  | How far behind the cut plane to draw, mm. Default (or 0): to the far end of the model. |
| `opposite` | boolean |  | Also draw outlines of what is in front of the cut plane (e.g. the slab edge, voids and eaves above a plan) as hidden lines. Default false. |
| `opposite_depth` | number |  | Depth of the opposite side, mm, used when 'opposite' is true. Default 1800. |
| `outline` | boolean |  | Draw the outline: the outer edge of everything that is not a backdrop class (ground, surroundings), taken as one mass, goes to the heavy outline layer (J-ELEV-OUT1) instead of the seen-line layer. Turn it on for elevations (the building's silhouette) and site/roof plans; sections and floor plans usually leave it off, since their heavy line is the cut. It works the same whether or not anything is cut. Default false. |
| `stair_fill` | boolean |  | Fill cut stairs: in this drawing, the cut face of objects on a layer linked to the 'stair' class is drawn like the structure class (heavy cut line, solid fill, merged with the slabs it touches). Seen lines stay stair lines. Turn it on for sections that cut through a stair; leave it off for floor plans (there the step at the cut height would be filled like a wall). Does nothing if no layer is linked to 'stair'. Default false. |

## `joho_section_update`

Change a JohoSection: title, scale, size (lower-left corner stays), depth, opposite side, outline, stair fill, title-block fields, move, where it sits on the sheet (sheet_offset), or flip the view direction. A blank drawing (kind=blank) has no cut plane: only name, scale (0 = no scale, NONE in the title block), number, file_number and date apply to it; the others are refused. If the drawing already exists and auto-update is on, it is regenerated shortly after. The rectangle sits in the middle of the sheet's content area unless sheet_offset says otherwise, so moving or resizing it (or changing the scale) moves the lines on the paper. Annotations already placed follow on the next regeneration: every set is re-placed from what was sent (model-coordinate points go with the lines, paper-coordinate points and the bands stay on the paper), so nothing has to be sent again.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name from joho_section_list. |
| `name` | string |  | Drawing title. |
| `scale` | integer |  | Scale denominator. |
| `width` | number |  | Rectangle width, mm. |
| `height` | number |  | Rectangle height, mm. |
| `depth` | number |  | Depth behind the cut plane, mm. |
| `opposite` | boolean |  | Draw the opposite side. |
| `opposite_depth` | number |  | Opposite depth, mm. |
| `outline` | boolean |  | Draw the outline: the outer edge of everything that is not a backdrop class (ground, surroundings), taken as one mass, goes to the heavy outline layer (J-ELEV-OUT1) instead of the seen-line layer. Turn it on for elevations (the building's silhouette) and site/roof plans; sections and floor plans usually leave it off, since their heavy line is the cut. It works the same whether or not anything is cut. |
| `stair_fill` | boolean |  | Fill cut stairs: in this drawing, the cut face of objects on a layer linked to the 'stair' class is drawn like the structure class (heavy cut line, solid fill, merged with the slabs it touches). Seen lines stay stair lines. Turn it on for sections that cut through a stair; leave it off for floor plans (there the step at the cut height would be filled like a wall). Does nothing if no layer is linked to 'stair'. |
| `number` | string |  | Title block DWG NO. |
| `file_number` | string |  | Title block DWG FILE NO. |
| `date` | string |  | Title block date. Empty string = automatic (yyyy.MM at generation time). |
| `move` | array of number |  | Translate the section by [dx, dy, dz] in model coordinates. |
| `sheet_offset` | array of number |  | Where the drawing sits on the sheet: [dx, dy] in paper mm from the default position (the rectangle centred in the content area), + is right and up. Yours to choose, e.g. to leave room for a table or legend. [0, 0] = centred. Lines move at the next joho_drawing_update; annotations follow as after any move (model-coordinate items with the lines, paper-coordinate and band items stay). |
| `flip` | boolean |  | true = look from the other side of the same rectangle. |
| `refs` | object |  | How grid lines and levels (joho_refs_set) appear on this drawing: {show: bool, grid_vertical: top\|bottom\|both, grid_horizontal: left\|right\|both, level: left\|right}. grid_vertical is the bubble side of grid lines that run up the sheet, grid_horizontal of those that run across. Give only what changes. Default: shown, top, left, left. |

## `joho_section_delete`

Delete a JohoSection with everything that belongs to its drawing: the generated lines, all its annotation sets (annotation_sets_removed: set name → object count) and whatever was drawn by hand inside its sheet frame on the JOHO drawing layers (hand_drawn_removed). What belongs to a drawing is decided by place: objects on the drawing layers whose centre lies inside the sheet frame move with the drawing, are exported with it and are deleted with it. Things drawn outside any sheet frame, or on other layers, are never touched. One undo brings it all back.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name from joho_section_list. |

## `joho_section_preview`

Turn the 3D preview on or off. On: the active viewport is clipped by the section, and the cut faces inside the rectangle are shown with their drawing fills and lineweights. Only one section is previewed at a time.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string |  | Section id or name from joho_section_list. |
| `on` | boolean |  | Default true. false turns every preview off (section may be omitted). |

## `joho_drawing_update`

Generate or regenerate the 2D drawing of a section (all sections that already have a drawing when 'section' is omitted; a section that has none yet is made only when named). The drawing is placed in model space at 1:1 with a title block scaled by the drawing scale, on layers JOHO::도면::J-…. Returns counts per J layer, fills, the number of unclassified objects and warnings. fits_a3 = the drawn content stays inside the A3 drawing area at the section's scale (the drawing is never scaled down to fit; if false, choose a smaller scale or move the section). User-drawn additions are never touched.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string |  | Section id or name from joho_section_list. |

## `joho_refs_read`

The project's grid lines and levels: reference objects kept in the 3D model (layers JOHO::축선, JOHO::레벨), independent of model geometry. JOHO draws them on every drawing they cross, in the standard shape (set '축선·레벨'), and redraws them when they are moved. Also the project's north: degrees clockwise from model +Y (0 = +Y is north), used by the north symbol.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_refs_set`

Create, move, rename or remove grid lines and levels by name. Define them once. Where a grid line runs (column centres, wall centres, a wall face…) and which heights are levels (structural or finished floor…) follow the design's own references: JOHO prescribes neither; every drawing then shows them at the true position and follows later changes, so do not place grid or level items per drawing with joho_annotate. A grid is a line in plan (a vertical plane); it appears on plans, and on sections and elevations it is not parallel to. A level is a height; it appears on sections and elevations. In joho_annotate a point may be given as a grid or level name instead of coordinates, e.g. a dimension {points: ["X1", "X2", "X3"]} — such items follow the reference when it moves. Where the bubbles and level marks sit on one drawing: joho_section_update refs. 'north' sets the project's north (the site's orientation is a fact of the design; unset it is model +Y); north symbols already placed turn with it.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `grids` | array of object |  | Grid lines to create or move, matched by name. |
| `levels` | array of object |  | Levels to create or move, matched by name. Drawings write the height from the datum next to the name. |
| `north` | number |  | Direction of north in degrees clockwise from model +Y: 0 = +Y, 90 = +X, 180 = −Y. Read it from the site, do not assume. |
| `remove` | array of string |  | Names of grid lines or levels to remove. |
| `rename` | array of object |  | Rename grid lines or levels (done first). Annotation items that use the old name as a point are rewritten to the new name. |

## `joho_annotate`

Place annotation on a drawing in the office's standard shapes. You decide what to place and where; JOHO decides how it looks (text heights, symbol sizes and J layers come from the standard: joho_standard_read part=annotation). A point is model coordinates [x, y, z] (projected onto the drawing along the view direction), paper millimetres [x, y] from the sheet's lower-left corner, or the name of a grid line or level (joho_refs_set): the point where it crosses this drawing, which follows the reference when it moves. On a blank drawing (joho_section_create kind=blank) there is no model, so only paper millimetres [x, y] are taken. The objects are ordinary Rhino objects on JOHO::도면::J-… layers: they survive joho_drawing_update and are exported. A 'set' is replaced as a whole: send the complete set again to change it (e.g. after the model changed); items=[] removes it. If any item is invalid nothing is placed. Item types — text {at, text, style: label|room|note|title, align: left|center|right, angle}: 'at' is the middle of the text height and, by align, its left end, centre (default) or right end. dimension {points: [p, p, …], side: top|bottom|left|right, tier: 1.., overall: bool}: a chain between consecutive points. side top and left put it in the sheet's band — fixed places measured from the top / left edge of the drawing area, wherever the building is: on top, dimension lines at 32, 28, 24 mm (tier 1, 2, 3), extension lines starting at 36 mm, grid bubbles beyond at 12–20 mm; the left band is 10 mm deeper (lines at 42, 38, 34, extension lines from 46, bubbles still at 12–20) so that floor level marks stand at 12–30 mm, as far from the frame as the bubbles. Each tier of the band holds one kind of dimension, so that every sheet reads the same: tier 2 = between grids (plans) or between levels (elevations, sections), tier 3 = the overall, tier 1 = details (openings, parts) or left empty. Without 'tier' a dimension whose points are all grid / level names goes on tier 2, any other on tier 1; 'overall' adds the total on tier 3. side right and bottom have no band: the line goes 8, 12, 16 mm outside the drawn content ('overall' one tier further out). Or give 'through' (a point on the dimension line, anywhere — e.g. inside a room for a detail dimension, or a dimension that has nothing to do with the grids). A 'through' dimension may run at any angle: it measures along the line from the first point to the last, unless you give direction: x | y (sheet horizontal / vertical) | [p, q] (along the line p→q, e.g. two points on a slanted wall), or across: [p, q] | a grid or level name (perpendicular to that line: the clear distance between slanted grids, or from a boundary line to a corner). extension: short|long — short (the standard's default) draws only a stub of the extension lines at the dimension line; long draws them from the measured points, for when it must be plain what is measured. A number stands at the middle of its own segment, also when it is wider than the segment; numbers of neighbouring segments that would touch are pushed apart along the line just far enough (the standard's notation rule — nothing to do by hand). shift: [mm, …] overrides that: one value per segment in paper mm, segments counted as they lie on the sheet (left to right, or bottom to top — not the order the points were sent in); + moves right on the sheet (up for a vertical dimension); the overall dimension is one more value at the end. A segment with a value has its number fixed at the middle of the segment plus that value; null or a missing value leaves it to the rule. A number whose place is crossed by a grid line steps aside along the dimension line by itself, just clear of it, toward the nearer side; a number fixed by shift stays where it is. grid {name, at, line: vertical|horizontal, bubble: top|bottom|left|right|both}: a grid line across the drawing through 'at' (and 'to' for a slanted one), pulled to the sheet's band where its bubble stands at a fixed place (top for vertical lines, left for horizontal ones by default). level {at, name, side: left|right, layout: split|above|below}: a floor level mark at the height of 'at' (filled triangle on a line; the name above the line, the height below it); JOHO writes the height from the datum. side left (default) puts the mark in the sheet's band, 12–30 mm from the left edge of the drawing area (the same margin as the grid bubbles), its line running in to the building; side right has no band: the mark stands 20 mm outside the drawn content. Grid lines and levels defined with joho_refs_set are drawn on every drawing automatically (set '축선·레벨', owned by JOHO); use grid and level items only for a one-off. Of two levels sent together that are too close for that (GL and the 1st floor) the upper one gets both rows above its line (above) and the lower one both below (below). level_mark {at, name, side: right|left, symbol}: the height of one particular line or surface, written where it is (not a floor level): an open triangle touching 'at', a shelf line and the height JOHO reads from the point's model Z (give 'value', a model Z in mm, to state it; it is written relative to the datum like every level). On a plan give symbol: 'level-spot' and 'value'. leader {points: [tip, …, text end], text, end: arrow|dot|none}. section_mark {name, sheet, section}: marks where another JohoSection cuts this drawing and which way it looks (both taken from that section); 'sheet' is the number of the sheet that section is drawn on (lower half of the bubble). Where its two ends sit is your call (no fixed place on the sheet): give 'from' and 'to', any two points, and they are moved onto the cut line and become the two ends (the inner end of each tail; the symbol reaches about 11.5 paper mm further out) - use the same two points on every floor plan; or 'offset', paper mm outside the building (the drawn content without backdrop classes such as ground); with neither: 20 mm outside the building, stopping inside the content area (never in the band or margin) - look at the image and move it if it lands on something. connect: true joins the two ends with a chain line across the drawing. Without 'section': {name, sheet, from, to, look} where 'look' is any point on the side the section looks toward. One end carries the head (circle with name / sheet and a triangle pointing the way it looks), the other a short thick bar on the looking side: the head is at 'from', or for 'section' at the end that is the left edge of that section's own drawing. arrow {points, text, text_at}: a direction arrow, e.g. stair UP; the text sits behind the tail unless text_at gives its centre. break {from, to}: a break line. north {at?}: north arrow, plans only; it points to the project's north (joho_refs_set north; model +Y while unset) and turns when that changes. symbol {name, at, toward | angle, mirror, texts: {slot: text}}: one symbol of the office's symbol library (joho_standard_read part=annotation → symbols lists them with their text slots): entrance / entrance-parking (tip at 'at', pointing 'toward'), slope (arrow tip at 'at'), window (number, type), room / room-number (name, number; the box fits the name), title (number, series, sheet, title; the scale line is written by JOHO), level-mark and level-spot (placed with a level_mark item, which writes the height). 'toward' is a point the symbol's +X points at, 'angle' the same in degrees on the sheet; texts never rotate. detail_mark {from, to, name, sheet, bubble?}: marks the part drawn as a detail: a rounded box (two-dot chain line) with corners 'from' and 'to', a bubble with the detail's name over the number of the sheet it is on, and a line from the bubble (centre 'bubble', default outside the top-left corner) to the box. notes {points, to, texts: [..], side: right|left, grow: up|down}: a stacked material note for a wall or roof build-up: a dot at each of 'points' (one per layer), a line from the point farthest from 'to' through the others to 'to', and from 'to' one row per text with a tick. texts[i] names the material at points[i]; rows stack upward, so the first point's text is the bottom row, level with 'to' (grow: down stacks them downward instead). table {at, rows: [[cell, …], …], header: true|false, title, widths: [mm|null, …], align: [left|center|right, …]}: a table (building summary, area schedule, drawing list). 'at' is its top-left corner; it grows down and to the right. The look is the standard's and the same for every table: lines on J-ANNO-GRA1 (a line under every row, lines between columns, open at both sides), text 2.0 mm, rows 6 mm; header: true makes the first row a header (8 mm, centred); 'title' stands above the table at 3.0 mm with a bar in front. What the table says and where it stands is yours to decide. A column without a width is as wide as its longest text plus the margins; give widths (paper mm) to line several tables up. Never build a table from polyline and text items. revision {points | from, to}: a revision cloud around a closed polygon or a rectangle; write what changed next to it with a text item on layer J-REV1. polyline {points, layer, closed, fill}: free lines or a solid fill on any J layer. arc {center, from, to, layer}: an arc around 'center' from 'from' to the direction of 'to', the shorter way round (a door swing: hinge, leaf end when open, leaf end when closed). Any item may give 'layer' (a J layer name) to override its default layer. Look at the result with joho_drawing_image. More: joho_guide topic=annotation.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name; it must already have a drawing. |
| `set` | string |  | Name of the set these items form, e.g. '치수', '실명'. Default '주기'. |
| `replace` | boolean |  | Default true: the existing set of this name on this drawing is replaced. false adds to it. |
| `around` | array of  |  | Two points [p, p]: place this set's side-placed items (dimension side/tier, grid bubbles, level marks) around this box instead of in the sheet's band. Default: grid bubbles and top/left dimensions go to the sheet's band; level marks and right/bottom dimensions stay outside everything drawn except the sheet frame and backdrop classes (ground, surrounding buildings). |
| `items` | array of object | 예 | Annotation items. |

## `joho_annotate_edit`

Change single items of one annotation set without sending the set again: replace an item, remove items, append items. 'index' is the item's position in that set as joho_annotate_read lists it, counted from 0; every index in one call refers to the list as it was before the call. The set is then re-placed as a whole from the edited list, exactly as if that list had been sent with joho_annotate, so the result and the warnings cover the whole set. Use it after a model change (one dimension points at a wall that is gone, one room label has a new area) and when fixing an overlap (move one text). A set left with no items is removed.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name. |
| `set` | string | 예 | The set to edit. |
| `update` | array of object |  | Items to replace. |
| `remove` | array of integer |  | Indexes of items to remove. |
| `add` | array of object |  | Items to append after the existing ones. |

## `joho_annotate_read`

Read back the annotation sets of a drawing as the items they were placed with (the same shape joho_annotate takes), so a set can be changed without rewriting it: find the item's index here and change just that item with joho_annotate_edit, or edit the list and send it whole again with joho_annotate. Items are returned as sent: an object moved by hand afterwards is not reflected, and an item whose objects were all deleted is gone.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name. |
| `set` | string |  | One set. Omit for all sets of this drawing. |

# 대지 도구

## `joho_site_search`

Find a Korean site by parcel (지번) or road (도로명) address with VWorld. Returns candidates {pnu, parcel_address, road_address, building, longitude, latitude} in WGS84 degrees; an address part VWorld did not give is null. One candidate per parcel, from at most 100 road and 100 parcel matches: narrow the query if the site is not among them. If several candidates could be meant, ask the user instead of choosing. status: ok | not_found | no_key (the user must enter a VWorld key) | failed (network, refused key or changed response; see notice).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `query` | string | 예 | Address text, parcel or road style. |

## `joho_site_parcel`

Read one parcel of the continuous cadastral map (연속지적도, VWorld) by PNU or by a point inside it: {pnu, address, jibun, area_m2, polygons}. jibun is the map's own label (lot number + land-category letter). polygons is polygon → ring → [longitude, latitude] in WGS84 degrees; the first ring of a polygon is its exterior, the others are holes; rings are closed. area_m2 is calculated from this boundary, so it is not the registered area (joho_site_regulation gives that one). Not a survey result. Creates nothing in Rhino. status: ok | not_found | no_key (the user must enter a VWorld key) | failed (network, refused key or changed response; see notice).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `pnu` | string |  | 19-digit parcel code from joho_site_search. If given, the point is ignored. |
| `longitude` | number |  | WGS84 longitude of a point inside the parcel (with latitude, instead of pnu). |
| `latitude` | number |  | WGS84 latitude of that point. |

## `joho_site_regulation`

Read the land-use plan (토지이용계획) of one parcel from the public pages of 토지이음 (eum.go.kr, not an official API; no key needed). parcel: land_category, area_m2 (registered), land_use_zones. candidates: bcr_percent, far_percent, max_height_m, max_floors, setback_m, each {status: candidate | unknown | conditional, value (only for candidate), text, source_text, requires_confirmation}. BCR/FAR (건폐율/용적률) candidates are the SMALLEST percentage seen in the ordinance cells (method minimum_percentage, all of them in observed_percentages): conditions, exceptions and overlapping zones are not judged. unknown and conditional never mean 'no limit'. sections: the five source sections (parcel, bcr_far, height_floors, building_line, open_space) as tables and paragraphs in their own words, to read the conditions. sources: page urls, when they were read, the legal reference date. Give the user 'url', the parcel's page, to check. status: ok | partial (some sections missing, see warnings) | failed (see notice).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `pnu` | string | 예 | 19-digit parcel code, e.g. from joho_site_search. |

## `joho_site_create`

Build the real site of one or more parcels in the Rhino document from VWorld data: terrain, roads (cadastral road parcels), neighbouring buildings as solids, the site boundary and the source parcel lines. Touching parcels become one site. Everything goes on new layers under '대지 <지번>' (numbered if the name exists); objects get a name (jibun, building name) and no other data. The centre of the parcels is the model origin, +Y north, Z the source elevation (not lowered to 0), in document units. Existing objects are not touched. One undo removes it all. The document's location (anchor point and sun, UTC+9) is written only if none is set (location_written). Returns layer, objects {total, by_layer}, origin, parcels and site_area_m2 (calculated from the boundary), site_elevation_m [min, max] of the ground inside the parcels, model_bounds in document units, buildings (how each height was decided), options, warnings, seconds. Building heights come from floor counts or a default where the source has none (layers 층수로 추정, 기본 높이): not measured. Waits until it is done; Rhino stays usable meanwhile. Time grows with the range and faster with the size of the site (the near region follows it). Measured with default options: a 12,700 m2 site at 400 m 7-14 s, 800 m 12 s, 1600 m 26 s, 3000 m 185 s; a 19,500 m2 site (807 x 870 m) 218 s; a 70,400 m2 site (813 x 836 m) about 306 s, with near_region=false 15 s. If your call times out, the work goes on and the site still appears: look at joho_site_read before calling again. status: ok | partial (built from what could be read; 'missing' and warnings say what is absent) | not_found (a PNU is not on the map; nothing built) | no_key (the user must enter a VWorld key) | failed (nothing built; see notice).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `pnus` | array of string | 예 | 1-100 different 19-digit parcel codes. |
| `width_m` | number |  | East-west size of the model in metres, 50-3000. Default 400, or as much more as the parcels and the near region need. |
| `depth_m` | number |  | North-south size in metres, same rule. |
| `xy_only` | boolean |  | true: only the source lines (site, parcels, roads, building footprints) as flat curves at Z=0, no terrain or buildings. Uses only the options roads and min_building_area_m2. Default false. |
| `terrain_level` | integer |  | Terrain tile level 3-15; each step halves the sample spacing and takes more tiles. Default 12. |
| `near_region` | boolean |  | Split into a near region around the site (closed editable solids) and a far region (meshes). Default true. |
| `near_ratio` | number |  | Near region radius as a multiple of the site radius, at least 1.5. Default 2. |
| `near_depth_m` | number |  | Depth of the near ground solid below its lowest point, metres. Default 30. |
| `contour` | boolean |  | Build the near ground as stacked contour plates instead of a smooth solid (needs near_region). Default false. |
| `contour_interval_m` | number |  | Plate thickness in metres; near_depth_m must be more than twice this. Default 1. |
| `terrain_nurbs` | boolean |  | Far terrain as NURBS surfaces instead of meshes. Default false. |
| `buildings_nurbs` | boolean |  | Far buildings as NURBS solids instead of meshes. Default false. |
| `roads` | boolean |  | Take roads from the cadastral road parcels. Default true. |
| `separate_roads` | boolean |  | Roads as their own surfaces instead of part of the terrain. Default true. |
| `lower_roads` | boolean |  | Lower separated roads by road_drop_m. Default true. |
| `road_drop_m` | number |  | Default 0.2. |
| `separate_foundations` | boolean |  | Split each building at the mean ground height into foundation and building. Default false. |
| `parapets` | boolean |  | Parapets on near buildings. Default true. |
| `parapet_width_m` | number |  | Default 0.3. |
| `parapet_height_m` | number |  | Default 0.3. |
| `unknown_height_m` | number |  | Height of buildings with neither a height nor a floor count. Default 6. |
| `floor_height_m` | number |  | Metres per floor when only the floor count is known. Default 3. |
| `min_building_area_m2` | number |  | Leave out smaller building footprints. Default 10. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_site_read`

List the sites joho_site_create built in the document: sites [{id, created_at, layer, mode, origin, parcels, width_m, depth_m, terrain_level, options, sources, missing, layer_exists, objects {total, by_layer}}], oldest first. objects counts what is on those layers now, including anything added since; layer_exists is false if the layer was deleted. Empty list if none. Reads only the document.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

# 해 도구

## `joho_sun_read`

Read the document's location for the sun and where the sun is at one local time. Changes nothing. location {latitude, longitude, north, utc_offset, daylight_saving}: degrees; north clockwise from model +Y (as in joho_context); utc_offset in hours, daylight saving included. sun {date, time, altitude, azimuth, up, light_direction}: altitude in degrees above the horizon, azimuth in degrees clockwise from true north, up = above the horizon, light_direction = unit vector in model axes along which sunlight travels (shadows fall that way). analyses: the sunlight-hours analyses made in this document, oldest first, as recorded by joho_sun_hours, with layer_exists. analysis_running: progress of the one being made now, if any. movie: the last movie job of this Rhino session, if any, with its state (running | ok | frames_only | cancelled | failed), progress text and paths. status: ok | no_location (the document has no location) | busy (another picture, movie or Rhino command is running) | failed; when not ok, 'notice' says what to do.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `date` | string |  | yyyy-MM-dd. Default: the date in the document's sun settings. |
| `time` | string |  | HH:mm, 24 hours. Default: the time in the document's sun settings. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_sun_set`

Set where on earth the model stands, in the document's sun settings; Rhino's earth anchor point follows. The sun's date and time are kept, a manually aimed sun is switched back to a calculated one. One undo step. Returns previous and location in the same shape as joho_sun_read. Only use a location the user gave or that comes from the project; never guess one. status: ok | no_location (the document has no location) | busy (another picture, movie or Rhino command is running) | failed; when not ok, 'notice' says what to do.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `latitude` | number | 예 | Degrees, north positive, -90 to 90. |
| `longitude` | number | 예 | Degrees, east positive, -180 to 180. |
| `north` | number |  | True north in degrees clockwise from model +Y, 0 to 360 (0 = +Y is north). Omit to keep the present value. |
| `utc_offset` | number |  | Hours the local clock is ahead of UTC, -12 to 14, daylight saving included (Korea 9). Omit to keep the present value; the notice says so if it does not fit Korea. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_sun_image`

Draw one view with the sun and shadows of one local time and return it as a PNG image. By default a plain white diagram with thin edges and clear shadows (style diagram); style current keeps the view's own display mode. The document's sun, lights, view and display modes are put back afterwards; document_restored is false and changed lists the parts if something differs. marked_modified true: everything is back, but Rhino now shows the document as having unsaved changes (Mac). Also returns view, date, time, sun (as in joho_sun_read), width, height and path. With the sun below the horizon the picture has no sunlight (sun.up false). status: ok | no_location (the document has no location) | busy (another picture, movie or Rhino command is running) | failed; when not ok, 'notice' says what to do.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `view` | string |  | Name of an open model view, e.g. Perspective. Default: the active view. Its camera is used as it is. |
| `date` | string | 예 | yyyy-MM-dd. |
| `time` | string | 예 | HH:mm, 24 hours, local. |
| `width` | integer |  | Pixels, even, 320-4096. Default 1280. |
| `height` | integer |  | Pixels, even. Omit to keep the view's own proportions; if given, the view is cropped at the centre on one axis. |
| `path` | string |  | Absolute path of a PNG file to write as well. An existing file is not overwritten: a number is added and the real path returned. |
| `style` | string (diagram, current) |  | diagram: one surface colour, thin edges, neutral white sunlight. current: the view's display mode as it is (the options below are then unused; Raytraced is not supported). Default diagram. |
| `surface_color` | string |  | #RRGGBB. Default #FFFFFF. |
| `edge_color` | string |  | #RRGGBB. Default #35414B. |
| `edge_width` | integer |  | Pixels at the view's size, 0-10; 0 hides edges and curves. Default 1. |
| `shadow_strength` | integer |  | Percent, 0-100. Default 85. |
| `dark_brightness` | integer |  | Brightness of faces without direct light, 0-255. Default 160. Unused with ambient_shadows. |
| `ambient_shadows` | boolean |  | Add soft skylight shadows. Default false. |
| `shadow_resolution` | integer |  | Shadow map size in pixels: 1024, 2048, 4096, 8192 or 16384. Default 8192. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_sun_movie`

Make a sun and shadow time-lapse of one view as an MP4 file (H.264), with an information band. Waits until it is done; Rhino stays usable meanwhile, but leave the view, the model and the location alone. Returns path, folder, view, images (pictures drawn), frames (movie frames), fps, seconds (length), width, height, start, end, elapsed_seconds, document_restored (as in joho_sun_image). The default is 79 pictures. If your call times out, the work goes on: look at 'movie' in joho_sun_read before calling again. status frames_only: the pictures are in frames_folder with an info.txt timetable but no MP4 could be made (notice says why). cancelled: the user stopped it. status: ok | no_location (the document has no location) | busy (another picture, movie or Rhino command is running) | failed; when not ok, 'notice' says what to do.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `view` | string |  | Name of an open model view. Default: the active view. Do not move it, edit the model or change the location while the movie is made: that stops it. |
| `mode` | string (day, dates) |  | day: one date, the time runs. dates: one clock time, the date runs. Default day. |
| `date` | string |  | mode day: yyyy-MM-dd. Default: the date in the document's sun settings. |
| `start_time` | string |  | mode day: HH:mm. Default 08:00. |
| `end_time` | string |  | mode day: HH:mm. Default 21:00. Earlier than start_time means the next day. |
| `step_minutes` | integer |  | mode day: one picture every so many minutes, 1-1440. Default 10. |
| `start_date` | string |  | mode dates: yyyy-MM-dd. Default 1 January of the document's sun year. |
| `end_date` | string |  | mode dates: yyyy-MM-dd. Default 31 December of that year. |
| `time` | string |  | mode dates: HH:mm. Default 12:00. |
| `step_days` | integer |  | mode dates: one picture every so many days, 1-3660. Default 1. |
| `holds` | array of string |  | Moments to pause at: HH:mm in mode day (default 09:00, 12:00, 15:00, 18:00), MM-dd or yyyy-MM-dd in mode dates (default the equinoxes and solstices). Added to the timetable if they fall between steps; [] for none. |
| `hold_seconds` | number |  | Extra seconds at each hold, 0-600. Default 2. |
| `fps` | integer |  | Pictures per second, 1-60. Default 10. |
| `width` | integer |  | Pixels, even, 320-4096. Default 1280. |
| `height` | integer |  | Pixels, even, information band included. Omit to keep the view's proportions; if given, the view is cropped at the centre on one axis. |
| `title` | string |  | Title in the information band. Default 'Daylight Analysis'; empty for none. |
| `footer_percent` | integer |  | Height of the information band (title, date, time, place, timeline) in percent of the picture, 0-50. Default 5; 0 = no band. |
| `folder` | string |  | Absolute folder for the result. Default JohoSun_Exports next to the 3dm (in the user's documents folder if the document was never saved). |
| `name` | string |  | Name of the result without extension. Default JohoSun_<date>_<time>. A number is added if it exists. |
| `save_frames` | boolean |  | Also keep every picture as PNG with an info.txt, in a folder of that name. Default false. |
| `style` | string (diagram, current) |  | diagram: one surface colour, thin edges, neutral white sunlight. current: the view's display mode as it is (the options below are then unused; Raytraced is not supported). Default diagram. |
| `surface_color` | string |  | #RRGGBB. Default #FFFFFF. |
| `edge_color` | string |  | #RRGGBB. Default #35414B. |
| `edge_width` | integer |  | Pixels at the view's size, 0-10; 0 hides edges and curves. Default 1. |
| `shadow_strength` | integer |  | Percent, 0-100. Default 85. |
| `dark_brightness` | integer |  | Brightness of faces without direct light, 0-255. Default 160. Unused with ambient_shadows. |
| `ambient_shadows` | boolean |  | Add soft skylight shadows. Default false. |
| `shadow_resolution` | integer |  | Shadow map size in pixels: 1024, 2048, 4096, 8192 or 16384. Default 8192. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_sun_hours`

Count, for points on the chosen surfaces, how long the sun is seen on one date and time range, and add a coloured mesh with a legend to the document (like a Ladybug heat map). Rule: the surface is divided into cells no larger than grid_m; from the centre of each cell one ray goes to the sun at the middle of every step; the step counts as sunlight if the sun is above the horizon and nothing is hit. Shade comes from every visible object with faces, the analysed ones included (blocks too), except earlier analyses. A closed solid shades its own back; a single open surface counts sun from either side. Returns hours for total (all sunlight) and longest (longest unbroken stretch): {min, max, mean (weighted by area), zero_area_m2, area_by_hours [{from, to, area_m2, percent}]}; also sun_up_hours (the most possible), cells, area_m2, objects (per analysed object, first 100; object_count is all), occluders {objects, triangles, left_out}, layer, analysis_id, seconds. Everything is on one new layer '일조 분석 <date>' (numbered if it exists); one undo removes it. The sun settings, lights and views are not changed. These are hours only: it does not judge legal sunlight rules (such as two unbroken hours). Time grows with cells x steps; a huge analysis runs rather than being refused, Rhino stays usable, and if your call times out the work goes on: look at joho_sun_read before calling again. status: ok | no_location | no_target (nothing with faces was chosen) | no_sun (the sun is not up in that range) | too_fine (more cells than fit in memory; notice gives a workable grid_m) | busy | cancelled | failed. Only ok adds anything; 'notice' says what was left out or what to do.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `objects` | array of string |  | Ids of the objects whose faces are analysed. Give objects, layers or both. |
| `layers` | array of string |  | Layers whose visible objects are analysed, sublayers included: full path (Parent::Child), unique name or id. |
| `grid_m` | number | 예 | Resolution: longest cell edge in metres, whatever the document's units. No default: choose it from the size of the surface and the detail needed. Halving it makes about four times as many cells. |
| `date` | string |  | yyyy-MM-dd. Default: the date in the document's sun settings. |
| `start_time` | string |  | HH:mm. Default 00:00. |
| `end_time` | string |  | HH:mm, or 24:00. Default 24:00. Not later than start_time means the next day. |
| `step_minutes` | integer |  | Length of a step, 1-1440. Default 10. |
| `color_by` | string (total, longest) |  | Which value colours the mesh. Default total. |
| `occluder_objects` | array of string |  | Only these objects (and the analysed ones) cast shade. Default: every visible object. |
| `occluder_layers` | array of string |  | The same by layer, sublayers included. Together with occluder_objects if both are given. |
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
