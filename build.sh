#!/usr/bin/env bash
# Build with Windows' own .NET 4 C# compiler, from WSL.
#   ./build.sh          -> bin/er-build-bot.exe
#   ./build.sh test     -> builds bin/tests-<pid>.exe, runs it (exit code = failures), deletes it
#   ./build.sh probe    -> bin/offset-probe.exe
#   ./build.sh release [version] -> bin/er-build-bot-<version>.zip (exe, example config, README, LICENSE)
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p bin
mode="${1:-main}"
win() { wslpath -w "$1"; }

csc() { # csc <out.exe> <files...>
  local out="$1"; shift
  local args="/nologo /optimize /platform:x64 /r:System.Web.Extensions.dll /out:'$(win "$out")'"
  if [ -f data/names.json ]; then args="$args /resource:'$(win data/names.json)',names.json"; fi
  for f in "$@"; do args="$args '$(win "$f")'"; done
  powershell.exe -NoProfile -Command "& \"\$env:WINDIR\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe\" $args; exit \$LASTEXITCODE" | tr -d '\r'
}

case "$mode" in
  main)  csc bin/er-build-bot.exe src/*.cs
         [ -f config.example.ini ] && cp config.example.ini bin/ ;;
  test)
    files=(); for f in src/*.cs; do [ "$f" = src/Program.cs ] || files+=("$f"); done
    exe="bin/tests-$$.exe"   # per run, so parallel runs don't fight over a locked exe
    trap 'rm -f "$exe"' EXIT
    csc "$exe" "${files[@]}" tests/*.cs
    powershell.exe -NoProfile -Command "Set-Location '$(win .)'; & '$(win "$exe")'; exit \$LASTEXITCODE" | tr -d '\r' ;;
  probe) csc bin/offset-probe.exe src/Mem.cs probes/OffsetProbe.cs ;;
  release)
    version="${2:-$(git describe --tags --always)}"
    csc bin/er-build-bot.exe src/*.cs
    stage="$(mktemp -d)"; trap 'rm -rf "$stage"' EXIT
    cp bin/er-build-bot.exe config.example.ini README.md LICENSE "$stage/"
    rm -f "bin/er-build-bot-$version.zip"
    (cd "$stage" && zip -q -X "$OLDPWD/bin/er-build-bot-$version.zip" er-build-bot.exe config.example.ini README.md LICENSE)
    echo "bin/er-build-bot-$version.zip" ;;
  *) echo "usage: $0 [main|test|probe|release [version]]" >&2; exit 2 ;;
esac
