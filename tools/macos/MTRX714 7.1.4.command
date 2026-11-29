#!/bin/zsh
set -eu

root=${0:A:h}
app="MTRX714-Spatial.app"
if [[ ${1:-} == --original ]]; then
    app="MTRX714.app"
fi
player="$root/$app/Contents/MacOS/WwiseUpmix"
source="$root/MTRX714 Support/ApplicationOutput.m"
log="$HOME/Library/Logs/DefaultCompany/WwiseUpmix/Player-714.log"
build=$(/usr/bin/mktemp -d "${TMPDIR:-/tmp}/mtrx714.XXXXXXXX")
trap '/bin/rm -f "$build/ApplicationOutput.dylib"; /bin/rmdir "$build"' EXIT

/usr/bin/clang -fobjc-arc -dynamiclib -arch arm64 -Wall -Wextra -Werror -O2 \
    "$source" -o "$build/ApplicationOutput.dylib" \
    -framework AVFAudio -framework CoreAudio -framework AudioUnit \
    -framework CoreFoundation -framework Foundation

/bin/mkdir -p "${log:h}"
DYLD_INSERT_LIBRARIES="$build/ApplicationOutput.dylib" "$player" -logFile "$log"
