# 13 — Animation & Presentation

The presentation layer **reads** simulation state and **never writes** it.

## Motion source: baked root motion

The Animator never drives gameplay motion. Instead:

- **Baked root motion**: an editor tool samples each clip's root motion **once at import/bake time** into a per-tick curve (position + rotation deltas at 60 Hz) stored with the action. The sim reads this data deterministically.
- **Code curves** (fallback / design precision): e.g. "dodge: 6 m over 21 ticks, ease-out". Used where the clip has poor root motion or exact numbers are required.
- Baked curves can be **scaled** at runtime (lunge adaptation toward targets, see 09).

## Animation playback: Playables API

A custom runtime `PlayableGraph` per character (no Animator Controller state machine — composed movesets have open-ended clip sets):

| Layer | Content |
|---|---|
| Locomotion | 2D blend (speed / direction) from sim velocity; grounded/airborne poses |
| Action | Plays the clip referenced by the current `ActionDefinition`, **sampled at the action's elapsed sim time** (interpolated between ticks); crossfade on action change (blend length per action) |
| Upper body (Avatar Mask) | Flinch reactions, aim poses |
| Additive | Hit reactions, breathing, cosmetic hit-stop shake |

- Clips play with **root motion disabled** — motion comes from the sim.
- Cosmetic hit-stop (PvP victims) and local perfect-dodge slow-mo freeze/slow the graph and then **catch up** to sim time.

## IK: Animation Rigging

Unity **Animation Rigging** package (cosmetic only):

- Foot placement on slopes/steps.
- Aim IK (spine/arms) for over-the-shoulder ranged aiming.

## Render interpolation

The visual transform is interpolated between the last two simulated tick states using the tick accumulator alpha. Remote characters (M7) use snapshot interpolation.

## Effects

VFX, SFX, camera shake and hit sparks are driven by `SimEvent`s with **(tick, eventId) deduplication** (see 01).

## Ragdolls

- **Death only**: on death the presenter swaps the visual rig to a cosmetic ragdoll receiving the final impulse. The sim body stops participating in gameplay.
- Knockback/launch/knockdown are **animation-driven** (no partial ragdoll). Accepted trade-off.

## Bone colliders

The cosmetic rig carries **per-bone colliders** used only for client-side ranged hit detection (see 07).

## Character assets

Prototype uses humanoid rigs and clips from **Kevin Iglesias Human Animations** (`Assets/Kevin Iglesias/Human Animations`).
