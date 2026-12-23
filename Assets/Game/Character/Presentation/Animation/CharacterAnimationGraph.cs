using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Game.Character.Presentation
{
    /// <summary>Per-frame animation inputs, read from sim state by the presenter (or synthesized by tests).</summary>
    public struct AnimationFrame
    {
        public float PlanarSpeed;
        public float VerticalVelocity;
        public bool Grounded;
        public int ActionId;
        public int ActionStartTick;
        /// <summary>Own action elapsed time in (fractional) scaled ticks.</summary>
        public float ActionElapsedTicks;
        /// <summary>Rendered frame time (s); the graph is evaluated manually once per frame.</summary>
        public float DeltaTime;
    }

    /// <summary>
    /// Runtime PlayableGraph for one character (Design/13). Cosmetic only: drives the Animator's output, root motion off.
    /// Top mixer: [0] locomotion (idle/walk/run/sprint foot-synced by planar speed, rise/fall in the air),
    /// [1] action layer (2-input mixer, crossfades previous to current action clip). Action clip time is set explicitly each
    /// frame from the sim's elapsed action time; clip playables run at speed 0 so Evaluate never advances them.
    /// </summary>
    public sealed class CharacterAnimationGraph : IDisposable
    {
        public const float TickSeconds = 1f / 60f;
        public const int MispredictionCrossfadeFrames = 4;

        private const int LocoIdle = 0, LocoWalk = 1, LocoRun = 2, LocoSprint = 3, LocoRise = 4, LocoFall = 5, LocoCount = 6;

        private struct Slot
        {
            public AnimationClipPlayable Playable;
            public bool Valid;
            public float Speed;
            public bool Loop;
            public float Length;
            public float Time;
            public int BlendInTicks;
        }

        private readonly LocomotionClipSet _set;
        private PlayableGraph _graph;
        private AnimationMixerPlayable _top, _loco, _actionMix;
        private readonly AnimationClipPlayable[] _locoClips = new AnimationClipPlayable[LocoCount];
        private readonly bool[] _locoValid = new bool[LocoCount];
        private readonly float[] _locoTime = new float[LocoCount];
        private readonly float[] _locoLength = new float[LocoCount];
        private readonly float[] _locoRef = new float[LocoCount];
        private float _airWeight;

        private Slot _cur, _prev;
        private int _displayedId, _displayedStart;
        private bool _replayPending;
        private float _crossProgress = 1f;
        private float _topWeight;
        private bool _fadeFrames;
        private int _fadeFramesTotal;
        private float _fadeSeconds;

        public bool IsValid => _graph.IsValid();
        public PlayableGraph Graph => _graph;
        public int DisplayedActionId => _displayedId;
        public int DisplayedActionStartTick => _displayedStart;
        /// <summary>Weight of the action layer in the top mixer (0 = pure locomotion).</summary>
        public float ActionLayerWeight => _top.IsValid() ? _top.GetInputWeight(1) : 0f;
        /// <summary>Time (s) of the current action clip playable.</summary>
        public float CurrentActionClipTime => _cur.Valid ? (float)_cur.Playable.GetTime() : 0f;
        /// <summary>0..1 progress of the previous to current clip crossfade (1 = done).</summary>
        public float CrossfadeProgress => _crossProgress;
        public bool HasPreviousClip => _prev.Valid;

        public CharacterAnimationGraph(Animator animator, LocomotionClipSet set)
        {
            _set = set;
            animator.applyRootMotion = false;
            _graph = PlayableGraph.Create("CharacterAnimationGraph");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(_graph, "Animation", animator);

            _top = AnimationMixerPlayable.Create(_graph, 2);
            _loco = AnimationMixerPlayable.Create(_graph, LocoCount);
            _actionMix = AnimationMixerPlayable.Create(_graph, 2);
            _top.ConnectInput(0, _loco, 0, 1f);
            _top.ConnectInput(1, _actionMix, 0, 0f);
            output.SetSourcePlayable(_top);

            if (set != null)
            {
                AddLoco(LocoIdle, set.idle.Clip, set.idle.ReferenceSpeed);
                AddLoco(LocoWalk, set.walk.Clip, set.walk.ReferenceSpeed);
                AddLoco(LocoRun, set.run.Clip, set.run.ReferenceSpeed);
                AddLoco(LocoSprint, set.sprint.Clip, set.sprint.ReferenceSpeed);
                AddLoco(LocoRise, set.jumpRise, 1f);
                AddLoco(LocoFall, set.fall, 1f);
            }
        }

        private void AddLoco(int i, AnimationClip clip, float reference)
        {
            if (clip == null) return;
            var p = AnimationClipPlayable.Create(_graph, clip);
            p.SetSpeed(0);
            _loco.ConnectInput(i, p, 0, 0f);
            _locoClips[i] = p;
            _locoValid[i] = true;
            _locoLength[i] = clip.length;
            _locoRef[i] = reference > 0.0001f ? reference : 1f;
        }

        /// <summary>The sim rolled back and replayed; the next <see cref="Update"/> checks for a mispredicted action.</summary>
        public void NotifyReplayed() => _replayPending = true;

        public void Update(in AnimationFrame f, IActionClipProvider provider)
        {
            if (!_graph.IsValid()) return;
            float dt = Mathf.Max(0f, f.DeltaTime);

            bool changed = f.ActionId != _displayedId || (f.ActionId != 0 && f.ActionStartTick != _displayedStart);
            if (changed) BeginChange(f, provider);
            _replayPending = false;

            AdvanceFades(dt);
            UpdateActionLayer(f, dt);
            UpdateLocomotion(f, dt);
            _graph.Evaluate(dt);
        }

        private void BeginChange(in AnimationFrame f, IActionClipProvider provider)
        {
            bool mispredicted = _replayPending;
            bool hasNew = false;
            ActionClipInfo info = default;
            if (f.ActionId != 0 && provider != null && provider.TryGetClip(f.ActionId, out info) && info.Clip != null)
                hasNew = true;

            // Slide cur -> prev (the old prev is dropped).
            DropSlot(ref _prev, 1);
            if (_cur.Valid)
            {
                _actionMix.DisconnectInput(0);
                _actionMix.ConnectInput(1, _cur.Playable, 0, 0f);
                _prev = _cur;
                _cur = default;
            }

            if (hasNew)
            {
                var p = AnimationClipPlayable.Create(_graph, info.Clip);
                p.SetSpeed(0);
                _actionMix.ConnectInput(0, p, 0, 0f);
                _cur = new Slot
                {
                    Playable = p, Valid = true, Speed = info.Speed > 0f ? info.Speed : 1f, Loop = info.Loop,
                    Length = info.Clip.length, BlendInTicks = info.BlendInTicks
                };
            }

            if (mispredicted)
            {
                _fadeFrames = true;
                _fadeFramesTotal = MispredictionCrossfadeFrames;
            }
            else
            {
                _fadeFrames = false;
                int ticks = hasNew ? info.BlendInTicks : _prev.BlendInTicks; // fade out with the ending clip's blend
                _fadeSeconds = Mathf.Max(0, ticks) * TickSeconds;
            }

            _crossProgress = _prev.Valid && _cur.Valid ? 0f : 1f;
            _displayedId = f.ActionId;
            _displayedStart = f.ActionId != 0 ? f.ActionStartTick : 0;
        }

        private void DropSlot(ref Slot s, int input)
        {
            if (!s.Valid) return;
            _actionMix.DisconnectInput(input);
            s.Playable.Destroy();
            s = default;
        }

        private void AdvanceFades(float dt)
        {
            float step = _fadeFrames ? 1f / _fadeFramesTotal : (_fadeSeconds > 0f ? dt / _fadeSeconds : 1f);
            _crossProgress = Mathf.Min(1f, _crossProgress + step);
            float target = _cur.Valid ? 1f : 0f;
            _topWeight = Mathf.MoveTowards(_topWeight, target, step);
            if (_prev.Valid && ((_cur.Valid && _crossProgress >= 1f) || (!_cur.Valid && _topWeight <= 0f)))
                DropSlot(ref _prev, 1);
        }

        private static float SlotTime(in Slot s, float seconds)
        {
            float t = seconds * s.Speed;
            if (s.Length <= 0f) return 0f;
            return s.Loop ? Mathf.Repeat(t, s.Length) : Mathf.Min(t, s.Length);
        }

        private void UpdateActionLayer(in AnimationFrame f, float dt)
        {
            if (_cur.Valid)
            {
                float seconds = f.ActionId != 0
                    ? f.ActionElapsedTicks * TickSeconds
                    : _cur.Time / _cur.Speed + dt; // action ended: keep playing while fading out
                _cur.Time = SlotTime(_cur, seconds);
                _cur.Playable.SetTime(_cur.Time);
                _actionMix.SetInputWeight(0, _prev.Valid ? _crossProgress : 1f);
            }
            if (_prev.Valid)
            {
                _prev.Time = SlotTime(_prev, _prev.Time / _prev.Speed + dt);
                _prev.Playable.SetTime(_prev.Time);
                _actionMix.SetInputWeight(1, _cur.Valid ? 1f - _crossProgress : 1f);
            }
            _top.SetInputWeight(1, _topWeight);
            _top.SetInputWeight(0, 1f - _topWeight);
        }

        private void UpdateLocomotion(in AnimationFrame f, float dt)
        {
            if (_set == null) return;
            float airTarget = f.Grounded ? 0f : 1f;
            float fade = _set.airFadeSeconds;
            _airWeight = fade > 0f ? Mathf.MoveTowards(_airWeight, airTarget, dt / fade) : airTarget;
            float ground = 1f - _airWeight;

            // Ground: piecewise-linear blend over the valid clips ordered by reference speed (idle at 0).
            Span<int> order = stackalloc int[4];
            Span<float> speeds = stackalloc float[4];
            int n = 0;
            for (int i = LocoIdle; i <= LocoSprint; i++)
            {
                if (!_locoValid[i]) continue;
                order[n] = i;
                speeds[n] = i == LocoIdle ? 0f : _locoRef[i];
                n++;
            }
            Span<float> w = stackalloc float[LocoCount];
            w.Clear();
            if (n == 1) w[order[0]] = 1f;
            else if (n > 1)
            {
                float s = f.PlanarSpeed;
                if (s <= speeds[0]) w[order[0]] = 1f;
                else if (s >= speeds[n - 1]) w[order[n - 1]] = 1f;
                else
                {
                    for (int k = 0; k < n - 1; k++)
                    {
                        if (s > speeds[k + 1]) continue;
                        float t = Mathf.InverseLerp(speeds[k], speeds[k + 1], s);
                        w[order[k]] = 1f - t;
                        w[order[k + 1]] = t;
                        break;
                    }
                }
            }
            for (int i = LocoIdle; i <= LocoSprint; i++) w[i] *= ground;

            float fallT = Mathf.Clamp01(Mathf.InverseLerp(_set.airBlendVelocity, -_set.airBlendVelocity, f.VerticalVelocity));
            if (_locoValid[LocoRise] && _locoValid[LocoFall])
            {
                w[LocoRise] = _airWeight * (1f - fallT);
                w[LocoFall] = _airWeight * fallT;
            }
            else if (_locoValid[LocoRise]) w[LocoRise] = _airWeight;
            else if (_locoValid[LocoFall]) w[LocoFall] = _airWeight;

            for (int i = 0; i < LocoCount; i++)
            {
                if (!_locoValid[i]) continue;
                _loco.SetInputWeight(i, w[i]);
                float rate = i <= LocoSprint ? (i == LocoIdle ? 1f : f.PlanarSpeed / _locoRef[i]) : 1f;
                float len = _locoLength[i];
                _locoTime[i] = len > 0f ? Mathf.Repeat(_locoTime[i] + dt * rate, len) : 0f;
                _locoClips[i].SetTime(_locoTime[i]);
            }
        }

        public void Dispose()
        {
            if (_graph.IsValid()) _graph.Destroy();
        }
    }
}
