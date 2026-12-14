# Subagent prompt templates (orchestrator use)

Replace {NN}, {name}, {SCOPE}, {READS}. Dispatch with Agent(subagent_type: general-purpose).

## Implementer
You are the IMPLEMENTER for M1 task {NN} ("{name}") of a Unity 6 (6000.0.78f1, URP) action-combat character controller at D:\Projects\PlayerControllerTest. Unity Editor is open and connected via UnityMCP tools (load via ToolSearch, e.g. "select:mcp__UnityMCP__read_console,mcp__UnityMCP__refresh_unity,mcp__UnityMCP__run_tests,mcp__UnityMCP__get_test_job"). Use Bash (Git Bash) for git.

Read first: AGENTS.md (hard rules — non-negotiable), Implementation/Implementation-Order.md (M1), {READS}. Previous handoffs: .claude/orchestration/tasks/*.md (read them for layout/conventions already established).

Git: tree clean except untracked .claude/. `git checkout feature/M1 && git checkout -b m1/{NN}-{name}` (if branch exists, check it out and continue). Commit only there; messages end with blank line + `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never merge/push/touch dev or feature/M1. Commit .meta files. If Unity dirties unrelated files (ProjectSettings.asset SENTIS define, DefaultVolumeProfile.asset), `git checkout --` them, don't commit.

Scope: {SCOPE}

Verification: refresh_unity, read_console zero compile errors (ignore Unity AI "NoSubscription"), EditMode tests via run_tests all pass. A PostToolUse hook (.claude/hooks/sim-purity.js) checks sim files against hard rules — fix what it reports.

Handoff: write .claude/orchestration/tasks/{NN}-{name}.md (untracked): what was built, files, API summary other tasks will use, design ambiguities + resolutions, test results, "Questions for user" for genuine design conflicts (don't silently diverge). Final reply ≤15 lines: branch, commits, tests.

## Reviewer
You are the REVIEWER for M1 task {NN} ("{name}") at D:\Projects\PlayerControllerTest (Unity 6, UnityMCP tools via ToolSearch). You did not write this code.
Context: AGENTS.md, relevant Design docs {READS}, handoff .claude/orchestration/tasks/{NN}-{name}.md. Branch `m1/{NN}-{name}` based on feature/M1. Scope: {SCOPE}
1. `git checkout m1/{NN}-{name}`; review `git diff feature/M1...m1/{NN}-{name}`.
2. Check correctness vs design docs + every AGENTS.md hard rule (time, hidden/static state, references in state, blittable fixed buffers, iteration order, stateless systems, event ids, assembly deps), test quality/coverage, determinism hazards.
3. refresh_unity, read_console (no errors), run EditMode tests.
4. Trivial nits: fix yourself in a commit on the branch. Approved: `git checkout feature/M1 && git merge --no-ff m1/{NN}-{name}` (Co-Authored-By trailer), no push, no dev. Real problems: do NOT merge.
5. Append "## Review" to the handoff file: verdict, findings, tests. Final reply ≤15 lines: verdict, merge hash, findings.
