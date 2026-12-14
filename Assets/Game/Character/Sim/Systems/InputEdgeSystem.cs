using System;
using System.Runtime.InteropServices;

namespace Game.Character.Sim
{
    /// <summary>Bit helpers for <see cref="InputButton"/> masks.</summary>
    public static class InputButtons
    {
        /// <summary>Mask of every logical button defined in <see cref="InputButton"/>.</summary>
        public const uint AllMask = (1u << TickInput.ButtonCount) - 1u;

        /// <summary>Bit index (0..31) of a single-bit <paramref name="button"/>. Throws for None / multi-bit values.</summary>
        public static int BitIndex(InputButton button)
        {
            uint v = (uint)button;
            if (v == 0 || (v & (v - 1)) != 0)
                throw new ArgumentException($"{button} is not a single button.", nameof(button));
            int i = 0;
            while ((v & 1u) == 0)
            {
                v >>= 1;
                i++;
            }

            return i;
        }

        public static InputButton FromBitIndex(int index) => (InputButton)(1u << index);
    }

    /// <summary>
    /// Per-tick, per-entity context for intent creation (Design/02 "Tap and hold intents"): which buttons have a Hold
    /// or Release transition in the current context (the current action's transitions, or the entry table). Built
    /// each tick by the caller from the combo graph (M2); transient, never stored in state. <c>default</c> = no Hold
    /// and no Release transitions anywhere, so every press becomes a Press intent (the M1 behaviour).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct IntentContext
    {
        /// <summary>Buttons with a Hold transition in context: their presses resolve into Tap or Hold.</summary>
        public uint HoldMask;
        /// <summary>Buttons with a Release transition in context: their releases produce Release intents.</summary>
        public uint ReleaseMask;
        /// <summary>Hold threshold per button bit, world ticks; 0 = use <see cref="InputTuning.DefaultHoldThresholdTicks"/>.</summary>
        public fixed ushort HoldThresholdTicks[InputEdgeState.MaxButtons];

        public static IntentContext None => default;

        /// <summary>Mark <paramref name="button"/> as having a Hold transition (threshold 0 = tuning default).</summary>
        public void SetHold(InputButton button, int thresholdTicks = 0)
        {
            HoldMask |= (uint)button;
            HoldThresholdTicks[InputButtons.BitIndex(button)] = (ushort)Math.Max(0, Math.Min(thresholdTicks, ushort.MaxValue));
        }

        public void SetRelease(InputButton button) => ReleaseMask |= (uint)button;
    }

    /// <summary>
    /// Edges phase (Design/02): derives Pressed / Released / HoldTicks from the raw <see cref="TickInput"/> bits and the
    /// previous tick's held mask in <see cref="CharacterState.InputEdges"/>, then creates Press / Tap / Hold / Release
    /// intents. Stateless; all state lives in <see cref="InputEdgeState"/>, so replays reproduce the same intents.
    /// Hold counting is in world ticks (physical holding continues through hit-stop).
    /// </summary>
    public static unsafe class InputEdgeSystem
    {
        /// <summary>Run the Edges phase for one character.</summary>
        public static void Tick(ref CharacterState c, in TickInput input, in IntentContext context, in InputTuning tuning)
        {
            Tick(ref c.InputEdges, input, context, tuning);
        }

        public static void Tick(ref InputEdgeState s, in TickInput input, in IntentContext context, in InputTuning tuning)
        {
            uint mask = InputButtons.AllMask;
            uint prev = s.PreviousHeld & mask;
            uint held = input.ButtonsHeld & mask;
            uint latched = input.ButtonsLatched & mask;
            uint relLatched = input.ButtonsReleasedLatched & mask;

            // Re-press: held last tick, released and pressed again within this tick, held now. Rare at 60 Hz, but the
            // latches can report it; treat it as a release of the old hold followed by a new press.
            uint rePress = prev & held & latched & relLatched;

            // Pressed = latched this tick and not held last tick. A held-but-not-latched rising edge (a source that
            // does not latch) is still a press, so a missing latch never loses one.
            uint pressed = ((latched | held) & ~prev) | rePress;

            // Released = held last tick and not held now, or pressed and released within this tick (intra-tick tap).
            uint intraTap = latched & relLatched & ~held & ~prev;
            uint released = (prev & ~held) | intraTap | rePress;

            // A release that ends an earlier press (not the tap of a new press this tick).
            uint releasedOld = (prev & ~held) | rePress;

            uint press = 0, tap = 0, hold = 0;
            uint pending = s.PendingTapHold & mask;

            // 1) Pending tap/hold presses that were released this tick, before reaching the threshold → Tap.
            uint resolvedTap = pending & releasedOld;
            tap |= resolvedTap;
            pending &= ~resolvedTap;

            // 2) Hold counters.
            for (int i = 0; i < TickInput.ButtonCount; i++)
            {
                uint bit = 1u << i;
                if ((held & bit) == 0) s.HoldTicks[i] = 0;
                else if ((pressed & bit) != 0) s.HoldTicks[i] = 1;
                else if (s.HoldTicks[i] < ushort.MaxValue) s.HoldTicks[i]++;
            }

            // 3) New presses.
            uint holdCtx = context.HoldMask & mask;
            press |= pressed & ~holdCtx;

            uint newHoldPresses = pressed & holdCtx;
            // Intra-tick tap of a button with a Hold transition → Tap at once (released before any threshold).
            tap |= newHoldPresses & intraTap;
            newHoldPresses &= ~intraTap;
            for (int i = 0; i < TickInput.ButtonCount; i++)
            {
                uint bit = 1u << i;
                if ((newHoldPresses & bit) == 0) continue;
                int threshold = context.HoldThresholdTicks[i];
                if (threshold <= 0) threshold = tuning.DefaultHoldThresholdTicks;
                if (threshold <= 0) threshold = 1;
                s.PendingHoldThreshold[i] = (ushort)threshold;
                pending |= bit;
            }

            // 4) Pending presses held to their threshold → Hold (checked on the press tick too, for threshold 1).
            for (int i = 0; i < TickInput.ButtonCount; i++)
            {
                uint bit = 1u << i;
                if ((pending & bit) == 0) continue;
                if ((held & bit) != 0 && s.HoldTicks[i] >= s.PendingHoldThreshold[i])
                {
                    hold |= bit;
                    pending &= ~bit;
                }
            }

            // Clear stale thresholds so the state stays canonical (hash-friendly) once nothing is pending.
            for (int i = 0; i < InputEdgeState.MaxButtons; i++)
                if ((pending & (1u << i)) == 0) s.PendingHoldThreshold[i] = 0;

            s.Pressed = pressed;
            s.Released = released;
            s.PendingTapHold = pending;
            s.PressIntents = press;
            s.TapIntents = tap;
            s.HoldIntents = hold;
            s.ReleaseIntents = released & context.ReleaseMask & mask;
            s.PreviousHeld = held;
        }
    }
}
