#!/usr/bin/env python3
"""JOHO의 MCP 서버를 명령줄에서 불러 본다(개발·검사용).

    python3 tools/mcp_call.py                      도구 목록
    python3 tools/mcp_call.py joho_context
    python3 tools/mcp_call.py joho_layers_update '{"links": [{"layer": "구조", "class": "structure"}]}'

Rhino에서 JOHO 패널의 출력 탭 → 'MCP 서버 켜기'가 켜져 있어야 한다.
"""
import json
import os
import sys
import urllib.request

# 다른 포트로 띄운 서버를 볼 때는 JOHO_MCP_URL로 바꾼다.
URL = os.environ.get("JOHO_MCP_URL", "http://127.0.0.1:18941/mcp/")


def rpc(method, params=None):
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode("utf-8")
    request = urllib.request.Request(URL, data=body, headers={"Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return json.loads(response.read().decode("utf-8"))


def call(tool, arguments=None):
    """도구를 부르고 (결과, 오류 여부)를 돌려준다. 결과는 JSON이면 풀어서 준다."""
    reply = rpc("tools/call", {"name": tool, "arguments": arguments or {}})
    if "error" in reply:
        return reply["error"], True
    result = reply["result"]
    texts = [c["text"] for c in result.get("content", []) if c.get("type") == "text"]
    text = "\n".join(texts)
    try:
        value = json.loads(text)
    except ValueError:
        value = text
    return value, bool(result.get("isError"))


if __name__ == "__main__":
    if len(sys.argv) < 2:
        for tool in rpc("tools/list")["result"]["tools"]:
            print(tool["name"], "-", tool["description"][:90])
        sys.exit(0)
    value, failed = call(sys.argv[1], json.loads(sys.argv[2]) if len(sys.argv) > 2 else {})
    print(json.dumps(value, ensure_ascii=False, indent=1) if not isinstance(value, str) else value)
    sys.exit(1 if failed else 0)
