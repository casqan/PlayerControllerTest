using System;
using System.Text;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// In-game IMGUI debug overlay (Design/14): tick, frame / tick rates, state hash, rollback torture stats, input-log
    /// recorder, per-character movement state and the transition log (accepted / rejected transitions with reasons).
    /// <para>Read-only view of sim state. It installs a <see cref="TransitionLog"/> as the runner's write-only
    /// <see cref="SimRunner.Diagnostics"/> sink while enabled.</para>
    /// <para>Keys are polled by <c>DebugHotkeys</c> (Game.Character.Runtime, Input System <c>Keyboard.current</c>; the
    /// project is Input-System-only, so this assembly stays free of input dependencies): F1 overlay on/off, F2 torture
    /// mode on/off, F3 start/stop input-log recording, F4 replay + verify the last log. See <see cref="Command"/>.</para>
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class SimDebugOverlay : MonoBehaviour
    {
        [Tooltip("Component implementing ISimDebugSource (LocalTickRunner).")]
        [SerializeField] private MonoBehaviour source;
        [SerializeField] private bool visible = true;
        [Tooltip("Transition log lines shown.")]
        [Range(4, TransitionLog.Capacity)] [SerializeField] private int logLines = 14;
        [Tooltip("Characters listed (lowest entity ids first).")]
        [Range(1, 16)] [SerializeField] private int maxCharacters = 4;

        private readonly TransitionLog _log = new TransitionLog();
        private readonly StringBuilder _sb = new StringBuilder(2048);
        private ISimDebugSource _source;
        private int runnerTick;
        private SimRunner _installedOn;
        private GUIStyle _style;
        private Vector2 _scroll;

        public TransitionLog Log => _log;

        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        public void SetSource(ISimDebugSource s)
        {
            _source = s;
            source = s as MonoBehaviour;
        }

        private void OnEnable()
        {
            if (_source == null && source != null) _source = source as ISimDebugSource;
            if (_source == null && source != null)
                Debug.LogError($"{nameof(SimDebugOverlay)}: {source.GetType().Name} does not implement ISimDebugSource.", this);
        }

        private void Update() => InstallSink();

        private void OnDisable()
        {
            if (_installedOn != null && _installedOn.Diagnostics == _log) _installedOn.Diagnostics = null;
            _installedOn = null;
        }

        private void InstallSink()
        {
            SimRunner runner = _source?.Runner;
            if (runner == _installedOn) return;
            if (_installedOn != null && _installedOn.Diagnostics == _log) _installedOn.Diagnostics = null;
            _installedOn = runner;
            if (runner != null && runner.Diagnostics == null) runner.Diagnostics = _log;
        }

        private void OnGUI()
        {
            if (!visible || _source == null) return;
            SimRunner runner = _source.Runner;
            if (runner == null) return;

            _style ??= new GUIStyle(GUI.skin.label)
            {
                fontSize = 12, richText = true, wordWrap = false,
                normal = { textColor = Color.white },
            };

            BuildText(runner);
            var area = new Rect(8, 8, 620, Screen.height - 16);
            GUI.Box(new Rect(area.x - 4, area.y - 4, area.width + 8, Mathf.Min(area.height + 8, 24 + LineCount() * 15)), GUIContent.none);
            GUILayout.BeginArea(area);
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.Label(_sb.ToString(), _style);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private int LineCount()
        {
            int n = 1;
            for (int i = 0; i < _sb.Length; i++)
                if (_sb[i] == '\n') n++;
            return n;
        }

        public enum DebugCommand
        {
            ToggleOverlay,
            ToggleTorture,
            ToggleRecording,
            ReplayLastLog,
        }

        /// <summary>Execute a debug hotkey command (called by the key poller).</summary>
        public void Command(DebugCommand command)
        {
            if (command == DebugCommand.ToggleOverlay)
            {
                visible = !visible;
                return;
            }
            if (_source == null) return;
            switch (command)
            {
                case DebugCommand.ToggleTorture: _source.TortureMode = !_source.TortureMode; break;
                case DebugCommand.ToggleRecording: _source.ToggleRecording(); break;
                case DebugCommand.ReplayLastLog: _source.ReplayLastLog(); break;
            }
        }

        private void BuildText(SimRunner runner)
        {
            StringBuilder sb = _sb;
            sb.Clear();
            ref WorldState w = ref runner.World;

            sb.Append("<b>SIM</b>  tick ").Append(w.Tick)
                .Append("   fps ").Append(_source.FramesPerSecond.ToString("0"))
                .Append("   ticks/s ").Append(_source.TicksPerSecond.ToString("0.0"))
                .Append("   ticks/frame ").Append(_source.TicksLastFrame)
                .Append("   tick ").Append(_source.LastTickMilliseconds.ToString("0.00")).Append(" ms")
                .Append("   dropped ").Append(_source.DroppedTicks);
            if (_source.Paused) sb.Append("   <color=yellow>PAUSED</color>");
            sb.Append('\n');
            sb.Append("hash ").Append(runner.Hash().ToString("X16"))
                .Append("   tables ").Append(runner.Tables.ContentHash.ToString("X16"))
                .Append("   history floor ").Append(runner.HistoryFloor).Append('\n');

            RollbackTorture t = _source.Torture;
            if (t == null) sb.Append("torture <color=grey>OFF</color> (F2)");
            else
            {
                string color = t.Divergences == 0 ? "lime" : "red";
                sb.Append("torture <color=").Append(color).Append(">ON</color> seed ").Append(t.Seed)
                    .Append("  depth ").Append(t.MinDepth).Append('-').Append(t.MaxDepth)
                    .Append(" (last ").Append(t.LastDepth).Append(")  rollbacks ").Append(t.Rollbacks)
                    .Append("  skipped ").Append(t.Skipped)
                    .Append("  <color=").Append(color).Append(">divergences ").Append(t.Divergences).Append("</color>");
                if (t.LastDivergence != null)
                    sb.Append("\n  last: tick ").Append(t.LastDivergence.Tick).Append(" entities [")
                        .Append(t.LastDivergence.Entities).Append(']');
            }
            sb.Append('\n');
            sb.Append(_source.IsRecording ? "<color=red>REC</color> " : "rec off ").Append("(F3 rec / F4 replay)  ")
                .Append(_source.RecorderStatus ?? "").Append('\n');
            sb.Append("events ").Append(w.Events.Count).Append("  pending ").Append(w.Pending.Count).Append('\n');

            // Characters.
            int shown = 0;
            for (int slot = 0; slot < CharacterArray.Capacity && shown < maxCharacters; slot++)
            {
                ref CharacterState c = ref w.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                shown++;
                runnerTick = w.Tick;
                AppendCharacter(sb, ref c, runner.Tables);
            }

            // Transition log.
            sb.Append("\n<b>TRANSITIONS</b> (newest first, ").Append(_log.TotalRecords).Append(" total)\n");
            int lines = Mathf.Min(logLines, _log.Count);
            for (int i = 0; i < lines; i++)
            {
                ref readonly TransitionLog.Entry entry = ref _log.Recent(i);
                bool rejected = entry.Record.Outcome == SimTransitionOutcome.Rejected;
                if (rejected) sb.Append("<color=orange>");
                sb.Append(TransitionLog.Format(in entry, Name));
                if (rejected) sb.Append("</color>");
                sb.Append('\n');
            }
        }

        private void AppendCharacter(StringBuilder sb, ref CharacterState c, SimTables tables)
        {
            ref MotorState m = ref c.Motor;
            Vector3 planar = m.PlanarVelocity;
            planar.y = 0f;
            sb.Append("\n<b>ENTITY ").Append(c.EntityId).Append("</b>  mode ").Append(c.Movement.ModeId)
                .Append(" (since t").Append(c.Movement.ModeEnteredTick).Append(")  flags ").Append(c.Flags)
                .Append("  grounded ").Append(m.IsStableOnGround != 0 ? "yes" : "no")
                .Append(m.FoundAnyGround != 0 && m.IsStableOnGround == 0 ? " (unstable)" : "")
                .Append('\n');
            sb.Append("  pos ").Append(V(m.Position)).Append("  yaw ").Append(m.Rotation.eulerAngles.y.ToString("0.0")).Append('\n');
            sb.Append("  locomotion ").Append(V(c.Movement.LocomotionVelocity))
                .Append("  planar ").Append(V(planar)).Append(" |").Append(planar.magnitude.ToString("0.00")).Append("|")
                .Append('\n');
            sb.Append("  vertical ").Append(m.VerticalVelocity.ToString("0.00"))
                .Append("  base ").Append(V(m.BaseVelocity))
                .Append("  external ").Append(V(c.External.Planar)).Append('\n');
            sb.Append("  unground ").Append(m.UngroundTicks)
                .Append("  gravity x").Append(c.Movement.GravityScale.ToString("0.00"))
                .Append("  jumps ").Append(c.Movement.JumpCount)
                .Append("  timescale ").Append(Fixed16.ToFloat(c.TimeScale.DeltaFx).ToString("0.00"))
                .Append("  hitstop ").Append(c.TimeScale.HitStopTicks).Append('\n');
            ref InputEdgeState ie = ref c.InputEdges;
            sb.Append("  held ").Append(Buttons(ie.PreviousHeld));
            AppendIntents(sb, "press", ie.PressIntents);
            AppendIntents(sb, "tap", ie.TapIntents);
            AppendIntents(sb, "hold", ie.HoldIntents);
            AppendIntents(sb, "release", ie.ReleaseIntents);
            if (ie.PendingTapHold != 0) sb.Append("  pending tap/hold ").Append(Buttons(ie.PendingTapHold));
            int dodgeHold = ie.GetHoldTicks(InputButton.Dodge);
            if (dodgeHold > 0) sb.Append("  Dodge held ").Append(dodgeHold);
            sb.Append('\n');
            AppendAction(sb, ref c, tables);
        }

        private string Name(int id) => _source?.DescribeDefinition(id);

        private string ActionLabel(int id) => id == 0 ? "none" : Name(id) is string n && n.Length > 0 ? $"{n} (#{id})" : $"#{id}";

        private void AppendAction(StringBuilder sb, ref CharacterState c, SimTables tables)
        {
            ref ActionState a = ref c.Action;
            string moveset = c.Equipment.ComposedMovesetId == 0 ? "none" : ActionLabel((int)c.Equipment.ComposedMovesetId);
            sb.Append("  <b>action</b> ").Append(ActionLabel(a.ActionId)).Append("  moveset ").Append(moveset);
            ActionRow row = default;
            bool have = a.ActionId != 0 && tables.TryGetAction(a.ActionId, out row);
            if (have)
            {
                int cur = a.ElapsedTicksFx >> 16;
                sb.Append("  tick ").Append(cur).Append('/').Append(row.LengthTicks)
                    .Append(" (").Append(Fixed16.ToFloat(a.ElapsedTicksFx).ToString("0.0")).Append(")  tier ").Append(row.Tier)
                    .Append("  prev ").Append(ActionLabel(a.PreviousActionId)).Append('\n');
                ReadOnlySpan<ActionWindowRow> windows = tables.Windows(in row);
                ActionSystem.CrossedRange(in a, out int lo, out int hi);
                sb.Append("    windows: ");
                bool any = false;
                for (int i = 0; i < windows.Length; i++)
                {
                    if (!windows[i].Overlaps(lo, hi)) continue;
                    if (any) sb.Append(", ");
                    any = true;
                    sb.Append(windows[i].Type);
                    if (windows[i].Type == ActionWindowType.Cancel) sb.Append('[').Append(Categories(windows[i].Mask)).Append(']');
                }
                if (!any) sb.Append('-');
                ushort allowed = ActionSystem.AllowedCancelMask(in c, in row, windows, in tables.Tuning.Action, lo, hi);
                sb.Append("\n    cancel allows: ").Append(Categories(allowed));
            }
            else sb.Append("  (locomotion: all input allowed)");
            sb.Append('\n');
            ref BufferState b = ref c.Buffer;
            if (b.HasIntent)
            {
                sb.Append("    <color=yellow>buffered</color> ").Append((InputButton)(1u << b.Button)).Append(' ').Append(b.Intent)
                    .Append("  remaining ").Append(Fixed16.ToFloat(b.ExpiryRemainingFx).ToString("0.0")).Append(" ticks  age ")
                    .Append(Mathf.Max(0, runnerTick - b.CreatedTick)).Append('\n');
            }
            else sb.Append("    buffered -\n");

        }

        private static string Categories(int mask)
        {
            if (mask == 0) return "none";
            if ((mask & (int)CancelCategory.AllInput) == (int)CancelCategory.AllInput) return "all";
            var s = new StringBuilder();
            for (int bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                if (s.Length > 0) s.Append('|');
                s.Append((CancelCategory)(1 << bit));
            }
            return s.ToString();
        }

        private static void AppendIntents(StringBuilder sb, string label, uint mask)
        {
            if (mask == 0) return;
            sb.Append("  <color=cyan>").Append(label).Append(' ').Append(Buttons(mask)).Append("</color>");
        }

        private static string Buttons(uint mask)
        {
            if (mask == 0) return "-";
            var s = new StringBuilder();
            for (int bit = 0; bit < 32; bit++)
            {
                uint b = 1u << bit;
                if ((mask & b) == 0) continue;
                if (s.Length > 0) s.Append('|');
                s.Append(((InputButton)b).ToString());
            }
            return s.ToString();
        }

        private static string V(Vector3 v) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";
    }
}
