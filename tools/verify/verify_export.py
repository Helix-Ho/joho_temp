#!/usr/bin/env python3
"""내보낸 도면을 AutoCAD 없이 검사한다.

    python3 -m venv tools/verify/.venv && tools/verify/.venv/bin/pip install -r tools/verify/requirements.txt   (처음 한 번)
    tools/verify/.venv/bin/python tools/verify/verify_export.py <내보낸 폴더> [--preset standard] [--ctb 경로] [--out 폴더]

같은 이름의 .dxf와 .pdf를 한 쌍으로 본다.

1. DXF 감사      ezdxf audit 오류 0, 단위 mm, 모든 개체가 색·선종류·선두께 ByLayer(트루컬러 없음)
2. 표준 대조     레이어 이름이 표준에 있고, 레이어 색(ACI)·선종류가 표준과 같음, 점선의 선종류 축척 = 도면 축척,
                 도곽 블록이 원점에 축척배로 있고 도면이 도곽 안에 있음
3. PDF           종이 420×297mm, 선두께가 프리셋에서 그 도면의 레이어들이 갖는 값뿐임
4. CTB 대조      DXF에 CTB를 입혀 그린 그림과 Rhino의 PDF를 겹쳐 본다(--ctb를 주었을 때). 비교 그림을 --out에 남긴다.

DWG는 Rhino가 내보낼 때 스스로 다시 읽어 견준다(joho_export 결과의 check).
"""
import argparse
import collections
import json
import os
import sys
from pathlib import Path

import ezdxf
import fitz  # pymupdf

ROOT = Path(__file__).resolve().parents[2]
HAIRLINE_MM = 0.02   # Joho.Pen.HairlineMm: CTB의 0.00mm를 Rhino 인쇄폭으로 옮긴 값


def load_standard():
    std = json.loads((ROOT / "standard" / "joho-standard.json").read_text(encoding="utf-8"))
    presets = json.loads((ROOT / "standard" / "presets.json").read_text(encoding="utf-8"))
    return std, {p["id"]: p for p in presets}


def pen_mm(preset, aci):
    pen = preset["pens"].get(str(aci), preset["default"])
    mm = pen.get("mm")
    return HAIRLINE_MM if not mm or mm <= 0 else mm


class Report:
    def __init__(self, name):
        self.name = name
        self.fails = []
        self.notes = []

    def check(self, ok, text):
        if not ok:
            self.fails.append(text)

    def note(self, text):
        self.notes.append(text)


def entities(doc):
    """모델 공간과 블록 정의 안의 개체 전부."""
    for e in doc.modelspace():
        yield e
    for block in doc.blocks:
        # '*…'은 종이·치수의 익명 블록, '_…'은 치수 화살촉 블록(_Dot 등)이다.
        # 화살촉 블록은 CAD의 관례대로 0번 레이어·ByBlock이어서 치수의 레이어와 색을 따른다.
        if block.name.startswith("*") or block.name.startswith("_"):
            continue
        for e in block:
            yield e


def text_measure(family):
    """표준 글꼴로 글자 폭을 재는 함수(대문자 높이 1일 때의 폭). 글꼴 파일이 없으면 None."""
    import glob
    from PIL import ImageFont
    folders = ["~/Library/Fonts", "/Library/Fonts", "/System/Library/Fonts", "~/.fonts", "/usr/share/fonts", "C:/Windows/Fonts"]
    wanted = family.replace(" ", "").lower()
    for folder in folders:
        for path in sorted(glob.glob(os.path.join(os.path.expanduser(folder), "**", "*.[ot]tf"), recursive=True)):
            name = os.path.splitext(os.path.basename(path))[0].replace(" ", "").lower()
            if name in (wanted, wanted + "r", wanted + "regular", wanted + "-regular"):
                font = ImageFont.truetype(path, 1000)
                top, bottom = font.getbbox("H")[1], font.getbbox("H")[3]
                cap = float(bottom - top)
                return lambda text: font.getlength(text) / cap
    return None


def text_extent(entity, measure):
    """글자 개체의 실제 범위(여러 줄·회전은 없다고 본다: JOHO가 쓰는 글자는 모두 한 줄, 수평이다)."""
    from ezdxf.math import Vec3
    if entity.dxftype() == "MTEXT":
        text, height, at = entity.plain_text(), entity.dxf.char_height, Vec3(entity.dxf.insert)
        attach = entity.dxf.get("attachment_point", 1)
        column, row = (attach - 1) % 3, (attach - 1) // 3          # 0 왼쪽·1 가운데·2 오른쪽 / 0 위·1 중간·2 아래
    else:
        text, height = entity.dxf.text, entity.dxf.height
        column, row = min(entity.dxf.get("halign", 0), 2), {0: 2, 1: 2, 2: 1, 3: 0}.get(entity.dxf.get("valign", 0), 2)
        at = Vec3(entity.dxf.align_point if (column or entity.dxf.get("valign", 0)) and entity.dxf.hasattr("align_point") else entity.dxf.insert)
    if measure is None:
        return [at]
    width = measure(text) * height
    left = at.x - width * column / 2
    bottom = at.y - height * (2 - row) / 2
    return [Vec3(left, bottom), Vec3(left + width, bottom + height)]


