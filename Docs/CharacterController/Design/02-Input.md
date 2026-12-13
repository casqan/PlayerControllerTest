# 02 — Input

## TickInput (what the sim sees)

Raw state per tick — the sim derives all semantics itself so that timing is measured in ticks and replays deterministically.

```csharp
struct TickInput {
    uint   ButtonsHeld;      // bitmask: buttons held at this tick
    uint   ButtonsLatched;   // bitmask: pressed at any point since last tick (catches sub-tick taps)
    uint   ButtonsReleasedLatched; // bitmask: released at any point since last tick (pressed+released within one tick)
    sbyte  MoveX, MoveY;     // quantized move stick (-127..127)
    ushort CameraYaw;        // quantized 0..65535 → 0..360°
    short  CameraPitch;      // quantized
    byte   TargetSwitch;     // latched: 0 = none, 1..4 = left/right/up/down (from right-stick flick / mouse)
}
```

Target size ~16 bytes per tick (network-friendly).

Rare, discrete requests that are not per-tick input (equip / socket changes) travel as tick-stamped **`SimCommand`s** next to `TickInput` and are recorded and replayed with it (see 11).

### Logical buttons

`Jump, Dodge, LightAttack, HeavyAttack, Aim, Fire, LockOn, Interact, Ultimate, SkillSlot0..SkillSlot7`

- **Hard cap: 8 `SkillSlotN` bits** across all skill-bar pages. Pages are resolved before the sim, so the cap is on assignable skill-bar slots in total.
- Aim mode is the held `Aim` button; there is no separate flag.
- **Sprint** has no button: holding `Dodge` after a dodge continues into sprint (a Hold intent, see below).
- Skill **pages are resolved before the sim**: the input layer maps *physical button + active page/modifier* → *logical skill-bar slot*. The sim only sees "SkillSlot6 pressed".

## Edge derivation (inside the sim)

Per button, from the previous tick's bitmask stored in `CharacterState.InputEdges`:

- **Pressed** = latched this tick and not held last tick.
- **Released** = held last tick and not held this tick, **or** pressed and released within this tick (`ButtonsReleasedLatched`). An intra-tick tap therefore produces both Pressed and Released.
- **HoldTicks** = consecutive ticks held (saturating counter).

### Tap and hold intents

If the current context (the current action's transitions, or the entry table) has a **Hold** transition for a button, its press is **not** turned into an intent immediately:

- Released before the hold threshold → a **Tap** intent at the release tick.
- Held to the threshold → a **Hold** intent at that tick.

If no hold transition exists for the button in context, the press becomes a **Press** intent at once. **Release** transitions produce **Release** intents. The buffer expiry (04) starts when the intent is created, not at the press.

### Same-tick conflicts

If several buttons produce intents on the same tick, the **higher tier wins**. On a tier tie, fixed priority applies: **Evade > Ultimate > Skill > Heavy > Light**.

Charge attacks, tap vs hold and pause combos are all evaluated in ticks inside the sim (see 05 — Combo Graph).

## Input sources

```csharp
interface IInputSource { TickInput Sample(int tick); }
```

- `PlayerInputSource` — Unity **Input System** (extends the existing `Assets/InputSystem_Actions.inputactions`).
- `AIInputSource` — server-only behaviour logic outside the sim, producing the same struct; its output is recorded like player input (see 12).
- `ReplayInputSource` — from recorded history (rollback, tests).

## Devices

- **Gamepad** (Xbox / PlayStation) and **Keyboard + Mouse** from the start.
- Camera input is read every rendered frame for smooth camera motion; only the value at tick time is written into `TickInput`.
- Target switching: right-stick flick (gamepad) or mouse flick is detected in the input layer and written as the latched `TargetSwitch` direction.

## Rebinding & skill pages

- Full runtime rebinding via the Input System rebinding API; bindings persisted per player.
- Skill bar is **configurable**: default 4 skill buttons + 1 Ultimate, number of buttons per page configurable, **multiple pages** selected by holding a page modifier (e.g. `Alt` / gamepad shoulder) or cycling pages — within the 8-slot total cap.
- Page selection and slot assignment are input-layer concerns; see 11 — Equipment & Skills for the skill-bar data model.
