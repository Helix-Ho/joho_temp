#!/usr/bin/env python3
"""Rhino 안에서 도는 JOHO를 MCP로 검사한다.

준비: Rhino 8에 Joho.rhp를 올리고, tools/testmodel/make_testmodel.py로 시험 모델을 만들고,
JOHO 패널 → 출력 → 'MCP 서버 켜기'.

    python3 tools/check/run_check.py            전체
    python3 tools/check/run_check.py --keep     이미 만든 단면을 지우지 않고 이어서
"""
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
from mcp_call import call, rpc  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
failures = []


def check(name, ok, detail=""):
    print(("  ok    " if ok else "  FAIL  ") + name + (("  — " + str(detail)) if detail and not ok else ""))
    if not ok:
        failures.append(name)


def near_zero(value):
    return value is not None and abs(value) < 0.15


def must(tool, args=None):
    value, failed = call(tool, args or {})
    if failed:
        raise SystemExit("%s failed: %s" % (tool, value))
    return value


def entities(section, codes):
    """그 도면을 DXF로 내보내 개체마다 {코드: 값}으로 읽는다(코드마다 첫 값). 값은 글자 그대로다."""
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [section], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    found = []
    for code, value in zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2])):
        if code == "0":
            found.append({"0": value})
        elif found and code in codes:
            found[-1].setdefault(code, value)
    return found


def numbers_in(section):
    """가로 치수의 숫자: 잰 길이 → 구간의 가운데에서 옮겨진 거리(종이 mm)."""
    scale = next(x["scale"] for x in must("joho_section_list")["sections"] if x["name"] == section)
    placed = {}
    for e in entities(section, ("11", "13", "14")):
        if e["0"] != "DIMENSION":
            continue
        a, b = float(e["13"]), float(e["14"])
        placed[round(abs(a - b))] = round((float(e["11"]) - (a + b) / 2) / scale, 2)
    return placed


# 명령과 같은 세 방식으로 만든다. 평면은 바닥(z)의 두 모서리 + 띄우기, 단면·입면은 왼쪽 아래 → 오른쪽 아래 → 위.
SECTIONS = [
    {"kind": "two_point", "name": "1층 평면도", "corner_a": [-3000, -3000, 0], "corner_b": [15000, 11000, 0], "offset": 1200},
    {"kind": "two_point", "name": "2층 평면도", "corner_a": [-3000, -3000, 3300], "corner_b": [15000, 11000, 3300], "offset": 1200,
     "depth": 1300, "opposite": True, "opposite_depth": 2500},
    {"kind": "three_point", "name": "A-A 단면도", "origin": [-3000, 5800, -2000], "right": [15000, 5800, -2000], "up": [-3000, 5800, 8500], "depth": 3000},
    {"kind": "three_point", "name": "남측 입면도", "origin": [-7000, -4000, -2000], "right": [26000, -4000, -2000], "up": [-7000, -4000, 11000], "outline": True},
    {"kind": "three_point", "name": "대각 단면도", "origin": [-2000, 500, -2000], "right": [13200, 8100, -2000], "up": [-2000, 500, 8500],
     "depth": 4000, "opposite": True, "opposite_depth": 2000},
]


