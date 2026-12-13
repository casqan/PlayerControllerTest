using System;

namespace Game.Character.Sim
{
    /// <summary>
    /// Fixed-depth ring of blittable values keyed by tick (Design/01): the world snapshot ring
    /// (<c>TickRingBuffer&lt;WorldState&gt;</c>, keyed by the state's <see cref="WorldState.Tick"/>, i.e. the state at the
    /// start of that tick) and the input-history ring (<c>TickRingBuffer&lt;TickInputs&gt;</c>, keyed by the tick the
    /// inputs are applied to). Lives outside WorldState; holds copies of it. Storage is preallocated; no per-tick allocation.
    /// </summary>
    public sealed class TickRingBuffer<T> where T : unmanaged
    {
        private const int Empty = int.MinValue;

        private readonly T[] _items;
        private readonly int[] _ticks;

        public TickRingBuffer(int capacity = SimConstants.DefaultHistoryTicks)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _items = new T[capacity];
            _ticks = new int[capacity];
            Clear();
        }

        public int Capacity => _items.Length;

        /// <summary>Highest tick stored, or int.MinValue if empty.</summary>
        public int NewestTick { get; private set; }

        public void Clear()
        {
            for (int i = 0; i < _ticks.Length; i++) _ticks[i] = Empty;
            NewestTick = Empty;
        }

        /// <summary>Copy <paramref name="value"/> into the slot for <paramref name="tick"/>, overwriting whatever was there.</summary>
        public void Store(int tick, in T value)
        {
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            int i = tick % _items.Length;
            _items[i] = value;
            _ticks[i] = tick;
            if (tick > NewestTick || NewestTick == Empty) NewestTick = tick;
        }

        public bool Contains(int tick) => tick >= 0 && _ticks[tick % _items.Length] == tick;

        /// <summary>Readonly reference to the stored value. Throws if the tick has been overwritten or never stored.</summary>
        public ref readonly T Get(int tick)
        {
            if (!Contains(tick)) throw new ArgumentException($"Tick {tick} is not in the ring (newest {NewestTick}, capacity {Capacity}).", nameof(tick));
            return ref _items[tick % _items.Length];
        }

        /// <summary>Copy the stored value into <paramref name="target"/>. Returns false if the tick is not present.</summary>
        public bool TryCopyTo(int tick, ref T target)
        {
            if (!Contains(tick)) return false;
            target = _items[tick % _items.Length];
            return true;
        }
    }
}
