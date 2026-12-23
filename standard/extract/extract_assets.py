"""표준도 DWG에서 도곽 블록과 해치 패턴을 뽑아 standard/assets.3dm 을 만든다.

Rhino 8 안에서 실행한다(ScriptEditor 또는 Rhino MCP):
    SRC, OUT 를 정한 뒤 이 파일을 exec 한다.

하는 일
- 블록 'joho_title_2206' 을 복사한다. 레이어는 표준 이름으로 바꾼다
  (0_JSTYLE_line → J-BORD-FORM, 0_JSTYLE_TEXT → J-BORD-TEXT; 색이 같다).
- 블록 안의 자리표시 글자(공사명 예시 세 줄)는 뺀다. 그 자리는 표제란 입력값이 채운다.
- 표준이 쓰는 해치 패턴을 복사한다.
"""
import Rhino
import Rhino.DocObjects as D
import Rhino.FileIO as F
import Rhino.Geometry as G
from System.Drawing import Color

TITLE_BLOCK = "joho_title_2206"
LAYER_MAP = {"0_JSTYLE_line": ("J-BORD-FORM", (255, 255, 255)), "0_JSTYLE_TEXT": ("J-BORD-TEXT", (0, 255, 0)), "0": ("J-BORD-FORM", (255, 255, 255))}
PLACEHOLDERS = {"신축공사", "######시설", "##시 ###동 #번지"}
HATCH_PATTERNS = ["User_45_100", "AR-CONC", "ANSI31", "EARTH"]


def run(src, out):
    hd = Rhino.RhinoDoc.CreateHeadless(None)
    if not F.FileDwg.Read(src, hd, F.FileDwgReadOptions()):
        raise Exception("DWG를 읽지 못함: " + src)
    od = Rhino.RhinoDoc.CreateHeadless(None)
    od.ModelUnitSystem = Rhino.UnitSystem.Millimeters
    layers = {}
    for name, rgb in set(LAYER_MAP.values()):
        l = D.Layer()
        l.Name = name
        l.Color = Color.FromArgb(*rgb)
        layers[name] = od.Layers.Add(l)

    idef = hd.InstanceDefinitions.Find(TITLE_BLOCK)
    if idef is None:
        raise Exception("블록이 없음: " + TITLE_BLOCK)
    geos, attrs, skipped, fonts = [], [], [], set()
    for ob in idef.GetObjects():
        g = ob.Geometry
        if isinstance(g, G.TextEntity):
            fonts.add(g.Font.FamilyName if g.Font else "?")
            if g.PlainText.strip() in PLACEHOLDERS:
                skipped.append(g.PlainText)
                continue
        src_layer = hd.Layers[ob.Attributes.LayerIndex].Name
        if src_layer not in LAYER_MAP:
            raise Exception("예상하지 못한 블록 레이어: " + src_layer)
        a = D.ObjectAttributes()
        a.LayerIndex = layers[LAYER_MAP[src_layer][0]]
        if isinstance(g, G.TextEntity):
            # 원본 글자는 원본 문서의 주석 스타일에 묶여 있어 그대로는 옮겨지지 않는다. 새로 만든다.
            t = G.TextEntity.Create(g.PlainText, g.Plane, od.DimStyles.Current, False, 0, 0)
            t.Font = g.Font
            t.TextHeight = g.TextHeight
            t.Justification = g.Justification
            t.DimensionScale = 1.0
            geos.append(t)
        elif isinstance(g, G.Hatch):
            h = g.Duplicate()
            h.PatternIndex = od.HatchPatterns.FindName("Solid").Index
            geos.append(h)
        else:
            geos.append(g.Duplicate())
        attrs.append(a)
    idx = od.InstanceDefinitions.Add(TITLE_BLOCK, "JOHO A3 도곽 (420x297mm)", G.Point3d.Origin, geos, attrs)
    if idx < 0:
        raise Exception("블록을 만들지 못함")

    copied = []
    for name in HATCH_PATTERNS:
        p = hd.HatchPatterns.FindName(name)
        if p is None:
            raise Exception("해치 패턴이 없음: " + name)
        q = D.HatchPattern()
        q.Name = p.Name
        q.Description = p.Description
        q.FillType = p.FillType
        for line in p.HatchLines:
            q.AddHatchLine(line)
        if od.HatchPatterns.Add(q) < 0:
            raise Exception("해치 패턴을 만들지 못함: " + name)
        copied.append("%s(%d줄)" % (name, len(list(p.HatchLines))))

    ok = od.Write3dmFile(out, F.FileWriteOptions())
    print("블록 개체 %d개, 뺀 글자 %s, 글꼴 %s" % (len(geos), skipped, sorted(fonts)))
    print("해치 패턴:", ", ".join(copied))
    print("저장:", ok, out)
    hd.Dispose()
    od.Dispose()


run(SRC, OUT)
