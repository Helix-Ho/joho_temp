"""3dm에서 JOHO가 만든 것을 모두 빼고 모델만 남겨 다른 이름으로 저장한다. Rhino 안에서 exec로 부른다.

    이 파일을 exec 한 뒤 strip(doc)을 부른다(doc = 모델을 불러온 문서).

빼는 것: JOHO::… 레이어의 개체(단면, 도면)와 그 레이어, 레이아웃, 문서의 JOHO\\… 사용자 텍스트(JOHO\\site와 JOHO\\sun은 남긴다),
모델 레이어의 joho.* 사용자 문자열(분류 연결, 메모). 모델 개체와 레이어 구조는 그대로 둔다.
JOHO\\site는 모델에 든 대지(지형, 주변 건물)가 어디서 왔는지의 기록이라 모델과 함께 간다.
일조 분석의 결과(`일조 분석 <날짜>` 레이어)도 JOHO 아래가 아니라 모델로 남고, 그 기록인 JOHO\\sun이 함께 간다.
"""
import Rhino, System

def strip(doc):
    n = {"objects": 0, "layers": 0, "layouts": 0, "doc_keys": 0, "layer_keys": 0}
    joho = [l for l in doc.Layers if not l.IsDeleted and (l.FullPath == "JOHO" or l.FullPath.startswith("JOHO::"))]
    ids = set(l.Index for l in joho)
    settings = Rhino.DocObjects.ObjectEnumeratorSettings()
    settings.HiddenObjects = True; settings.LockedObjects = True; settings.IncludeLights = True; settings.NormalObjects = True
    settings.ActiveObjects = True; settings.ReferenceObjects = False
    for obj in list(doc.Objects.GetObjectList(settings)):
        if obj.Attributes.LayerIndex in ids:
            if doc.Objects.Delete(obj.Id, True): n["objects"] += 1
    for view in list(doc.Views.GetPageViews()):
        if view.Close(): n["layouts"] += 1
    for layer in sorted(joho, key=lambda l: -len(l.FullPath)):
        if doc.Layers.Purge(layer.Index, True): n["layers"] += 1
    strings = doc.Strings
    for i in reversed(range(strings.Count)):
        key = strings.GetKey(i)
        if key is not None and key.upper().startswith("JOHO") and key.upper() not in ("JOHO\\SITE", "JOHO\\SUN"):
            strings.Delete(key); n["doc_keys"] += 1
    for layer in doc.Layers:
        if layer.IsDeleted: continue
        keys = [k for k in (layer.GetUserStrings().AllKeys or []) if k.startswith("joho.")]
        for k in keys:
            layer.SetUserString(k, None); n["layer_keys"] += 1
    return n

# 부르는 쪽: doc에 A의 3dm을 불러온 뒤 strip(doc)을 부르고, 다른 이름으로 저장한다.