def check_dxf(path, std, report):
    doc = ezdxf.readfile(path)
    layers = {l["name"].upper(): l for l in std["layers"]}
    paper = std["paper"]["A3"]

    auditor = doc.audit()
    report.check(len(auditor.errors) == 0, f"DXF 감사 오류 {len(auditor.errors)}개")
    report.check(doc.header.get("$INSUNITS") == 4, f"단위가 mm가 아님($INSUNITS={doc.header.get('$INSUNITS')})")

    # 도곽: 원점, 축척배
    inserts = [e for e in doc.modelspace() if e.dxftype() == "INSERT" and e.dxf.name == paper["titleBlock"]]
    report.check(len(inserts) == 1, f"도곽 블록 {paper['titleBlock']}이 {len(inserts)}개")
    scale = None
    if inserts:
        ins = inserts[0]
        scale = round(ins.dxf.xscale)
        report.check(abs(ins.dxf.xscale - ins.dxf.yscale) < 1e-9 and abs(ins.dxf.xscale - scale) < 1e-9, "도곽 축척이 정수배가 아님")
        report.check(abs(ins.dxf.insert.x) < 1e-6 and abs(ins.dxf.insert.y) < 1e-6, "도곽이 원점에 있지 않음")

    used = collections.Counter()
    for e in entities(doc):
        kind, layer = e.dxftype(), e.dxf.layer
        used[layer] += 1
        report.check(e.dxf.get("color", 256) == 256, f"{kind}({layer}): 색이 ByLayer가 아님")
        report.check(not e.dxf.hasattr("true_color"), f"{kind}({layer}): 트루컬러가 있음")
        report.check(e.dxf.get("linetype", "BYLAYER").upper() == "BYLAYER", f"{kind}({layer}): 선종류가 ByLayer가 아님")
        report.check(e.dxf.get("lineweight", -1) == -1, f"{kind}({layer}): 선두께가 ByLayer가 아님")

    linetypes = {lt.dxf.name.upper() for lt in doc.linetypes}
    used_aci = set()
    for name in used:
        if name == "0":
            continue
        want = layers.get(name.upper())
        report.check(want is not None, f"표준에 없는 레이어: {name}")
        if want is None:
            continue
        layer = doc.layers.get(name)
        used_aci.add(want["aci"])
        # '미분류 강조' 모드에서는 미분류 레이어만 강조색으로 나간다.
        highlighted = name.upper() == std["rules"]["unclassified"].upper() and layer.dxf.color == std["rules"]["highlightAci"]
        if highlighted:
            used_aci.add(layer.dxf.color)
        report.check(layer.dxf.color == want["aci"] or highlighted, f"{name}: 색 {layer.dxf.color}, 표준은 {want['aci']}")
        report.check(not layer.dxf.hasattr("true_color"), f"{name}: 레이어에 트루컬러가 있음")
        wanted_lt = want.get("linetype", "Continuous")
        report.check(layer.dxf.linetype.upper() == wanted_lt.upper(), f"{name}: 선종류 {layer.dxf.linetype}, 표준은 {wanted_lt}")
        report.check(layer.dxf.linetype.upper() in linetypes, f"{name}: 선종류 정의가 없음({layer.dxf.linetype})")
        if wanted_lt.upper() != "CONTINUOUS" and scale:
            bad = [e for e in doc.modelspace() if e.dxf.layer == name and abs(e.dxf.get("ltscale", 1.0) - scale) > 1e-6]
            report.check(not bad, f"{name}: 선종류 축척이 도면 축척({scale})과 다른 개체 {len(bad)}개")

    # 도면이 도곽 안에 있는가.
    # 글자는 따로 잰다: Rhino가 쓰는 MTEXT의 폭(group 41)은 줄바꿈용 상자라 실제 글자보다 두 배쯤 넓다.
    # 그 상자로 재면 왼쪽 정렬된 큰 글자(회사 이름)가 종이 밖으로 나간 것처럼 보인다. 표준 글꼴로 실제 폭을 잰다.
    if scale:
        from ezdxf import bbox
        from ezdxf.math import BoundingBox
        texts = [e for e in doc.modelspace() if e.dxftype() in ("TEXT", "MTEXT")]
        box = bbox.extents((e for e in doc.modelspace() if e.dxftype() not in ("TEXT", "MTEXT")), fast=True)
        measure = text_measure(paper["font"])
        if measure is None:
            report.note(f"글꼴 파일({paper['font']})을 찾지 못해 글자는 기준점만 봄")
        for e in texts:
            box.extend(text_extent(e, measure))
        w, h = paper["width"] * scale, paper["height"] * scale
        tol = w * 1e-4
        report.check(box.extmin.x > -tol and box.extmin.y > -tol and box.extmax.x < w + tol and box.extmax.y < h + tol,
                     f"도면이 도곽({w:.0f}×{h:.0f}) 밖으로 나감: {box.extmin} ~ {box.extmax}")

    fonts = set()
    for style in doc.styles:
        family = style.get_extended_font_data()[0] if style.has_extended_font_data else ""
        fonts.add(family or style.dxf.font)
    report.check(paper["font"] in fonts, f"글자 스타일에 표준 글꼴 {paper['font']}이 없음({sorted(fonts)})")
    report.note(f"DXF 개체 {sum(used.values())}개, 레이어 {len(used)}개, 축척 1/{scale}")
    return doc, scale, used_aci


