"""해 도구 가운데 MCP로는 볼 수 없는 것을 Rhino 안에서 시험한다(미리보기, 임시 적용, 취소·실패, 저장, 되돌리기, 도우미가 없을 때, 패널, 일조 시간).

시험은 src/Joho.SunChecks에 있다. **비어 있는 새 문서**에서 떠 있는 Rhino(JOHO가 올라온 것)에 Rhino MCP의 run_python으로 실행한다:

    exec(open("/Users/helix/Desktop/AX_mvp/tools/check/sun_check.py").read(), {"OUT": "/…/폴더"})

일조 시간의 시험만 하려면 "HOURS": True를 함께 준다. 잰 숫자(알려진 답과의 차이, 수렴, 속도)는 OUT/hours.txt.

시작만 하고 돌아온다. 진행은 OUT/progress.log, 결과는 OUT/report.json(status가 passed여야 한다). 한 번 올린 어셈블리는 Rhino를 껐다 켜야 바뀐다.
"""
import os
import System

ROOT = "/Users/helix/Desktop/AX_mvp"
path = os.path.join(ROOT, "src/Joho.SunChecks/bin/Debug/net7.0/Joho.SunChecks.dll")
loaded = [a for a in System.AppDomain.CurrentDomain.GetAssemblies() if a.GetName().Name == "Joho.SunChecks"]
assembly = loaded[0] if loaded else System.Reflection.Assembly.LoadFrom(path)
print(assembly.GetType("Joho.Sun.Checks.SunCheckRunner").GetMethod("StartHours" if globals().get("HOURS") else "Start").Invoke(None, System.Array[System.Object]([globals()["OUT"]])))
