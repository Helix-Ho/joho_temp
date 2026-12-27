"""3dm 파일 하나를 열지 않고 읽어 E2E 평가에 쓸 숫자를 뽑는다. Rhino 안에서 exec 한 뒤 stats(path)를 부른다.

돌려주는 것(dict): 모델 레이어와 개체 수·분류 연결, 단면 목록(이름·축척·옵션),
도면 레이어마다 자동 생성/덧그린 개체 수, 덧그린 것의 종류·글자 높이·치수 스타일·선종류 축척,
J 레이어 밖에 놓인 주기(모델 레이어의 문자·치수).
"""
import collections, json
import Rhino


def stats(path):
    f = Rhino.FileIO.File3dm.Read(path)
    layers = {}
    for l in f.AllLayers: layers[l.Index] = l
    out = {"model_layers": {}, "sections": [], "drawing_layers": {}, "added": {}, "off_layer_annotation": collections.Counter(), "layouts": 0}
    links = {}
    for l in layers.values():
        cls = l.GetUserString("joho.class")
        if cls: links[l.FullPath] = cls
    gen = collections.Counter(); add = collections.Counter(); model = collections.Counter()
    kinds = collections.Counter(); heights = collections.Counter(); dimstyles = collections.Counter(); ltscale = collections.Counter(); closed = collections.Counter()
    refs = {"grids": {}, "levels": {}}; sets = collections.Counter()
    styles = {}
    for s in f.AllDimStyles: styles[s.Id] = s.Name
    for o in f.Objects:
        a = o.Attributes; g = o.Geometry
        layer = layers.get(a.LayerIndex); path_ = layer.FullPath if layer else "?"
        kind = type(g).__name__
        if path_.startswith("JOHO::단면"):
            data = a.GetUserString("joho.section")
            if data:
                d = json.loads(data); out["sections"].append({k: d.get(k) for k in ("name", "scale", "opposite", "outline", "stairFill", "number", "sheetScale") if k in d})
            continue
        if path_.startswith("JOHO::축선") or path_.startswith("JOHO::레벨"):
            if isinstance(g, Rhino.Geometry.Curve):
                b = g.GetBoundingBox(True)
                if a.GetUserString("joho.grid"):
                    p0, p1 = g.PointAtStart, g.PointAtEnd
                    refs["grids"][a.GetUserString("joho.grid")] = [round(p0.X), round(p0.Y), round(p1.X), round(p1.Y)]
                if a.GetUserString("joho.level"): refs["levels"][a.GetUserString("joho.level")] = round(b.Min.Z)
            continue
        if path_.startswith("JOHO::도면"):
            j = path_.split("::")[-1]
            if a.GetUserString("joho.gen"): gen[j] += 1
            else:
                tag = a.GetUserString("joho.anno") or ""
                sets[tag.split(":", 1)[1] if ":" in tag else "(묶음 없음)"] += 1
                add[j] += 1; kinds[kind] += 1
                if isinstance(g, Rhino.Geometry.AnnotationBase):
                    heights[round(g.TextHeight * g.DimensionScale, 1)] += 1; dimstyles[styles.get(g.DimensionStyleId, "?")] += 1
                if a.LinetypeSource == Rhino.DocObjects.ObjectLinetypeSource.LinetypeFromObject or a.LinetypePatternScale != 1.0:
                    ltscale[round(a.LinetypePatternScale, 2)] += 1
            continue
        if path_ == "JOHO" or path_.startswith("JOHO::"): continue
        model[path_] += 1
        if isinstance(g, (Rhino.Geometry.AnnotationBase, Rhino.Geometry.TextDot)): out["off_layer_annotation"][path_ + " / " + kind] += 1
        if isinstance(g, (Rhino.Geometry.Brep, Rhino.Geometry.Extrusion)):
            solid = g.IsSolid
            closed["닫힘" if solid else "열림"] += 1
    out["model_layers"] = {p: {"objects": n, "class": links.get(p)} for p, n in sorted(model.items())}
    out["links"] = links
    out["solids"] = dict(closed)
    out["drawing_layers"] = {j: {"gen": gen.get(j, 0), "added": add.get(j, 0)} for j in sorted(set(gen) | set(add))}
    out["added"] = {"kinds": dict(kinds), "text_heights_model": {str(k): v for k, v in sorted(heights.items())}, "dimstyles": dict(dimstyles), "linetype_scales": {str(k): v for k, v in ltscale.items()}}
    out["off_layer_annotation"] = dict(out["off_layer_annotation"])
    out["refs"] = refs
    out["annotation_sets"] = dict(sets.most_common())
    out["doc_keys"] = [f.Strings.GetKey(i) for i in range(f.Strings.Count)][:30]
    return out
