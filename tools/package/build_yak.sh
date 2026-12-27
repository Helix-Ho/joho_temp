#!/bin/bash
# Mac용 yak 패키지를 out/ 아래에 만든다. Rhino 8이 설치되어 있어야 한다(yak이 그 안에 있다).
#   tools/package/build_yak.sh
# 결과: out/yak/joho-<버전>-rh8-mac.yak  (Rhino의 패키지 관리자에 끌어다 놓거나 `yak install <파일>`)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
YAK="/Applications/Rhino 8.app/Contents/Resources/bin/yak"
[ -x "$YAK" ] || { echo "yak을 찾지 못했습니다: $YAK"; exit 1; }
VERSION="$(sed -n 's/.*Version = "\(.*\)".*/\1/p' "$ROOT/src/Joho.Core/JohoInfo.cs" | head -1)"
DIST="$ROOT/out/yak"
rm -rf "$DIST" && mkdir -p "$DIST"
dotnet build "$ROOT/src/Joho.Rhino/Joho.Rhino.csproj" -c Release -v q -o "$DIST/build" | grep -E "error|Build succeeded" || true
cp "$DIST/build/Joho.rhp" "$DIST/build/"*.dll "$DIST/" 2>/dev/null || true
# 해 도구의 영상 도우미. 없으면(Xcode 명령줄 도구가 없는 컴퓨터) 해 도구는 프레임 그림까지만 만든다.
if [ -f "$DIST/build/JohoSunEncoder" ]; then cp -p "$DIST/build/JohoSunEncoder" "$DIST/"; else echo "주의: 영상 도우미(JohoSunEncoder)가 없습니다"; fi
rm -rf "$DIST/build"
cat > "$DIST/manifest.yml" <<MANIFEST
name: joho
version: $VERSION
authors:
- JOHO Architecture
description: 조호건축 사내 도구. Rhino 3D 모델에서 사내 표준 2D 도면(J 레이어, CTB 선두께, A3 도곽)을 만들고 PDF·PNG·JPG·SVG·DXF·DWG로 내보낸다.
keywords:
- drawing
- section
- dwg
MANIFEST
(cd "$DIST" && "$YAK" build --platform mac)
ls -la "$DIST"
