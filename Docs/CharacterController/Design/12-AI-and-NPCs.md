# 12 — AI & NPCs

## One shared core

Players and NPCs run the **same character simulation core**. The only difference is the **input source**:

| Character | Input source |
|---|---|
| Player | `PlayerInputSource` (Input System → `TickInput`) |
| NPC | `AIInputSource` (behaviour logic → the same `TickInput`: move vector, look yaw, button intents) |

NPCs therefore get movesets, combo graph, poise, knockback, resources, time scale, hit-stop and perfect-dodge interactions for free.

## Where AI runs

- AI runs **outside the sim**, as an `IInputSource`, **only on the server** (the server owns NPCs; clients interpolate them, see 01).
- Each tick the AI reads sim state (read-only) and produces a `TickInput`. That output is **recorded in the input history** exactly like player input, so a rollback **replays the recorded AI input** instead of re-running the AI.
- AI state (perception, aggro, current behaviour, path) is **not sim state**: it is never snapshotted, hashed or rolled back. This keeps rule 2 (no hidden *sim* state) intact.
- AI decisions do not need to be deterministic; only their recorded output must be replayed faithfully.

## Navigation

The **AI Navigation** package (`com.unity.ai.navigation`, already installed) is used **only for path queries** (`NavMesh.CalculatePath`) by the AI. NavMesh queries never run inside the sim. The NPC is moved by the sim/KCC motor, never by a `NavMeshAgent`.

## AI rules

- AI may read action phases (`Startup/Active/Recovery`) to time its own attacks and reactions.
- AI uses the same `TickInput` budget as players (no direct state writes, no extra privileges).

## Prototype content

- **Training dummy** — no AI; configurable poise, mass, Health pool with optional regen (or very high max); used for juggle/knockback tuning.
- **Basic melee enemy** — `AIInputSource` that chases (path query), attacks with telegraphed moves (to practise perfect dodges), and can be knocked around.
- **Stress scene (M4)** — 100 basic enemies to measure the server sim budget (see 01 — Rollback budget).

## Future

A lightweight sim variant for swarm/filler enemies (no KCC, simplified movement, reduced reaction tiers) will be considered **only when MMO-scale counts demand it**, i.e. if the M4 stress scene misses the 5 ms budget.
