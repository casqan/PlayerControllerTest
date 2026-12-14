#!/usr/bin/env bash
# Runs Unity tests headless and prints a short summary.
# Usage: .claude/scripts/run-unity-tests.sh [EditMode|PlayMode] [test filter]
# The Unity Editor must be closed: it locks the project while open.
set -u
PLATFORM="${1:-EditMode}"
FILTER="${2:-}"
PROJECT="$(cd "$(dirname "$0")/../.." && pwd -W 2>/dev/null || pwd)"
UNITY="${UNITY_EXE:-/c/Program Files/Unity/Hub/Editor/6000.0.78f1/Editor/Unity.exe}"
OUT="$PROJECT/Logs/TestResults-$PLATFORM.xml"
LOG="$PROJECT/Logs/TestRun-$PLATFORM.log"

ARGS=(-batchmode -nographics -projectPath "$PROJECT" -runTests -testPlatform "$PLATFORM"
      -testResults "$OUT" -logFile "$LOG")
[ -n "$FILTER" ] && ARGS+=(-testFilter "$FILTER")

"$UNITY" "${ARGS[@]}"
CODE=$?

if [ -f "$OUT" ]; then
  grep -o '<test-run[^>]*>' "$OUT" | grep -oE '(result|total|passed|failed|skipped)="[^"]*"' | tr '\n' ' '; echo
  grep -B0 -A3 'result="Failed"' "$OUT" | grep -E 'fullname=|<message>' | sed -E 's/.*fullname="([^"]*)".*/FAILED: \1/; s/.*<message><!\[CDATA\[(.*)/  \1/' | head -60
else
  echo "No results file. Exit code $CODE. Is the Editor open, or did compilation fail? Last log lines:"
  grep -iE 'error|exception' "$LOG" | tail -30
fi
exit $CODE
