#!/usr/bin/env python3
"""켜져 있는 JOHO MCP 서버의 도구 목록으로 docs/MCP.md를 다시 쓴다."""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from mcp_call import URL, call, rpc  # noqa: E402

HEAD = """# JOHO MCP 도구

JOHO는 서로 별개인 도구들의 모음이다. 필요한 것만 쓴다. 도구끼리는 Rhino 문서로만 만난다.
MCP 도구의 이름 앞머리가 어느 도구의 것인지 말한다(`joho_<도구>_…`). 앞머리가 없는 것은 도면 도구의 것이고,
그 가운데 `joho_guide`와 `joho_context`는 모든 도구가 함께 쓴다.

패널에서 할 수 있는 일은 모두 MCP 도구로도 할 수 있다. 예외는 VWorld 키다: 있는지 없는지만 `joho_context`가 알려 주고, 넣고 지우는 것은 사람이 한다
(`JohoSite` 패널, `JohoSiteKey` 명령. `docs/DEV.md`). 서버는 플러그인 안에 있고 기본은 꺼져 있다.
JOHO 패널 → 출력 → 'MCP 서버 켜기'로 켠다(이 컴퓨터 안에서만 접속 가능, 켠 상태는 기억된다).

- 주소: `%s` (Streamable HTTP, 상태 없음)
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
"""


def main():
    tools = rpc("tools/list")["result"]["tools"]
    # JOHO의 도구 목록(id, 이름)은 joho_guide가 준다. 첫 도구(도면)가 앞머리 없는 이름의 주인이다.
    sets = call("joho_guide")[0]["tools"]
    owner = lambda name: next((s["tool"] for s in sets if name.startswith("joho_%s_" % s["tool"])), sets[0]["tool"])
    lines = [HEAD % URL]
    for group in sets:
        lines.append("\n# %s 도구" % group["name"])
        for tool in tools:
            if owner(tool["name"]) == group["tool"]:
                describe(tool, lines)
    path = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "docs", "MCP.md")
    with open(path, "w", encoding="utf-8") as out:
        out.write("\n".join(lines) + "\n")
    print("%s: 도구 %d개" % (path, len(tools)))


def describe(tool, lines):
    lines.append("\n## `%s`\n" % tool["name"])
    lines.append(tool.get("description", "").strip() + "\n")
    schema = tool.get("inputSchema", {})
    props = schema.get("properties", {})
    required = set(schema.get("required", []))
    if props:
        lines.append("| 인자 | 형 | 필수 | 설명 |\n|---|---|---|---|")
        for name, prop in props.items():
            kind = prop.get("type", "")
            if kind == "array":
                kind = "array of " + prop.get("items", {}).get("type", "")
            if "enum" in prop:
                kind += " (" + ", ".join(map(str, prop["enum"])) + ")"
            text = prop.get("description", "").replace("|", "\\|").replace("\n", " ")
            lines.append("| `%s` | %s | %s | %s |" % (name, kind, "예" if name in required else "", text))


if __name__ == "__main__":
    main()
