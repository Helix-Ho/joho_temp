"""CTB(AutoCAD 색상 종속 플롯 스타일) → JOHO 선두께 프리셋.

사용: python ctb_to_presets.py <CTB 폴더> <출력 presets.json>  (보통 standard/presets.json)

CTB는 'pmzlibcodec' 머리말 + 12바이트 뒤에 zlib으로 압축된 글이다.
plot_style{ n{ ... } } 의 n은 ACI-1 이다. lineweight=k 는 0이면 "개체 선두께",
아니면 custom_lineweight_table[k-1] (mm). color=-1 또는 0xC3FFFFFF 는 "개체 색".
"""
import json
import re
import sys
import zlib
from collections import Counter
from pathlib import Path

# 프리셋 id → (CTB 파일 이름, 표시 이름)
PRESETS = [
    ("standard", "J_CTB_100.ctb", "기본"),
    ("thin", "JOHO(A3).ctb", "가늘게"),
    ("thick", "JOHO_DTL.ctb", "굵게"),
]
OBJECT_COLOR = {-1, -1006632961}


def decode(path: Path) -> str:
    raw = path.read_bytes()
    i = raw.find(b"pmzlibcodec")
    if i < 0:
        raise ValueError(f"CTB 머리말이 없음: {path}")
    return zlib.decompress(raw[i + 11 + 12:]).decode("cp949", "replace")


def parse(text: str) -> dict[int, dict]:
    table_block = re.search(r"custom_lineweight_table\{(.*?)\}", text, re.S).group(1)
    table = {int(k): float(v) for k, v in re.findall(r"(\d+)=([0-9.]+)", table_block)}
    pens: dict[int, dict] = {}
    for m in re.finditer(r"\n (\d+)\{(.*?)\n \}", text, re.S):
        aci = int(m.group(1)) + 1
        if not 1 <= aci <= 255:
            continue
        f = dict(re.findall(r"\n\s+(\w+)=(-?[\w.]+)", m.group(2)))
        color = int(f["color"])
        lw = int(f["lineweight"])
        pens[aci] = {
            "mm": None if lw == 0 else round(table[lw - 1], 2),
            "color": None if color in OBJECT_COLOR else "#%06x" % (color & 0xFFFFFF),
            "screen": int(float(f.get("screen", "100"))),
        }
    return pens


def compact(pens: dict[int, dict]) -> dict:
    """가장 흔한 펜을 default로 두고 다른 것만 적는다."""
    key = lambda p: (p["mm"], p["color"], p["screen"])
    common = Counter(key(p) for p in pens.values()).most_common(1)[0][0]
    default = {"mm": common[0], "color": common[1], "screen": common[2]}
    return {
        "default": default,
        "pens": {str(a): p for a, p in sorted(pens.items()) if key(p) != common},
    }


def main() -> None:
    src, out = Path(sys.argv[1]), Path(sys.argv[2])
    result = []
    for pid, fname, label in PRESETS:
        pens = parse(decode(src / fname))
        if len(pens) != 255:
            raise ValueError(f"{fname}: 펜 {len(pens)}개 (255개여야 함)")
        result.append({"id": pid, "name": label, "source": fname, **compact(pens)})
    out.write_text(json.dumps(result, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    for r in result:
        print(r["id"], r["source"], "default", r["default"], "예외", len(r["pens"]))
        print("  ", {a: r["pens"].get(str(a), r["default"])["mm"] for a in range(1, 10)})


if __name__ == "__main__":
    main()
