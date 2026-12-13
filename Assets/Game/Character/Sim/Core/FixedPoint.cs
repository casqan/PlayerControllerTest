namespace Game.Character.Sim
{
    /// <summary>16.16 fixed-point helpers for scaled time (Design/08).</summary>
    public static class Fixed16
    {
        public const int One = 1 << 16;
        public const int FractionMask = One - 1;

        public static int FromFloat(float v) => (int)System.Math.Round(v * One);
        public static float ToFloat(int fx) => fx / (float)One;
        public static int FromTicks(int ticks) => ticks << 16;
        /// <summary>Whole ticks (floor for non-negative values).</summary>
        public static int WholeTicks(int fx) => fx >> 16;
        public static int Mul(int a, int b) => (int)(((long)a * b) >> 16);
    }

    /// <summary>Per-entity time scale stepping (Design/08). Stateless.</summary>
    public static class TimeScaleMath
    {
        public const int MinScaleFx = Fixed16.One / 4; // 0.25
        public const int MaxScaleFx = Fixed16.One * 2; // 2.0

        /// <summary>Effective scale for this tick: 0 during hit-stop, else ScaleFx clamped to [0.25, 2.0].</summary>
        public static int EffectiveScaleFx(in TimeScaleState ts)
        {
            if (ts.HitStopTicks > 0) return 0;
            int s = ts.ScaleFx;
            if (s < MinScaleFx) return MinScaleFx;
            if (s > MaxScaleFx) return MaxScaleFx;
            return s;
        }

        /// <summary>
        /// Advance one world tick: compute the effective scale, consume one hit-stop tick, accumulate the fraction and
        /// return the number of whole scaled action ticks crossed this tick (0.5× → 1 every 2 ticks).
        /// </summary>
        public static int Step(ref TimeScaleState ts)
        {
            int eff = EffectiveScaleFx(ts);
            if (ts.HitStopTicks > 0) ts.HitStopTicks--;
            ts.DeltaFx = eff;
            int acc = ts.AccumulatorFx + eff;
            ts.AccumulatorFx = acc & Fixed16.FractionMask;
            return acc >> 16;
        }
    }
}
