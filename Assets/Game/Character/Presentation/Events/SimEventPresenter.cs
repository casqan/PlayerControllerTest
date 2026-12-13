using System;
using System.Collections.Generic;
using Game.Character.Sim;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Receiver of rollback-corrected side effects (VFX, SFX, camera shake, hit sparks ...). Implemented by presentation
    /// components and registered on a <see cref="SimEventPresenter"/>. Never called from the sim.
    /// </summary>
    public interface ISimEventListener
    {
        /// <summary>
        /// <paramref name="e"/> happened: first presentation of its tick, or it appeared in a re-simulated tick after a
        /// rollback. Called exactly once per EventId while the event stays in the history window.
        /// </summary>
        void OnSimEvent(in SimEvent e);

        /// <summary>
        /// A previously fired event vanished after a replay (mispredicted). Stop it if it is still cancellable
        /// (looping effects); otherwise ignore (Design/01).
        /// </summary>
        void OnSimEventCancelled(in SimEvent e);
    }

    /// <summary>
    /// Presenter-side event dispatcher (Design/01 "Event pipeline", Design/13): keeps the <b>event set per tick</b> for
    /// the rollback window and, when a tick is presented again after a rollback/replay, <b>diffs</b> the old set against
    /// the new one by <see cref="SimEvent.EventId"/>: unchanged ids do nothing, new ids fire, vanished ids are cancelled.
    /// Plain C#, allocation-free after construction. Not sim state.
    /// <para>Usage (runner): after <see cref="SimRunner.Step"/> call <see cref="Present(in WorldState)"/> with the live
    /// world; after <see cref="SimRunner.RollbackAndReplay"/>(t) call <see cref="PresentReplay"/>(snapshots, t, present).
    /// The world after simulating tick N (= snapshot N+1) carries tick N's event set.</para>
    /// </summary>
    public sealed class SimEventPresenter
    {
        private readonly TickSet[] _ring;
        private readonly List<ISimEventListener> _listeners = new List<ISimEventListener>();
        private int _newestTick = int.MinValue;

        public SimEventPresenter(int historyTicks = SimConstants.DefaultHistoryTicks)
        {
            if (historyTicks <= 0) throw new ArgumentOutOfRangeException(nameof(historyTicks));
            _ring = new TickSet[historyTicks];
            for (int i = 0; i < _ring.Length; i++) _ring[i] = new TickSet();
        }

        public int HistoryTicks => _ring.Length;

        /// <summary>Newest tick presented so far (int.MinValue if none).</summary>
        public int NewestTick => _newestTick;

        public void AddListener(ISimEventListener listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            if (!_listeners.Contains(listener)) _listeners.Add(listener);
        }

        public void RemoveListener(ISimEventListener listener) => _listeners.Remove(listener);

        /// <summary>Forget every stored set (e.g. after a hard snap beyond the window). Fires nothing.</summary>
        public void Clear()
        {
            foreach (TickSet s in _ring)
            {
                s.Tick = int.MinValue;
                s.Count = 0;
            }

            _newestTick = int.MinValue;
        }

        /// <summary>Present the event set of the tick just simulated: <c>world.Tick - 1</c>.</summary>
        public void Present(in WorldState world) => Present(world.Tick - 1, in world.Events);

        /// <summary>
        /// Re-present ticks [<paramref name="fromTick"/>, <paramref name="toTickExclusive"/>) from the snapshot ring after
        /// a rollback/replay (snapshot t+1 holds tick t's events). Ticks whose snapshot was evicted are skipped.
        /// </summary>
        public void PresentReplay(TickRingBuffer<WorldState> snapshots, int fromTick, int toTickExclusive)
        {
            for (int t = fromTick; t < toTickExclusive; t++)
                if (snapshots.Contains(t + 1))
                    Present(t, in snapshots.Get(t + 1).Events);
        }

        /// <summary>
        /// Present tick <paramref name="tick"/>'s complete event set (an empty set is meaningful: it cancels whatever
        /// that tick fired before). Ticks older than the history window are ignored.
        /// </summary>
        public void Present(int tick, in SimEventBuffer events)
        {
            if (_newestTick != int.MinValue && tick <= _newestTick - _ring.Length) return; // outside the window
            if (tick > _newestTick) _newestTick = tick;

            TickSet stored = _ring[Mod(tick, _ring.Length)];
            bool known = stored.Tick == tick;

            if (known)
            {
                // Vanished: in the old set, not in the new one.
                for (int i = 0; i < stored.Count; i++)
                    if (!SimEvents.Contains(in events, stored.Events[i].EventId))
                        Dispatch(in stored.Events[i], cancelled: true);

                // Appeared: in the new set, not in the old one.
                for (int i = 0; i < events.Count; i++)
                {
                    SimEvent e = events.Get(i);
                    if (!stored.Contains(e.EventId)) Dispatch(in e, cancelled: false);
                }
            }
            else
            {
                for (int i = 0; i < events.Count; i++)
                {
                    SimEvent e = events.Get(i);
                    Dispatch(in e, cancelled: false);
                }
            }

            stored.Tick = tick;
            stored.Count = events.Count;
            for (int i = 0; i < events.Count; i++) stored.Events[i] = events.Get(i);
        }

        /// <summary>True if the stored set for <paramref name="tick"/> contains <paramref name="eventId"/>.</summary>
        public bool HasEvent(int tick, uint eventId)
        {
            TickSet s = _ring[Mod(tick, _ring.Length)];
            return s.Tick == tick && s.Contains(eventId);
        }

        private void Dispatch(in SimEvent e, bool cancelled)
        {
            for (int i = 0; i < _listeners.Count; i++)
            {
                if (cancelled) _listeners[i].OnSimEventCancelled(in e);
                else _listeners[i].OnSimEvent(in e);
            }
        }

        private static int Mod(int a, int m)
        {
            int r = a % m;
            return r < 0 ? r + m : r;
        }

        private sealed class TickSet
        {
            public int Tick = int.MinValue;
            public int Count;
            public readonly SimEvent[] Events = new SimEvent[SimEventBuffer.Capacity];

            public bool Contains(uint eventId)
            {
                for (int i = 0; i < Count; i++)
                    if (Events[i].EventId == eventId)
                        return true;
                return false;
            }
        }
    }
}
