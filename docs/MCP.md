# JOHO MCP 도구

패널에서 할 수 있는 일은 모두 MCP 도구로도 할 수 있다. 서버는 플러그인 안에 있고 기본은 꺼져 있다.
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
| `joho_export` | 출력 탭: 내보내기 |
| `joho_drawing_image` | (도면을 그림으로 보기) |


## `joho_context`

Start here. Lists open Rhino documents (document_id is runtime-only) with units, layer-link summary, JohoSections and settings, plus the drawing classes available for linking.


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

Read the drawing standard in effect for the document: classes (class → cut layer, fill, seen layer), J layers (ACI colour, linetype, use), rules (outline hierarchy, opposite side, unclassified), lineweight presets, paper. custom=true means this file carries its own edited copy.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `part` | string (classes, layers, rules, presets, paper) |  | Which part to return. Default classes. |

## `joho_standard_update`

Edit this file's copy of the standard (saved only in this 3dm). Upsert classes or J layers by id/name, merge rules, remove classes, or reset to the built-in company standard. Rejected if the result is inconsistent (e.g. a class pointing at a missing layer).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `classes` | array of object |  | Classes to add or change, matched by id. |
| `remove_classes` | array of string |  | Classes to delete. |
| `layers` | array of object |  | J layers to add or change, matched by name. |
| `rules` | object |  | Partial rules object to merge: sceneOutline, objectOutline, innerEdge, opposite, unclassified, highlightAci, frame. |
| `reset` | boolean |  | true discards this file's copy and returns to the built-in standard (other arguments are ignored). |

## `joho_settings_update`

Change this file's drawing settings (saved in the 3dm). preset = lineweight preset applied to every drawing at once (ids from joho_standard_read part=presets; 'standard' is the company default). unclassified = how layers without a class are drawn. Existing drawings follow the change.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `preset` | string |  | Lineweight preset id: standard, thin or thick. |
| `auto_update` | boolean |  | Regenerate drawings automatically when the model changes. |
| `unclassified` | string (thin, exclude, highlight) |  | thin = thin neutral lines (default), exclude = not drawn, highlight = one distinct colour. |
| `show_additions` | boolean |  | Show or hide what the user drew on top of the drawings. |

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

## `joho_export`

Export drawings to files, one file per drawing and format, named '<DWG NO.> <title>.<ext>'; existing files with the same name are overwritten. pdf/png/jpg/svg = the A3 sheet with title block, printed with the preset's lineweights. dxf/dwg = the 1:1 drawing plus the title block scaled by the drawing scale in model space, flat layer names J-…, ACI colours, everything ByLayer (for the company CTB); each is read back and compared (check.ok). Drawings that are missing or out of date are regenerated first.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `folder` | string | 예 | Absolute path of the folder to write to (created if missing). Ask the user where to save if they have not said. |
| `formats` | array of string | 예 | One or more formats. |
| `sections` | array of string |  | Which drawings. Default: every section that has a drawing. |
| `dpi` | integer |  | Resolution for png/jpg, 50–1200. Default 300. |

## `joho_drawing_image`

Look at a drawing: returns the A3 sheet as a PNG image (printed colours and lineweights), without writing any file. Use it to check the result after joho_drawing_update.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string | 예 | Section id or name. |
| `dpi` | integer |  | 50–300. Default 110 (about 1800 px wide). |

## `joho_section_list`

List the JohoSections of a document. A JohoSection is a rectangle that is both the cut plane and the view direction, plus a depth: horizontal = plan, vertical = section, placed outside the building = elevation. Frame: origin = lower-left corner of the drawing, x_axis = drawing right, y_axis = drawing up, view_direction = what the viewer looks toward. rect_fits_a3 only says whether the rectangle itself is within the A3 drawing area at that scale; a larger rectangle is fine as long as what is drawn stays inside (fits_a3 of joho_drawing_update).

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |

## `joho_section_create`

