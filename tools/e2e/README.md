# E2E 루프 도구

JOHO 플러그인과 Rhino MCP만 가진 별도 세션에 설계·도면화를 맡기고, 그 결과로 플러그인을 고치는 루프에 쓴다.
기록은 `docs/E2E.md`, 결과물은 `e2e/<루프>/<세션>/`(git에 넣지 않음).

- 작업 폴더: `~/Desktop/AX_e2e/run` — `.mcp.json`(JOHO 주소)과 `.claude/settings.json`(JOHO·Rhino 도구 허용)만 있다.
- `archive.py <루프> <세션> [--seed 모델.3dm] [--keep]` — 작업 폴더의 결과를 보관하고 비운다. 그 폴더의 Claude 기억도 옮긴다.
- `strip_model.py` — Rhino 안에서: 3dm에서 JOHO가 만든 것을 빼고 모델만 남긴다(B·C 세션용).

## Rhino를 창 없이 끝내기 (Mac)

- Mac의 Rhino는 프로세스 하나에 문서가 여럿 열린다. Rhino MCP의 슬롯 하나 = 문서 하나다.
- 저장하지 않은 문서가 있으면 종료할 때 저장 창이 뜨고, 강제로 끝내면 다음 실행 때 "Recover Autosaved File?" 창이 뜬다.
  그래서 끝낼 때는: 슬롯마다 `close_doc`(저장하지 않고 닫기) → `osascript -e 'tell application id "com.mcneel.rhinoceros.8" to quit'`.
- `RhinoApp.Exit()`와 `doc.Modified = false`는 Mac에서 듣지 않는다. 저장 창은 접근성으로 단추를 읽을 수 없다(Esc로 취소만 된다).
- 문서가 둘 이상이면 `close_doc`을 하나씩 차례로 보낸다. 루프 3에서 두 문서에 동시에 보냈을 때 Rhino가 한 번 비정상 종료했다(원인은 확인하지 못함).
  마지막 문서를 닫을 때 `close_doc`이 JSON 오류를 돌려줄 수 있는데, 문서는 닫혀 있다(`joho_context`로 확인).
- 슬롯을 하나 더 띄웠다 닫으면 남은 슬롯이 'adopted'가 되어 `close_slot`이 거절된다. 그때도 위 순서는 된다.