def check_pdf(path, preset, used_aci, report):
    page = fitz.open(path)[0]
    w, h = page.rect.width / 72 * 25.4, page.rect.height / 72 * 25.4
    report.check(abs(w - 420) < 0.5 and abs(h - 297) < 0.5, f"PDF 종이가 A3가 아님({w:.1f}×{h:.1f}mm)")
    allowed = sorted({round(pen_mm(preset, a), 3) for a in used_aci})
    widths = collections.Counter()
    for d in page.get_drawings():
        if d.get("type") in ("s", "fs") and d.get("width"):
            widths[round(d["width"] / 72 * 25.4, 3)] += 1
    strange = {w: n for w, n in widths.items() if not any(abs(w - a) < 0.006 for a in allowed)}
    report.check(not strange, f"프리셋에 없는 선두께: {strange} (있어야 할 값 {allowed})")
    report.note("PDF 선두께(mm): " + ", ".join(f"{w:g}×{n}" for w, n in sorted(widths.items())))
    return page


def dash_gap(doc, std):
    """이 도면에 쓰인 점선 가운데 가장 긴 빈칸(종이 위 mm). 점선이 없으면 0."""
    used = {e.dxf.layer.upper() for e in doc.modelspace()}
    names = {l.get("linetype", "Continuous").upper() for l in std["layers"] if l["name"].upper() in used}
    gaps = [abs(v) for lt in std.get("linetypes", []) if lt["name"].upper() in names for v in lt["pattern"] if v < 0]
    return max(gaps, default=0.0)


def render_dxf(doc, ctb, scale, paper, dpi, out_png):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from ezdxf.addons.drawing import Frontend, RenderContext
    from ezdxf.addons.drawing.config import BackgroundPolicy, ColorPolicy, Configuration, LineweightPolicy
    from ezdxf.addons.drawing.matplotlib import MatplotlibBackend

    width_in, height_in = paper["width"] / 25.4, paper["height"] / 25.4
    fig = plt.figure(figsize=(width_in, height_in), dpi=dpi)
    ax = fig.add_axes([0, 0, 1, 1])
    context = RenderContext(doc, ctb=str(ctb))
    config = Configuration(background_policy=BackgroundPolicy.WHITE, lineweight_policy=LineweightPolicy.ABSOLUTE, color_policy=ColorPolicy.COLOR)
    Frontend(context, MatplotlibBackend(ax), config=config).draw_layout(doc.modelspace(), finalize=False)
    ax.set_xlim(0, paper["width"] * scale)
    ax.set_ylim(0, paper["height"] * scale)
    ax.set_aspect("equal")
    ax.axis("off")
    fig.savefig(out_png, dpi=dpi, facecolor="white")
    plt.close(fig)


