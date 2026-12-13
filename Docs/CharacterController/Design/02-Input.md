# 02 — Input

## TickInput (what the sim sees)

Raw state per tick — the sim derives all semantics itself so that timing is measured in ticks and replays deterministically.

```csharp
struct TickInput {
    uint   ButtonsHeld;      // bitmask: buttons held at this tick
    uint   ButtonsLatched;   // bitmask: pressed at any point since last tick (catches sub-tick taps)
    sbyte  MoveX, MoveY;     // quantized move stick (-127..127)
    ushort CameraYaw;        // quantized 0..65535 → 0..360°
    short  CameraPitch;      // quantized
    byte   Flags;            // e.g. AimMode held
}
```

Target size ~10–16 bytes per tick (network-friendly).

### Logical buttons

`Jump, Dodge, LightAttack, HeavyAttack, Aim, Fire, LockOn, Interact, Ultimate, SkillSlot0..SkillSlotN` (N = configured total skill-bar slots across all pages).

Skill **pages are resolved before the sim**: the input layer maps *physical button + active page/modifier* → *logical skill-bar slot*. The sim only sees "SkillSlot6 pressed".

## Edge derivation (inside the sim)

Per button, from the previous tick's bitmask stored in `CharacterState.InputEdges`:

- **Pressed** = latched this tick and not held last tick (or latched-and-released within the tick).
- **Released** = held last tick, not held this tick.
- **HoldTicks** = consecutive ticks held (saturating counter).

Tap vs hold, charge attacks, and pause combos are all evaluated in ticks inside the sim (see 05 — Combo Graph).

## Input sources

```csharp
interface IInputSource { TickInput Sample(int tick); }
```

- `PlayerInputSource` — Unity **Input System** (extends the existing `Assets/InputSystem_Actions.inputactions`).
- `AIInputSource` — behaviour logic producing the same struct (see 12 — AI).
- `ReplayInputSource` — from recorded history (rollback, tests).

## Devices

- **Gamepad** (Xbox / PlayStation) and **Keyboard + Mouse** from the start.
- Camera input is read every rendered frame for smooth camera motion; only the value at tick time is written into `TickInput`.

## Rebinding & skill pages

- Full runtime rebinding via the Input System rebinding API; bindings persisted per player.
- Skill bar is **configurable**: default 4 skill buttons + 1 Ultimate, number of buttons per page configurable, **multiple pages** selected by holding a page modifier (e.g. `Alt` / gamepad shoulder) or cycling pages.
- Page selection and slot assignment are input-layer concerns; see 11 — Equipment & Skills for the skill-bar data model.
