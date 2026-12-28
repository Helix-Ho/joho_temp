#!/bin/bash
# 문서를 모두 닫은 뒤(close_doc)에 부른다: Rhino에 정상 종료를 부탁하고 꺼질 때까지 기다린다. 강제로 끝내지 않는다.
sleep 4
osascript -e 'with timeout of 20 seconds' -e 'tell application id "com.mcneel.rhinoceros.8" to quit' -e 'end timeout' 2>&1
for i in $(seq 1 25); do sleep 2; pgrep -f "MacOS/Rhinoceros" >/dev/null || { echo closed; exit 0; }; done
echo "still running"; pgrep -fl "MacOS/Rhinoceros"; exit 1
