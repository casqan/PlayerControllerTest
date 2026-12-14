#!/usr/bin/env node
// PostToolUse hook: checks C# files in the Game.Character.Sim assembly against
// the hard rules in AGENTS.md. A file belongs to the sim if the nearest .asmdef
// above it is named Game.Character.Sim. On a violation it exits 2, so Claude
// sees the report and fixes the file.
const fs = require("fs");
const path = require("path");

let input = "";
process.stdin.on("data", (c) => (input += c));
process.stdin.on("end", () => {
  let filePath;
  try {
    const data = JSON.parse(input);
    filePath = data.tool_input && (data.tool_input.file_path || data.tool_input.path);
  } catch {
    process.exit(0);
  }
  if (!filePath || !filePath.endsWith(".cs") || !fs.existsSync(filePath)) process.exit(0);
  if (nearestAsmdefName(path.dirname(filePath)) !== "Game.Character.Sim") process.exit(0);

  const rules = [
    [/\bTime\.(time|deltaTime|fixedDeltaTime|timeScale|frameCount|unscaledDeltaTime|unscaledTime|realtimeSinceStartup|fixedTime)\b/, "Rule 1: no Unity time; use the tick index and fixed dt"],
    [/\b(OnTrigger|OnCollision)(Enter|Stay|Exit)\b|\bOnAnimatorMove\b|\bOnAnimatorIK\b/, "Rule 4: no Unity callbacks that mutate gameplay"],
    [/:\s*(MonoBehaviour|ScriptableObject)\b/, "Rule 2/3: sim types are plain structs; no MonoBehaviour/ScriptableObject in the sim"],
    [/\bUnityEngine\.Random\b|\bnew\s+System\.Random\b|\bRandom\.(Range|value|insideUnitSphere|insideUnitCircle)\b/, "Rule 2: no hidden RNG state; RNG state must live in WorldState"],
    [/\b(Dictionary|HashSet)\s*</, "Rule 3/7: no managed collections in state and no Dictionary/HashSet iteration for results"],
    [/\bList\s*</, "Rule 3: fixed-size buffers only in state (check this List is not sim state)"],
    [/\busing\s+(UnityEditor|Game\.Character\.(Presentation|Input|Net|Editor|AI|Debug))\b/, "Assembly rule: Game.Character.Sim must not reference Presentation/Input/Net/Editor"],
    [/\bAnimator\b|\bGetBoneTransform\b/, "Rule 6: the Animator is cosmetic; gameplay never reads it"],
    [/\bstatic\s+(?!readonly\b|extern\b|class\b|partial\b|void\b|implicit\b|explicit\b|operator\b)[\w<>\[\],.?\s]+?\s+\w+\s*(=[^=>]|;)/, "Rule 2: no mutable static fields (use static readonly or const)"],
  ];

  const lines = fs.readFileSync(filePath, "utf8").split(/\r?\n/);
  const problems = [];
  lines.forEach((raw, i) => {
    const line = raw.replace(/\/\/.*$/, "");
    if (/sim-purity:\s*ignore/.test(raw)) return;
    for (const [re, msg] of rules) {
      if (re.test(line)) problems.push(`  line ${i + 1}: ${msg}\n    ${raw.trim()}`);
    }
  });

  if (problems.length) {
    process.stderr.write(
      `Sim purity check failed for ${filePath} (AGENTS.md hard rules):\n${problems.join("\n")}\n` +
        `Fix these, or if a line is a deliberate, agreed exception add the comment "// sim-purity: ignore" to it.\n`
    );
    process.exit(2);
  }
  process.exit(0);
});

function nearestAsmdefName(dir) {
  for (let d = dir; ; d = path.dirname(d)) {
    let entries = [];
    try { entries = fs.readdirSync(d); } catch { return null; }
    const asmdef = entries.find((f) => f.endsWith(".asmdef"));
    if (asmdef) {
      try { return JSON.parse(fs.readFileSync(path.join(d, asmdef), "utf8")).name; } catch { return null; }
    }
    if (path.basename(d).toLowerCase() === "assets" || path.dirname(d) === d) return null;
  }
}
