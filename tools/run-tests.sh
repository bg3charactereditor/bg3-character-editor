#!/bin/bash
# Runs the BG3 Character Editor test suite by category.
#   tools/run-tests.sh core      fast set for every build (Category=Core)
#   tools/run-tests.sh release   heavy combination / soak runs (Category=Release)
#   tools/run-tests.sh all       core + release
# Each test class runs in its own process, because the Avalonia headless UI test classes each call
# AppBuilder.SetupWithoutStarting() and fail with "Setup was already called" when they share a process.
# Plain equivalents (one process, so the UI classes fail): dotnet test --filter Category=Core
# Sample saves: the suite expects the testing-tools sample saves under /tmp (see docs/TEST-SUITE.md).
set -u
SET="${1:-core}"
case "$SET" in
  core) FILTER='Category=Core' ;;
  release) FILTER='Category=Release' ;;
  all) FILTER='' ;;
  *) echo "usage: $0 core|release|all"; exit 2 ;;
esac
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
dotnet build -c Release tests/Bg3Editor.Tests/Bg3Editor.Tests.csproj >/dev/null || { echo "build failed"; exit 3; }
cd tests/Bg3Editor.Tests
if [ -n "$FILTER" ]; then F=(--filter "$FILTER"); else F=(); fi
LIST=$(dotnet test -c Release --no-build "${F[@]}" --list-tests 2>/dev/null | sed -n '/following Tests are available/,$p' | tail -n +2 | sed 's/^ *//' | grep .)
CLASSES=$(echo "$LIST" | sed -E 's/\(.*$//' | awk -F. '{print $(NF-1)}' | sort -u)
echo "$SET: $(echo "$LIST" | wc -l) tests in $(echo "$CLASSES" | wc -l) classes"
pass=0; fail=0; skip=0; bad=0
start=$(date +%s)
for c in $CLASSES; do
  if [ -n "$FILTER" ]; then CF="FullyQualifiedName~$c.&($FILTER)"; else CF="FullyQualifiedName~$c."; fi
  log=$(dotnet test -c Release --no-build --filter "$CF" 2>&1)
  p=$(echo "$log" | grep -oE 'Passed: +[0-9]+' | tail -1 | grep -oE '[0-9]+$'); f=$(echo "$log" | grep -oE 'Failed: +[0-9]+' | tail -1 | grep -oE '[0-9]+$'); s=$(echo "$log" | grep -oE 'Skipped: +[0-9]+' | tail -1 | grep -oE '[0-9]+$')
  pass=$((pass + ${p:-0})); fail=$((fail + ${f:-0})); skip=$((skip + ${s:-0}))
  if [ -z "$p" ] || [ "${f:-0}" != 0 ]; then bad=$((bad+1)); echo "$c: FAILED"; echo "$log" | grep -E '\[FAIL\]' ; else echo "$c: $p passed"; fi
done
echo "$SET done in $(( $(date +%s) - start )) s: $pass passed, $fail failed, $skip skipped"
[ $fail -eq 0 ] && [ $bad -eq 0 ]
