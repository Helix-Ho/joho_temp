#!/usr/bin/env python3
"""E2E 작업 폴더의 결과를 저장소의 e2e/<루프>/<세션>/ 으로 옮기고 폴더를 비운다.

    python3 tools/e2e/archive.py L00 A            # 옮기기
    python3 tools/e2e/archive.py L00 B --seed e2e/L00/model.3dm   # 옮긴 뒤 다음 세션용 모델을 넣어 둔다

설정 파일(.mcp.json, .claude/settings.json)은 남긴다. 그 폴더의 Claude 기억도 비운다
(앞 세션의 메모가 다음 세션에 새지 않게).
"""
import argparse, os, shutil, sys

RUN = os.path.expanduser("~/Desktop/AX_e2e/run")
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
KEEP = {".mcp.json", ".claude"}
MEMORY = os.path.expanduser("~/.claude/projects/-Users-helix-Desktop-AX-e2e-run/memory")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("loop"); ap.add_argument("session"); ap.add_argument("--seed")
    ap.add_argument("--keep", action="store_true", help="옮기지 않고 복사만 한다(같은 세션이 이어서 쓸 때)")
    a = ap.parse_args()
    dst = os.path.join(ROOT, "e2e", a.loop, a.session)
    os.makedirs(dst, exist_ok=True)
    moved = []
    for name in sorted(os.listdir(RUN)):
        if name in KEEP: continue
        src = os.path.join(RUN, name); to = os.path.join(dst, name)
        if os.path.exists(to): shutil.rmtree(to) if os.path.isdir(to) else os.remove(to)
        if a.keep: (shutil.copytree if os.path.isdir(src) else shutil.copy2)(src, to)
        else: shutil.move(src, to)
        moved.append(name)
    # 세션이 .claude 안에 만든 것(설정 파일 말고)도 치운다.
    for name in (os.listdir(os.path.join(RUN, ".claude")) if os.path.isdir(os.path.join(RUN, ".claude")) else []):
        if name != "settings.json" and not a.keep:
            p = os.path.join(RUN, ".claude", name); shutil.move(p, os.path.join(dst, "_claude_" + name)); moved.append(".claude/" + name)
    if not a.keep and os.path.isdir(MEMORY):
        for name in os.listdir(MEMORY):
            shutil.move(os.path.join(MEMORY, name), os.path.join(dst, "_memory_" + name)); moved.append("memory/" + name)
    if a.seed: shutil.copy2(os.path.join(ROOT, a.seed) if not os.path.isabs(a.seed) else a.seed, os.path.join(RUN, "model.3dm"))
    print(("복사" if a.keep else "옮김"), len(moved), "개 →", os.path.relpath(dst, ROOT)); [print("  ", m) for m in moved]
    print("작업 폴더:", sorted(os.listdir(RUN)))


if __name__ == "__main__":
    sys.exit(main())
