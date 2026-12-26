#!/usr/bin/env python3
"""E2E 세션 하나를 마무리한다: 대화 기록·결과물·호출 기록을 e2e/<루프>/ 로 모으고 작업 폴더를 비운다.

    python3 tools/e2e/finish.py L04 A --task <에이전트 id>            # 세션 A를 보관
    python3 tools/e2e/finish.py L04 B --task <id> --seed --label L04-C  # 보관한 뒤 다음 세션용 모델과 기록 이름을 놓는다
    python3 tools/e2e/finish.py L04 - --seed --label L04-B            # 보관 없이 다음 세션 준비만
    python3 tools/e2e/finish.py L04 - --snapshot A_v1 --label L04-A2  # 수정 요청 앞: 지금의 작업 폴더를 e2e/L04/A_v1 로 복사만 하고(비우지 않는다) 기록 이름을 바꾼다

세션이 끝날 때마다 하던 명령(기록 복사, trace.py, archive.py, 호출 기록 복사, *.rhl 지우기)을 하나로 묶은 것이다.
명령이 하나로 고정되어 있어 허락 규칙 하나로 덮을 수 있다: Bash(python3 tools/e2e/finish.py:*)

읽고 쓰는 곳은 정해져 있다: 이 저장소의 e2e/<루프>/, ~/Desktop/AX_e2e/(run, log, bin/.label),
그 작업 폴더의 Claude 기억, 이 세션의 에이전트 기록(읽기만).
"""
import argparse, collections, glob, json, os, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
E2E = os.path.expanduser("~/Desktop/AX_e2e")
TASKS = "/private/tmp/claude-501/-Users-helix-Desktop-AX-mvp/*/tasks"


def calls(path):
    rows = []
    for line in open(path, encoding="utf-8"):
        try: rows.append(json.loads(line))
        except ValueError: pass
    made = [r for r in rows if r.get("op") == "call"]
    failed = [r for r in made if r.get("failed")]
    print(f"  {os.path.basename(path)}: 호출 {len(made)}, 실패 {len(failed)}, {rows[0].get('t')} ~ {rows[-1].get('t')}" if rows else f"  {path}: 비어 있음")
    print("   ", ", ".join(f"{k} {v}" for k, v in collections.Counter(r.get("tool") for r in made).most_common()))
    for r in failed[:8]:
        print("    실패:", r.get("tool"), json.dumps(r.get("args"), ensure_ascii=False)[:160], "→", str(r.get("result"))[:200])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("loop"); ap.add_argument("session", help="A, B, C. '-'이면 보관하지 않는다")
    ap.add_argument("--task", help="에이전트 id(이 세션의 tasks/<id>.output) 또는 기록 파일의 경로")
    ap.add_argument("--seed", action="store_true", help="e2e/<루프>/model.3dm을 작업 폴더에 놓는다")
    ap.add_argument("--label", help="다음 세션의 호출 기록 이름(bin/.label)")
    ap.add_argument("--snapshot", help="작업 폴더를 비우지 않고 e2e/<루프>/<이름>으로 복사한다(수정 요청 앞의 첫 결과)")
    a = ap.parse_args()
    base = os.path.join(ROOT, "e2e", a.loop)
    os.makedirs(base, exist_ok=True)
    if a.session != "-":
        if a.task:
            found = [a.task] if os.path.isfile(a.task) else glob.glob(os.path.join(TASKS, a.task + ".output"))
            if not found: sys.exit(f"기록을 찾지 못했습니다: {a.task}")
            transcript = os.path.join(base, f"{a.session}_transcript.jsonl")
            shutil.copy2(found[0], transcript)
            subprocess.run([sys.executable, os.path.join(HERE, "trace.py"), transcript])
        subprocess.run([sys.executable, os.path.join(HERE, "archive.py"), a.loop, a.session], check=True)
        dst = os.path.join(base, a.session)
        print("JOHO 호출 기록")
        for suffix, name in (("", "joho_calls.jsonl"), ("2", "joho_calls_change.jsonl")):
            log = os.path.join(E2E, "log", f"{a.loop}-{a.session}{suffix}.jsonl")
            if os.path.isfile(log):
                shutil.copy2(log, os.path.join(dst, name)); calls(log)
        for junk in glob.glob(os.path.join(dst, "**", "*.rhl"), recursive=True): os.remove(junk)
    if a.snapshot:
        dst = os.path.join(base, a.snapshot)
        shutil.rmtree(dst, ignore_errors=True)
        shutil.copytree(os.path.join(E2E, "run"), dst, ignore=shutil.ignore_patterns("*.rhl", "*.3dmbak", "_*"))
        log = os.path.join(E2E, "log", open(os.path.join(E2E, "bin", ".label")).read().strip() + ".jsonl")
        if os.path.isfile(log):
            shutil.copy2(log, os.path.join(dst, "joho_calls.jsonl")); calls(log)
        print("복사:", dst, sorted(os.listdir(dst))[:8])
    if a.seed:
        shutil.copy2(os.path.join(base, "model.3dm"), os.path.join(E2E, "run", "model.3dm"))
    if a.label:
        with open(os.path.join(E2E, "bin", ".label"), "w") as f: f.write(a.label)
    print("작업 폴더:", sorted(os.listdir(os.path.join(E2E, "run"))), "| 기록 이름:", open(os.path.join(E2E, "bin", ".label")).read())


if __name__ == "__main__":
    main()
