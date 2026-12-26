# -*- coding: utf-8 -*-
"""JOHO 시험 모델. Rhino 8의 ScriptEditor(Python 3)나 Rhino MCP에서 실행한다.

2층짜리 단순한 건물을 만든다. 일부러 넣은 것:
  - 제각각인 한글 레이어 이름과 중첩 레이어
  - 블록(창), 곡면 벽, 메시(탁자), 열린 면(캐노피)
  - 분류를 연결하지 않을 레이어('임시')와 도면에서 뺄 레이어('참고선')
단위는 mm. 레이어 연결은 하지 않는다(LINKS 표를 보고 따로 한다).
"""
import math
import System
import Rhino
import Rhino.Geometry as rg
from System.Drawing import Color

try:
    doc = __rhino_doc__
except NameError:
    import scriptcontext
    doc = scriptcontext.doc

TOL = 0.01

# 레이어 → 도면 분류. tools/testmodel/links.json과 같다.
LINKS = {
    "구조": "structure",
    "벽체::조적": "masonry",
    "벽체::건식벽": "drywall",
    "외피::단열": "insulation",
    "외피::마감": "finish",
    "창호::프레임": "window-frame",
    "창호::유리": "glass",
    "창호::문": "door",
    "계단": "stair",
    "계단::난간": "railing",
    "가구": "furniture",
    "대지": "ground",
    "주변": "context",
    "대지::경계": "site-boundary",
    "참고선": "exclude",
}

COLORS = {
    "구조": (90, 90, 90), "벽체": (170, 120, 80), "외피": (230, 190, 90), "창호": (70, 140, 200),
    "계단": (120, 160, 120), "가구": (200, 120, 160), "대지": (150, 130, 100), "주변": (190, 190, 190),
    "임시": (255, 80, 200), "참고선": (255, 0, 0),
}


def layer(path):
    """'부모::자식' 경로의 레이어 색인. 없으면 만든다."""
    index = doc.Layers.FindByFullPath(path, -1)
    if index >= 0:
        return index
    parent_id = System.Guid.Empty
    built = ""
    for name in path.split("::"):
        built = name if not built else built + "::" + name
        index = doc.Layers.FindByFullPath(built, -1)
        if index < 0:
            l = Rhino.DocObjects.Layer()
            l.Name = name
            l.ParentLayerId = parent_id
            r, g, b = COLORS.get(built.split("::")[0], (0, 0, 0))
            l.Color = Color.FromArgb(r, g, b)
            index = doc.Layers.Add(l)
        parent_id = doc.Layers[index].Id
    return index


def attrs(path):
    a = Rhino.DocObjects.ObjectAttributes()
    a.LayerIndex = layer(path)
    return a


def box(x0, y0, z0, x1, y1, z1):
    return rg.Box(rg.Plane.WorldXY, rg.Interval(x0, x1), rg.Interval(y0, y1), rg.Interval(z0, z1)).ToBrep()


def cut(solid, holes):
    """solid에서 holes를 뺀다."""
    if not holes:
        return [solid]
    result = rg.Brep.CreateBooleanDifference([solid], holes, TOL)
    if result is None or len(result) == 0:
        raise Exception("boolean difference failed")
    return list(result)


def add(path, breps):
    if not isinstance(breps, (list, tuple)):
        breps = [breps]
    for b in breps:
        doc.Objects.AddBrep(b, attrs(path))


# ---- 치수
W, D = 12000.0, 8000.0          # 건물 바깥(구조체 기준) 가로, 세로
T = 200.0                       # 콘크리트 벽 두께
INS, FIN = 100.0, 30.0          # 단열, 마감 두께
H = 3300.0                      # 층고
SLAB = 200.0
LEVELS = [0.0, H]               # 1층, 2층 바닥 높이
ROOF = 2 * H

# 남쪽 벽(y=0)의 창: (x 시작, 폭, 창대 높이, 창 높이)
SOUTH_WINDOWS = [(1500.0, 2400.0, 900.0, 1500.0), (7500.0, 3000.0, 900.0, 1500.0)]
# 동쪽 벽(x=W)의 문: (y 시작, 폭, 높이) 1층만
EAST_DOOR = (3000.0, 1000.0, 2100.0)

# ---- 대지와 주변
add("대지", box(-9000, -8000, -1500, 27000, 16000, -SLAB))
# 대지경계선: 곡선. '대지'의 아래 레이어지만 따로 연결한다(물려받은 '지형·대지'보다 자기 연결이 먼저다).
doc.Objects.AddCurve(rg.PolylineCurve([rg.Point3d(-2500, -2600, 0), rg.Point3d(14500, -2600, 0), rg.Point3d(14800, 10600, 0), rg.Point3d(-2500, 10800, 0), rg.Point3d(-2500, -2600, 0)]), attrs("대지::경계"))
add("주변", box(18000, 0, -SLAB, 24000, 9000, 9500))
add("주변::나무", rg.Sphere(rg.Point3d(-4000, 2000, 2800), 1800).ToBrep())
add("주변::나무", rg.Cylinder(rg.Circle(rg.Plane(rg.Point3d(-4000, 2000, -SLAB), rg.Vector3d.ZAxis), 150), 1600).ToBrep(True, True))

