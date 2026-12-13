# 09 — Targeting & Camera

## Principles

- Target selection runs **inside the simulation**, in the Targeting phase (see 00).
- The camera itself is **not simulated**; only its yaw/pitch enter the sim via `TickInput` (see 02), so targeting replays deterministically on the server.
- Candidates are gathered from the sim's character list (never from PhysX trigger callbacks), iterated in **entity-id order**; score ties go to the lower entity id.
- Line-of-sight checks query **static geometry only** (see 01 — Physics world under rollback).

## Soft targeting (default, melee)

When an action starts (and optionally during its `Tracking` window), the sim picks the best target in a cone:

```
score = w_dir   * alignment(stick direction or camera forward, toTarget)
      + w_dist  * (1 - distance / maxRange)
      + w_last  * (target == lastHitTarget ? 1 : 0)   // stickiness; lastHitTarget in TargetingState
```

- Character **rotates toward the target** at the action's max turn rate (degrees per tick) during `Tracking`.
- **Lunge adaptation**: action motion (code curve / baked root motion) is scaled to reach the target, clamped to `[minScale, maxScale]` per action, and stopped by `StopOnTargetContact` / `StopAtLedge` (see 03).
- No valid target → attack follows stick direction, else camera forward.

## Hard lock-on (optional toggle)

- `LockOn` button toggles lock to a single target. Switching uses the latched **`TargetSwitch`** direction in `TickInput` (from right-stick flick / mouse flick, see 02).
- Overrides soft target selection; dodge and movement directions become target-relative.
- Camera frames player + target (Cinemachine target group).
- Breaks on distance / line-of-sight loss rules, evaluated in the Targeting phase.

## Ranged aiming

| Mode | Input | Aim |
|---|---|---|
| **Hip-fire** | Fire without Aim | Auto-aims at the soft target (NieR-pod style); falls back to camera forward |
| **Aimed** | Hold Aim | Over-the-shoulder camera, free crosshair aim; precise bone hits via client claims (see 07); aim IK on presenter |

Aim direction in aimed mode comes from `CameraYaw/Pitch` in `TickInput`.

## Camera

**Cinemachine 3** rigs (presentation only):

- Free-look orbit camera (exploration and default combat).
- Lock-on group framing camera.
- Over-the-shoulder aim camera.
- Optional combat feel: impulse-based camera shake driven by `SimEvent`s, local perfect-dodge effect.

Camera rotation is sampled every frame; the value at tick time is quantized into `TickInput`.