Create a JohoSection. kind=point (what the JohoSection command does by default): a rectangle centred on 'center', sized so that it fits the A3 drawing area at 'scale' with room left for grid lines and dimensions (280×210 mm on paper; scale defaults to 200); plane=xy looks down (plan), zx looks from −Y toward +Y (like the Front view), yz looks from +X toward −X (like the Right view); flip=true looks from the other side. kind=horizontal: a plan cut at cut_z over the XY rectangle corner_a..corner_b (look down by default). kind=vertical: a section/elevation along the line from→to between bottom_z and top_z, looking to the LEFT of the from→to direction (look_side=right for the other side). kind=plane: any orientation from origin, x_axis, y_axis, width, height (the view looks along −(x_axis × y_axis)). Only what lies inside the rectangle and within depth behind it is drawn. Does not create the drawing; call joho_drawing_update.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `kind` | string (point, horizontal, vertical, plane) | 예 | How the rectangle is given. |
| `name` | string |  | Drawing title, e.g. '1층 평면도'. Default '도면 N'. |
| `scale` | integer |  | Scale denominator (100 = 1/100). Default: 200 for kind=point; otherwise the largest common scale at which the rectangle fits the A3 drawing area. |
| `depth` | number |  | How far behind the cut plane to draw, mm. Default 3000 for horizontal sections, to the far end of the model otherwise. |
| `opposite` | boolean |  | Also draw outlines of what is in front of the cut plane (e.g. the slab edge, voids and eaves above a plan) as hidden lines. Default true for horizontal sections, false otherwise. |
| `opposite_depth` | number |  | Depth of the opposite side, mm. Default 1800 (cut height 1200 + 1800 = a 3000 storey). |
| `center` | array of number |  | point: centre of the rectangle [x, y, z]. For a plan, z is the cut height (typically floor level + 1200). |
| `plane` | string (xy, yz, zx) |  | point: orientation in world axes. Default xy. |
| `flip` | boolean |  | point: look from the other side. Default false. |
| `corner_a` | array of number |  | horizontal: one corner [x, y]. |
| `corner_b` | array of number |  | horizontal: opposite corner [x, y]. |
| `cut_z` | number |  | horizontal: height of the cut plane (model Z), typically floor level + 1200. |
| `look` | string (down, up) |  | horizontal: down (plan, default) or up (reflected ceiling). |
| `from` | array of number |  | vertical: start of the section line [x, y]. |
| `to` | array of number |  | vertical: end of the section line [x, y]. |
| `bottom_z` | number |  | vertical: bottom of the rectangle. Default: model bottom − 500. |
| `top_z` | number |  | vertical: top of the rectangle. Default: model top + 500. |
| `look_side` | string (left, right) |  | vertical: side of the from→to line the view looks toward. Default left. |
| `origin` | array of number |  | plane: lower-left corner [x, y, z]. |
| `x_axis` | array of number |  | plane: drawing-right direction. |
| `y_axis` | array of number |  | plane: drawing-up direction. |
| `width` | number |  | plane: rectangle width, mm. |
| `height` | number |  | plane: rectangle height, mm. |

## `joho_section_update`

Change a JohoSection: title, scale, size (lower-left corner stays), depth, opposite side, title-block fields, move, or flip the view direction. If the drawing already exists and auto-update is on, it is regenerated shortly after.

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
| `number` | string |  | Title block DWG NO. |
| `file_number` | string |  | Title block DWG FILE NO. |
| `date` | string |  | Title block date. Empty string = automatic (yyyy.MM at generation time). |
| `move` | array of number |  | Translate the section by [dx, dy, dz] in model coordinates. |
| `flip` | boolean |  | true = look from the other side of the same rectangle. |

## `joho_section_delete`

Delete a JohoSection and its generated drawing. Things the user drew on top of the drawing are kept.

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

Generate or regenerate the 2D drawing of a section (all sections that already have a drawing when 'section' is omitted). The drawing is placed in model space at 1:1 with a title block scaled by the drawing scale, on layers JOHO::도면::J-…. Returns counts per J layer, fills, the number of unclassified objects and warnings. fits_a3 = the drawn content stays inside the A3 drawing area at the section's scale (the drawing is never scaled down to fit; if false, choose a smaller scale or move the section). User-drawn additions are never touched.

| 인자 | 형 | 필수 | 설명 |
|---|---|---|---|
| `document_id` | integer |  | document_id from joho_context. Omit to use the active Rhino document. |
| `section` | string |  | Section id or name from joho_section_list. |