# ---- 기초: 땅속에 묻혀 있고 지붕보다 넓다. 위에서 보면 대지에 가려 한 줄도 그려지지 않는다(외곽선의 덩어리에 들면 안 된다).
add("구조::기초", box(-1500, -1500, -1000, W + 1500, D + 1500, -400))

# ---- 슬래브
stair_hole = box(900, 5200, H - SLAB - 10, 4400, 6400, H + 10)
add("구조::슬래브", box(0, 0, -SLAB, W, D, 0))
add("구조::슬래브", cut(box(0, 0, H - SLAB, W, D, H), [stair_hole]))
add("구조::슬래브", box(-600, -600, ROOF - SLAB, W + 600, D + 600, ROOF))
# 파라펫
add("구조::콘크리트 벽", cut(box(-600, -600, ROOF, W + 600, D + 600, ROOF + 600), [box(-400, -400, ROOF - 10, W + 400, D + 400, ROOF + 700)]))

# ---- 외벽: 구조체 + 단열 + 마감 (층마다)
for level in LEVELS:
    z0, z1 = level, level + H - SLAB
    holes_s = [box(x, -400, z0 + sill, x + w, T + 100, z0 + sill + h) for (x, w, sill, h) in SOUTH_WINDOWS]
    holes_e = []
    if level == 0.0:
        y, w, h = EAST_DOOR
        holes_e = [box(W - T - 100, y, z0, W + 400, y + w, z0 + h)]
    # 구조체
    add("구조::콘크리트 벽", cut(box(0, 0, z0, W, T, z1), holes_s))                 # 남
    add("구조::콘크리트 벽", box(0, D - T, z0, W, D, z1))                            # 북
    add("구조::콘크리트 벽", box(0, T, z0, T, D - T, z1))                            # 서
    add("구조::콘크리트 벽", cut(box(W - T, T, z0, W, D - T, z1), holes_e))          # 동
    # 단열과 마감은 슬래브 앞도 덮는다
    zi0, zi1 = level - SLAB, level + H - SLAB
    for name, a, b in (("외피::단열", 0.0, INS), ("외피::마감", INS, INS + FIN)):
        add(name, cut(box(-b, -b, zi0, W + b, -a, zi1), holes_s))                    # 남
        add(name, box(-b, D + a, zi0, W + b, D + b, zi1))                            # 북
        add(name, box(-b, -a, zi0, -a, D + a, zi1))                                  # 서
        add(name, cut(box(W + a, -a, zi0, W + b, D + a, zi1), holes_e))              # 동

# ---- 기둥(원형)과 곡면 벽: 1층
for x in (3000.0, 9000.0):
    add("구조::기둥", rg.Cylinder(rg.Circle(rg.Plane(rg.Point3d(x, 4000, 0), rg.Vector3d.ZAxis), 200), H - SLAB).ToBrep(True, True))
outer = rg.Arc(rg.Point3d(8000, 7800, 0), rg.Point3d(9100, 6500, 0), rg.Point3d(10800, 6000, 0)).ToNurbsCurve()
inner = rg.Arc(rg.Point3d(8150, 7800, 0), rg.Point3d(9200, 6630, 0), rg.Point3d(10800, 6150, 0)).ToNurbsCurve()
profile = rg.Curve.JoinCurves([outer, rg.LineCurve(outer.PointAtEnd, inner.PointAtEnd), inner, rg.LineCurve(inner.PointAtStart, outer.PointAtStart)], TOL)[0]
curved = rg.Extrusion.Create(profile, H - SLAB, True).ToBrep()
if curved.GetBoundingBox(True).Min.Z < -1:   # 곡선 방향에 따라 아래로 돌출될 수 있다
    curved.Transform(rg.Transform.Translation(0, 0, H - SLAB))
add("구조::콘크리트 벽", curved)

# ---- 내벽
# 조적벽(1층, x=6000), 문 구멍 하나
add("벽체::조적", cut(box(6000, T, 0, 6190, 5000, H - SLAB), [box(5900, 2000, 0, 6300, 2900, 2100)]))
# 건식벽(2층, x=4500)
add("벽체::건식벽", cut(box(4500, T, H, 4600, D - T, 2 * H - SLAB), [box(4400, 2500, H, 4700, 3400, H + 2100)]))

