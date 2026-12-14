namespace Game.Character.Input
{
    /// <summary>
    /// Latches button presses and releases between ticks (Design/02), independent of the Input System so it can be
    /// unit-tested without devices. Feed it every rendered frame with <see cref="Observe"/>; once per simulated tick
    /// call <see cref="Consume"/>, which returns the held mask plus every press / release seen since the previous
    /// consume and clears the latches.
    /// <list type="bullet">
    /// <item>Several frames per tick: presses and releases from all of them accumulate, so a tap shorter than a tick
    /// still reaches the sim as Latched + ReleasedLatched (an intra-tick tap).</item>
    /// <item>Several ticks per frame: the first tick consumes the latches; later ticks of the same frame see only the
    /// held mask, so a press is delivered exactly once.</item>
    /// </list>
    /// </summary>
    public sealed class ButtonLatch
    {
        private uint _held;
        private uint _pressed;
        private uint _released;

        /// <summary>Held mask from the most recent observation.</summary>
        public uint Held => _held;

        /// <summary>Presses latched since the last <see cref="Consume"/>.</summary>
        public uint PendingPressed => _pressed;

        /// <summary>Releases latched since the last <see cref="Consume"/>.</summary>
        public uint PendingReleased => _released;

        /// <summary>
        /// Record one observation. <paramref name="heldNow"/> is the current held mask; <paramref name="pressedExtra"/>
        /// / <paramref name="releasedExtra"/> are presses / releases the device layer reports since the last observation
        /// that a held-mask comparison could miss (e.g. Input System <c>WasPressedThisFrame</c> /
        /// <c>WasReleasedThisFrame</c> for a press and release inside one frame).
        /// </summary>
        public void Observe(uint heldNow, uint pressedExtra = 0, uint releasedExtra = 0)
        {
            uint rising = heldNow & ~_held;
            uint falling = _held & ~heldNow;
            _pressed |= rising | pressedExtra;
            _released |= falling | releasedExtra;
            _held = heldNow;
        }

        /// <summary>Return the held mask and the latched presses / releases, then clear the latches.</summary>
        public void Consume(out uint held, out uint latchedPressed, out uint latchedReleased)
        {
            held = _held;
            latchedPressed = _pressed;
            latchedReleased = _released;
            _pressed = 0;
            _released = 0;
        }

        /// <summary>Forget everything (e.g. on focus loss or when possession changes).</summary>
        public void Reset()
        {
            _held = 0;
            _pressed = 0;
            _released = 0;
        }
    }
}
