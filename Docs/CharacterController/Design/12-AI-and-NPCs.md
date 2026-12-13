# 12 — AI & NPCs

## One shared core

Players and NPCs run the **same `CharacterSimulation` core**. The only difference is the **input source**:

| Character | Input source |
|---|---|
| Player | `PlayerInputSource` (Input System → `TickInput`) |
| NPC | `AIInputSource` (behaviour logic → the same `TickInput`: move vector, look yaw, button intents) |

NPCs therefore get movesets, combo graph, poise, knockback, resources, time scale, hit-stop and perfect-dodge interactions for free.

## Navigation

The **AI Navigation** package (`com.unity.ai.navigation`, already installed) is used **only for path queries** (`NavMesh.CalculatePath`) by the AI. The NPC is moved by the sim/KCC motor, never by a `NavMeshAgent`.

## AI rules

- AI decisions must be deterministic w.r.t. sim state if they run on the server (the server owns NPCs; clients interpolate them in M7).
- AI may read action phases (`Startup/Active/Recovery`) to time its own attacks and reactions.

## Prototype content

- **Training dummy** — no AI; configurable poise, mass, infinite or regenerating health; used for juggle/knockback tuning.
- **Basic melee enemy** — `AIInputSource` that chases (path query), attacks with telegraphed moves (to practise perfect dodges), and can be knocked around.

## Future

A lightweight sim variant for swarm/filler enemies (no KCC, simplified movement, reduced reaction tiers) will be considered **only when MMO-scale counts demand it**.
