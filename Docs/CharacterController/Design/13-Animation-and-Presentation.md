# 13 — Animation & Presentation

The presentation layer **reads** simulation state and **never writes** it.

## Motion source: code curves first

The Animator never drives gameplay motion. Instead:

- **Code curves** (primary, from M2): authored distance/time curves on the `ActionDefinition` (e.g. "dodge: 6 m over 21 ticks, ease-out"), or an `AnimationCurve`. The Kevin Iglesias `Male/Combat` clips are **in-place** (148 of 1,502 FBX files have root motion, none in Combat), so code curves are the default for combat actions.
- **Baked root motion** (optional): for clips that do have root motion, an editor tool samples the clip **once at bake time** into a per-tick curve (position + rotation deltas at 60 Hz) stored with the action. The sim reads it deterministically.
- Both can be **scaled** at runtime (lunge adaptation toward targets, see 09).

## Animation playback: Playables API

A custom runtime `PlayableGraph` per character (no Animator Controller state machine — composed movesets have open-ended clip sets):

| Layer | Content |
|---|---|
| Locomotion | 2D blend (speed / direction) from sim velocity; grounded/airborne poses |
| Action | Plays the clip referenced by the current action, **sampled at the action's elapsed sim time** (interpolated between ticks); crossfade on action change (blend length per action) |
| Upper body (Avatar Mask) | Flinch reactions (cosmetic, not a sim action), aim poses |
| Additive | Hit reactions, breathing, cosmetic hit-stop shake |

- Clips play with **root motion disabled** — motion comes from the sim.
- **Mispredicted action**: when a rollback changes the current action retroactively, the presenter **crossfades over 4 frames** to the corrected action at the corrected action tick (no snap, no rewind).
- **Cosmetic freezes** (PvP victim hit-stop, local perfect-dodge slow-mo) hold the **pose and the interpolated root transform together**, then both catch up to sim time. This prevents foot sliding during knockback that starts after the freeze.

## IK: Animation Rigging

Unity **Animation Rigging** package (cosmetic only):

- Foot placement on slopes/steps.
- Aim IK (spine/arms) for over-the-shoulder ranged aiming.

Integration: the rig is **injected into our `PlayableGraph`** (`RigBuilder.Build(graph)`), and the graph is **evaluated manually**, so the presenter owns the evaluation order (locomotion/action → rig → output). `RigBuilder` does not run its own graph.

## Render interpolation

- **Own character**: the visual transform is interpolated between the last two simulated tick states using the tick accumulator alpha.
- **Remote characters (M7)**: snapshot interpolation of the **presentation subset** (position, yaw, action id, action tick, reaction tier, HP fraction, time scale; see 01). The action layer is sampled from the replicated action id and action tick.

## Effects

VFX, SFX, camera shake and hit sparks are driven by `SimEvent`s. The presenter keeps a per-tick event set for the rollback window and **diffs** it after each replay (see 01): new events play, vanished cancellable events stop.

## Cosmetic props

The presenter moves a kinematic proxy capsule along each rendered character to shove cosmetic rigidbody props, and applies `AddExplosionForce` on explosion events. Cosmetic props never affect gameplay (see 06).

## Ragdolls

- **Death only**: on death the presenter swaps the visual rig to a cosmetic ragdoll receiving the final impulse. The sim body stops participating in gameplay.
- Knockback/launch/knockdown are **animation-driven** (no partial ragdoll). Accepted trade-off.

## Bone colliders

The cosmetic rig carries **per-bone colliders** used only for client-side ranged hit **claims** (see 07). The sim never queries them.

## Character assets

Prototype uses humanoid rigs and clips from **Kevin Iglesias Human Animations** (`Assets/Kevin Iglesias/Human Animations`).
