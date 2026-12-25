#!/usr/bin/env python3
"""E2E 결과물을 숫자와 그림으로 비교한다 (tools/verify/.venv 의 파이썬으로 실행).

    compare.py stats <폴더|pdf> [...]            PDF마다: 선 두께별 길이, 글자 크기, 채움 수
    compare.py sheet <출력.png> <이름=pdf[:쪽]> [...]   여러 도면을 나란히 놓은 비교 장

선 두께는 PDF의 펜 두께(mm), 글자 크기는 종이 위 높이(mm)다. 흔들림을 보는 용도이므로 반올림한다.
"""
import collections, glob, json, os, sys
import fitz

MM = 25.4 / 72


def pdfs(arg):
    if os.path.isdir(arg):
        return sorted(glob.glob(os.path.join(arg, "**", "*.pdf"), recursive=True))
    return [arg]


def page_stats(page):
    widths = collections.Counter(); fills = 0; dashed = 0.0
    for d in page.get_drawings():
        if d.get("fill") is not None and d.get("type") in ("f", "fs"): fills += 1
        if d.get("color") is None: continue
        w = round((d.get("width") or 0) * MM, 2); length = 0.0
        for it in d["items"]:
            if it[0] == "l": length += abs(it[2] - it[1])
            elif it[0] == "c": length += abs(it[4] - it[1])
            elif it[0] == "re": length += 2 * (it[1].width + it[1].height)
            elif it[0] == "qu": length += abs(it[1].ur - it[1].ul) * 2 + abs(it[1].ll - it[1].ul) * 2
        widths[w] += length * MM
        if (d.get("dashes") or "[] 0") not in ("[] 0", ""): dashed += length * MM
    sizes = collections.Counter(); fonts = collections.Counter(); chars = 0
    for b in page.get_text("dict")["blocks"]:
        for l in b.get("lines", []):
            for s in l["spans"]:
                t = s["text"].strip()
                if not t: continue
                sizes[round(s["size"] * MM * 2) / 2] += len(t); fonts[s["font"]] += len(t); chars += len(t)
    return {"widths_mm": {str(k): round(v) for k, v in sorted(widths.items())}, "dashed_mm": round(dashed), "fills": fills,
            "text_sizes_mm": {str(k): v for k, v in sorted(sizes.items())}, "fonts": dict(fonts), "chars": chars}


def stats(args):
    out = {}
    for a in args:
        for path in pdfs(a):
            doc = fitz.open(path); name = os.path.relpath(path, a) if os.path.isdir(a) else os.path.basename(path)
            out[name] = [page_stats(p) for p in doc]
    for name, pages in out.items():
        for i, s in enumerate(pages):
            print("%s%s\n   선(mm): %s | 점선 %s | 채움 %d\n   글자(mm): %s (%d자) %s" % (name, " [%d]" % (i + 1) if len(pages) > 1 else "", s["widths_mm"], s["dashed_mm"], s["fills"], s["text_sizes_mm"], s["chars"], list(s["fonts"])))
    return out


def sheet(out, items, dpi=80):
    from PIL import Image, ImageDraw, ImageFont
    tiles = []
    for it in items:
        label, _, rest = it.partition("="); path, _, page = rest.partition(":")
        doc = fitz.open(path); pix = doc[int(page or 1) - 1].get_pixmap(dpi=dpi)
        tiles.append((label, Image.frombytes("RGB", (pix.width, pix.height), pix.samples)))
    w = max(t.width for _, t in tiles); h = max(t.height for _, t in tiles); pad = 46
    cols = len(tiles) if len(tiles) <= 3 else 2; rows = (len(tiles) + cols - 1) // cols
    img = Image.new("RGB", (cols * w, rows * (h + pad)), "white"); d = ImageDraw.Draw(img)
    try: font = ImageFont.truetype("/System/Library/Fonts/AppleSDGothicNeo.ttc", 26)
    except OSError: font = ImageFont.load_default()
    for i, (label, t) in enumerate(tiles):
        x, y = (i % cols) * w, (i // cols) * (h + pad)
        d.text((x + 14, y + 8), label, fill="black", font=font); img.paste(t, (x, y + pad))
    img.save(out); print(out, img.size)


if __name__ == "__main__":
    if len(sys.argv) < 3: print(__doc__); sys.exit(1)
    if sys.argv[1] == "stats":
        r = stats(sys.argv[2:])
        json.dump(r, open(os.environ.get("E2E_STATS_OUT", os.devnull), "w"), ensure_ascii=False, indent=1)
    elif sys.argv[1] == "sheet": sheet(sys.argv[2], sys.argv[3:])
