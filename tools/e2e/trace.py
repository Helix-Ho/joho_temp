#!/usr/bin/env python3
"""에이전트의 대화 기록(JSONL)을 요약한다: 도구 호출 수, 오류, JOHO 호출, Rhino 스크립트, 걸린 시간.

    python3 tools/e2e/trace.py <기록.jsonl> [--calls] [--errors] [--text]

--calls  호출을 차례로 한 줄씩, --errors 오류가 난 호출과 그 결과, --text 에이전트가 쓴 글.
"""
import collections, json, re, sys
from datetime import datetime


def load(path):
    rows = []
    for line in open(path, encoding="utf-8"):
        try: rows.append(json.loads(line))
        except ValueError: pass
    return rows


def blocks(rows):
    """(시각, 역할, 블록)을 차례로."""
    for o in rows:
        m = o.get("message") or {}
        c = m.get("content")
        ts = o.get("timestamp")
        if isinstance(c, str): yield ts, m.get("role"), {"type": "text", "text": c}
        elif isinstance(c, list):
            for b in c:
                if isinstance(b, dict): yield ts, m.get("role"), b


def result_text(b):
    c = b.get("content")
    if isinstance(c, list): c = "\n".join(x.get("text", "") for x in c if isinstance(x, dict) and x.get("type") == "text")
    return str(c or "")


def short(s, n=160):
    s = re.sub(r"\s+", " ", s or ""); return s if len(s) <= n else s[:n] + "…"


def describe(name, inp):
    if name == "Bash":
        cmd = inp.get("command", "")
        if "bin/joho" in cmd:
            # 한 명령에서 여러 도구를 부르기도 한다($J joho_context; $J joho_layers_read …).
            tools = re.findall(r"(?<![\w/])(joho_[a-z_]+|--list|--help\s+joho_[a-z_]+)", cmd)
            return "JOHO", " + ".join(re.sub(r"\s+", " ", t) for t in tools) or "?", short(cmd, 200)
        return "Bash", "", short(cmd, 200)
    if name.startswith("mcp__rhino__"):
        key = name.replace("mcp__rhino__", "")
        body = inp.get("script") or inp.get("command") or inp.get("path") or ""
        return "Rhino", key, short(str(body), 200) + (" [%d줄]" % (str(body).count("\n") + 1) if inp.get("script") else "")
    return name, "", short(json.dumps(inp, ensure_ascii=False), 160)


def main():
    path = sys.argv[1]; flags = set(sys.argv[2:])
    rows = load(path); uses = {}; order = []; results = {}; texts = []
    times = []
    for ts, role, b in blocks(rows):
        t = b.get("type")
        if ts and t in ("tool_use", "tool_result"): times.append(ts)   # 일한 시간만(앞의 대기 시간은 뺀다)
        if t == "tool_use": uses[b["id"]] = (ts, b["name"], b.get("input") or {}); order.append(b["id"])
        elif t == "tool_result": results[b.get("tool_use_id")] = (bool(b.get("is_error")), result_text(b))
        elif t == "text" and role == "assistant" and b.get("text", "").strip(): texts.append((ts, b["text"]))
    kinds = collections.Counter(); joho = collections.Counter(); rhino = collections.Counter(); errors = []; script_lines = 0
    for i in order:
        ts, name, inp = uses[i]; kind, key, body = describe(name, inp)
        kinds[kind] += 1
        if kind == "JOHO":
            for k in key.split(" + "): joho[k] += 1
        if kind == "Rhino":
            rhino[key] += 1
            if inp.get("script"): script_lines += str(inp["script"]).count("\n") + 1
        failed, text = results.get(i, (False, ""))
        soft = kind == "Rhino" and ('"error"' in text[:200] or "Traceback" in text)
        if failed or soft or (kind == "JOHO" and re.search(r"isError|\"code\":|JOHO 서버에 닿지|인자가 JSON", text[:300])): errors.append((ts, kind, key, body, short(text, 400)))
    if times:
        f = "%Y-%m-%dT%H:%M:%S"
        a, z = datetime.strptime(times[0][:19], f), datetime.strptime(times[-1][:19], f)
        print("시간: %s → %s (%d분)" % (times[0][11:16], times[-1][11:16], (z - a).seconds // 60))
    print("도구 호출 %d회:" % len(order), dict(kinds.most_common()))
    print("JOHO:", dict(joho.most_common()))
    print("Rhino:", dict(rhino.most_common()), "| 스크립트 %d줄" % script_lines)
    print("오류가 난 호출: %d" % len(errors))
    if "--errors" in flags:
        for ts, kind, key, body, text in errors: print("\n[%s] %s %s  %s\n   → %s" % ((ts or "")[11:19], kind, key, body, text))
    if "--calls" in flags:
        for i in order:
            ts, name, inp = uses[i]; kind, key, body = describe(name, inp); failed, text = results.get(i, (False, ""))
            print("[%s]%s %s %s  %s" % ((ts or "")[11:19], " ✗" if failed else "", kind, key, short(body, 110)))
    if "--text" in flags:
        for ts, t in texts: print("\n[%s] %s" % ((ts or "")[11:19], t.strip()[:1500]))


if __name__ == "__main__":
    main()
