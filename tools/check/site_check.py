"""대지 도구의 엔진과 서비스를 Rhino 안에서 시험한다(꾸민 자료, 네트워크 없음, 창 없는 문서).

시험은 src/Joho.SiteChecks(AHA 0.1.1의 topo/checks/native에서 옮긴 것과 서비스 시험)에 있다. 열린 문서는 건드리지 않는다.
떠 있는 Rhino(JOHO가 올라온 것)에서 Rhino MCP의 run_python으로 실행한다:

    exec(open("/Users/helix/Desktop/AX_mvp/tools/check/site_check.py").read(), {"SELECT": "All", "OUT": "/…/폴더"})

시작만 하고 돌아온다. 진행은 OUT 아래 latest.txt가 가리키는 폴더의 progress.log, 결과는 report.json(status가 passed여야 한다).
SELECT에는 "Service", "Panel", "XY", "Contour"처럼 묶음 하나를 줄 수도 있다. 한 번 올린 어셈블리는 Rhino를 껐다 켜야 바뀐다.
"""
import os
import System

ROOT = "/Users/helix/Desktop/AX_mvp"
path = os.path.join(ROOT, "src/Joho.SiteChecks/bin/Debug/net7.0/Joho.SiteChecks.dll")
loaded = [a for a in System.AppDomain.CurrentDomain.GetAssemblies() if a.GetName().Name == "Joho.SiteChecks"]
assembly = loaded[0] if loaded else System.Reflection.Assembly.LoadFrom(path)
runner = assembly.GetType("Joho.Site.Checks.SurfaceCheckRunner")
args = System.Array[System.Object]([globals().get("SELECT", "All"), globals()["OUT"]])
print(runner.GetMethod("Start").Invoke(None, args))
