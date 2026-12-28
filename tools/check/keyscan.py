"""이 컴퓨터에 저장된 VWorld 키가 저장소의 파일에 들어가지 않았는지 센다. 키는 출력하지 않는다(개수만).

    python3 tools/check/keyscan.py [더 볼 폴더 …]

키는 Rhino의 플러그인 설정 파일(JOHO 대지 패널에서 넣은 것)에서 읽는다. 커밋·푸시 전에 돌린다.
"""
import glob, os, re, subprocess, sys

HERE = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
found = glob.glob(os.path.expanduser("~/Library/Application Support/McNeel/Rhinoceros/8.0/Plug-ins/Joho (*)/settings/settings-Scheme__Default.xml"))
if not found:
    sys.exit("설정 파일이 없습니다(키를 넣은 적이 없다).")
text = open(found[0], encoding="utf-8", errors="ignore").read()
m = re.search(r'key="VWorldKey"[^>]*>([^<]+)<', text) or re.search(r'VWorldKey[^>]*>\s*(?:<[^>]+>)?([^<\s]+)', text)
if not m:
    sys.exit("저장된 키가 없습니다.")
key = m.group(1).strip()
if len(key) < 12:
    sys.exit("키가 너무 짧아 찾지 않습니다.")
needles = {key.encode(), key.lower().encode(), key.upper().encode(), key[:12].encode()}
skip = {".git", "initial_src", "node_modules", ".venv"}
files = hits = 0
for root in [HERE] + sys.argv[1:]:
    for d, ds, fs in os.walk(root):
        ds[:] = [x for x in ds if x not in skip]
        for f in fs:
            p = os.path.join(d, f)
            try:
                data = open(p, "rb").read()
            except OSError:
                continue
            files += 1
            if any(n in data for n in needles):
                hits += 1
                print("HIT", p)
# 지난 커밋에 들어간 적이 있는지도 본다: git이 가진 모든 개체의 내용을 풀어 읽는다.
objects = 0
try:
    out = subprocess.run(["git", "-C", HERE, "cat-file", "--batch-all-objects", "--batch"], capture_output=True, check=True).stdout
    objects = out.count(b" blob ") + out.count(b" commit ") + out.count(b" tree ")
    if any(n in out for n in needles):
        hits += 1
        print("HIT git history")
except (OSError, subprocess.CalledProcessError):
    print("git 기록은 보지 못했습니다.")
print("files", files, "git objects", objects, "hits", hits)
sys.exit(1 if hits else 0)
