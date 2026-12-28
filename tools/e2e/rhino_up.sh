#!/bin/bash
# Rhino를 창 복원 없이 띄우고(Rhino MCP 포트 10500) JOHO 서버가 답할 때까지 기다린다. 이미 떠 있으면 띄우지 않는다.
# spawn_slot이 "문서를 다시 열까요" 창에서 멈출 때 이 스크립트로 띄운 뒤 list_slots로 받아 쓴다.
cd "$(dirname "$0")/../.."
if pgrep -f "MacOS/Rhinoceros" >/dev/null; then echo "already running"; pgrep -fl "MacOS/Rhinoceros"; exit 1; fi
open --env RHINO_MCP_AUTOSTART_PORT=10500 -na "/Applications/Rhino 8.app" --args -nosplash -runscript=_MCPSpawn -ApplePersistenceIgnoreState YES
for i in $(seq 1 20); do sleep 5; if python3 tools/mcp_call.py joho_context >/dev/null 2>&1; then echo "up after $i"; break; fi; done
sleep 8; pgrep -fl "MacOS/Rhinoceros"