def main():
    keep = "--keep" in sys.argv
    print("문서")
    context = must("joho_context")
    doc = next(d for d in context["documents"] if d["active"])
    check("단위가 mm", doc["units"] == "Millimeters", doc["units"])
    bounds = doc.get("model_bounds")
    check("모델 범위를 알려 줌", bool(bounds) and bounds["min"][2] < 0 < bounds["max"][2], bounds)
    check("위치를 정하지 않은 새 문서의 위치는 없음", "location" in doc and doc["location"] is None, doc.get("location"))
    check("VWorld 키는 있음/없음만 알려 줌", "vworld_key" in context and context["vworld_key"] in (True, False), context.get("vworld_key"))

    def to_end(distance):
        """보는 방향으로 모델 끝까지의 깊이: 100mm 단위로 올림."""
        return max(1000, math.ceil((distance + 100) / 100) * 100)

    print("레이어 연결")
    links = json.load(open(os.path.join(ROOT, "tools", "testmodel", "links.json"), encoding="utf-8"))
    must("joho_layers_update", {"links": [{"layer": k, "class": v} for k, v in links.items()]})
    layers = must("joho_layers_read")
    by_path = {l["layer"]: l for l in layers["layers"]}
    check("연결한 레이어 수", layers["summary"]["linked"] == len(links), layers["summary"])
    check("하위 레이어가 상속", by_path["구조::슬래브"].get("class") == "structure" and by_path["구조::슬래브"].get("inherited") is True)
    check("블록을 둔 레이어는 미분류로 남음", by_path["창호"].get("class") is None)
    _, failed = call("joho_layers_update", {"links": [{"layer": "구조", "class": "nope"}]})
    check("없는 분류는 거절", failed)

    print("단면")
    if not keep:
        for s in must("joho_section_list")["sections"]:
            must("joho_section_delete", {"section": s["id"]})
    existing = {s["name"]: s for s in must("joho_section_list")["sections"]}
    for spec in SECTIONS:
        if spec["name"] not in existing:
            existing[spec["name"]] = must("joho_section_create", spec)
    plan = existing["1층 평면도"]
    check("평면: 아래를 봄, 띄운 만큼 올라감", plan["view_direction"] == [0, 0, -1] and plan["origin"] == [-3000, -3000, 1200], plan)
    check("깊이를 주지 않으면 모델 끝까지, 반대편과 외곽선은 끔", plan["depth"] == to_end(1200 - bounds["min"][2]) and plan["opposite"] is False
          and plan["outline"] is False, plan)
    check("평면: 크기", plan["width"] == 18000 and plan["height"] == 14000, plan)
    check("평면: A3에 들어가는 가장 큰 축척(1/60)을 제안", plan["scale"] == 60 and plan["rect_fits_a3"], plan)
    sect = existing["A-A 단면도"]
    check("3점: 밑변의 왼쪽(북)을 봄, 준 깊이 그대로", sect["view_direction"] == [0, 1, 0] and sect["y_axis"] == [0, 0, 1] and sect["depth"] == 3000, sect)
    elev = existing["남측 입면도"]
    check("입면: 깊이는 모델 끝까지", elev["depth"] and elev["depth"] >= 20000, elev)
    check("입면: 넓은 범위는 1/100을 제안", elev["scale"] == 100 and elev["rect_fits_a3"], elev)

    print("도면")
    results = {}
    for spec in SECTIONS:
        results[spec["name"]] = must("joho_drawing_update", {"section": spec["name"]})["drawings"][0]
    for name, r in results.items():
        print("   %-10s 선 %4d  채움 %2d  %.2f초  %s" % (name, r["lines"], r["fills"], r["seconds"], r.get("warnings", "")))
    p = results["1층 평면도"]["lines_by_layer"]
    for layer in ("J-WALL-1", "J-WALL-2", "J-INS", "J-FIN-TYP1", "J-WIN-FRAME", "J-WIN-GLAS", "J-DOOR", "J-STAIR-MAIN", "J-FURN-ETC"):
        check("평면에 " + layer, p.get(layer, 0) > 0, p)
    check("평면: 제외 분류(참고선)는 없음", "J-NONE" not in p, p)
    check("평면: 구조체 채움", results["1층 평면도"]["fills"] >= 2)
    p2 = results["2층 평면도"]["lines_by_layer"]
    check("2층 평면: 미분류 개체는 J-NONE", p2.get("J-NONE", 0) > 0 and results["2층 평면도"]["unclassified_objects"] > 0, p2)
    check("2층 평면: 건식벽", p2.get("J-WALL-3", 0) > 0, p2)
    check("2층 평면: 반대편(위쪽) 선", p2.get("J-HIDDEN-ABOV", 0) > 0, p2)
    s = results["A-A 단면도"]["lines_by_layer"]
    check("단면: 구조체 절단선", s.get("J-WALL-1", 0) > 0, s)
    check("단면: 지면선", s.get("J-SECT-GL", 0) > 0, s)
    check("단면: 외곽선을 켜지 않았으면 외곽선(OUT1)이 없음", "J-ELEV-OUT1" not in s and "J-ELEV-OUT1" not in p and "J-ELEV-OUT1" not in p2, s)
    check("단면: 보이는 선은 분류의 레이어 하나(구조체 OUT3. 안쪽 모서리를 따로 나누지 않음)", s.get("J-ELEV-OUT3", 0) > 0 and "J-ELEV-OUT4" not in s, s)
    e = results["남측 입면도"]["lines_by_layer"]
    check("입면: 외곽선을 켜면 건물의 바깥선이 OUT1", e.get("J-ELEV-OUT1", 0) > 0, e)
    check("입면: 외곽선 안쪽의 보이는 선은 그대로 OUT3", e.get("J-ELEV-OUT3", 0) > 0, e)
    check("입면: 주변 건물은 J-ELEV-BHND", e.get("J-ELEV-BHND", 0) > 0, e)
    check("입면: 창은 J-WIN", e.get("J-WIN", 0) > 0, e)
    check("입면: 절단된 벽 없음", "J-WALL-1" not in e, e)
    # 같은 모델은 같은 도면을 낸다: 다시 만들어도 레이어마다 선의 수가 같다(은선 계산을 여러 스레드로 돌리면 달라졌다. 루프 12).
    again = {}
    for name in ("남측 입면도", "A-A 단면도", "1층 평면도"):
        kinds = {json.dumps(must("joho_drawing_update", {"section": name})["drawings"][0]["lines_by_layer"], sort_keys=True) for _ in range(6)}
        kinds.add(json.dumps(results[name]["lines_by_layer"], sort_keys=True))
        again[name] = len(kinds)
    check("같은 도면을 여섯 번 다시 만들어도 레이어마다 선의 수가 같다", all(v == 1 for v in again.values()), again)
    d = results["대각 단면도"]["lines_by_layer"]
    check("대각: 절단선과 반대편 선", d.get("J-WALL-1", 0) > 0 and d.get("J-HIDDEN-ABOV", 0) > 0, d)

    print("외곽선")
    # 은선 계산은 같은 선을 만들 때마다 다르게 나누기도 한다(같은 도면에서 J-WIN 26개/25개, 길이의 합은 같다).
    # 그래서 선의 수가 똑같은지는 보지 않고, 어느 레이어에 선이 있는지를 본다.
    # 건물 앞에 나온 것(구조체)이 조금 잘리는 자리의 입면
    probe = must("joho_section_create", {"kind": "three_point", "name": "외곽선 시험", "origin": [-7000, -600, -2000], "right": [26000, -600, -2000],
                                         "up": [-7000, -600, 11000], "outline": True, "scale": 150})
    check("단면을 만들 때 외곽선을 켬", probe["outline"] is True, probe)
    cut = must("joho_drawing_update", {"section": "외곽선 시험"})["drawings"][0]
    c = cut["lines_by_layer"]
    check("잘린 것이 있는 도면에서도 외곽선이 나온다", cut["fills"] >= 1 and c.get("J-WALL-1", 0) > 0 and c.get("J-ELEV-OUT1", 0) > 0, c)
    must("joho_section_update", {"section": "외곽선 시험", "outline": False})
    plain = must("joho_drawing_update", {"section": "외곽선 시험"})["drawings"][0]["lines_by_layer"]
    check("끄면 외곽선만 없어진다", "J-ELEV-OUT1" not in plain and set(plain) == set(c) - {"J-ELEV-OUT1"}, (plain, c))
    must("joho_section_delete", {"section": "외곽선 시험"})
    # 방 안이 깊이 끝에서 비어 보이는 단면: 안쪽 구멍의 테두리(방 안의 계단)는 외곽선이 아니다.
    on = must("joho_section_update", {"section": "대각 단면도", "outline": True})
    inner = must("joho_drawing_update", {"section": "대각 단면도"})["drawings"][0]["lines_by_layer"]
    check("단면에 켜도 방 안의 계단은 계단 선 그대로", on["outline"] is True and abs(inner.get("J-STAIR-MAIN", 0) - d.get("J-STAIR-MAIN", 0)) <= 3
          and abs(inner.get("J-STAIR-SUB", 0) - d.get("J-STAIR-SUB", 0)) <= 3 and inner.get("J-WALL-1") == d.get("J-WALL-1"), (inner, d))
    must("joho_section_update", {"section": "대각 단면도", "outline": False})
    back = must("joho_drawing_update", {"section": "대각 단면도"})["drawings"][0]["lines_by_layer"]
    check("끄면 처음과 같은 레이어들이다", set(back) == set(d), (back, d))
    off = must("joho_section_update", {"section": "남측 입면도", "outline": False})
    plain = must("joho_drawing_update", {"section": "남측 입면도"})["drawings"][0]["lines_by_layer"]
    check("입면: 외곽선을 끄면 OUT1만 없어진다", off["outline"] is False and set(plain) == set(e) - {"J-ELEV-OUT1"}, plain)
    must("joho_section_update", {"section": "남측 입면도", "outline": True})
    again = must("joho_drawing_update", {"section": "남측 입면도"})["drawings"][0]["lines_by_layer"]
    check("입면: 다시 켜면 외곽선이 돌아온다", set(again) == set(e) and again.get("J-ELEV-OUT1", 0) > 0, (again, e))
    _, failed = call("joho_standard_update", {"rules": {"sceneOutline": "J-ELEV-OUT2"}})
    check("옛 윤곽 규칙 이름은 거절", failed)
    check("표준의 외곽선 레이어", must("joho_standard_read", {"part": "rules"})["rules"].get("outline") == "J-ELEV-OUT1")
    # 위에서 내려다본 도면: 땅속의 기초(지붕보다 넓다)는 대지(배경)에 가려 그려지지 않는다. 덩어리에 들지 않아야 지붕의 바깥선이 외곽선이 된다.
    top = must("joho_section_create", {"kind": "two_point", "name": "배치 외곽선 시험", "corner_a": [-3000, -3000, 9000], "corner_b": [15000, 11000, 9000],
                                       "outline": True, "scale": 150})
    roof = must("joho_drawing_update", {"section": top["id"]})["drawings"][0]
    check("배경에 가려 그려지지 않은 것(땅속 기초)은 덩어리에 들지 않는다", roof["lines_by_layer"].get("J-ELEV-OUT1", 0) >= 4 and not roof.get("warnings"), roof)
    # 지붕 슬래브는 꼭 맞는 상자의 위가 z=7200이고 느슨한 상자(곡면 전체의 상자)의 위는 7260이다. 그 사이(7230)에서 내려다봐도
    # 지붕은 자르는 면에 걸친 것이 아니다. 걸친 것으로 보면 자를 것이 없어 덩어리에서 빠지고, 지붕의 바깥선이 외곽선이 되지 못한다.
    must("joho_section_update", {"section": top["id"], "move": [0, 0, -1770]})
    near = must("joho_drawing_update", {"section": top["id"]})["drawings"][0]
    check("느슨한 상자만 자르는 면에 걸친 것도 덩어리에 남는다", near["lines_by_layer"] == roof["lines_by_layer"] and not near.get("warnings"),
          (near["lines_by_layer"], roof["lines_by_layer"]))
    must("joho_section_delete", {"section": top["id"]})

    print("계단 채움")
    # A-A 단면도는 계단(y 5200~6400)을 y=5800에서 자른다. 켜면 잘린 계단이 구조체의 절단선과 채움이 되고, 끄면 그대로 돌아온다.
    listed = next(x for x in must("joho_section_list", {})["sections"] if x["name"] == "A-A 단면도")
    check("계단 채움의 기본은 끔", listed["stair_fill"] is False, listed)
    before = must("joho_drawing_update", {"section": "A-A 단면도"})["drawings"][0]
    on = must("joho_section_update", {"section": "A-A 단면도", "stair_fill": True})
    filled = must("joho_drawing_update", {"section": "A-A 단면도"})["drawings"][0]
    b, f = before["lines_by_layer"], filled["lines_by_layer"]
    # 이 단면에서 계단의 선은 잘린 윤곽 하나뿐이다. 켜면 그 윤곽이 바닥 슬래브와 한 덩어리가 되어 계단 선이 없어지고, 구조체 채움의 수는 그대로다.
    check("켜면 잘린 계단이 계단 선에서 구조체의 덩어리로 간다", on["stair_fill"] is True and b.get("J-STAIR-MAIN", 0) >= 1 and f.get("J-STAIR-MAIN", 0) == 0
          and f.get("J-WALL-1", 0) == b.get("J-WALL-1", 0) and filled["fills"] == before["fills"] and not filled.get("warnings"), (before, filled))
    stairs = results["1층 평면도"]["lines_by_layer"].get("J-STAIR-MAIN", 0)
    must("joho_section_update", {"section": "1층 평면도", "stair_fill": True})
    plan_on = must("joho_drawing_update", {"section": "1층 평면도"})["drawings"][0]["lines_by_layer"]
    check("도면마다 따로다: 평면도에 켜면 걸린 단이 구조체로 가고(그래서 평면도에서는 끈다), 다른 도면은 그대로", plan_on.get("J-STAIR-MAIN", 0) < stairs, (stairs, plan_on))
    must("joho_section_update", {"section": "1층 평면도", "stair_fill": False})
    plan_off = must("joho_drawing_update", {"section": "1층 평면도"})["drawings"][0]["lines_by_layer"]
    check("평면도를 다시 끄면 계단 선이 돌아온다", abs(plan_off.get("J-STAIR-MAIN", 0) - stairs) <= 3, (stairs, plan_off))
    must("joho_section_update", {"section": "A-A 단면도", "stair_fill": False})
    back = must("joho_drawing_update", {"section": "A-A 단면도"})["drawings"][0]
    check("끄면 그대로 돌아온다", back["fills"] == before["fills"] and abs(back["lines_by_layer"].get("J-STAIR-MAIN", 0) - b.get("J-STAIR-MAIN", 0)) <= 3
          and abs(back["lines_by_layer"].get("J-WALL-1", 0) - b.get("J-WALL-1", 0)) <= 3, (before, back))
    made = must("joho_section_create", {"kind": "three_point", "name": "계단 채움 시험", "origin": [-3000, 5800, -2000], "right": [15000, 5800, -2000],
                                        "up": [-3000, 5800, 8500], "depth": 3000, "stair_fill": True})
    check("단면을 만들 때 계단 채움을 켬", made["stair_fill"] is True, made)
    must("joho_section_delete", {"section": made["id"]})
    stair = next(c for c in must("joho_standard_read", {"part": "classes"})["classes"] if c["id"] == "stair")
    check("표준: 계단의 잘린 면은 켰을 때 구조체처럼", stair.get("fillAs") == "structure", stair)

    print("단면 사각형을 바꾸면 주기가 선을 따라온다")
    # 사각형은 내용 칸의 가운데에 놓이므로 크기나 자리를 바꾸면 선이 종이에서 움직인다.
    # 모델 좌표로 준 주기는 그만큼 따라가고, 종이 좌표로 준 것과 띠에 놓인 것은 종이에 남는다. 손으로 덧그린 것은 선과 함께 옮겨진다.
    follow = must("joho_section_create", {"kind": "three_point", "name": "따라오기 시험", "origin": [-7000, -600, -2000], "right": [26000, -600, -2000],
                                          "up": [-7000, -600, 11000], "scale": 150})
    must("joho_drawing_update", {"section": follow["id"]})
    must("joho_annotate", {"section": follow["id"], "set": "따라오기", "items": [
        {"type": "text", "at": [3000, -600, 3000], "text": "FOLLOWMODEL"}, {"type": "text", "at": [120, 100], "text": "STAYPAPER"}]})

    def where(section):
        # DXF의 좌표는 도곽 왼쪽 아래에서 잰 모델 길이다(÷ 축척 = 종이 mm). 글자마다 놓인 점, 그리고 모델의 점 [3000, -600, 3000]이 놓여야 할 자리.
        folder = tempfile.mkdtemp(prefix="joho_check_")
        try:
            path = must("joho_export", {"sections": [section], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
            with open(path, encoding="utf-8", errors="replace") as dxf:
                rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
        finally:
            shutil.rmtree(folder, ignore_errors=True)
        found, entity = {}, None
        for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
            if code == "0":
                for mark in ("FOLLOWMODEL", "STAYPAPER"):
                    if entity and mark in entity.get("1", "") and "10" in entity: found[mark] = (float(entity["10"]), float(entity["20"]))
                entity = {"0": value}
            elif entity is not None and code in ("1", "10", "20"):
                entity.setdefault(code, value)
        now = next(x for x in must("joho_section_list")["sections"] if x["id"] == section)
        m, o = now["model_to_sheet"], now["sheet_origin"]
        found["target"] = (m[0] * 3000 + m[1] * -600 + m[2] * 3000 + m[3] - o[0], m[4] * 3000 + m[5] * -600 + m[6] * 3000 + m[7] - o[1])
        return found

    def gap(a, b): return math.hypot(a[0] - b[0], a[1] - b[1])
    w0 = where(follow["id"])
    check("놓은 글자를 CAD 파일에서 찾음", "FOLLOWMODEL" in w0 and "STAYPAPER" in w0, w0)
    lead = (w0["FOLLOWMODEL"][0] - w0["target"][0], w0["FOLLOWMODEL"][1] - w0["target"][1])
    must("joho_section_update", {"section": follow["id"], "height": 16000})
    must("joho_drawing_update", {"section": follow["id"]})
    w1 = where(follow["id"])
    check("높이를 늘리면 선이 종이에서 내려간다(가운데에 놓으므로 늘린 만큼의 절반)", abs(w1["target"][1] - w0["target"][1] + 1500) < 0.5 and abs(w1["target"][0] - w0["target"][0]) < 0.5, (w0, w1))
    check("모델 좌표로 준 글자가 따라온다", gap((w1["FOLLOWMODEL"][0] - w1["target"][0], w1["FOLLOWMODEL"][1] - w1["target"][1]), lead) < 0.5, (w0, w1))
    check("종이 좌표로 준 글자는 종이에 남는다", gap(w1["STAYPAPER"], w0["STAYPAPER"]) < 0.5, (w0, w1))
    must("joho_section_update", {"section": follow["id"], "move": [1500, 0, 0]})
    must("joho_drawing_update", {"section": follow["id"]})
    w2 = where(follow["id"])
    check("사각형을 옆으로 옮겨도 따라온다", abs(w2["target"][0] - w1["target"][0] + 1500) < 0.5
          and gap((w2["FOLLOWMODEL"][0] - w2["target"][0], w2["FOLLOWMODEL"][1] - w2["target"][1]), lead) < 0.5 and gap(w2["STAYPAPER"], w0["STAYPAPER"]) < 0.5, (w1, w2))
    must("joho_section_update", {"section": follow["id"], "scale": 200})
    must("joho_drawing_update", {"section": follow["id"]})
    w3 = where(follow["id"])
    check("축척을 바꾸면 종이 좌표의 글자는 종이의 같은 자리(모델 길이로는 축척배)", gap((w3["STAYPAPER"][0] / 200, w3["STAYPAPER"][1] / 200), (w0["STAYPAPER"][0] / 150, w0["STAYPAPER"][1] / 150)) < 0.05
          and gap((w3["FOLLOWMODEL"][0] - w3["target"][0], w3["FOLLOWMODEL"][1] - w3["target"][1]), (lead[0] * 200 / 150, lead[1] * 200 / 150)) < 0.5, (w0, w3))
    # 종이에서 도면을 옮긴다(자리는 판단이다. 기본은 가운데). 선과 모델 좌표의 주기가 그만큼 가고, 종이 좌표의 주기는 남는다.
    moved = must("joho_section_update", {"section": follow["id"], "sheet_offset": [20, -10]})
    check("종이에서 옮긴 거리가 적힌다", moved["sheet_offset"] == [20, -10], moved.get("sheet_offset"))
    shifted = must("joho_drawing_update", {"section": follow["id"]})["drawings"][0]
    w4 = where(follow["id"])
    check("종이에서 옮기면 선이 그만큼 간다(1/200에서 20mm, −10mm)", abs(w4["target"][0] - w3["target"][0] - 4000) < 0.5 and abs(w4["target"][1] - w3["target"][1] + 2000) < 0.5, (w3, w4))
    check("옮겨도 모델 좌표의 글자는 따라오고 종이 좌표의 글자는 남는다",
          gap((w4["FOLLOWMODEL"][0] - w4["target"][0], w4["FOLLOWMODEL"][1] - w4["target"][1]), (lead[0] * 200 / 150, lead[1] * 200 / 150)) < 0.5 and gap(w4["STAYPAPER"], w3["STAYPAPER"]) < 0.5, (w3, w4))
    far = must("joho_section_update", {"section": follow["id"], "sheet_offset": [250, 0]})
    out_of = must("joho_drawing_update", {"section": follow["id"]})["drawings"][0]
    check("옮겨서 도면 칸을 벗어나면 알린다", not any("도면 칸 밖" in w for w in shifted.get("warnings", [])) and any("도면 칸 밖" in w and "옮긴 자리" in w for w in out_of.get("warnings", [])),
          (shifted.get("warnings"), out_of.get("warnings")))
    back0 = must("joho_section_update", {"section": follow["id"], "sheet_offset": [0, 0]})
    must("joho_drawing_update", {"section": follow["id"]})
    w5 = where(follow["id"])
    check("[0, 0]이면 가운데로 돌아온다", back0["sheet_offset"] == [0, 0] and gap(w5["target"], w3["target"]) < 0.5 and gap(w5["FOLLOWMODEL"], w3["FOLLOWMODEL"]) < 0.5, (w3, w5))
    # 단면을 지우면 그 도면의 것이 함께 지워진다: 만든 선, 주기 묶음, 도곽 안에 손으로 덧그린 것(이 검사에는 손으로 그린 것이 없다).
    gone = must("joho_section_delete", {"section": follow["id"]})
    check("단면을 지우면 그 도면의 주기 묶음도 지운다", gone.get("annotation_sets_removed") == {"따라오기": 2} and gone.get("hand_drawn_removed") == 0, gone)

    print("단면 수정")
    updated = must("joho_section_update", {"section": "1층 평면도", "number": "A-101", "scale": 30})
    check("축척 1/30에서는 사각형이 A3 도면 칸보다 큼", updated["scale"] == 30 and not updated["rect_fits_a3"], updated)
    updated = must("joho_section_update", {"section": "1층 평면도", "scale": 100, "depth": 1500})
    check("깊이 변경", updated["depth"] == 1500 and updated["rect_fits_a3"], updated)
    flipped = must("joho_section_update", {"section": "A-A 단면도", "flip": True})
    check("뒤집으면 남쪽을 봄", flipped["view_direction"] == [0, -1, 0] and flipped["width"] == sect["width"], flipped)
    must("joho_section_update", {"section": "A-A 단면도", "flip": True})

    print("점으로 만들기")
    p = must("joho_section_create", {"kind": "point", "name": "점 평면", "center": [6000, 4000, 1200]})
    check("기본 축척 1/200, 크기는 종이 위 296×233mm(도면 칸에서 띠와 여백을 뺀 칸)", p["scale"] == 200 and p["width"] == 59200 and p["height"] == 46600 and p["rect_fits_a3"], p)
    check("점이 사각형의 중심, 아래를 봄", p["origin"] == [6000 - 29600, 4000 - 23300, 1200] and p["view_direction"] == [0, 0, -1], p)
    check("기본: 모델 끝까지, 반대편은 끔", p["depth"] == to_end(1200 - bounds["min"][2]) and p["opposite"] is False, p)
    must("joho_section_delete", {"section": p["id"]})
    p = must("joho_section_create", {"kind": "point", "name": "점 정면", "center": [6000, -5000, 3000], "plane": "zx", "scale": 100})
    check("zx: 앞에서(+Y 쪽을) 봄, 위는 Z", p["view_direction"] == [0, 1, 0] and p["x_axis"] == [1, 0, 0] and p["y_axis"] == [0, 0, 1] and p["width"] == 29600, p)
    check("기본: 모델 끝까지, 반대편은 끔", p["depth"] >= 10000 and p["opposite"] is False, p)
    must("joho_section_delete", {"section": p["id"]})
    p = must("joho_section_create", {"kind": "point", "name": "점 우측", "center": [20000, 4000, 3000], "plane": "yz", "scale": 100, "flip": True})
    check("yz + flip: 왼쪽에서(+X 쪽을) 봄", p["view_direction"] == [1, 0, 0] and p["y_axis"] == [0, 0, 1], p)
    must("joho_section_delete", {"section": p["id"]})

    print("방향을 짐작하지 않는다")
    p = must("joho_section_create", {"kind": "two_point", "name": "2점 정면", "plane": "zx", "corner_a": [0, -5000, 0], "corner_b": [12000, 9999, 7000], "scale": 100})
    check("2점 zx: 첫 점을 지나는 면 위의 사각형", p["origin"] == [0, -5000, 0] and p["width"] == 12000 and p["height"] == 7000 and p["view_direction"] == [0, 1, 0], p)
    must("joho_section_delete", {"section": p["id"]})
    p = must("joho_section_create", {"kind": "three_point", "name": "3점 거꾸로", "origin": [0, -5000, 7000], "right": [12000, -5000, 7000], "up": [0, -5000, 0], "scale": 100})
    check("3점: 위를 아래로 줘도 준 그대로", p["y_axis"] == [0, 0, -1] and p["view_direction"] == [0, -1, 0] and p["height"] == 7000, p)
    must("joho_section_delete", {"section": p["id"]})
    p = must("joho_section_create", {"kind": "point", "name": "띄우기", "center": [6000, -5000, 3000], "plane": "zx", "scale": 100, "offset": 2000,
                                     "depth": 5000, "opposite": True, "opposite_depth": 700})
    check("띄우기·깊이·반대편은 방향과 상관없이 그대로", p["origin"][1] == -7000 and p["depth"] == 5000 and p["opposite"] is True and p["opposite_depth"] == 700, p)
    must("joho_section_delete", {"section": p["id"]})
    p = must("joho_section_create", {"kind": "point", "name": "뒤집어 띄우기", "center": [6000, -5000, 3000], "plane": "zx", "scale": 100, "flip": True, "offset": 2000})
    check("뒤집은 뒤의 보는 사람 쪽으로 띄움", p["view_direction"] == [0, -1, 0] and p["origin"][1] == -3000, p)
    must("joho_section_delete", {"section": p["id"]})
    _, failed = call("joho_section_create", {"kind": "horizontal", "corner_a": [0, 0], "corner_b": [1000, 1000], "cut_z": 0})
    check("예전 방식(horizontal)은 거절", failed)

    print("종이에 맞는지는 그려진 내용으로 본다")
    # 주변 건물(6×9m)의 꼭대기만 자르는, 넉넉한 사각형(16×30m). 대지경계선의 바깥이다.
    big = must("joho_section_create", {"kind": "two_point", "name": "큰 사각형", "corner_a": [16000, -10000, 9000], "corner_b": [32000, 20000, 9000],
                                       "depth": 300, "scale": 50})
    check("사각형은 1/50 도면 칸보다 큼", not big["rect_fits_a3"], big)
    drawn = must("joho_drawing_update", {"section": big["id"]})["drawings"][0]
    check("내용이 칸 안이면 맞는 것으로 보고 경고하지 않음", drawn["fits_a3"] and drawn["lines"] > 0 and not any("도면 칸" in w for w in drawn.get("warnings", [])), drawn)
    must("joho_section_update", {"section": big["id"], "scale": 20})
    drawn = must("joho_drawing_update", {"section": big["id"]})["drawings"][0]
    check("1/20에서는 내용이 칸을 넘어 경고(넘는 양, 맞는 축척)", not drawn["fits_a3"] and any("밖으로" in w and "맞는 축척" in w for w in drawn.get("warnings", [])), drawn)
    must("joho_section_delete", {"section": big["id"]})

    print("설정")
    settings = must("joho_settings_update", {"unclassified": "exclude", "auto_update": False})["settings"]
    check("설정이 저장됨", settings["unclassified"].lower() == "exclude" and settings["autoUpdate"] is False, settings)
    excluded = must("joho_drawing_update", {"section": "2층 평면도"})["drawings"][0]
    check("미분류 제외: J-NONE 없음", "J-NONE" not in excluded["lines_by_layer"], excluded["lines_by_layer"])
    must("joho_settings_update", {"unclassified": "highlight"})
    shown = must("joho_drawing_update", {"section": "2층 평면도"})["drawings"][0]
    check("미분류 강조: J-NONE에 그림", shown["lines_by_layer"].get("J-NONE", 0) > 0, shown["lines_by_layer"])
    must("joho_settings_update", {"unclassified": "thin", "auto_update": True})
    must("joho_drawing_update", {"section": "2층 평면도"})
    _, failed = call("joho_settings_update", {"preset": "nope"})
    check("없는 프리셋은 거절", failed)
    for preset in ("thin", "thick", "standard"):
        check("프리셋 " + preset, must("joho_settings_update", {"preset": preset})["settings"]["preset"] == preset)

    print("분류의 선, 선두께표(CTB)")
    cls = {c["id"]: c for c in must("joho_standard_read", {"part": "classes"})["classes"]}
    lines = cls["structure"]["lines"]
    check("구조체: 절단선 J-WALL-1 · 색 2 · 0.30, 보이는 선은 J-ELEV-OUT3 하나",
          lines["cut"] == {"layer": "J-WALL-1", "aci": 2, "linetype": "Continuous", "mm": 0.3} and "seen_by_rule" not in lines
          and lines["seen"]["layer"] == "J-ELEV-OUT3" and lines["fill"]["aci"] == 252, lines)
    lines = cls["window-frame"]["lines"]
    check("창호 프레임: 보이는 선은 J-WIN 하나", lines["seen"]["layer"] == "J-WIN" and lines["fill"] is None, lines)
    check("그리지 않는 분류에는 선이 없음", "lines" not in cls["exclude"], cls["exclude"])
    listed = must("joho_standard_read", {"part": "presets"})
    check("내장 선두께표 셋, 고치지 않음", [p["id"] for p in listed["presets"]] == ["standard", "thin", "thick"]
          and all(p["built_in"] and not p["edited"] for p in listed["presets"]) and listed["in_use"] == "standard", listed)
    edited = must("joho_preset_update", {"preset": "standard", "pens": [{"aci": 2, "mm": 0.5}, {"aci": 3, "color": None, "screen": 40}, {"aci": 4}]})
    pens = edited["preset"]["pens"]
    check("펜 고치기: 바뀐 것만 셈, 주지 않은 값은 그대로",
          edited["changed"] == 2 and pens["2"] == {"mm": 0.5, "color": "#000000", "screen": 100} and pens["3"] == {"mm": 0.2, "color": None, "screen": 40}
          and edited["preset"]["edited"], edited)
    lines = {c["id"]: c for c in must("joho_standard_read", {"part": "classes"})["classes"]}["structure"]["lines"]
    check("분류의 절단선 두께가 따라 바뀜", lines["cut"]["mm"] == 0.5, lines)
    for bad in ({"aci": 2, "mm": 9}, {"aci": 300, "mm": 0.1}, {"aci": 2, "color": "red"}, {"aci": 2, "screen": 140}):
        _, failed = call("joho_preset_update", {"preset": "standard", "pens": [bad]})
        check("틀린 펜은 거절 %s" % json.dumps(bad), failed)
    ctb_folder = tempfile.mkdtemp(prefix="joho_ctb_")
    try:
        out = must("joho_ctb_export", {"preset": "standard", "path": ctb_folder})
        raw = open(out["path"], "rb").read()
        check("CTB 내보내기: 폴더를 주면 회사 CTB의 이름으로", os.path.basename(out["path"]) == "J_CTB_100.ctb" and len(raw) == out["bytes"] > 3000, out)
        check("CTB 머리말", raw.startswith(b"PIAFILEVERSION_2.0,CTBVER1,compress\r\npmzlibcodec"))
        imported = must("joho_ctb_import", {"path": out["path"], "name": "검사용"})
        got = imported["preset"]
        check("CTB 불러오기: 새 표가 되고 그 표를 씀", got["id"] == "검사용" and not got["built_in"] and imported["in_use"] == "검사용" and got["source"] == "J_CTB_100.ctb", imported)
        check("불러온 값이 내보낸 값과 같음", got["pens"] == pens and got["default"] == edited["preset"]["default"])
        again = must("joho_ctb_import", {"path": out["path"]})
        check("같은 파일을 다시 불러오면 그 표를 바꿈(늘지 않음)", again["preset"]["id"] == "검사용" and len(must("joho_standard_read", {"part": "presets"})["presets"]) == 4, again["preset"]["id"])
        copy = must("joho_preset_update", {"preset": "검사용", "action": "duplicate", "name": "검사용 둘", "use": False})
        check("복제: 새 id, 쓰는 표는 그대로", copy["preset"]["id"] == "검사용-둘" and copy["in_use"] == "검사용" and copy["preset"]["pens"] == pens, copy["preset"]["id"])
        renamed = must("joho_preset_update", {"preset": "검사용-둘", "name": "검사용 셋"})
        check("이름 바꾸기(id는 그대로)", renamed["preset"]["name"] == "검사용 셋" and renamed["preset"]["id"] == "검사용-둘", renamed["preset"])
        must("joho_preset_update", {"preset": "검사용-둘", "action": "delete"})
        gone = must("joho_preset_update", {"preset": "검사용", "action": "delete"})
        check("쓰던 표를 지우면 기본 표로", gone["in_use"] == "standard" and len(must("joho_standard_read", {"part": "presets"})["presets"]) == 3, gone)
        _, failed = call("joho_preset_update", {"preset": "standard", "action": "delete"})
        check("내장 표는 지울 수 없음", failed)
        _, failed = call("joho_ctb_import", {"path": os.path.join(ctb_folder, "none.ctb")})
        check("없는 파일은 거절", failed)
        open(os.path.join(ctb_folder, "bad.ctb"), "w").write("not a ctb")
        _, failed = call("joho_ctb_import", {"path": os.path.join(ctb_folder, "bad.ctb")})
        check("CTB가 아닌 파일은 거절", failed)
    finally:
        shutil.rmtree(ctb_folder, ignore_errors=True)
    restored = must("joho_preset_update", {"preset": "standard", "action": "reset"})
    check("원래대로", not restored["preset"]["edited"] and restored["preset"]["pens"]["2"]["mm"] == 0.3 and "3" in restored["preset"]["pens"], restored["preset"]["edited"])
    must("joho_standard_update", {"reset": True})

    print("표제란")
    sheet = must("joho_sheet_update", {"project1": "JOHO 시험 주택", "project2": "신축공사", "section": "1층 평면도", "file_number": "F-001"})
    check("공사명", sheet["project"]["project1"] == "JOHO 시험 주택", sheet["project"])
    check("도면번호는 그대로, 파일번호 추가", sheet["sheet"]["number"] == "A-101" and sheet["sheet"]["file_number"] == "F-001", sheet["sheet"])

    # 회사 연락처: 줄 수를 바꿔도 되고, 고친 값은 파일에 남는다(이 컴퓨터도 기억한다. 검사가 끝나면 기본값으로 되돌린다).
    sheet = must("joho_sheet_update", {"contact": ["JOHO-CHECK-ADDRESS 1", "JOHO-CHECK-TEL"]})
    check("연락처 두 줄", sheet["contact"] == ["JOHO-CHECK-ADDRESS 1", "JOHO-CHECK-TEL"], sheet)
    _, failed = call("joho_sheet_update", {"contact": ["1", "2", "3", "4", "5", "6"]})
    check("연락처는 5줄까지", failed)

    print("내보내기")
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        formats = ["pdf", "png", "jpg", "svg", "dxf", "dwg"]
        files = must("joho_export", {"folder": folder, "formats": formats, "dpi": 100})["files"]
        check("도면마다, 형식마다 파일 하나", len(files) == len(SECTIONS) * len(formats), len(files))
        check("파일이 실제로 있고 비어 있지 않음", all(os.path.getsize(f["path"]) == f["bytes"] > 1000 for f in files))
        check("파일 이름은 '도면번호 도면명'", any(os.path.basename(f["path"]) == "A-101 1층 평면도.pdf" for f in files), [os.path.basename(f["path"]) for f in files][:6])
        cad = [f for f in files if f["format"] in ("dxf", "dwg")]
        check("CAD 파일을 다시 읽어 견준 결과", all(f.get("check", {}).get("ok") for f in cad), [f for f in cad if not f.get("check", {}).get("ok")])
        pdfs = must("joho_export", {"folder": folder, "formats": ["pdf"], "combined_pdf": "시험 도면집"})["files"]
        book = [f for f in pdfs if os.path.basename(f["path"]) == "시험 도면집.pdf"]
        check("PDF 합본", len(book) == 1 and len(pdfs) == len(SECTIONS) + 1 and book[0]["bytes"] > max(f["bytes"] for f in pdfs if f is not book[0]), [os.path.basename(f["path"]) for f in pdfs])
        _, failed = call("joho_export", {"folder": folder, "formats": ["pdf"], "combined_pdf": "A-101 1층 평면도"})
        check("합본 이름이 도면 파일과 같으면 거절", failed)
        _, failed = call("joho_export", {"folder": folder, "formats": ["bmp"]})
        check("없는 형식은 거절", failed)
        dxf = open(next(f["path"] for f in files if f["format"] == "dxf"), encoding="utf-8", errors="replace").read()
        check("DXF에 고친 연락처와 회사 이름", "JOHO-CHECK-TEL" in dxf and "JOHO-CHECK-ADDRESS 1" in dxf and "ARCHITECTURE" in dxf)
        check("DXF에 예전 기본 연락처는 없음", "02)6257-9101" not in dxf)
        sheet = must("joho_sheet_update", {"contact": []})
        check("빈 목록은 기본 연락처 세 줄로", len(sheet["contact"]) == 3 and sheet["contact"][-1] == "02)6257-9101", sheet)
        files = must("joho_export", {"folder": folder, "formats": ["dxf"], "sections": ["1층 평면도"]})["files"]
        dxf = open(files[0]["path"], encoding="utf-8", errors="replace").read()
        check("기본 연락처가 DXF에", "02)6257-9101" in dxf and "JOHO-CHECK-TEL" not in dxf)

        # REVISION 칸: 줄은 맨 위 칸부터 아래로 채운다(아래의 번호는 맨 위 칸이 0). DATE 칸의 대각선은 빈 칸 표시라 날짜가 없는 줄에만 남는다.
        def date_marks(text):
            rows = text.split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
            found, entity = [], None
            for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
                if code == "0":
                    if entity and entity["0"] == "LINE" and all(k in entity for k in ("10", "20", "11", "21")):
                        x0, y0, x1, y1 = (entity[k] / 100 for k in ("10", "20", "11", "21"))
                        if 392.3 < min(x0, x1) and max(x0, x1) < 400.7 and abs(x1 - x0) > 0.5 and abs(y1 - y0) > 0.5 and 87 <= min(y0, y1) and max(y0, y1) <= 112.01:
                            found.append(4 - int((min(y0, y1) + max(y0, y1)) / 2 - 87) // 5)
                    entity = {"0": value}
                elif entity is not None and code in ("10", "20", "11", "21"):
                    entity.setdefault(code, float(value))
            return sorted(found)
        check("개정이 없으면 DATE 칸 다섯에 빈 칸 표시", date_marks(dxf) == [0, 1, 2, 3, 4] and "revisions" not in sheet.get("sheet", {}), date_marks(dxf))
        revised = must("joho_sheet_update", {"section": "1층 평면도", "revisions": [
            {"no": "1", "note": "JOHO-REV-A", "date": "26.12.27", "app": "HJ"}, {"no": "2", "note": "JOHO-REV-B"}, {}]})
        check("개정 두 줄(빈 줄은 버린다)", revised["sheet"].get("revisions") == [
            {"no": "1", "note": "JOHO-REV-A", "date": "26.12.27", "app": "HJ"}, {"no": "2", "note": "JOHO-REV-B", "date": "", "app": ""}], revised["sheet"].get("revisions"))
        files = must("joho_export", {"folder": folder, "formats": ["dxf", "dwg"], "sections": ["1층 평면도"]})["files"]
        dxf = open(files[0]["path"], encoding="utf-8", errors="replace").read()
        check("날짜를 적은 줄만 빈 칸 표시가 빠지고 글자가 DXF에", date_marks(dxf) == [1, 2, 3, 4] and all(t in dxf for t in ("JOHO-REV-A", "JOHO-REV-B", "26.12.27")), date_marks(dxf))
        check("개정이 있는 도면도 되읽은 수가 같다", all(f.get("check", {}).get("ok") for f in files), [f.get("check") for f in files])
        _, failed = call("joho_sheet_update", {"section": "1층 평면도", "revisions": [{"number": "1"}]})
        check("개정 줄에 없는 칸은 거절", failed)
        _, failed = call("joho_sheet_update", {"revisions": []})
        check("개정은 도면 하나의 것(section 없이 거절)", failed)
        must("joho_sheet_update", {"section": "1층 평면도", "revisions": [{"no": str(i), "date": "JREV-D%d" % i} for i in range(1, 8)]})
        files = must("joho_export", {"folder": folder, "formats": ["dxf"], "sections": ["1층 평면도"]})["files"]
        dxf = open(files[0]["path"], encoding="utf-8", errors="replace").read()
        check("칸보다 많으면 뒤의 다섯 줄만", date_marks(dxf) == [] and all("JREV-D%d" % i in dxf for i in range(3, 8)) and "JREV-D2" not in dxf and "JREV-D1" not in dxf, date_marks(dxf))
        cleared = must("joho_sheet_update", {"section": "1층 평면도", "revisions": []})
        check("빈 목록은 개정을 지운다", "revisions" not in cleared["sheet"], cleared["sheet"].get("revisions"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    reply = rpc("tools/call", {"name": "joho_drawing_image", "arguments": {"section": "1층 평면도", "dpi": 60}})
    kinds = [c.get("type") for c in reply.get("result", {}).get("content", [])]
    check("도면 그림(MCP 이미지)", "image" in kinds, kinds)

    print("안내문")
    tools = {t["name"]: t for t in rpc("tools/list")["result"]["tools"]}
    sets = must("joho_guide")["tools"]
    topics = [t["topic"] for t in sets[0]["topics"]]
    check("주제 목록은 도구별로 묶이고 첫 도구는 도면", sets[0]["tool"] == "drawing" and topics == ["workflow", "layers", "sections", "annotation", "freehand", "export"], sets)
    check("다른 도구는 MCP 도구가 등록된 것만", all(any(n.startswith("joho_%s_" % s["tool"]) for n in tools) for s in sets[1:]), [s["tool"] for s in sets])
    instructions = rpc("initialize")["result"]["instructions"]
    named = set(re.findall(r"joho_[a-z_]+[a-z]", instructions))
    check("서버 안내문은 도구 모음이라고 말하고, 있는 도구만 부른다", instructions.startswith("JOHO is a collection of separate tools")
          and "DRAWING tool" in instructions and named <= set(tools), named - set(tools))
    check("도면 도구는 인터넷을 쓰지 않는다(openWorldHint)", all(t["annotations"]["openWorldHint"] is False for n, t in tools.items()
          if not any(n.startswith("joho_%s_" % s["tool"]) for s in sets[1:])))
    check("키를 다루는 MCP 도구나 인자는 없다", not [n for n, t in tools.items() if "key" in n or any("key" in p for p in t["inputSchema"]["properties"])])
    text = must("joho_guide", {"topic": "annotation"})
    check("주제 읽기", isinstance(text, str) and text.startswith("# 주기"), str(text)[:40])
    _, failed = call("joho_guide", {"topic": "없는 주제"})
    check("없는 주제는 거절", failed)

    print("주기")
    plan = "1층 평면도"
    before = next(x for x in must("joho_section_list")["sections"] if x["name"] == plan)
    check("도면 좌표 변환 행렬", len(before.get("model_to_sheet", [])) == 16, before.get("model_to_sheet"))
    placed = must("joho_annotate", {"section": plan, "set": "검사", "items": [
        {"type": "grid", "name": "X1", "at": [0, 0, 0], "line": "vertical", "bubble": "top"},
        {"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0], [12000, 0, 0]], "side": "bottom", "tier": 1, "overall": True},
        {"type": "text", "at": [3000, 3000, 0], "text": "거실", "style": "room"},
        {"type": "leader", "points": [[1000, 1000, 0], [2500, 2500, 0]], "text": "THK200", "end": "dot"},
        {"type": "arrow", "points": [[4000, 4000, 0], [4000, 6000, 0]], "text": "UP"},
        {"type": "break", "from": [3500, 5000, 0], "to": [4500, 5000, 0]},
        {"type": "north"},
        {"type": "polyline", "points": [[0, 0, 0], [1000, 0, 0], [1000, 1000, 0]], "layer": "J-HIDDEN-ABOV"},
        {"type": "arc", "center": [2000, 0, 0], "from": [2900, 0, 0], "to": [2000, 900, 0], "layer": "J-DOOR"},
    ]})
    check("요소마다 놓임", placed["placed"] == {"grid": 1, "dimension": 1, "text": 1, "leader": 1, "arrow": 1, "break": 1, "north": 1, "polyline": 1, "arc": 1}, placed["placed"])
    count = placed["objects"]
    check("묶음의 개체 수", placed["sets"] == {"검사": count} and count > 12, placed["sets"])
    back = must("joho_annotate_read", {"section": plan, "set": "검사"})["sets"][0]
    check("보낸 항목을 그대로 다시 읽는다", [i["type"] for i in back["items"]] == ["grid", "dimension", "text", "leader", "arrow", "break", "north", "polyline", "arc"]
          and back["items"][2] == {"type": "text", "at": [3000, 3000, 0], "text": "거실", "style": "room"} and back["objects"] == count, back)
    more = must("joho_annotate", {"section": plan, "set": "검사", "replace": False, "items": [{"type": "text", "at": [5000, 3000, 0], "text": "방"}]})
    back = must("joho_annotate_read", {"section": plan, "set": "검사"})["sets"][0]
    check("더한 항목은 뒤에 붙는다", len(back["items"]) == 10 and back["items"][-1]["text"] == "방", [i["type"] for i in back["items"]])
    resent = must("joho_annotate", {"section": plan, "set": "검사", "items": back["items"][:9]})
    check("읽은 것을 다시 보내면 같은 결과", resent["objects"] == count and resent["removed_objects"] == count + more["objects"], resent)
    _, failed = call("joho_annotate_read", {"section": plan, "set": "없는 묶음"})
    check("없는 묶음은 거절", failed)

    # 항목 하나만 고친다: 번호는 읽은 목록에서의 자리. 결과는 고친 목록을 통째로 보낸 것과 같다.
    edited = must("joho_annotate_edit", {"section": plan, "set": "검사",
                                         "update": [{"index": 2, "item": {"type": "text", "at": [3200, 3000, 0], "text": "주방", "style": "room"}}],
                                         "remove": [4, 5], "add": [{"type": "text", "at": [5000, 3000, 0], "text": "방"}]})
    back = must("joho_annotate_read", {"section": plan, "set": "검사"})["sets"][0]
    check("하나씩 고친다(바꾸기·지우기·더하기)", [i["type"] for i in back["items"]] == ["grid", "dimension", "text", "leader", "north", "polyline", "arc", "text"]
          and back["items"][2]["text"] == "주방" and back["items"][-1]["text"] == "방" and edited["items"] == 8
          and edited["edited"] == {"updated": 1, "removed": 2, "added": 1} and back["objects"] == edited["objects"], (edited, [i["type"] for i in back["items"]]))
    for bad, why in (({"remove": [8]}, "없는 번호"), ({"update": [{"index": 1, "item": {"type": "text", "at": [0, 0, 0], "text": "x"}}], "remove": [1]}, "고치면서 지우기"),
                     ({"update": [{"index": 0}]}, "새 항목 없이 고치기"), ({}, "아무것도 없이"), ({"update": [{"index": 0, "item": {"type": "없는 요소"}}]}, "없는 요소로 바꾸기")):
        _, failed = call("joho_annotate_edit", dict({"section": plan, "set": "검사"}, **bad))
        check("하나씩 고치기 거절: " + why, failed)
    same = must("joho_annotate_read", {"section": plan, "set": "검사"})["sets"][0]
    check("거절된 뒤에도 묶음은 그대로", same["items"] == back["items"] and same["objects"] == back["objects"], same)
    _, failed = call("joho_annotate_edit", {"section": plan, "set": "축선·레벨", "remove": [0]})
    check("축선·레벨 묶음은 하나씩 고치지 않는다", failed)
    _, failed = call("joho_annotate_edit", {"section": plan, "set": "없는 묶음", "remove": [0]})
    check("없는 묶음은 고치지 않는다", failed)
    must("joho_annotate", {"section": plan, "set": "지울 묶음", "items": [{"type": "text", "at": [1000, 1000, 0], "text": "a"}, {"type": "text", "at": [1000, 2000, 0], "text": "b"}]})
    gone = must("joho_annotate_edit", {"section": plan, "set": "지울 묶음", "remove": [0, 1]})
    check("모두 지우면 묶음이 없어진다", gone["items"] == 0 and "지울 묶음" not in gone["sets"], gone)

    # 북쪽은 프로젝트의 설정이다(정하지 않으면 모델 +Y). 바꾸면 놓아 둔 방위 기호가 따라 돈다.
    def north_box():
        # 방위 기호만 든 묶음의 범위(도면 좌표). 막대와 N이 북쪽으로 뻗으므로 북쪽 방향으로 길다.
        folder = tempfile.mkdtemp(prefix="joho_check_")
        try:
            path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
            with open(path, encoding="utf-8", errors="replace") as dxf:
                rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
        finally:
            shutil.rmtree(folder, ignore_errors=True)
        circles, labels, entity = [], [], None
        for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
            if code == "0":
                if entity and "10" in entity:
                    at = (float(entity["10"]), float(entity["20"]))
                    if entity["0"] == "CIRCLE" and abs(float(entity.get("40", 0)) - 270) < 1: circles.append(at)
                    if entity.get("1") == "N": labels.append(at)
                entity = {"0": value}
            elif entity is not None and code in ("1", "10", "20", "40"):
                entity.setdefault(code, value)
        # '검사' 묶음에도 방위가 하나 있다. 모델의 [6000, 3000, 0]에 놓은 것을 고른다.
        now = next(x for x in must("joho_section_list")["sections"] if x["name"] == plan)
        m, o = now["model_to_sheet"], now["sheet_origin"]
        target = (m[0] * 6000 + m[1] * 3000 + m[3] - o[0], m[4] * 6000 + m[5] * 3000 + m[7] - o[1])
        circle = min(circles, key=lambda c: gap(c, target)) if circles else None
        label = min(labels, key=lambda n: gap(n, circle)) if circle and labels else None
        return circle, label

    check("북쪽을 정하지 않았으면 0(모델 +Y)", must("joho_refs_read")["north"] == 0)
    must("joho_annotate", {"section": plan, "set": "방위", "items": [{"type": "north", "at": [6000, 3000, 0]}]})
    c0, n0 = north_box()
    check("방위 기호를 CAD 파일에서 찾음", c0 is not None and n0 is not None, (c0, n0))
    if c0 and n0:
        check("북쪽이 +Y이면 N은 원의 위쪽", n0[1] - c0[1] > 100 and abs(n0[0] - c0[0]) < 150, (c0, n0))
    turned = must("joho_refs_set", {"north": 90})
    check("북쪽을 90°로(모델 +X)", turned["north"] == 90 and must("joho_refs_read")["north"] == 90 and turned["drawings_updated"] >= 1, turned)
    c1, n1 = north_box()
    if c0 and n0 and c1 and n1:
        check("북쪽을 바꾸면 놓아 둔 방위 기호가 돈다(N이 원의 오른쪽), 자리는 그대로", gap(c1, c0) < 0.5 and n1[0] - c1[0] > 100, (c0, n0, c1, n1))
    wrapped = must("joho_refs_set", {"north": -90})
    check("각도는 0 이상 360 미만으로 적는다", wrapped["north"] == 270, wrapped["north"])
    _, failed = call("joho_annotate", {"section": "남측 입면도", "items": [{"type": "north"}]})
    check("입면에는 방위를 놓지 않는다(북쪽을 바꿔도)", failed)
    must("joho_refs_set", {"north": 0})
    c2, n2 = north_box()
    if c0 and n0 and c2 and n2:
        check("북쪽을 되돌리면 방위 기호도 돌아온다", gap(n2, n0) < 0.5, (n0, n2))
    must("joho_annotate_edit", {"section": plan, "set": "방위", "remove": [0]})
    must("joho_annotate", {"section": plan, "set": "검사", "items": back["items"][:7] + [{"type": "arrow", "points": [[4000, 4000, 0], [4000, 6000, 0]], "text": "UP"}, {"type": "break", "from": [3500, 5000, 0], "to": [4500, 5000, 0]}]})
    must("joho_drawing_update", {"section": plan})
    after = next(x for x in must("joho_section_list")["sections"] if x["name"] == plan)
    check("도면을 다시 만들어도 남는다", after.get("annotation_sets") == {"검사": count}, after.get("annotation_sets"))
    again = must("joho_annotate", {"section": plan, "set": "검사", "items": [{"type": "text", "at": [3000, 3000, 0], "text": "거실"}]})
    check("같은 묶음은 통째로 바뀐다", again["removed_objects"] == count and again["sets"] == {"검사": 1}, again)
    _, failed = call("joho_annotate", {"section": plan, "set": "검사", "items": [{"type": "text", "at": [0, 0, 0], "text": "a"}, {"type": "dimension", "points": [[0, 0, 0]], "side": "top"}]})
    kept = next(x for x in must("joho_section_list")["sections"] if x["name"] == plan).get("annotation_sets")
    check("하나라도 틀리면 아무것도 바뀌지 않는다", failed and kept == {"검사": 1}, kept)
    _, failed = call("joho_annotate", {"section": plan, "items": [{"type": "polyline", "points": [[0, 0, 0], [1, 1, 0]], "layer": "없는 레이어"}]})
    check("표준에 없는 레이어는 거절", failed)
    square = [[2000, 2000, 0], [3000, 2000, 0], [3000, 3000, 0], [2000, 3000, 0], [2000, 2000, 0]]
    shut = must("joho_annotate", {"section": plan, "set": "닫힘", "items": [
        {"type": "polyline", "points": square, "layer": "J-ANNO-ETC", "closed": True},
        {"type": "polyline", "points": square, "layer": "J-ANNO-ETC", "fill": True}]})
    check("끝에 첫 점을 한 번 더 준 닫힌 폴리선과 채움도 놓인다", shut["placed"] == {"polyline": 2}, shut)
    must("joho_annotate", {"section": plan, "set": "닫힘", "items": []})
    crossing = must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "grid", "name": "X2", "at": [6000, 0, 0], "line": "vertical", "bubble": "top"},
        {"type": "dimension", "points": [[0, 0, 0], [12000, 0, 0]], "side": "top", "tier": 1},
        {"type": "dimension", "points": [[0, 0, 0], [100, 0, 0], [12000, 0, 0]], "side": "top", "tier": 2}]})
    warned = " ".join(crossing.get("warnings", []))
    aside = numbers_in(plan)
    check("축선이 지나는 숫자는 저절로 비킨다(경고 없음, 가운데면 오른쪽으로)", not warned and 2.5 < aside.get(12000, 0) < 6, (warned, aside))
    # 11,900의 가운데는 축선에서 50 오른쪽이다: 그만큼 덜 옮긴다.
    check("축선에서 벌어지는 데 필요한 만큼만 옮긴다", 1 < aside.get(11900, 0) < aside.get(12000, 0) and near_zero(aside.get(100)), aside)
    fixed = must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "grid", "name": "X2", "at": [6000, 0, 0], "line": "vertical", "bubble": "top"},
        {"type": "dimension", "points": [[0, 0, 0], [12000, 0, 0]], "side": "top", "tier": 1, "shift": [0]}]})
    check("shift로 고정한 숫자는 비키지 않고, 축선이 지난다고 알린다", any("12,000" in w and "축선" in w for w in fixed.get("warnings", []))
          and near_zero(numbers_in(plan).get(12000)), fixed.get("warnings"))
    must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [12000, 0, 0]], "side": "top", "tier": 1}]})
    centred = numbers_in(plan).get(12000)
    late = must("joho_annotate", {"section": plan, "set": "겹침 축선", "items": [
        {"type": "grid", "name": "X2", "at": [6010, 0, 0], "line": "vertical", "bubble": "top"}]})
    check("축선을 나중에 놓아도 있던 숫자가 비킨다(축선의 왼쪽이 가까우면 왼쪽으로)", near_zero(centred) and not late.get("warnings")
          and -6 < numbers_in(plan).get(12000, 0) < -2.5, (centred, numbers_in(plan), late.get("warnings")))
    must("joho_annotate", {"section": plan, "set": "겹침 축선", "items": []})
    shifted = must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "grid", "name": "X2", "at": [6000, 0, 0], "line": "vertical", "bubble": "top"},
        {"type": "dimension", "points": [[0, 0, 0], [12000, 0, 0]], "side": "top", "tier": 1, "shift": [12]},
        {"type": "dimension", "points": [[0, 0, 0], [100, 0, 0], [12000, 0, 0]], "side": "top", "tier": 2, "shift": [-6, 12]}]})
    check("shift로 옮기면 경고가 없다", not shifted.get("warnings"), shifted.get("warnings"))
    _, failed = call("joho_annotate", {"section": plan, "set": "겹침", "items": [{"type": "dimension", "points": [[0, 0, 0], [12000, 0, 0]], "side": "top", "shift": [1, 2]}]})
    check("shift가 치수보다 많으면 거절", failed)
    # 숫자는 제 구간의 가운데에 놓인다(구간보다 넓어도). shift에 값을 준 구간은 가운데에서 그만큼 옮긴 자리에 고정된다.
    # 이웃한 숫자와 닿으면 닿지 않을 만큼만 서로 밀어 낸다(아래 '좁은 구간이 이어질 때').
    # CAD 파일에도 같은 자리에 적힌다(Rhino의 DWG 쓰기는 자리를 정한 숫자를 글자의 왼쪽 끝으로 적으므로 내보낼 때 맞춰 준다).
    must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [100, 0, 0], [5000, 0, 0]], "side": "top", "tier": 1, "shift": [0, 3]},
        {"type": "dimension", "points": [[0, 0, 0], [100, 0, 0]], "side": "top", "tier": 2},
        {"type": "dimension", "points": [[0, 0, 0], [0, 5000, 0]], "side": "left", "tier": 1, "shift": [3]}]})
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    scale = next(x["scale"] for x in must("joho_section_list", {})["sections"] if x["name"] == plan)
    placed, entity = {}, None
    for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("0") == "DIMENSION" and entity.get("8") == "J-ST-AXIS-DIM":
                # 11·21 = 숫자의 자리, 13·23과 14·24 = 잰 두 점, 20 = 치수선의 높이, 70의 128 = 자리를 정한 숫자.
                v = {k: float(entity[k]) for k in ("11", "21", "13", "23", "14", "24", "20")}
                across = abs(v["13"] - v["14"]) > abs(v["23"] - v["24"])
                length = abs(v["13"] - v["14"]) if across else abs(v["23"] - v["24"])
                off = ((v["11"] - (v["13"] + v["14"]) / 2) if across else (v["21"] - (v["23"] + v["24"]) / 2)) / scale
                tier = round(288 - v["20"] / scale) if across else 0
                placed[(round(length), "가로" if across else "세로", tier)] = (bool(int(entity["70"]) & 128), round(off, 2))
            entity = {"0": value}
        elif entity is not None and code in ("8", "11", "21", "13", "23", "14", "24", "20", "70"):
            entity.setdefault(code, value)
    near = lambda key, want: key in placed and placed[key][0] and abs(placed[key][1] - want) < 0.15
    check("좁은 구간의 숫자도 제 구간의 가운데에 놓인다(shift를 주지 않아도)", near((100, "가로", 32), 0) and near((100, "가로", 28), 0), placed)
    check("shift를 준 숫자는 CAD 파일에서도 그 자리다(가로 +3mm, 세로 +3mm)", near((4900, "가로", 32), 3) and near((5000, "세로", 0), 3), placed)
    # 좁은 구간이 이어질 때: 숫자끼리 닿지 않을 만큼만 치수선을 따라 벌어지고(한쪽으로 쏠리지 않는다), 경고가 없다.
    spread = must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [100, 0, 0], [210, 0, 0], [330, 0, 0], [6000, 0, 0]], "side": "top", "tier": 1}]})
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    at, entity = {}, None
    for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("0") == "DIMENSION" and entity.get("8") == "J-ST-AXIS-DIM":
                v = {k: float(entity[k]) for k in ("11", "13", "14")}
                at[round(abs(v["13"] - v["14"]))] = (v["11"] / scale, (v["11"] - (v["13"] + v["14"]) / 2) / scale)
            entity = {"0": value}
        elif entity is not None and code in ("8", "11", "13", "14"):
            entity.setdefault(code, value)
    three = [at.get(100), at.get(110), at.get(120)]
    check("좁은 구간이 이어지면 숫자가 닿지 않게 벌어진다",
          all(three) and three[1][0] - three[0][0] > 3.0 and three[2][0] - three[1][0] > 3.0 and abs(three[1][1]) < 0.3 and abs(three[0][1] + three[2][1]) < 0.3
          and at.get(5670) is not None and abs(at[5670][1]) < 0.15 and not spread.get("warnings"), (at, spread.get("warnings")))
    clash = must("joho_annotate", {"section": plan, "set": "겹침", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [3000, 0, 0], [6000, 0, 0]], "side": "top", "tier": 1, "shift": [30, 0]}]})
    check("shift로 옮긴 숫자가 옆 숫자와 겹치면 알린다", any("숫자끼리 겹칩니다" in w for w in clash.get("warnings", [])), clash.get("warnings"))
    must("joho_annotate", {"section": plan, "set": "겹침", "items": []})

    # 표: 모양은 표준이 정한다(줄마다 가로선, 칸 사이의 세로선, 글자 2.0, 줄 6, 머리줄 8). 내용과 자리는 부르는 쪽이 정한다.
    table = must("joho_annotate", {"section": plan, "set": "표", "items": [
        {"type": "table", "at": [250, 200], "title": "건축개요", "header": True,
         "rows": [["구분", "내용"], ["대지면적", "280.00㎡"], ["건축면적", "119.56㎡"], ["규모"]]}]})
    check("표를 놓는다(가로선 5, 세로선 1, 글자 7, 제목과 막대)", table["placed"] == {"table": 1} and table["objects"] == 15 and not table.get("warnings"), table)
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    ruled, entity = [], None
    for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("8") == "J-ANNO-GRA1" and entity.get("0") in ("LINE", "LWPOLYLINE"):
                ruled.append(entity)
            entity = {"0": value, "xy": []}
        elif entity is not None:
            if code == "8": entity.setdefault("8", value)
            if code in ("10", "20", "11", "21"): entity["xy"].append((code, float(value)))
    ys = sorted({round(v / scale, 2) for e in ruled for c, v in e["xy"] if c in ("20", "21")})
    xs = sorted({round(v / scale, 2) for e in ruled for c, v in e["xy"] if c in ("10", "11")})
    check("표의 선은 J-ANNO-GRA1에 있고 줄 높이가 표준대로다(머리줄 8, 줄 6)",
          len(ruled) == 6 and len(ys) == 5 and [round(ys[i + 1] - ys[i], 2) for i in range(4)] == [6.0, 6.0, 6.0, 8.0]
          and abs(ys[-1] - 200) < 0.01 and abs(xs[0] - 250) < 0.01, (len(ruled), ys, xs))
    wide = must("joho_annotate", {"section": plan, "set": "표", "items": [
        {"type": "table", "at": [250, 200], "widths": [30, None], "align": ["left", "right"], "rows": [["대지면적", "280.00㎡"], ["건축면적", "119.56㎡"]]}]})
    tight = must("joho_annotate", {"section": plan, "set": "표", "items": [
        {"type": "table", "at": [250, 200], "widths": [5], "rows": [["대지면적", "280.00㎡"]]}]})
    check("칸의 폭을 줄 수 있고, 글자보다 좁으면 알린다", not wide.get("warnings") and any("칸보다 긴 글자" in w for w in tight.get("warnings", [])), (wide.get("warnings"), tight.get("warnings")))
    for bad in ({"type": "table", "at": [250, 200]}, {"type": "table", "at": [250, 200], "rows": []}, {"type": "table", "at": [250, 200], "rows": ["가", "나"]},
                {"type": "table", "at": [250, 200], "rows": [["가"]], "align": ["middle"]}, {"type": "table", "at": [250, 200], "rows": [["가"]], "widths": [10, 20]}):
        _, failed = call("joho_annotate", {"section": plan, "set": "표", "items": [bad]})
        check("틀린 표는 거절: " + json.dumps({k: v for k, v in bad.items() if k not in ("type", "at")}, ensure_ascii=False), failed)
    back = must("joho_annotate_read", {"section": plan, "set": "표"})["sets"][0]
    check("표는 보낸 대로 다시 읽힌다", [i.get("type") for i in back["items"]] == ["table"] and back["items"][0].get("widths") == [5], back)
    must("joho_annotate", {"section": plan, "set": "표", "items": []})
    classes = {c["id"]: c for c in must("joho_standard_read", {"part": "classes"})["classes"]}
    check("표준에 점경 분류가 있다(배경, J-FURN-ETC)", classes.get("entourage", {}).get("backdrop") is True and classes["entourage"].get("seen") == "J-FURN-ETC", classes.get("entourage"))

    elevation = must("joho_annotate", {"section": "남측 입면도", "set": "레벨", "items": [
        {"type": "level", "at": [0, 0, 0], "name": "GL"}, {"type": "level", "at": [0, 0, 150], "name": "1층 F.L"}, {"type": "level", "at": [0, 0, 3300], "name": "2층 F.L"}]})
    check("레벨 표시", elevation["placed"] == {"level": 3}, elevation)
    spot = must("joho_annotate", {"section": "남측 입면도", "set": "레벨", "replace": False, "items": [{"type": "level_mark", "at": [6000, 0, 6600], "side": "left"}]})
    check("특정한 선의 높이를 덧붙여 적음", spot["placed"] == {"level_mark": 1}, spot)
    _, failed = call("joho_annotate", {"section": "남측 입면도", "items": [{"type": "north"}]})
    check("입면에는 방위를 놓지 않는다", failed)
    mark = must("joho_annotate", {"section": plan, "set": "단면 표시", "items": [{"type": "section_mark", "name": "A", "section": "A-A 단면도"}]})
    check("단면 표시는 다른 단면에서", mark["placed"] == {"section_mark": 1}, mark)
    # 양 끝의 자리는 두 점으로 준다(자르는 선 위로 옮겨 쓴다). connect는 그 사이를 일점쇄선으로 잇는다:
    # 140mm면 무늬 넷(긴 선 다섯 + 점 넷 = 선 9개)이 더해진다.
    ends = {"type": "section_mark", "name": "A", "section": "A-A 단면도", "from": [-1000, 0, 0], "to": [13000, 9000, 0]}
    plain = must("joho_annotate", {"section": plan, "set": "단면 표시", "items": [ends]})
    joined = must("joho_annotate", {"section": plan, "set": "단면 표시", "items": [dict(ends, connect=True)]})
    check("단면 표시의 가운데 선(connect)", joined["objects"] - plain["objects"] == 9 and not joined.get("warnings"), (plain["objects"], joined["objects"], joined.get("warnings")))
    _, failed = call("joho_annotate", {"section": plan, "set": "단면 표시", "items": [{"type": "section_mark", "name": "A", "section": "A-A 단면도", "from": [-1000, 0, 0]}]})
    check("단면 표시의 양 끝은 둘 다 준다", failed)
    must("joho_annotate", {"section": plan, "set": "단면 표시", "items": [{"type": "section_mark", "name": "A", "section": "A-A 단면도"}]})
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        must("joho_annotate", {"section": plan, "set": "치수", "items": [{"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0]], "side": "bottom"}]})
        files = must("joho_export", {"folder": folder, "formats": ["dxf"], "sections": [plan]})["files"]
        dxf = open(files[0]["path"], encoding="utf-8", errors="replace").read()
        check("DXF에 치수와 JOHO 치수 스타일", "DIMENSION" in dxf and "JOHO 1_100" in dxf and "6,000" in dxf and files[0]["check"]["ok"], files[0]["check"])
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    # 내보낼 때의 경고는 지금 놓인 주기를 다시 본 것이다: 겹친 글자를 옮기면 경고도 없어진다(도면을 다시 만들지 않아도).
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        def overlap_warned():
            files = must("joho_export", {"folder": folder, "formats": ["pdf"], "sections": [plan]})["files"]
            return any("겹칩니다" in w for w in files[0].get("warnings", []))
        must("joho_annotate", {"section": plan, "set": "겹침 가", "items": [{"type": "text", "at": [3000, 4000, 0], "text": "겹침 검사 가"}]})
        over = must("joho_annotate", {"section": plan, "set": "겹침 나", "items": [{"type": "text", "at": [3000, 4000, 0], "text": "겹침 검사 나"}]})
        check("겹친 글자는 놓을 때 알린다", any("겹칩니다" in w for w in over.get("warnings", [])), over.get("warnings"))
        check("겹친 글자는 내보낼 때도 알린다", overlap_warned())
        moved = must("joho_annotate", {"section": plan, "set": "겹침 나", "items": [{"type": "text", "at": [3000, 2500, 0], "text": "겹침 검사 나"}]})
        check("옮긴 뒤에는 내보낼 때 알리지 않는다", not any("겹칩니다" in w for w in moved.get("warnings", [])) and not overlap_warned(), moved.get("warnings"))
        must("joho_annotate", {"section": plan, "set": "겹침 가", "items": []})
        must("joho_annotate", {"section": plan, "set": "겹침 나", "items": []})
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    gone = must("joho_annotate", {"section": plan, "set": "검사", "items": []})
    check("빈 목록은 묶음을 지운다", "검사" not in gone["sets"], gone["sets"])
    renamed = must("joho_sheet_update", {"section": plan, "title": "1층 평면도 (검사)"})
    check("도면명을 바꾼 뒤에도 결과를 돌려준다", renamed["sheet"]["name"] == "1층 평면도 (검사)", renamed.get("sheet"))
    must("joho_sheet_update", {"section": "1층 평면도 (검사)", "title": plan})

    ext = must("joho_annotate", {"section": plan, "set": "보조선", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0]], "through": [0, 3000, 0]},
        {"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0]], "through": [0, 3600, 0], "extension": "long"}]})
    check("치수 보조선: 기본(짧게)과 long을 함께 놓을 수 있다", ext["placed"].get("dimension") == 2, ext)
    bad, failed = call("joho_annotate", {"section": plan, "set": "보조선", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0]], "through": [0, 3000, 0], "extension": "middle"}]})
    check("보조선 방식이 short / long이 아니면 거절", failed and "extension" in str(bad), bad)
    must("joho_annotate", {"section": plan, "set": "보조선", "items": []})

    over = must("joho_annotate", {"section": plan, "set": "글자 겹침", "items": [
        {"type": "polyline", "points": [[2000, 3000, 0], [5000, 3000, 0]], "layer": "J-ANNO-ETC"},
        {"type": "text", "at": [3500, 3000, 0], "text": "선 위의 글자", "style": "label"},
        {"type": "text", "at": [9000, 3000, 0], "text": "빈 곳의 글자", "style": "label"},
        {"type": "arrow", "points": [[8000, 6000, 0], [9500, 6000, 0]], "text": "UP", "text_at": [8750, 6500, 0]}]})
    warned = " ".join(over.get("warnings", []))
    check("글자가 다른 주기의 선과 겹치면 알린다(겹치지 않은 글자는 빼고)", "선 위의 글자" in warned and "빈 곳의 글자" not in warned and "UP" not in warned, over.get("warnings"))
    moved = must("joho_annotate", {"section": plan, "set": "글자 겹침", "items": [
        {"type": "polyline", "points": [[2000, 3000, 0], [5000, 3000, 0]], "layer": "J-ANNO-ETC"},
        {"type": "text", "at": [3500, 3400, 0], "text": "선 위의 글자", "style": "label"}]})
    check("글자를 옮기면 경고가 없다", not moved.get("warnings"), moved.get("warnings"))
    must("joho_annotate", {"section": plan, "set": "글자 겹침", "items": []})

    print("축선과 레벨")
    REFS = "축선·레벨"
    refs = must("joho_refs_set", {
        "grids": [{"name": "X1", "from": [0, -1000], "to": [0, 9000]}, {"name": "X2", "from": [6000, -1000], "to": [6000, 9000]},
                  {"name": "X3", "from": [12000, -1000], "to": [12000, 9000]},
                  {"name": "Y1", "from": [-1000, 0], "to": [13000, 0]}, {"name": "Y2", "from": [-1000, 8000], "to": [13000, 8000]}],
        "levels": [{"name": "GL", "z": 0}, {"name": "지상 1층 F.L", "z": 300}, {"name": "지상 2층 F.L", "z": 3600}, {"name": "지붕 S.L", "z": 6900}]})
    check("축선 5, 레벨 4가 정해지고 도면들에 놓임", len(refs["grids"]) == 5 and len(refs["levels"]) == 4 and refs["drawings_updated"] >= 4, refs)
    check("joho_context가 수를 알려 줌", must("joho_context")["documents"][0]["refs"] == {"grids": 5, "levels": 4})
    # 기울어진 치수: through의 치수는 어느 각도로든 잰다. 잰 값(글자)과 치수선의 각도를 내보낸 DXF에서 읽는다.
    slant = must("joho_annotate", {"section": plan, "set": "기울기", "items": [
        {"type": "dimension", "points": [[1000, 1000, 0], [5000, 3000, 0]], "through": [1000, 4000, 0]},
        {"type": "dimension", "points": [[5000, 3000, 0], [1000, 1000, 0]], "through": [1000, 5000, 0], "direction": [[0, 0, 0], [1000, 1000, 0]]},
        {"type": "dimension", "points": [[1000, 1000, 0], [5000, 3000, 0]], "through": [6000, 1000, 0], "across": [[0, 0, 0], [1000, 1000, 0]]},
        {"type": "dimension", "points": [[1000, 1000, 0], [5000, 3000, 0]], "through": [1000, 6000, 0], "across": "X1"},
        {"type": "dimension", "points": ["X1", "X2"], "through": [3000, 7000, 0], "direction": [[0, 0, 0], [1000, 1000, 0]]}]})
    check("기울어진 치수 다섯이 놓인다", slant["placed"].get("dimension") == 5, slant)
    turned = {}
    for e in entities(plan, ("1", "50")):
        if e["0"] == "DIMENSION" and e.get("1"):
            turned.setdefault(e["1"], set()).add(round(float(e.get("50", 0))) % 180)
    check("방향을 주지 않으면 첫 점에서 끝 점으로 잰다(4,472, 27°)", 27 in turned.get("4,472", ()), turned)
    check("direction 두 점: 그 선을 따라 잰다(4,243, 45°)", 45 in turned.get("4,243", ()), turned)
    check("across 두 점: 그 선에 직각으로 잰다(1,414, 135°)", 135 in turned.get("1,414", ()), turned)
    check("across 축선 이름: 그 축선에 직각으로 잰다(4,000, 0°)", 0 in turned.get("4,000", ()), turned)
    check("이름으로 준 점도 준 방향으로 잰다(X1~X2를 45°로: 8,485)", 45 in turned.get("8,485", ()), turned)
    for wrong, word in (({"direction": "z"}, "direction"), ({"direction": [1, 0]}, "direction"), ({"direction": "x", "across": "X1"}, "하나만"),
                        ({"across": [[0, 0, 0], [0, 0, 0]]}, "같습니다")):
        bad, failed = call("joho_annotate", {"section": plan, "set": "기울기", "items": [
            dict({"type": "dimension", "points": [[1000, 1000, 0], [5000, 3000, 0]], "through": [1000, 4000, 0]}, **wrong)]})
        check("방향을 잘못 주면 거절하고 까닭을 말한다: %s" % json.dumps(wrong, ensure_ascii=False), failed and word in str(bad), bad)
    must("joho_annotate", {"section": plan, "set": "기울기", "items": []})
    # 띠의 단에는 놓는 것이 정해져 있다: 이름만으로 준 치수는 단을 주지 않으면 2단(도면 칸의 위 끝에서 28mm), 전체는 3단(24), 다른 치수는 1단(32).
    must("joho_annotate", {"section": plan, "set": "띠의 단", "items": [
        {"type": "dimension", "points": ["X1", "X2", "X3"], "side": "top", "overall": True},
        {"type": "dimension", "points": [[0, 0, 0], [3000, 0, 0]], "side": "top"}]})
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    scale = next(x["scale"] for x in must("joho_section_list", {})["sections"] if x["name"] == plan)
    tiers, entity = [], None
    for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("0") == "DIMENSION" and entity.get("8") == "J-ST-AXIS-DIM":
                tiers.append(round(288 - float(entity["20"]) / scale, 1))
            entity = {"0": value}
        elif entity is not None and code in ("8", "20"):
            entity.setdefault(code, value)
    check("띠의 단: 축선 사이는 2단(28), 전체는 3단(24), 그 밖은 1단(32)", sorted(tiers) == [24.0, 28.0, 28.0, 32.0], tiers)
    # 왼쪽 띠는 10 깊다(레벨 기호의 자리): 치수선이 도면 칸의 왼쪽 끝(x 16)에서 42, 38, 34.
    must("joho_annotate", {"section": plan, "set": "띠의 단", "items": [
        {"type": "dimension", "points": [[0, 0, 0], [0, 5000, 0]], "side": "left", "tier": tier} for tier in (1, 2, 3)]})
    folder = tempfile.mkdtemp(prefix="joho_check_")
    try:
        path = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": folder})["files"][0]["path"]
        with open(path, encoding="utf-8", errors="replace") as dxf:
            rows = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    tiers, entity = [], None
    for code, value in list(zip((x.strip() for x in rows[1::2]), (x.strip() for x in rows[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("0") == "DIMENSION" and entity.get("8") == "J-ST-AXIS-DIM":
                tiers.append(round(float(entity["10"]) / scale - 16, 1))
            entity = {"0": value}
        elif entity is not None and code in ("8", "10"):
            entity.setdefault(code, value)
    check("왼쪽 띠의 단: 1단 42, 2단 38, 3단 34(위쪽보다 10 깊다)", sorted(tiers) == [34.0, 38.0, 42.0], tiers)
    must("joho_annotate", {"section": plan, "set": "띠의 단", "items": []})
    this = must("joho_context")["documents"][0]["document_id"]
    check("joho_context에 document_id를 주면 그 문서만", [d["document_id"] for d in must("joho_context", {"document_id": this})["documents"]] == [this])

    def ref_items(section):
        sets = must("joho_annotate_read", {"section": section})["sets"]
        found = [x for x in sets if x["set"] == REFS]
        return found[0]["items"] if found else []

    on_plan = ref_items(plan)
    check("평면: 축선 다섯, 레벨 없음", sorted(i["name"] for i in on_plan) == ["X1", "X2", "X3", "Y1", "Y2"] and all(i["type"] == "grid" for i in on_plan), on_plan)
    on_sect = ref_items("A-A 단면도")
    check("단면: 가로지르는 축선 셋과 레벨 넷(나란한 축선은 없음)",
          sorted(i["name"] for i in on_sect if i["type"] == "grid") == ["X1", "X2", "X3"] and len([i for i in on_sect if i["type"] == "level"]) == 4, on_sect)
    on_diag = ref_items("대각 단면도")
    check("대각 단면: X와 Y 축선이 함께", {"X2", "Y2"} <= {i["name"] for i in on_diag}, on_diag)

    named = must("joho_annotate", {"section": "A-A 단면도", "set": "층고", "items": [
        {"type": "dimension", "points": ["GL", "지상 2층 F.L", "지붕 S.L"], "side": "right", "tier": 1},
        {"type": "dimension", "points": ["X1", "X2", "X3"], "side": "bottom", "tier": 1}]})
    check("점을 축선·레벨의 이름으로 준 치수", named["placed"].get("dimension") == 2, named)
    _, failed = call("joho_annotate", {"section": "A-A 단면도", "set": "층고2", "items": [{"type": "dimension", "points": ["GL", "없는 레벨"], "side": "right"}]})
    check("없는 이름은 거절", failed)
    _, failed = call("joho_annotate", {"section": plan, "set": "층고2", "items": [{"type": "dimension", "points": ["GL", "지붕 S.L"], "side": "right"}]})
    check("평면에서 레벨 이름은 거절(나란해서 만나지 않음)", failed)
    _, failed = call("joho_annotate", {"section": plan, "set": REFS, "items": []})
    check("'축선·레벨' 묶음은 joho_annotate로 못 바꿈", failed)

    moved = must("joho_refs_set", {"levels": [{"name": "지붕 S.L", "z": 7500}]})
    roof = [i for i in ref_items("A-A 단면도") if i.get("name") == "지붕 S.L"]
    check("레벨을 옮기면 도면이 따라옴", len(moved["levels"]) == 4 and roof and roof[0]["value"] == 7500, roof)
    regenerated = must("joho_drawing_update", {"section": "A-A 단면도"})
    check("도면을 다시 만들어도 축선·레벨과 이름으로 준 치수가 남음", len(ref_items("A-A 단면도")) == 7
          and any(x["set"] == "층고" for x in must("joho_annotate_read", {"section": "A-A 단면도"})["sets"]), regenerated.get("warnings"))

    shown = must("joho_section_update", {"section": "A-A 단면도", "refs": {"level": "right", "grid_vertical": "both"}})
    items = ref_items("A-A 단면도")
    check("도면마다 기호의 쪽을 고름", shown["refs"]["level"] == "right" and all(i["side"] == "right" for i in items if i["type"] == "level")
          and all(i["bubble"] == "both" for i in items if i["type"] == "grid"), items)
    _, failed = call("joho_section_update", {"section": "A-A 단면도", "refs": {"level": "top"}})
    check("없는 쪽은 거절", failed)
    must("joho_section_update", {"section": "A-A 단면도", "refs": {"show": False}})
    check("이 도면에서 끄면 묶음이 사라짐", ref_items("A-A 단면도") == [])
    must("joho_section_update", {"section": "A-A 단면도", "refs": {"show": True, "level": "left", "grid_vertical": "top"}})
    check("다시 켜면 돌아옴", len(ref_items("A-A 단면도")) == 7)

    renamed = must("joho_refs_set", {"rename": [{"from": "지상 2층 F.L", "to": "2층 F.L"}]})
    sent = [x for x in must("joho_annotate_read", {"section": "A-A 단면도"})["sets"] if x["set"] == "층고"][0]["items"]
    check("이름을 바꾸면 그 이름을 쓴 치수도 따라 바뀜", "2층 F.L" in [l["name"] for l in renamed["levels"]] and sent[0]["points"] == ["GL", "2층 F.L", "지붕 S.L"]
          and not any("못했습니다" in w for w in renamed.get("warnings", [])), (sent, renamed.get("warnings")))
    _, failed = call("joho_refs_set", {"rename": [{"from": "2층 F.L", "to": "GL"}]})
    check("이미 있는 이름으로는 못 바꿈", failed)
    _, failed = call("joho_refs_set", {"levels": [{"name": "X1", "z": 100}]})
    check("축선과 같은 이름의 레벨은 거절", failed)
    _, failed = call("joho_refs_set", {"remove": ["없는 것"]})
    check("없는 것을 지우라면 거절", failed)
    removed = must("joho_refs_set", {"remove": ["Y2"]})
    check("지우면 목록과 도면에서 빠짐", [g["name"] for g in removed["grids"]] == ["X1", "X2", "X3", "Y1"] and "Y2" not in {i["name"] for i in ref_items(plan)}, removed["grids"])
    must("joho_annotate", {"section": "A-A 단면도", "set": "층고", "items": []})
    # 다음 검사를 위해 기준을 모두 지운다.
    left = must("joho_refs_read")
    cleared = must("joho_refs_set", {"remove": [x["name"] for x in left["grids"] + left["levels"]]})
    check("모두 지우면 도면의 묶음도 사라짐", cleared["grids"] == [] and cleared["levels"] == [] and ref_items(plan) == [] and ref_items("A-A 단면도") == [])

    print("기호 모음")
    symbols = must("joho_standard_read", {"part": "annotation"})["annotation"]["symbols"]
    check("표준에 기호 모음이 있음", {"grid", "level", "level-above", "level-below", "level-mark", "level-spot", "section-head", "section-end", "north", "entrance", "entrance-parking", "slope", "window", "room", "room-number", "title"} <= set(symbols), list(symbols))
    placed = must("joho_annotate", {"section": plan, "set": "기호", "items": [
        {"type": "symbol", "name": "entrance", "at": [3000, -600, 0], "toward": [3000, 0, 0]},
        {"type": "symbol", "name": "room-number", "at": [3000, 3000, 0], "texts": {"name": "근린생활시설", "number": "101"}},
        {"type": "symbol", "name": "window", "at": [6000, 1000, 0], "texts": {"number": "1", "type": "AW"}},
        {"type": "symbol", "name": "slope", "at": [9000, 2000, 0], "angle": 180, "mirror": True, "texts": {"text": "1/50"}},
        {"type": "symbol", "name": "title", "at": [40, 30], "texts": {"number": "1", "series": "A", "sheet": "101", "title": "1층 평면도"}},
        {"type": "level_mark", "at": [9000, 5000, 0], "value": 300, "name": "1층 F.L", "symbol": "level-spot"},
        {"type": "section_mark", "name": "A", "sheet": "A-301", "from": [6000, -500, 0], "to": [6000, 8500, 0], "look": [0, 4000, 0]}]})
    check("기호를 놓음", placed["placed"] == {"symbol": 5, "level_mark": 1, "section_mark": 1}, placed)
    marks = must("joho_annotate", {"section": plan, "set": "기호3", "items": [
        {"type": "detail_mark", "from": [-500, -500, 0], "to": [2500, 2500, 0], "name": "1", "sheet": "A-501"},
        {"type": "notes", "points": [[11800, 4000, 0], [11950, 4000, 0], [12100, 4000, 0]], "to": [13500, 5000, 0], "texts": ["T30 외장재", "T100 단열재", "T200 콘크리트"]},
        {"type": "revision", "from": [7000, 5000, 0], "to": [10000, 7000, 0]},
        {"type": "revision", "points": [[1000, 5000, 0], [3000, 5000, 0], [3000, 6000, 0], [2000, 7000, 0], [1000, 7000, 0]]}]})
    check("상세 표시, 여러 줄 주기, 변경 구름", marks["placed"] == {"detail_mark": 1, "notes": 1, "revision": 2}, marks)
    def rows_of(texts):
        found = {e.get("1", ""): float(e["20"]) for e in entities(plan, ("1", "20")) if e["0"] in ("TEXT", "MTEXT")}
        return [next((y for text, y in found.items() if t in text), None) for t in texts]
    layers_up = rows_of(["T30", "T100", "T200"])
    check("여러 줄 주기: 첫 점의 글이 맨 아래 줄이고 점의 차례대로 위로 쌓인다", None not in layers_up and layers_up[0] < layers_up[1] < layers_up[2], layers_up)
    must("joho_annotate", {"section": plan, "set": "아래로", "items": [
        {"type": "notes", "points": [[11800, 2000, 0], [12100, 2000, 0]], "to": [13500, 3000, 0], "texts": ["T41 가", "T42 나"], "grow": "down"}]})
    layers_down = rows_of(["T41", "T42"])
    check("grow: down이면 아래로 쌓인다", None not in layers_down and layers_down[0] > layers_down[1], layers_down)
    must("joho_annotate", {"section": plan, "set": "아래로", "items": []})
    again = must("joho_annotate", {"section": plan, "set": "기호3", "items": must("joho_annotate_read", {"section": plan, "set": "기호3"})["sets"][0]["items"]})
    check("읽은 것을 다시 보내면 같은 결과", again["objects"] == marks["objects"], (again["objects"], marks["objects"]))
    for bad, why in [({"type": "detail_mark", "from": [0, 0, 0], "to": [0, 2000, 0], "name": "1"}, "넓이가 없는 상세 상자"),
                     ({"type": "notes", "points": [[0, 0, 0]], "to": [1000, 1000, 0], "texts": []}, "글자가 없는 여러 줄 주기"),
                     ({"type": "revision", "points": [[0, 0, 0], [1000, 0, 0], [2000, 0, 0]]}, "넓이가 없는 변경 구름")]:
        _, failed = call("joho_annotate", {"section": plan, "set": "기호3", "replace": False, "items": [bad]})
        check(f"{why}은(는) 거절", failed)
    must("joho_annotate", {"section": plan, "set": "띠", "items": [
        {"type": "grid", "name": "A", "at": [3000, 0, 0], "line": "vertical", "bubble": "top"},
        {"type": "grid", "name": "B", "at": [0, 5000, 0], "line": "horizontal", "bubble": "left"}]})
    out = tempfile.mkdtemp(prefix="joho_check_")
    exported = must("joho_export", {"sections": [plan], "formats": ["dxf"], "folder": out})["files"][0]
    with open(exported["path"], encoding="utf-8", errors="replace") as dxf:
        lines = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    # DXF는 (코드, 값) 두 줄씩이다. 코드 6이 개체의 선종류.
    own = [value.strip() for code, value in zip(lines[1::2], lines[2::2]) if code.strip() == "6" and value.strip().upper() != "BYLAYER"]
    check("그 도면의 DXF에 제 선종류를 가진 개체가 없다(모두 ByLayer)", exported["check"]["ok"] and not own, own[:5])
    # 종이의 띠: 축선 기호의 원은 도면 칸(A3: x 16~368, y 9~288)의 위쪽 끝이나 왼쪽 끝에서 15mm(원 12~18)에 있다. 건물의 자리와 상관없다.
    scale = next(x["scale"] for x in must("joho_section_list", {})["sections"] if x["name"] == plan)
    pairs = list(zip((x.strip() for x in lines[1::2]), (x.strip() for x in lines[2::2])))
    bubbles, entity = [], None
    for code, value in pairs:
        if code == "0":
            if entity and entity.get("0") == "CIRCLE" and entity.get("8") == "J-ST-AXIS-BUB":
                bubbles.append((float(entity["10"]) / scale, float(entity["20"]) / scale))
            entity = {"0": value}
        elif entity is not None and code in ("8", "10", "20"):
            entity.setdefault(code, value)
    off = [b for b in bubbles if abs(288 - 15 - b[1]) > 0.01 and abs(16 + 15 - b[0]) > 0.01]
    check("축선 기호는 종이의 띠에 있다(도면 칸의 위·왼쪽 끝에서 15mm)", len(bubbles) >= 2 and not off, (bubbles, off))
    # 층 레벨 기호도 왼쪽 띠에 있다: 기준선의 바깥 끝이 도면 칸의 왼쪽 끝에서 12mm(축선 기호의 원과 같은 여백).
    sect = "A-A 단면도"
    must("joho_annotate", {"section": sect, "set": "띠", "items": [{"type": "level", "at": [0, 0, 3300], "name": "지상 2층 F.L"}]})
    exported = must("joho_export", {"sections": [sect], "formats": ["dxf"], "folder": out})["files"][0]
    scale = next(x["scale"] for x in must("joho_section_list", {})["sections"] if x["name"] == sect)
    with open(exported["path"], encoding="utf-8", errors="replace") as dxf:
        lines = dxf.read().split("ENTITIES", 1)[1].split("ENDSEC", 1)[0].splitlines()
    ends, entity = [], None
    for code, value in list(zip((x.strip() for x in lines[1::2]), (x.strip() for x in lines[2::2]))) + [("0", "")]:
        if code == "0":
            if entity and entity.get("0") == "LINE" and entity.get("8") == "J-ANNO-LEVEL":
                ends.append(min(float(entity["10"]), float(entity["11"])) / scale)
            entity = {"0": value}
        elif entity is not None and code in ("8", "10", "11"):
            entity.setdefault(code, value)
    check("층 레벨 기호는 왼쪽 띠에 있다(기준선의 바깥 끝이 도면 칸의 끝에서 12mm, 축선 기호와 같은 여백)", ends and all(abs(x - 28) < 0.01 for x in ends), ends)
    must("joho_annotate", {"section": sect, "set": "띠", "items": []})
    shutil.rmtree(out, ignore_errors=True)
    must("joho_annotate", {"section": plan, "set": "기호3", "items": []})
    back = must("joho_annotate_read", {"section": plan, "set": "기호"})["sets"][0]["items"]
    check("놓은 기호를 그대로 다시 읽는다", [i.get("name") for i in back] == ["entrance", "room-number", "window", "slope", "title", "1층 F.L", "A"], back)
    short = must("joho_annotate", {"section": plan, "set": "기호2", "items": [{"type": "symbol", "name": "room", "at": [3000, 3000, 0], "texts": {"name": "실"}}]})
    long = must("joho_annotate", {"section": plan, "set": "기호2", "items": [{"type": "symbol", "name": "room", "at": [3000, 3000, 0], "texts": {"name": "근린생활시설(일반음식점)"}}]})
    check("실명 상자는 글자가 있을 때만", short["objects"] == 2 and long["objects"] == 2, (short, long))
    for bad, why in [({"type": "symbol", "name": "없는 기호", "at": [0, 0, 0]}, "없는 기호"),
                     ({"type": "symbol", "name": "window", "at": [0, 0, 0], "texts": {"없는 칸": "1"}}, "없는 글자 칸"),
                     ({"type": "symbol", "name": "entrance", "at": [0, 0, 0], "angle": 90, "toward": [0, 1000, 0]}, "angle과 toward를 함께"),
                     ({"type": "level", "at": [0, 0, 0], "name": "GL", "layout": "옆"}, "없는 layout 값"),
                     ({"type": "level_mark", "at": [40, 30]}, "높이를 알 수 없는 레벨 표시")]:
        _, failed = call("joho_annotate", {"section": plan, "set": "기호2", "items": [bad]})
        check(f"{why}은(는) 거절", failed)
    over = must("joho_annotate", {"section": plan, "set": "기호2", "items": [{"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0], [12000, 0, 0]], "side": "top", "tier": 3, "overall": True}]})
    check("세 단을 넘는 치수는 놓되 알린다", over["placed"] == {"dimension": 1} and any("3단을 넘" in w for w in over.get("warnings", [])), over.get("warnings"))
    must("joho_annotate", {"section": plan, "set": "기호", "items": []})
    must("joho_annotate", {"section": plan, "set": "기호2", "items": []})

    print("대지경계선과 연결이 모자란 경우")
    site_plan = must("joho_drawing_update", {"section": plan})["drawings"][0]
    check("평면에 대지경계선(곡선이 놓인 높이와 상관없이)", site_plan["lines_by_layer"].get("J-SITE-SITELINE", 0) >= 1 and not site_plan.get("warnings"), site_plan["lines_by_layer"])
    cross = must("joho_section_create", {"kind": "two_point", "name": "대지 단면", "plane": "zx", "corner_a": [-5000, 4000, -1000], "corner_b": [17000, 4000, 8000], "scale": 200})
    cut = must("joho_drawing_update", {"section": cross["id"]})["drawings"][0]
    check("단면에는 경계를 지나는 자리에 수직선 둘", cut["lines_by_layer"].get("J-SITE-SITELINE") == 2, cut["lines_by_layer"])
    links_now = [(l["layer"], l["class"]) for l in must("joho_layers_read")["layers"] if l.get("class") and not l.get("inherited")]
    must("joho_layers_update", {"links": [{"layer": "계단", "class": None}]})
    loose = must("joho_drawing_update", {"section": plan})["drawings"][0]
    check("계단 레이어를 연결하지 않아도 그려진다(가는 선으로)", loose["lines"] == site_plan["lines"] and "J-STAIR-MAIN" not in loose["lines_by_layer"] and loose["unclassified_objects"] > 0, loose["lines_by_layer"])
    must("joho_layers_update", {"links": [{"layer": l, "class": None} for l, _ in links_now]})
    bare = [must("joho_drawing_update", {"section": s})["drawings"][0] for s in (plan, "A-A 단면도", "남측 입면도", cross["id"])]
    check("연결이 하나도 없어도 모든 도면이 만들어진다", all(d["lines"] > 0 and set(d["lines_by_layer"]) == {"J-NONE"} for d in bare), [d["lines_by_layer"] for d in bare])
    noted = must("joho_annotate", {"section": plan, "set": "기호", "items": [{"type": "dimension", "points": [[0, 0, 0], [6000, 0, 0]], "side": "bottom"}]})
    check("그 상태에서도 주기가 놓인다", noted["placed"] == {"dimension": 1}, noted)
    must("joho_annotate", {"section": plan, "set": "기호", "items": []})
    must("joho_layers_update", {"links": [{"layer": l, "class": c} for l, c in links_now]})
    restored = must("joho_drawing_update", {"section": plan})["drawings"][0]
    check("다시 연결하면 처음과 같다", restored["lines_by_layer"] == site_plan["lines_by_layer"], restored["lines_by_layer"])
    must("joho_section_delete", {"section": cross["id"]})

    print("자르는 면이 개체의 면과 겹칠 때")
    # 벽의 면(y=200)에 꼭 맞춘 단면: 그 개체는 자르는 면의 바로 뒤(보는 쪽)에서 자르고, 겹친다고 알린다. 결과는 1mm 앞이나 뒤에서 자른 것과 같다.
    cuts = {}
    for y in (200, 199, 201):
        name = "면 위 단면 %d" % y
        must("joho_section_create", {"kind": "two_point", "name": name, "scale": 100, "plane": "zx", "corner_a": [-3000, y, -2000], "corner_b": [15000, y, 8500]})
        cuts[y] = must("joho_drawing_update", {"section": name})["drawings"][0]
    on = cuts[200]
    check("겹친다고 알린다", any("자르는 면이" in w for w in on.get("warnings", [])) and not any("자르는 면이" in w for w in cuts[199].get("warnings", []) + cuts[201].get("warnings", [])), on.get("warnings"))
    check("채움은 1mm 옆에서 자른 것과 같다", on["fills"] in (cuts[199]["fills"], cuts[201]["fills"]) and on["fills"] > 0, [cuts[y]["fills"] for y in (200, 199, 201)])
    for y in (200, 199, 201):
        must("joho_section_delete", {"section": "면 위 단면 %d" % y})
    print("단면 삭제")
    must("joho_refs_set", {"grids": [{"name": "X9", "from": [3000, -1000], "to": [3000, 9000]}]})
    extra = must("joho_section_create", {"kind": "two_point", "name": "지울 평면", "corner_a": [0, 0, 1000], "corner_b": [6000, 4000, 1000]})
    must("joho_drawing_update", {"section": extra["id"]})
    check("새 도면에도 축선이 놓임", [i["name"] for i in ref_items(extra["id"])] == ["X9"])
    out = tempfile.mkdtemp(prefix="joho_check_")
    must("joho_section_delete", {"section": extra["id"]})
    again = must("joho_section_create", {"kind": "two_point", "name": "지울 평면", "corner_a": [0, 0, 1000], "corner_b": [6000, 4000, 1000]})
    must("joho_refs_set", {"remove": ["X9"]})
    must("joho_drawing_update", {"section": again["id"]})
    with open([f["path"] for f in must("joho_export", {"sections": [again["id"]], "formats": ["dxf"], "folder": out})["files"]][0], encoding="utf-8", errors="replace") as dxf:
        check("지운 단면의 축선·레벨은 남지 않음(같은 자리의 새 도면에 섞이지 않음)", "X9" not in dxf.read())
    shutil.rmtree(out, ignore_errors=True)
    must("joho_section_delete", {"section": again["id"]})
    names = [x["name"] for x in must("joho_section_list")["sections"]]
    check("지운 단면은 목록에 없음", "지울 평면" not in names, names)

    print("빈 도면(단면 없는 도면)")
    before = len(must("joho_section_list")["sections"])
    blank = must("joho_section_create", {"kind": "blank", "name": "건축개요"})
    check("빈 도면: 만들면 장이 바로 놓이고 자르는 면에 관한 것은 없다", blank.get("blank") is True and blank.get("has_drawing") is True and blank.get("scale") == 0
          and "sheet_origin" in blank and not any(k in blank for k in ("origin", "width", "height", "depth", "model_to_sheet", "outline")), blank)
    _, failed = call("joho_section_create", {"kind": "blank", "name": "거절", "depth": 3000})
    check("빈 도면에 자르는 면의 인자는 거절", failed and len(must("joho_section_list")["sections"]) == before + 1)
    rows = [["대지면적", "280.00㎡"], ["건축면적", "119.56㎡"], ["연면적", "358.68㎡"]]
    placed = must("joho_annotate", {"section": blank["id"], "set": "표", "items": [
        {"type": "table", "at": [60, 250], "title": "건축개요", "rows": rows},
        {"type": "text", "at": [60, 262], "text": "JBLANK-NOTE", "style": "note", "align": "left"}]})
    check("빈 도면에 종이 좌표로 표와 글자를 놓는다", placed["placed"] == {"table": 1, "text": 1} and not placed.get("warnings"), placed)
    _, failed = call("joho_annotate", {"section": blank["id"], "set": "모델", "items": [{"type": "text", "at": [1000, 2000, 0], "text": "x", "style": "note"}]})
    check("빈 도면에 모델 좌표는 거절", failed)
    must("joho_refs_set", {"grids": [{"name": "X9", "from": [3000, -1000], "to": [3000, 9000]}]})
    _, failed = call("joho_annotate", {"section": blank["id"], "set": "모델", "items": [{"type": "text", "at": "X9", "text": "x", "style": "note"}]})
    check("빈 도면에 축선 이름은 거절", failed)
    sets = must("joho_section_list")["sections"]
    mine = next(x for x in sets if x["id"] == blank["id"])
    check("빈 도면에는 축선·레벨이 나타나지 않는다(묶음은 놓은 것 하나)", list(mine.get("annotation_sets", {})) == ["표"], mine.get("annotation_sets"))
    must("joho_refs_set", {"remove": ["X9"]})
    for key, value in (("width", 5000), ("flip", True), ("outline", True), ("move", [0, 0, 100]), ("sheet_offset", [10, 0])):
        _, failed = call("joho_section_update", {"section": blank["id"], key: value})
        check("빈 도면에 %s는 거절" % key, failed)
    _, failed = call("joho_section_preview", {"section": blank["id"]})
    check("빈 도면은 미리 볼 것이 없다(거절)", failed)
    sheet = must("joho_sheet_update", {"section": blank["id"], "number": "A-001", "revisions": [{"no": "1", "note": "면적 수정", "date": "JBLANK-D1"}]})
    check("빈 도면의 표제란: 번호와 개정", sheet["sheet"].get("number") == "A-001" and sheet["sheet"].get("revisions", [{}])[0].get("date") == "JBLANK-D1" and sheet["sheet"].get("blank") is True, sheet.get("sheet"))
    redone = must("joho_drawing_update", {"section": blank["id"]})["drawings"][0]
    check("빈 도면을 갱신하면 선은 없고 경고도 없다", redone["lines"] == 0 and redone["fills"] == 0 and redone["fits_a3"] and not redone.get("warnings"), redone)
    out = tempfile.mkdtemp(prefix="joho_check_")
    files = must("joho_export", {"sections": [blank["id"]], "formats": ["dxf", "dwg", "pdf"], "folder": out})["files"]
    check("빈 도면도 내보내지고 되읽은 수가 같다", len(files) == 3 and all(os.path.getsize(f["path"]) > 0 for f in files)
          and all(f.get("check", {}).get("ok") for f in files if f["path"].lower().endswith((".dxf", ".dwg"))), [(os.path.basename(f["path"]), f.get("check")) for f in files])
    with open(next(f["path"] for f in files if f["path"].lower().endswith(".dxf")), encoding="utf-8", errors="replace") as dxf:
        text = dxf.read()
    check("내보낸 빈 도면에 표·글자·개정·도면 번호가 있다", all(t in text for t in ("JBLANK-NOTE", "JBLANK-D1", "A-001", "280.00")), [t for t in ("JBLANK-NOTE", "JBLANK-D1", "A-001", "280.00") if t not in text])

    def scale_cell(folder):
        """내보낸 DXF의 글자 가운데 축척 칸에 올 수 있는 것(NONE, 1/n)."""
        path = [f["path"] for f in must("joho_export", {"sections": [blank["id"]], "formats": ["dxf"], "folder": folder})["files"]][0]
        with open(path, encoding="utf-8", errors="replace") as handle:
            lines = [line.strip() for line in handle.read().splitlines()]
        return sorted({line for line in lines if line == "NONE" or (line.startswith("1/") and line[2:].isdigit())})
    check("축척을 주지 않은 빈 도면은 SCALE 칸에 NONE", scale_cell(out) == ["NONE"], scale_cell(out))
    _, failed = call("joho_section_update", {"section": "1층 평면도", "scale": 0})
    check("단면이 있는 도면에 축척 0은 거절", failed)
    scaled = must("joho_section_update", {"section": blank["id"], "scale": 50, "name": "건축개요 및 면적표"})
    must("joho_drawing_update", {"section": blank["id"]})
    check("축척을 준 빈 도면은 SCALE 칸에 그 축척", scale_cell(out) == ["1/50"], scale_cell(out))
    none = must("joho_section_update", {"section": blank["id"], "scale": 0})
    must("joho_drawing_update", {"section": blank["id"]})
    check("축척 0으로 되돌리면 다시 NONE", none["scale"] == 0 and scale_cell(out) == ["NONE"], [none["scale"], scale_cell(out)])
    scaled = must("joho_section_update", {"section": blank["id"], "scale": 50})
    must("joho_drawing_update", {"section": blank["id"]})
    shutil.rmtree(out, ignore_errors=True)
    back = must("joho_annotate_read", {"section": blank["id"], "set": "표"})["sets"][0]
    check("빈 도면의 이름과 축척을 바꿔도 놓은 것은 그대로 읽힌다", scaled["scale"] == 50 and scaled["name"] == "건축개요 및 면적표"
          and [i.get("type") for i in back["items"]] == ["table", "text"] and back["items"][0].get("at") == [60, 250], back)
    every = must("joho_drawing_update")["drawings"]
    check("모든 도면 갱신에 빈 도면도 든다", any(d["section"] == blank["id"] for d in every), [d["name"] for d in every])
    gone = must("joho_section_delete", {"section": blank["id"]})
    check("빈 도면을 지우면 놓은 것도 함께 지워진다", gone["annotation_sets_removed"].get("표", 0) > 0 and gone["sections"] == before, gone)

    print("검사(joho_drawing_check)")
    plan = "1층 평면도"
    must("joho_settings_update", {"auto_update": False})
    must("joho_drawing_update")
    number = next(x for x in must("joho_section_list")["sections"] if x["name"] == plan).get("number") or ""
    sheet = must("joho_section_create", {"kind": "blank", "name": "검사용 빈 도면"})
    must("joho_drawing_update", {"section": sheet["id"]})
    out = tempfile.mkdtemp(prefix="joho_check_")
    must("joho_export", {"sections": [plan], "formats": ["pdf"], "folder": out})
    look = lambda: must("joho_drawing_check")
    reasons = lambda report, key: {r["section"]: r["reason"] for r in report[key]}
    plan_id = next(x["id"] for x in must("joho_section_list")["sections"] if x["name"] == plan)
    first = look()
    check("분류에 연결되지 않은 레이어와 개체 수", any(r["layer"] == "창호" and r["objects"] > 0 for r in first["unclassified"])
          and all(r["layer"] != "구조" for r in first["unclassified"]), first["unclassified"])
    check("갓 만든 도면은 뒤처지지 않았다", not first["stale"], first["stale"])
    check("자동 갱신이 꺼져 있다고 알린다", first.get("auto_update") is False, first.get("auto_update"))
    exported = reasons(first, "not_exported")
    check("방금 내보낸 장은 없고, 내보낸 적 없는 장은 never", plan_id not in exported and exported.get(sheet["id"]) == "never", exported)
    check("검사는 아무것도 바꾸지 않는다(두 번 불러도 같다)", look() == first)
    must("joho_drawing_update", {"section": plan})
    check("같은 모델에서 다시 만든 도면은 달라진 장이 아니다", plan_id not in reasons(look(), "not_exported"))
    must("joho_annotate", {"section": plan, "set": "검사표시", "items": [
        {"type": "section_mark", "name": "Z", "sheet": "Z-999", "from": [6000, -500, 0], "to": [6000, 8500, 0], "look": [0, 4000, 0]},
        {"type": "detail_mark", "from": [-500, -500, 0], "to": [2500, 2500, 0], "name": "7", "sheet": "Z-998"},
        {"type": "detail_mark", "from": [3000, -500, 0], "to": [5500, 2500, 0], "name": "8"}] + ([
        {"type": "detail_mark", "from": [6500, 3000, 0], "to": [8500, 5000, 0], "name": "9", "sheet": number}] if number else [])})
    marked = look()
    mine = [(m["type"], m["name"], m["points_to"]) for m in marked["marks"] if m["set"] == "검사표시"]
    check("없는 도면 번호를 가리키는 단면 표시와 상세 표시만 든다", mine == [("section_mark", "Z", "Z-999"), ("detail_mark", "7", "Z-998")], (number, mine))
    check("주기를 더하면 달라진 장이다", reasons(marked, "not_exported").get(plan_id) == "changed", marked["not_exported"])
    must("joho_annotate", {"section": plan, "set": "검사표시", "items": []})
    check("주기를 지우면 다시 내보낸 것과 같다", plan_id not in reasons(look(), "not_exported"))
    must("joho_layers_update", {"links": [{"layer": "가구", "class": "stair"}]})
    behind = look()
    check("분류를 바꾸고 다시 만들지 않은 도면은 뒤처진 것(changed)", reasons(behind, "stale").get(plan_id) == "changed", behind["stale"])
    must("joho_sheet_update", {"project1": "검사용 공사명"})
    check("빈 도면은 뒤처진 도면에 들지 않는다(표제란의 공통 항목이 바뀌어도)", sheet["id"] not in reasons(look(), "stale") and plan_id in reasons(look(), "stale"), look()["stale"])
    must("joho_sheet_update", {"project1": "JOHO 시험 주택"})
    must("joho_drawing_update")
    remade = look()
    check("다시 만들면 뒤처진 도면은 없고, 선이 바뀐 장은 달라진 장이다", not remade["stale"] and reasons(remade, "not_exported").get(plan_id) == "changed", remade)
    must("joho_layers_update", {"links": [{"layer": "가구", "class": "furniture"}]})
    must("joho_drawing_update")
    check("되돌려 다시 만들면 내보낸 것과 같다", plan_id not in reasons(look(), "not_exported"))
    shutil.rmtree(out, ignore_errors=True)
    must("joho_section_delete", {"section": sheet["id"]})
    must("joho_settings_update", {"auto_update": True})

    print("대지 도구(네트워크를 쓰지 않는 부분만)")
    listed = {t["name"]: t for t in rpc("tools/list")["result"]["tools"]}
    site = [listed.get("joho_site_" + n) for n in ("search", "parcel", "regulation")]
    check("대지 도구 셋은 읽기 전용이고 인터넷을 쓴다고 알림", all(t and t["annotations"]["readOnlyHint"] and t["annotations"]["openWorldHint"] for t in site), site)
    create, read = listed.get("joho_site_create"), listed.get("joho_site_read")
    check("만들기는 쓰는 도구이고 인터넷을 쓴다고 알림", create and not create["annotations"]["readOnlyHint"] and create["annotations"]["openWorldHint"], create)
    check("대지 읽기는 읽기 전용이고 문서만 본다고 알림", read and read["annotations"]["readOnlyHint"] and not read["annotations"]["openWorldHint"], read)
    check("대지를 만들지 않은 문서는 빈 목록", must("joho_site_read") == {"sites": []})
    before = must("joho_context")["documents"]
    # 형식이 틀린 인자는 키를 읽기 전에 거절한다: 키가 있어도 부르지 않는다.
    pnu = "9900000000100010000"
    wrong = [{}, {"pnus": []}, {"pnus": ["123"]}, {"pnus": [pnu, pnu]}, {"pnus": [pnu], "width_m": 49}, {"pnus": [pnu], "depth_m": 3001},
             {"pnus": [pnu], "terrain_level": 16}, {"pnus": [pnu], "near_ratio": 1.4}]
    check("만들기: 틀린 PNU, 범위, 레벨, 배율은 거절", all(call("joho_site_create", w)[1] for w in wrong), [call("joho_site_create", w) for w in wrong])
    check("거절한 만들기는 문서를 바꾸지 않는다", must("joho_context")["documents"] == before)
    groups = {g["tool"]: g for g in must("joho_guide")["tools"]}
    check("안내서 목록에 대지 묶음", [t["topic"] for t in groups.get("site", {}).get("topics", [])] == ["site"], groups.get("site"))
    check("규제: PNU 형식이 틀리면 거절", call("joho_site_regulation", {"pnu": "123"})[1])
    check("필지: PNU도 점도 없으면 거절", call("joho_site_parcel", {})[1])
    if must("joho_context")["vworld_key"]:
        print("  건너뜀  키가 없을 때의 결과(이 컴퓨터에 VWorld 키가 있다)")
    else:
        asked = [call("joho_site_search", {"query": "서울"}), call("joho_site_parcel", {"longitude": 127, "latitude": 37.5}), call("joho_site_create", {"pnus": [pnu]})]
        check("키가 없으면 오류가 아니라 no_key와 넣는 길", all(not failed and r["status"] == "no_key" and "JohoSiteKey" in r["notice"] for r, failed in asked), asked)

    print("해 도구")
    listed = {t["name"]: t for t in rpc("tools/list")["result"]["tools"]}
    sun = {n: listed.get("joho_sun_" + n) for n in ("read", "set", "image", "movie", "hours")}
    check("해 도구 다섯이 있고 인터넷을 쓰지 않는다고 알림", all(t and not t["annotations"]["openWorldHint"] for t in sun.values()), sun)
    check("해 읽기만 읽기 전용", [n for n, t in sun.items() if t["annotations"]["readOnlyHint"]] == ["read"])
    groups = {g["tool"]: g for g in must("joho_guide")["tools"]}
    check("안내서 목록에 해 묶음", [t["topic"] for t in groups.get("sun", {}).get("topics", [])] == ["sun"], groups.get("sun"))
    view = "Perspective"
    if must("joho_sun_read")["status"] == "no_location":
        asked = [must("joho_sun_read", {"date": "2026-03-20", "time": "12:00"}), must("joho_sun_image", {"view": view, "date": "2026-03-20", "time": "12:00"}), must("joho_sun_movie", {"view": view}), must("joho_sun_hours", {"layers": ["대지"], "grid_m": 1})]
        check("위치가 없으면 오류가 아니라 no_location과 할 일", all(a["status"] == "no_location" and "joho_sun_set" in a["notice"] for a in asked) and asked[0]["sun"] is None, asked)
        first = must("joho_sun_set", {"latitude": 37.5665, "longitude": 126.978})
        check("시간대를 주지 않으면 지금 값이 남고, 한국 위치와 맞지 않는다고 알림", first["previous"] is None and first["location"]["utc_offset"] == 0 and "utc_offset" in first["notice"], first)
    else:
        print("  건너뜀  위치가 없을 때의 결과(이 문서에 위치가 있다)")
    wrong = [("set", {"latitude": 91, "longitude": 0}), ("set", {"latitude": 0, "longitude": 0}), ("set", {"latitude": 37}), ("read", {"date": "2026-02-30"}), ("read", {"time": "25:00"}),
             ("image", {"date": "2026-03-20"}), ("image", {"date": "2026-03-20", "time": "12:00", "view": "없는 뷰"}), ("image", {"date": "2026-03-20", "time": "12:00", "width": 100}),
             ("image", {"date": "2026-03-20", "time": "12:00", "path": "a.png"}), ("image", {"date": "2026-03-20", "time": "12:00", "surface_color": "white"}),
             ("movie", {"mode": "dates", "start_date": "2026-02-01", "end_date": "2026-01-01"}), ("movie", {"fps": 0}), ("movie", {"name": "a/b"}), ("movie", {"holds": ["점심"]}), ("movie", {"folder": "out"}),
             ("hours", {"layers": ["대지"]}), ("hours", {"layers": ["대지"], "grid_m": 0}), ("hours", {"layers": ["대지"], "grid_m": 1, "end_time": "25:00"}), ("hours", {"layers": ["대지"], "grid_m": 1, "step_minutes": 0}),
             ("hours", {"layers": ["대지"], "grid_m": 1, "date": "2026-02-30"}), ("hours", {"layers": ["대지"], "grid_m": 1, "color_by": "average"})]
    # 거절하지 못해도 사용자의 문서 폴더에 만들지 않게 임시 폴더를 준다.
    spare = tempfile.mkdtemp(prefix="joho_sun_")
    wrong = [(n, dict({"folder": spare}, **a) if n == "movie" else a) for n, a in wrong]
    accepted = [(n, a) for n, a in wrong if not call("joho_sun_" + n, a)[1]]
    check("틀린 위치, 날짜, 시각, 뷰, 크기, 경로, 시간표는 거절", not accepted, accepted)
    shutil.rmtree(spare, ignore_errors=True)
    seoul = must("joho_sun_set", {"latitude": 37.5665, "longitude": 126.978, "north": 0, "utc_offset": 9})
    check("위치를 정하면 앞의 값과 새 값을 준다", seoul["previous"]["latitude"] == 37.5665 and seoul["location"] == {"latitude": 37.5665, "longitude": 126.978, "north": 0, "utc_offset": 9, "daylight_saving": False} and "notice" not in seoul, seoul)
    where = must("joho_context")["documents"][0]["location"]
    check("joho_context의 위치가 같다", where and (where["latitude"], where["longitude"], where["north"]) == (37.5665, 126.978, 0), where)
    noon = {name: must("joho_sun_read", {"date": day, "time": "12:00"})["sun"] for name, day in (("춘분", "2026-03-20"), ("하지", "2026-06-21"), ("동지", "2026-12-22"))}
    check("서울 춘분 정오의 고도는 48~55°", 48 < noon["춘분"]["altitude"] < 55, noon["춘분"])
    check("정오의 고도: 동지 < 춘분 < 하지", noon["동지"]["altitude"] < noon["춘분"]["altitude"] < noon["하지"]["altitude"], noon)
    check("한낮의 그림자는 북쪽(+Y)", all(s["light_direction"][1] > abs(s["light_direction"][0]) for s in noon.values()), noon)
    check("빛의 방향은 고도와 맞는다", all(near_zero(math.degrees(math.asin(-s["light_direction"][2])) - s["altitude"]) for s in noon.values()), noon)
    night = must("joho_sun_read", {"date": "2026-12-22", "time": "22:00"})["sun"]
    check("밤에는 해가 지평선 아래", not night["up"] and night["altitude"] < 0, night)
    turned = must("joho_sun_set", {"latitude": 37.5665, "longitude": 126.978, "north": 90})
    east = must("joho_sun_read", {"date": "2026-03-20", "time": "12:00"})["sun"]
    check("북쪽을 +X로 돌리면 한낮의 그림자는 +X", turned["location"]["north"] == 90 and turned["location"]["utc_offset"] == 9 and east["light_direction"][0] > abs(east["light_direction"][1]) and east["azimuth"] == noon["춘분"]["azimuth"], east)
    must("joho_sun_set", {"latitude": 37.5665, "longitude": 126.978, "north": 0})
    folder = tempfile.mkdtemp(prefix="joho_sun_")
    try:
        before = must("joho_sun_read")
        shot = {"view": view, "date": "2026-03-20", "time": "12:00", "width": 640, "height": 480, "path": os.path.join(folder, "그림")}
        reply = rpc("tools/call", {"name": "joho_sun_image", "arguments": shot})["result"]
        image = json.loads(next(c["text"] for c in reply["content"] if c["type"] == "text"))
        check("그림 한 장: MCP 이미지와 파일, 문서는 그대로", "image" in [c["type"] for c in reply["content"]] and image["status"] == "ok" and image["document_restored"] and image["sun"] == noon["춘분"], image)
        raw = open(image["path"], "rb").read()
        check("그림의 크기", raw[:8] == b"\x89PNG\r\n\x1a\n" and (int.from_bytes(raw[16:20], "big"), int.from_bytes(raw[20:24], "big")) == (640, 480) == (image["width"], image["height"]), raw[:30])
        again = must("joho_sun_image", dict(shot, time="15:00"))
        check("있는 파일은 덮어쓰지 않고, 다른 시각의 그림은 다르다", again["path"].endswith("그림_1.png") and open(image["path"], "rb").read() == raw != open(again["path"], "rb").read(), again)
        current = must("joho_sun_image", dict(shot, style="current", path=os.path.join(folder, "현재.png")))
        check("현재 표시 모드로도 찍는다", current["status"] == "ok" and current["document_restored"] and open(current["path"], "rb").read() != raw, current)

        day = {"view": view, "date": "2026-03-20", "start_time": "09:00", "end_time": "12:00", "step_minutes": 60, "holds": ["10:30"], "hold_seconds": 0.5, "fps": 10, "width": 640, "folder": folder, "name": "하루"}
        movie = must("joho_sun_movie", day)
        check("영상의 장수와 길이(4장 + 멈출 시각 1장, 0.5초)", (movie["images"], movie["frames"], movie["seconds"]) == (5, 10, 1.0) and movie["document_restored"], movie)
        encoder = os.path.join(ROOT, "src/Joho.Rhino/bin/Debug/net7.0/JohoSunEncoder")
        if movie["status"] == "frames_only":
            print("  건너뜀  영상 파일(이 컴퓨터에 영상 도우미가 없다: %s)" % movie["notice"])
            check("영상 도우미가 없으면 프레임 그림과 시간표", len(os.listdir(movie["frames_folder"])) == 5 and os.path.isfile(movie["info"]), movie)
        else:
            check("영상 파일이 준 이름으로 있다", movie["status"] == "ok" and movie["path"] == os.path.join(folder, "하루.mp4") and os.path.getsize(movie["path"]) > 1000, movie)
            if os.path.isfile(encoder):
                info = json.loads(subprocess.run([encoder, "--info", movie["path"]], capture_output=True, text=True).stdout or "{}")
                check("영상을 끝까지 풀어 보면 프레임 수, 길이, 크기가 같다", (info.get("frames"), info.get("seconds"), info.get("width"), info.get("height")) == (10, 1.0, movie["width"], movie["height"]), info)
        year = must("joho_sun_movie", {"view": view, "mode": "dates", "start_date": "2026-01-01", "end_date": "2026-12-31", "time": "12:00", "step_days": 91, "hold_seconds": 0.2, "height": 360, "width": 640, "save_frames": True, "folder": folder, "name": "하루"})
        check("날짜가 흐르는 영상: 네 절기에 멈추고, 같은 이름이면 번호, 프레임을 남긴다",
              year["status"] in ("ok", "frames_only") and year["images"] == len(os.listdir(year["frames_folder"])) == 9 and year["frames"] == 17 and (year["width"], year["height"]) == (640, 360) and os.path.isfile(year["info"]), year)
        last = must("joho_sun_read")
        check("읽기가 마지막 영상을 알려 준다", last["movie"]["folder"] == year["folder"] and last["movie"]["status"] == year["status"], last["movie"])
        check("그림과 영상 뒤에 해 설정이 그대로다", (last["location"], last["sun"]) == (before["location"], before["sun"]), last)

        # 만드는 동안 다른 그림은 busy이고, 위치도 바꿀 수 없다.
        worker = threading.Thread(target=lambda: results.append(must("joho_sun_movie", dict(day, name="긴 하루", step_minutes=2))))
        results = []
        worker.start()
        for _ in range(100):
            if must("joho_sun_read").get("movie", {}).get("status") == "running":
                break
            time.sleep(0.05)
        meanwhile = [must("joho_sun_image", shot), must("joho_sun_set", {"latitude": 1, "longitude": 1})]
        worker.join()
        check("영상을 만드는 동안 다른 부탁은 busy", [m["status"] for m in meanwhile] == ["busy", "busy"], meanwhile)
        check("그 영상은 끝까지 간다", results and results[0]["status"] in ("ok", "frames_only") and results[0]["images"] == 91, results)
        stale = [s for s in must("joho_drawing_check")["stale"]]
        check("해 도구는 도면을 뒤처지게 하지 않는다", not stale, stale)
    finally:
        shutil.rmtree(folder, ignore_errors=True)

    print("일조 시간 분석")
    ask = {"layers": ["대지"], "grid_m": 1, "date": "2026-12-22"}
    known = len(must("joho_sun_read")["analyses"])
    nothing = {"고르지 않음": {"grid_m": 1}, "없는 레이어": dict(ask, layers=["없는 레이어"]), "곡선만": dict(ask, layers=["대지::경계"]), "밤": dict(ask, start_time="20:00", end_time="23:00"), "너무 잔 격자": dict(ask, grid_m=0.001)}
    said = {n: must("joho_sun_hours", a) for n, a in nothing.items()}
    check("할 수 없으면 오류가 아니라 까닭: 고르지 않음, 없는 레이어, 곡선, 밤, 너무 잔 격자",
          [r["status"] for r in said.values()] == ["no_target"] * 3 + ["no_sun", "too_fine"] and all(r["notice"] for r in said.values()) and len(must("joho_sun_read")["analyses"]) == known, said)
    before = must("joho_sun_read")
    first = must("joho_sun_hours", ask)
    check("일조 분석: 레이어, 기본값(하루, 10분, 총 시간), 면이 없는 대지경계선은 알린다", first["status"] == "ok" and first["layer"].startswith("일조 분석 2026-12-22") and
          (first["start_time"], first["end_time"], first["step_minutes"], first["color_by"]) == ("00:00", "24:00", 10, "total") and "면이 없는 개체 1개" in first["notice"], first)
    # 대지는 36 × 24 × 1.3 m 상자 하나다.
    check("칸의 수와 넓이는 상자의 겉면", first["object_count"] == 1 and first["cells"] == 2 * 36 * 24 + 2 * 2 * (36 + 24) and near_zero(first["area_m2"] - 2 * 36 * 24 - 2 * 1.3 * (36 + 24)), first)
    total, longest = first["total"], first["longest"]
    check("넓이의 분포를 더하면 전체이고, 연속 시간은 총 시간보다 길지 않다", all(abs(sum(b["area_m2"] for b in f["area_by_hours"]) - first["area_m2"]) < 0.02 for f in (total, longest)) and
          0 <= longest["mean"] <= total["mean"] <= total["max"] <= first["sun_up_hours"] and total["min"] == 0 and total["zero_area_m2"] > 0, first)
    check("서울 동지에 해가 떠 있는 시간은 9~10시간", 9 < first["sun_up_hours"] < 10, first["sun_up_hours"])
    second = must("joho_sun_hours", dict(ask, layers=None, objects=[first["objects"][0]["id"]]))
    check("같은 부탁은 같은 숫자이고(레이어로 고르든 id로 고르든), 앞선 분석은 가리지 않는다", (second["total"], second["longest"], second["cells"]) == (total, longest, first["cells"]) and
          second["occluders"]["left_out"]["earlier_analyses"] > 0 and second["layer"] != first["layer"], second)
    alone = must("joho_sun_hours", dict(ask, occluder_layers=["대지"], color_by="longest", start_time="09:00", end_time="15:00", step_minutes=30))
    check("가리는 것을 대지로만 하면 볕이 늘고, 시간대를 주면 그 안에서 센다", alone["status"] == "ok" and alone["occluders"]["objects"] == 1 and alone["sun_up_hours"] == alone["total"]["max"] == 6 and alone["color_by"] == "longest", alone)
    after = must("joho_sun_read")
    check("읽기가 분석의 목록을 준다", len(after["analyses"]) == known + 3 and [a["id"] for a in after["analyses"][-3:]] == [r["analysis_id"] for r in (first, second, alone)] and all(a["layer_exists"] for a in after["analyses"][-3:])
          and after["analyses"][-1]["total"] == {k: alone["total"][k] for k in ("min", "max", "mean")}, after["analyses"])
    check("분석 뒤에 해 설정이 그대로다", (after["location"], after["sun"]) == (before["location"], before["sun"]), after)

    print()
    print("실패 %d개" % len(failures) if failures else "모두 통과")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