def compare(dxf_png, page, paper, dpi, out_png, report, tolerance_mm):
    """도면 칸 안에서 두 그림의 선이 서로 겹치는 정도."""
    import numpy as np
    from PIL import Image, ImageChops, ImageFilter

    a = Image.open(dxf_png).convert("L")
    pix = page.get_pixmap(dpi=dpi)
    b = Image.frombytes("RGB", (pix.width, pix.height), pix.samples).convert("L").resize(a.size)
    # 표제란 글자는 글꼴이 달라 견주지 않는다. 도면 칸만 본다.
    x0, y0, x1, y1 = paper["drawingArea"]
    k = a.size[0] / paper["width"]
    m = 2.0   # 도면 칸의 테두리 선은 빼고 본다(mm)
    box = (int((x0 + m) * k), int((paper["height"] - y1 + m) * k), int((x1 - m) * k), int((paper["height"] - y0 - m) * k))
    a, b = a.crop(box), b.crop(box)
    # 가장 가는 선은 이 해상도에서 옅은 회색으로만 남는다. 흰색이 아니면 선으로 본다.
    ink_a = a.point(lambda v: 255 if v < 245 else 0)
    ink_b = b.point(lambda v: 255 if v < 245 else 0)
    # 선두께와 안티에일리어싱 차이를 봐준다. 점선은 프로그램마다 무늬가 시작하는 자리가 달라, 빈칸의 반만큼 더 봐준다.
    grow = int(tolerance_mm / 25.4 * dpi) * 2 + 1
    near_a, near_b = ink_a.filter(ImageFilter.MaxFilter(grow)), ink_b.filter(ImageFilter.MaxFilter(grow))
    na, nb = np.asarray(ink_a) > 0, np.asarray(ink_b) > 0
    a_in_b = (na & (np.asarray(near_b) > 0)).sum() / max(na.sum(), 1)
    b_in_a = (nb & (np.asarray(near_a) > 0)).sum() / max(nb.sum(), 1)
    report.note(f"대조 허용 오차 {tolerance_mm:g}mm(종이 위)")
    report.note(f"CTB 대조: CAD 그림의 선 {a_in_b:.1%}가 Rhino PDF에 있고, PDF의 선 {b_in_a:.1%}가 CAD 그림에 있음")
    report.check(a_in_b > 0.97 and b_in_a > 0.97, f"CTB 렌더와 PDF가 다름(CAD→PDF {a_in_b:.1%}, PDF→CAD {b_in_a:.1%})")
    # 어긋난 곳만 남긴 그림(개발용)
    only_b = Image.fromarray(((nb & ~(np.asarray(near_a) > 0)) * 255).astype('uint8'))
    only_a = Image.fromarray(((na & ~(np.asarray(near_b) > 0)) * 255).astype('uint8'))
    Image.merge('RGB', (only_a, only_b, only_b)).save(str(out_png).replace('비교', '차이'))
    # 눈으로 볼 그림: 빨강 = CAD(CTB), 청록 = Rhino PDF, 겹치면 검정
    Image.merge("RGB", (b, a, a)).save(out_png)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder")
    parser.add_argument("--preset", default="standard")
    parser.add_argument("--ctb", help="프리셋의 원본 CTB. 주면 CTB를 입힌 그림과 PDF를 견준다.")
    parser.add_argument("--out", help="비교 그림을 둘 폴더(기본: 내보낸 폴더/_verify)")
    parser.add_argument("--dpi", type=int, default=200)
    args = parser.parse_args()

    std, presets = load_standard()
    preset = presets[args.preset]
    folder = Path(args.folder)
    out = Path(args.out) if args.out else folder / "_verify"
    reports = []
    for dxf in sorted(folder.glob("*.dxf")):
        report = Report(dxf.stem)
        reports.append(report)
        try:
            doc, scale, used_aci = check_dxf(dxf, std, report)
            pdf = dxf.with_suffix(".pdf")
            if pdf.exists():
                page = check_pdf(pdf, preset, used_aci, report)
                if args.ctb and scale:
                    out.mkdir(parents=True, exist_ok=True)
                    cad_png = out / (dxf.stem + " cad.png")
                    render_dxf(doc, args.ctb, scale, std["paper"]["A3"], args.dpi, cad_png)
                    compare(cad_png, page, std["paper"]["A3"], args.dpi, out / (dxf.stem + " 비교.png"), report, 0.3 + dash_gap(doc, std) / 2)
            else:
                report.note("PDF 없음(PDF 검사는 건너뜀)")
        except Exception as error:  # 검사 자체가 실패해도 나머지는 본다
            report.fails.append(f"검사 중 오류: {type(error).__name__}: {error}")

    if not reports:
        print("DXF 파일이 없습니다:", folder)
        return 2
    failed = 0
    for r in reports:
        print(("통과  " if not r.fails else "실패  ") + r.name)
        for note in r.notes:
            print("        " + note)
        shown = collections.Counter(r.fails)
        for text, n in list(shown.items())[:12]:
            print("      ✗ " + text + (f"  (×{n})" if n > 1 else ""))
        failed += bool(r.fails)
    print(f"\n도면 {len(reports)}장 중 {len(reports) - failed}장 통과")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