# ---- 창: 블록 정의 하나를 층마다, 창마다 쓴다(폭이 다르므로 정의는 둘)
def window_definition(name, w, h):
    existing = doc.InstanceDefinitions.Find(name)
    if existing is not None:
        return existing.Index
    f = 50.0  # 프레임 보이는 폭
    frame = cut(box(0, 0, 0, w, 120, h), [box(f, -10, f, w - f, 130, h - f)])
    mullion = box(w / 2 - 25, 20, f, w / 2 + 25, 100, h - f)
    glass = box(f, 50, f, w - f, 70, h - f)
    geometry = list(frame) + [mullion, glass]
    attributes = [attrs("창호::프레임") for _ in frame] + [attrs("창호::프레임"), attrs("창호::유리")]
    return doc.InstanceDefinitions.Add(name, "시험 모델의 창", rg.Point3d.Origin, geometry, attributes)

for level in LEVELS:
    for (x, w, sill, h) in SOUTH_WINDOWS:
        index = window_definition("창_%d" % int(w), w, h)
        # 블록 개체 자체는 '창호' 레이어에 둔다. 안의 개체는 각자의 레이어를 따른다.
        doc.Objects.AddInstanceObject(index, rg.Transform.Translation(x, 40, level + sill), attrs("창호"))

# ---- 문
y, w, h = EAST_DOOR
add("창호::문", box(W - 120, y, 0, W - 80, y + w, h))
add("창호::문", box(6075, 2000, 0, 6115, 2900, 2100))
# 열려 있는 문짝(2층 건식벽)
leaf = box(0, 0, 0, 900, 40, 2100)
leaf.Transform(rg.Transform.Rotation(math.radians(60), rg.Vector3d.ZAxis, rg.Point3d.Origin))
leaf.Transform(rg.Transform.Translation(4600, 2500, H))
add("창호::문", leaf)

# ---- 계단: 1층에서 2층으로, x 방향으로 올라간다
RISERS = 18
rise = H / RISERS
tread = 3400.0 / RISERS
for i in range(RISERS - 1):
    # 디딤판마다 솔리드 하나. 아래 단과 겹치게 해서 단면에서 한 덩어리가 되게 한다.
    add("계단", box(900 + i * tread, 5200, max(0.0, (i - 1) * rise), 900 + (i + 1.5) * tread, 6400, (i + 1) * rise))
# 난간: 기울어진 손스침 하나와 난간동자 몇 개
rail = rg.LineCurve(rg.Point3d(900, 5250, 900 + rise), rg.Point3d(900 + (RISERS - 1) * tread, 5250, 900 + H))
pipes = rg.Brep.CreatePipe(rail, 25, False, rg.PipeCapMode.Flat, True, TOL, 0.01)
add("계단::난간", list(pipes))
for i in range(0, RISERS - 1, 3):
    x = 900 + (i + 0.5) * tread
    add("계단::난간", rg.Cylinder(rg.Circle(rg.Plane(rg.Point3d(x, 5250, (i + 1) * rise), rg.Vector3d.ZAxis), 15), 900).ToBrep(True, True))

# ---- 가구: 탁자는 메시, 소파는 솔리드
table = rg.Mesh.CreateFromBox(rg.BoundingBox(2000, 1500, 700, 3600, 2400, 750), 1, 1, 1)
doc.Objects.AddMesh(table, attrs("가구"))
for (x, y) in ((2050, 1550), (3500, 1550), (2050, 2300), (3500, 2300)):
    leg = rg.Mesh.CreateFromBox(rg.BoundingBox(x, y, 0, x + 50, y + 50, 700), 1, 1, 1)
    doc.Objects.AddMesh(leg, attrs("가구"))
add("가구::소파", box(7500, 1000, 0, 9700, 1900, 420))
add("가구::소파", box(7500, 1000, 420, 9700, 1200, 850))

# ---- 열린 면: 문 위의 캐노피(두께 없는 면)
canopy = rg.NurbsSurface.CreateFromCorners(rg.Point3d(W + 130, 2700, 2400), rg.Point3d(W + 1400, 2700, 2300), rg.Point3d(W + 1400, 4300, 2300), rg.Point3d(W + 130, 4300, 2400))
doc.Objects.AddSurface(canopy, attrs("외피::마감"))

# ---- 분류하지 않을 것, 뺄 것
add("임시::매스", box(8000, 3000, H, 10000, 5000, H + 1200))
doc.Objects.AddCurve(rg.LineCurve(rg.Point3d(-3000, 4000, 0), rg.Point3d(W + 3000, 4000, 0)), attrs("참고선"))
doc.Objects.AddCurve(rg.LineCurve(rg.Point3d(6000, -3000, 0), rg.Point3d(6000, D + 3000, 0)), attrs("참고선"))

doc.Views.Redraw()
print("objects=%d layers=%d blocks=%d" % (doc.Objects.Count, doc.Layers.ActiveCount, doc.InstanceDefinitions.ActiveCount))
