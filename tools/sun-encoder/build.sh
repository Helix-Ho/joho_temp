#!/bin/bash
# 해 도구의 영상 도우미를 만든다(Mac). 플러그인을 빌드할 때 저절로 돈다(Joho.Rhino.csproj).
#   tools/sun-encoder/build.sh <놓을 폴더>
# Swift 컴파일러가 없는 컴퓨터에서는 아무것도 만들지 않고 0으로 끝난다: 도우미가 없으면 해 도구는 프레임 그림까지만 만든다.
OUT="${1:?놓을 폴더}/JohoSunEncoder"
SRC="$(cd "$(dirname "$0")" && pwd)/main.swift"
skip() { echo "영상 도우미를 만들지 않았습니다: $1"; exit 0; }
[ "$(uname)" = Darwin ] || skip "Mac이 아닙니다"
# /usr/bin/swiftc는 개발 도구가 없어도 있고, 부르면 설치 창을 띄운다. 그래서 먼저 xcode-select에 묻는다.
xcode-select -p >/dev/null 2>&1 || skip "Xcode 명령줄 도구가 없습니다"
SWIFTC="$(xcrun --find swiftc 2>/dev/null)" || skip "swiftc가 없습니다"
SDK="$(xcrun --sdk macosx --show-sdk-path 2>/dev/null)" || skip "macOS SDK가 없습니다"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
MADE=()
# 이 SDK에는 macOS 12용 Intel 호환 라이브러리가 없어 Intel은 13부터다.
for TARGET in arm64:12.0 x86_64:13.0; do
  ARCH="${TARGET%%:*}"
  "$SWIFTC" -sdk "$SDK" -O -swift-version 5 -suppress-warnings -target "$ARCH-apple-macos${TARGET##*:}" "$SRC" -o "$WORK/$ARCH" 2>"$WORK/$ARCH.log" && MADE+=("$WORK/$ARCH")
done
[ ${#MADE[@]} -gt 0 ] || { cat "$WORK"/*.log; skip "컴파일하지 못했습니다"; }
mkdir -p "$(dirname "$OUT")"
lipo -create "${MADE[@]}" -output "$WORK/both" && mv -f "$WORK/both" "$OUT" && chmod +x "$OUT" || skip "실행 파일을 놓지 못했습니다"
echo "영상 도우미: $OUT ($(lipo -archs "$OUT"))"
