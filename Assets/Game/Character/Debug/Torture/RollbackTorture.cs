using System;
using System.Text;
using Game.Character.Sim;

namespace Game.Character.DebugTools
{
    /// <summary>One detected divergence between the live timeline and its replay.</summary>
    public sealed class DivergenceReport
    {
        /// <summary>Tick (state at the start of it) where the first mismatch was seen.</summary>
        public int Tick;
        public int Depth;
        public int FromTick;
        public int PresentTick;
        public ulong ExpectedHash;
        public ulong ActualHash;
        /// <summary>Entity ids whose character bytes differ at <see cref="PresentTick"/>.</summary>
        public string Entities;
        /// <summary>Field-level diff of the world at <see cref="PresentTick"/> (expected → replayed).</summary>
        public string Diff;

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.AppendLine(
                $"ROLLBACK DIVERGENCE at tick {Tick} (rollback depth {Depth}: {FromTick} -> {PresentTick}); " +
                $"present hash expected {ExpectedHash:X16}, replayed {ActualHash:X16}; entities [{Entities}]");
            sb.Append(Diff);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Rollback torture mode (Design/14, AGENTS.md "Testing &amp; verification"): after every live tick, roll back a
    /// random 1–8 ticks, re-simulate the recorded inputs and verify the state hashes against the pre-rollback timeline.
    /// <para>Checks: every intermediate tick's character block ("prefix" hash: world header + character slots up to the
    /// highest active one) and the full raw-byte <see cref="WorldState"/> hash at the present tick. On a mismatch it
    /// builds a <see cref="DivergenceReport"/> with a field-level diff (<see cref="StateDiff"/>), counts it and raises
    /// <see cref="Diverged"/>; the replayed timeline is kept (so one bug is not reported every tick).</para>
    /// <para>Test harness, not sim: its RNG (seeded, SplitMix64) lives here, outside <see cref="WorldState"/>, and never
    /// influences simulation results—only which rollbacks are exercised. Same seed + same inputs → same rollbacks.</para>
    /// </summary>
    public sealed unsafe class RollbackTorture
    {
        private readonly SimRunner _runner;
        private readonly Func<int, bool> _rollback;
        private readonly ulong[] _expected = new ulong[MaxSupportedDepth];
        private readonly WorldState[] _before = new WorldState[1];
        private ulong _rng;
        private int _minDepth = 1;
        private int _maxDepth = 8;

        public const int MaxSupportedDepth = 32;

        /// <param name="runner">The runner to torture.</param>
        /// <param name="seed">RNG seed for the depth sequence (reproducible).</param>
        /// <param name="rollbackAndReplay">Rollback implementation (default <see cref="SimRunner.RollbackAndReplay"/>);
        /// LocalTickRunner passes its own so the event presenter diffs the replay.</param>
        public RollbackTorture(SimRunner runner, ulong seed, Func<int, bool> rollbackAndReplay = null)
        {
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
            _rollback = rollbackAndReplay ?? runner.RollbackAndReplay;
            Seed = seed;
            _rng = seed;
        }

        public ulong Seed { get; }
        public int MinDepth
        {
            get => _minDepth;
            set => _minDepth = Math.Max(1, Math.Min(value, MaxSupportedDepth));
        }
        public int MaxDepth
        {
            get => _maxDepth;
            set => _maxDepth = Math.Max(1, Math.Min(value, MaxSupportedDepth));
        }

        /// <summary>Successful rollback + replay + verify cycles.</summary>
        public long Rollbacks { get; private set; }
        /// <summary>Rollbacks skipped (target outside history or before <see cref="SimRunner.HistoryFloor"/>).</summary>
        public long Skipped { get; private set; }
        public long ReplayedTicks { get; private set; }
        public long Divergences { get; private set; }
        public int LastDepth { get; private set; }
        public DivergenceReport FirstDivergence { get; private set; }
        public DivergenceReport LastDivergence { get; private set; }

        /// <summary>Raised for every divergence (after the report is built).</summary>
        public event Action<DivergenceReport> Diverged;

        public void ResetCounters()
        {
            Rollbacks = Skipped = ReplayedTicks = Divergences = 0;
            FirstDivergence = LastDivergence = null;
        }

        /// <summary>
        /// Call right after a live tick. Rolls back a random depth, replays, verifies. Returns false on divergence.
        /// </summary>
        public bool Step()
        {
            int present = _runner.Tick;
            int span = Math.Max(0, _maxDepth - _minDepth);
            int depth = Math.Min(_minDepth, _maxDepth) + (int)(NextRandom() % (ulong)(span + 1));
            LastDepth = depth;
            int from = present - depth;
            if (from < _runner.HistoryFloor || !_runner.Snapshots.Contains(from))
            {
                Skipped++;
                return true;
            }

            // Expected timeline: intermediate snapshots (from+1 .. present-1) and the full present world.
            for (int t = from + 1; t < present; t++)
                _expected[t - from - 1] = PrefixHash(in _runner.Snapshots.Get(t));
            ulong expectedFull = _runner.Hash();
            _before[0] = _runner.World;

            if (!_rollback(from))
            {
                Skipped++;
                return true;
            }

            Rollbacks++;
            ReplayedTicks += depth;

            int firstBad = -1;
            for (int t = from + 1; t < present; t++)
            {
                if (PrefixHash(in _runner.Snapshots.Get(t)) == _expected[t - from - 1]) continue;
                firstBad = t;
                break;
            }

            ulong actualFull = _runner.Hash();
            if (firstBad < 0 && actualFull == expectedFull) return true;
            if (firstBad < 0) firstBad = present;

            Divergences++;
            var report = new DivergenceReport
            {
                Tick = firstBad,
                Depth = depth,
                FromTick = from,
                PresentTick = present,
                ExpectedHash = expectedFull,
                ActualHash = actualFull,
                Entities = DivergedEntities(in _before[0], in _runner.World),
                Diff = StateDiff.Describe(in _before[0], in _runner.World),
            };
            FirstDivergence ??= report;
            LastDivergence = report;
            Diverged?.Invoke(report);
            return false;
        }

        /// <summary>
        /// Hash of the world header plus the character slots up to the highest active one (cheap: a few KB instead of
        /// the full ~170 KB block). Used for intermediate ticks; the present tick is checked with the full hash.
        /// </summary>
        public static ulong PrefixHash(in WorldState world)
        {
            fixed (WorldState* w = &world)
            {
                byte* p = (byte*)w;
                int charOff = StateDiff.CharactersOffset;
                int last = -1;
                for (int slot = 0; slot < CharacterArray.Capacity; slot++)
                    if (p[charOff + slot * CharacterArray.Stride + StateDiff.ActiveOffset] != 0) last = slot;
                return StateHash.XxHash64(p, charOff + (last + 1) * CharacterArray.Stride);
            }
        }

        private static string DivergedEntities(in WorldState expected, in WorldState actual)
        {
            var sb = new StringBuilder();
            for (int id = 1; id <= CharacterArray.Capacity; id++)
            {
                if (StateHash.Character(in expected, id) == StateHash.Character(in actual, id)) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(id);
            }
            return sb.ToString();
        }

        private ulong NextRandom()
        {
            ulong z = _rng += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
