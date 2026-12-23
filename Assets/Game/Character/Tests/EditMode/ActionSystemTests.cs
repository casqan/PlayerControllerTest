using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>
    /// Action runner, input buffer and combo resolver (M2 task 02): "given state + inputs → expected state" with
    /// scene-less motors and tables baked from ActionDefinition / MovesetDefinition assets.
    /// </summary>
    public class ActionSystemTests
    {
        private const int Moveset = 10;
        private readonly List<Object> _created = new List<Object>();
        private SimRunner _r;
        private readonly List<SimEvent> _events = new List<SimEvent>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
            _events.Clear();
        }

        // ---------------- authoring helpers ----------------

        private static ActionWindowAuthoring W(ActionWindowType type, int s, int e, CancelCategoryMask mask = CancelCategoryMask.None,
            float value = 0f, int param = 0) => new ActionWindowAuthoring(type, s, e, mask, value, param);

        private ActionDefinition A(int id, int len = 12, ActionTier tier = ActionTier.Basic, params ActionWindowAuthoring[] windows)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Action" + id;
            a.SetStableId(id);
            a.lengthTicks = len;
            a.tier = tier;
            a.stopAtLedge = false;
            a.windows.AddRange(windows);
            _created.Add(a);
            return a;
        }

        private static TransitionAuthoring T(ActionDefinition target, AuthoringButton b = AuthoringButton.LightAttack,
            IntentType intent = IntentType.Press) => new TransitionAuthoring { target = target, button = b, intent = intent };

        private static (ActionDefinition, TransitionAuthoring[]) From(ActionDefinition a, params TransitionAuthoring[] t) => (a, t);

        private SimTables Bake(ActionDefinition[] actions, TransitionAuthoring[] entry,
            params (ActionDefinition from, TransitionAuthoring[] list)[] lists)
        {
            var m = ScriptableObject.CreateInstance<MovesetDefinition>();
            m.name = "Moveset";
            m.SetStableId(Moveset);
            _created.Add(m);
            m.actions.AddRange(actions);
            m.entryTransitions.AddRange(entry);
            foreach (var (from, list) in lists)
            {
                var at = new ActionTransitions { from = from };
                at.transitions.AddRange(list);
                m.actionTransitions.Add(at);
            }

            var defs = new List<IdentifiedDefinition>(actions) { m };
            return SimTablesBaker.Bake(defs);
        }

        private SimRunner Rig(SimTables tables, int movesetId = Moveset, ISimDiagnosticsSink sink = null)
        {
            var r = new SimRunner(new FlatGroundTestMotor(), tables, SimConstants.DefaultHistoryTicks, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, MovesetId = movesetId });
            r.World.Character(1).Motor.IsStableOnGround = 1;
            r.World.Character(1).Motor.FoundAnyGround = 1;
            r.Diagnostics = sink;
            r.SaveSnapshot();
            _r = r;
            _events.Clear();
            return r;
        }

        private ref CharacterState C => ref _r.World.Character(1);
        private int CurTick => C.Action.ElapsedTicksFx >> 16;

        /// <summary>One tick holding <paramref name="held"/> (a rising edge is a press); collects the tick's events.</summary>
        private void Step(InputButton held = InputButton.None, Vector2 move = default, float yaw = 0f)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            i.ButtonsHeld = (uint)held;
            i.Move = move;
            i.CameraYawDegrees = yaw;
            _r.Step(in inputs);
            for (int k = 0; k < _r.World.Events.Count; k++) _events.Add(_r.World.Events.Get(k));
        }

        private void Steps(int n, InputButton held = InputButton.None, Vector2 move = default)
        {
            for (int k = 0; k < n; k++) Step(held, move);
        }

        private int Count(SimEventType type, int actionId = -1)
        {
            int n = 0;
            foreach (SimEvent e in _events)
                if (e.Type == type && (actionId < 0 || e.SourceActionId == actionId)) n++;
            return n;
        }

        private List<int> Started()
        {
            var l = new List<int>();
            foreach (SimEvent e in _events)
                if (e.Type == SimEventType.ActionStarted) l.Add(e.SourceActionId);
            return l;
        }

        private SimEvent First(SimEventType type)
        {
            foreach (SimEvent e in _events)
                if (e.Type == type) return e;
            Assert.Fail("No " + type + " event.");
            return default;
        }

        private sealed class Sink : ISimDiagnosticsSink
        {
            public readonly List<SimTransitionRecord> Records = new List<SimTransitionRecord>();
            public void Transition(in SimTransitionRecord record) => Records.Add(record);

            public bool Has(SimTransitionReason reason)
            {
                foreach (SimTransitionRecord r in Records)
                    if (r.Reason == reason) return true;
                return false;
            }
        }

        // A: id 1, 10 ticks, Event window (cue 77) at tick 3; entry Light → 1.
        private SimRunner CueRig()
        {
            ActionDefinition a1 = A(1, 10, ActionTier.Basic, W(ActionWindowType.Event, 3, 3, param: 77));
            return Rig(Bake(new[] { a1 }, new[] { T(a1) }));
        }

        // ---------------- window crossing / time scale ----------------

        [Test]
        public void Cue_At1x_FiresOnceAtItsTick()
        {
            CueRig();
            Step(InputButton.LightAttack);
            Assert.AreEqual(1, C.Action.ActionId);
            int start = C.Action.StartWorldTick;
            Steps(14, InputButton.LightAttack);
            Assert.AreEqual(1, Count(SimEventType.ActionCue));
            SimEvent cue = First(SimEventType.ActionCue);
            Assert.AreEqual(start + 3, cue.Tick);
            Assert.AreEqual(77, cue.Param0);
            Assert.AreEqual(1, cue.SourceActionId);
            Assert.AreEqual(0, C.Action.ActionId);
            Assert.AreEqual(1, Count(SimEventType.ActionEnded));
        }

        [Test]
        public void Cue_At2x_OneTickWindowStillFiresOnce()
        {
            CueRig();
            Step(InputButton.LightAttack);
            C.TimeScale.ScaleFx = Fixed16.One * 2;
            Steps(10, InputButton.LightAttack);
            Assert.AreEqual(1, Count(SimEventType.ActionCue));
            Assert.AreEqual(0, C.Action.ActionId); // 10 ticks at 2x end after 5 world ticks
        }

        [Test]
        public void Cue_At05x_FiresOnce()
        {
            CueRig();
            Step(InputButton.LightAttack);
            C.TimeScale.ScaleFx = Fixed16.One / 2;
            Steps(40, InputButton.LightAttack);
            Assert.AreEqual(1, Count(SimEventType.ActionCue));
            Assert.AreEqual(1, Count(SimEventType.ActionEnded));
        }

        [Test]
        public void HitStop_FreezesElapsed_AndExpiry_ButBufferingContinues()
        {
            ActionDefinition a1 = A(1, 40, ActionTier.Basic,
                W(ActionWindowType.InputBuffer, 0, 39), W(ActionWindowType.Cancel, 0, 39, CancelCategoryMask.None));
            Rig(Bake(new[] { a1 }, new[] { T(a1) }));
            Step(InputButton.LightAttack);
            Steps(2, InputButton.LightAttack);
            int elapsed = C.Action.ElapsedTicksFx;
            C.TimeScale.HitStopTicks = 4;
            Step(InputButton.LightAttack | InputButton.HeavyAttack); // Heavy pressed during hit-stop: buffered (no allow-list)
            Assert.AreEqual(IntentType.Press, C.Buffer.Intent);
            int expiry = C.Buffer.ExpiryRemainingFx;
            Assert.AreEqual(Fixed16.FromTicks(12), expiry);
            Steps(3, InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.AreEqual(elapsed, C.Action.ElapsedTicksFx);
            Assert.AreEqual(expiry, C.Buffer.ExpiryRemainingFx);
            Step(InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.AreEqual(elapsed + Fixed16.One, C.Action.ElapsedTicksFx);
            Assert.AreEqual(expiry - Fixed16.One, C.Buffer.ExpiryRemainingFx);
        }

        // ---------------- cancel authority ----------------

        private static ActionRow Row(ActionTier tier = ActionTier.Basic, ActionFlags flags = ActionFlags.None) =>
            new ActionRow { LengthTicks = 20, Tier = tier, Flags = flags };

        private static ushort Mask(ActionRow row, ActionWindowRow[] w, int lo, int hi)
        {
            CharacterState c = default;
            return ActionSystem.AllowedCancelMask(in c, in row, w, ActionTuning.Default, lo, hi);
        }

        private static ActionWindowRow Cancel(int s, int e, CancelCategory mask) =>
            new ActionWindowRow { Type = ActionWindowType.Cancel, Start = (ushort)s, End = (ushort)e, Mask = (ushort)mask };

        [Test]
        public void Cancel_AuthoredWindowReplacesTierDefault()
        {
            ActionWindowRow[] w = { Cancel(5, 8, CancelCategory.Basic | CancelCategory.Locomotion) };
            Assert.AreEqual((ushort)CancelCategory.Evade, Mask(Row(), w, 2, 2)); // Basic tier default
            Assert.AreEqual((ushort)(CancelCategory.Basic | CancelCategory.Locomotion), Mask(Row(), w, 6, 6));
            Assert.AreEqual((ushort)(CancelCategory.Basic | CancelCategory.Locomotion), Mask(Row(), w, 3, 5)); // range overlap
            Assert.AreEqual((ushort)CancelCategory.Evade, Mask(Row(), w, 9, 9));
        }

        [Test]
        public void Cancel_OverlappingWindowsUnion_Uncancellable_CanCancelAnything()
        {
            ActionWindowRow[] w = { Cancel(1, 5, CancelCategory.Basic), Cancel(4, 8, CancelCategory.Skill) };
            Assert.AreEqual((ushort)(CancelCategory.Basic | CancelCategory.Skill), Mask(Row(), w, 4, 4));
            Assert.AreEqual(0, Mask(Row(flags: ActionFlags.Uncancellable), w, 4, 4));
            Assert.AreEqual((ushort)CancelCategory.AllInput, Mask(Row(flags: ActionFlags.CanCancelAnything), w, 0, 0));
            Assert.AreEqual(0, Mask(Row(ActionTier.Ultimate), Array.Empty<ActionWindowRow>(), 0, 0)); // Ultimate default: none
        }

        [Test]
        public void Cancel_LocomotionWindow_MoveCancelsAction()
        {
            ActionDefinition a1 = A(1, 20, ActionTier.Basic, W(ActionWindowType.Cancel, 5, 19, CancelCategoryMask.Locomotion));
            Rig(Bake(new[] { a1 }, new[] { T(a1) }));
            Step(InputButton.LightAttack);
            int start = C.Action.StartWorldTick;
            for (int k = 0; k < 4; k++) Step(InputButton.None, Vector2.up);
            Assert.AreEqual(1, C.Action.ActionId); // window not open yet
            Step(InputButton.None, Vector2.up);
            Assert.AreEqual(0, C.Action.ActionId);
            SimEvent end = First(SimEventType.ActionEnded);
            Assert.AreEqual((int)ActionEndKind.MoveCancel, end.Param0);
            Assert.AreEqual(5, end.Param1);
            Assert.AreEqual(start + 5, end.Tick);
        }

        [Test]
        public void Cancel_EndedActionAllowsEverything_BufferedIntentFiresOnFirstLegalTick()
        {
            ActionDefinition a1 = A(1, 6, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 5));
            ActionDefinition a2 = A(2, 6);
            Rig(Bake(new[] { a1, a2 }, new[] { T(a1) }, From(a1, T(a2))));
            Step(InputButton.LightAttack);
            int start = C.Action.StartWorldTick;
            Step(InputButton.None);
            Step(InputButton.LightAttack); // buffered mid-action; Basic is not allowed by the tier default
            Assert.IsTrue(C.Buffer.HasIntent);
            Steps(10);
            Assert.AreEqual(new List<int> { 1, 2 }, Started());
            SimEvent second = _events.Find(e => e.Type == SimEventType.ActionStarted && e.SourceActionId == 2);
            Assert.AreEqual(start + 6, second.Tick); // the tick action 1 completes
            Assert.AreEqual(1, Count(SimEventType.ActionEnded, 2)); // only action 2 ends "without follow-up"
            Assert.AreEqual(0, Count(SimEventType.ActionEnded, 1));
        }

        // ---------------- buffer ----------------

        private SimRunner EntryOnlyRig() // Light → 1; Skill0 / Heavy / Dodge have no transitions
        {
            ActionDefinition a1 = A(1, 30);
            return Rig(Bake(new[] { a1 }, new[] { T(a1) }));
        }

        [Test]
        public void Buffer_InLocomotion_UnmatchedIntentIsKept_AndLowerTierDoesNotReplace()
        {
            EntryOnlyRig();
            Step(InputButton.SkillSlot0);
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.SkillSlot0), C.Buffer.Button);
            Step(InputButton.SkillSlot0 | InputButton.HeavyAttack); // Basic < Skill
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.SkillSlot0), C.Buffer.Button);
            Step(InputButton.SkillSlot0 | InputButton.HeavyAttack | InputButton.Dodge); // Evade > Skill
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.Dodge), C.Buffer.Button);
        }

        [Test]
        public void Buffer_EqualTierReplaces()
        {
            EntryOnlyRig();
            Step(InputButton.HeavyAttack);
            Step(InputButton.HeavyAttack | InputButton.Fire);
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.Fire), C.Buffer.Button);
        }

        [Test]
        public void Buffer_DropsOutsideInputBufferWindow_AcceptsInside_EvadeAlways()
        {
            ActionDefinition a1 = A(1, 30, ActionTier.Basic, W(ActionWindowType.InputBuffer, 10, 20));
            Rig(Bake(new[] { a1 }, new[] { T(a1) }));
            Step(InputButton.LightAttack);
            Step(InputButton.LightAttack | InputButton.HeavyAttack); // action tick 0: outside the window
            Assert.IsFalse(C.Buffer.HasIntent);
            Step(InputButton.LightAttack | InputButton.HeavyAttack | InputButton.Dodge); // Evade: always
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.Dodge), C.Buffer.Button);
            C.Buffer = default;
            while (CurTick < 10) Step(InputButton.LightAttack);
            Step(InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.HeavyAttack), C.Buffer.Button);
        }

        [Test]
        public void Buffer_ExpiresAfter12ScaledTicks_ByDefault()
        {
            EntryOnlyRig();
            Step(InputButton.SkillSlot0); // creation tick counts as the first
            for (int k = 1; k < 12; k++)
            {
                Assert.IsTrue(C.Buffer.HasIntent, "tick " + k);
                Step(InputButton.SkillSlot0);
            }

            Assert.IsFalse(C.Buffer.HasIntent);
        }

        [Test]
        public void Buffer_PerActionExpiryOverride()
        {
            ActionDefinition a1 = A(1, 40, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 39),
                W(ActionWindowType.Cancel, 0, 39, CancelCategoryMask.None));
            a1.bufferExpiryTicks = 5;
            Rig(Bake(new[] { a1 }, new[] { T(a1) }));
            Step(InputButton.LightAttack);
            Step(InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.AreEqual(Fixed16.FromTicks(5) - Fixed16.One, C.Buffer.ExpiryRemainingFx);
            Steps(4, InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.IsFalse(C.Buffer.HasIntent);
        }

        [Test]
        public void Buffer_SameTickPriority_HeavyOverLight_SkillOverHeavy_UltimateOverEvade()
        {
            ActionDefinition none = A(2, 5);
            Rig(Bake(new[] { none }, Array.Empty<TransitionAuthoring>()));
            Step(InputButton.LightAttack | InputButton.HeavyAttack);
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.HeavyAttack), C.Buffer.Button);
            Rig(Bake(new[] { none }, Array.Empty<TransitionAuthoring>()));
            Step(InputButton.HeavyAttack | InputButton.SkillSlot3 | InputButton.SkillSlot1);
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.SkillSlot1), C.Buffer.Button);
            Rig(Bake(new[] { none }, Array.Empty<TransitionAuthoring>()));
            Step(InputButton.Dodge | InputButton.Ultimate); // tier first: Ultimate > Evade
            Assert.AreEqual((byte)InputButtons.BitIndex(InputButton.Ultimate), C.Buffer.Button);
        }

        // ---------------- combo resolution ----------------

        [Test]
        public void Combo_FirstMatchWins_DirectionNeutralVsForward()
        {
            ActionDefinition a1 = A(1), a2 = A(2);
            var fwd = T(a1); fwd.direction = TransitionDirection.Forward;
            var neutral = T(a2); neutral.direction = TransitionDirection.Neutral;
            SimTables t = Bake(new[] { a1, a2 }, new[] { fwd, neutral });
            Rig(t);
            Step(InputButton.LightAttack, Vector2.up);
            Assert.AreEqual(1, C.Action.ActionId);
            Rig(t);
            Step(InputButton.LightAttack);
            Assert.AreEqual(2, C.Action.ActionId);
            Rig(t);
            Step(InputButton.LightAttack, Vector2.down); // Back: neither matches, stays buffered
            Assert.AreEqual(0, C.Action.ActionId);
            Assert.IsTrue(C.Buffer.HasIntent);
        }

        [Test]
        public void Combo_DirectionIsCameraRelative()
        {
            ActionDefinition a1 = A(1);
            var right = T(a1); right.direction = TransitionDirection.Right;
            Rig(Bake(new[] { a1 }, new[] { right }));
            Step(InputButton.LightAttack, Vector2.up, yaw: 90f); // camera looks along +x: stick forward = world +x = right of facing +z
            Assert.AreEqual(1, C.Action.ActionId);
        }

        [Test]
        public void Combo_FirstMatchOrderMatters()
        {
            ActionDefinition a1 = A(1), a2 = A(2);
            Rig(Bake(new[] { a1, a2 }, new[] { T(a2), T(a1) }));
            Step(InputButton.LightAttack);
            Assert.AreEqual(2, C.Action.ActionId);
        }

        [Test]
        public void Combo_PressTransitionMatchesTap_HeavyHoldCharges_HeavyTapDoesNot()
        {
            ActionDefinition other = A(2), charge = A(3);
            var hold = T(charge, AuthoringButton.HeavyAttack, IntentType.Hold); hold.holdTicks = 10;
            SimTables t = Bake(new[] { other, charge }, new[] { hold, T(other, AuthoringButton.HeavyAttack) });
            Rig(t);
            Steps(14, InputButton.HeavyAttack);
            Assert.AreEqual(3, C.Action.ActionId);

            Rig(t);
            Step(InputButton.HeavyAttack);
            Assert.AreEqual(0, C.Action.ActionId); // pending tap/hold
            Step(InputButton.None); // released before the threshold → Tap → matches the Press transition
            Assert.AreEqual(2, C.Action.ActionId);
        }

        [Test]
        public void Combo_HoldThresholdRespected()
        {
            ActionDefinition charge = A(3);
            var hold = T(charge, AuthoringButton.HeavyAttack, IntentType.Hold); hold.holdTicks = 10;
            Rig(Bake(new[] { charge }, new[] { hold }));
            Steps(9, InputButton.HeavyAttack);
            Assert.AreEqual(0, C.Action.ActionId);
            Step(InputButton.HeavyAttack);
            Assert.AreEqual(3, C.Action.ActionId);
        }

        [Test]
        public void Combo_JustFrameTiming_TwoTickWindow()
        {
            ActionDefinition a1 = A(1, 20, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 19),
                W(ActionWindowType.Cancel, 0, 19, CancelCategoryMask.Basic));
            ActionDefinition a2 = A(2);
            var timed = T(a2); timed.timingStart = 3; timed.timingEnd = 4;
            SimTables t = Bake(new[] { a1, a2 }, new[] { T(a1, AuthoringButton.HeavyAttack) }, From(a1, timed));
            Rig(t);
            Step(InputButton.HeavyAttack);
            int start = C.Action.StartWorldTick;
            Step(InputButton.None);
            Step(InputButton.LightAttack); // early: buffered, waits for tick 3
            Assert.AreEqual(1, C.Action.ActionId);
            Steps(5);
            SimEvent s2 = _events.Find(e => e.Type == SimEventType.ActionStarted && e.SourceActionId == 2);
            Assert.AreEqual(start + 3, s2.Tick);

            Rig(t); // late: pressed at tick 6 → never matches, stays buffered until it expires
            Step(InputButton.HeavyAttack);
            while (CurTick < 5) Step(InputButton.None);
            Step(InputButton.LightAttack);
            Steps(6);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.AreEqual(new List<int> { 1 }, Started());
        }

        [Test]
        public void Combo_FallbackToEntryTable_IsGatedByCancelWindow()
        {
            ActionDefinition a1 = A(1, 20, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 19),
                W(ActionWindowType.Cancel, 6, 19, CancelCategoryMask.Basic));
            ActionDefinition a2 = A(2), a3 = A(3);
            var sink = new Sink();
            Rig(Bake(new[] { a1, a2, a3 }, new[] { T(a1), T(a3, AuthoringButton.HeavyAttack) }, From(a1, T(a2))), sink: sink);
            Step(InputButton.LightAttack);
            Step(InputButton.None);
            Step(InputButton.HeavyAttack); // action tick 2: buffered, but Basic is not allowed yet
            Assert.IsTrue(C.Buffer.HasIntent);
            Assert.IsTrue(sink.Has(SimTransitionReason.NoCancelWindow));
            while (C.Action.ActionId == 1 && CurTick < 19) Step(InputButton.None);
            Assert.AreEqual(3, C.Action.ActionId);
            int fallbackStartedAt = _events.Find(e => e.Type == SimEventType.ActionStarted && e.SourceActionId == 3).Tick;
            Assert.AreEqual(C.Action.StartWorldTick, fallbackStartedAt);
            Assert.AreEqual((int)ActionStartKind.Fallback, _events.Find(e => e.SourceActionId == 3 && e.Type == SimEventType.ActionStarted).Param1);
            Assert.IsTrue(sink.Has(SimTransitionReason.AcceptedFallback));
            // action 1 started at tick 0, so tick 6 is the first tick the Basic cancel window is open
            Assert.AreEqual(6, fallbackStartedAt);
        }

        [Test]
        public void Combo_RequirementSkipsToNextTransition_AndIsReported()
        {
            ActionDefinition a1 = A(1, 20, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 19),
                W(ActionWindowType.Cancel, 0, 19, CancelCategoryMask.Basic));
            ActionDefinition a2 = A(2), a3 = A(3);
            var costly = T(a2); costly.requirementResource = ResourceKind.Energy; costly.requirementAmount = 100f;
            SimTables t = Bake(new[] { a1, a2, a3 }, new[] { T(a1, AuthoringButton.HeavyAttack) }, From(a1, costly, T(a3)));

            var sink = new Sink();
            Rig(t, sink: sink);
            C.Resources.Energy.Current = 40f;
            Step(InputButton.HeavyAttack);
            Step(InputButton.LightAttack);
            Assert.AreEqual(3, C.Action.ActionId);
            Assert.IsTrue(sink.Has(SimTransitionReason.SkippedRequirement));
            SimTransitionRecord skip = sink.Records.Find(r => r.Reason == SimTransitionReason.SkippedRequirement);
            Assert.AreEqual(40f, skip.ValueA);
            Assert.AreEqual(100f, skip.ValueB);
            Assert.AreEqual((int)ResourceKind.Energy, skip.B);
            Assert.AreEqual(2, skip.TargetActionId);

            Rig(t);
            C.Resources.Energy.Current = 100f;
            Step(InputButton.HeavyAttack);
            Step(InputButton.LightAttack);
            Assert.AreEqual(2, C.Action.ActionId);
        }

        [Test]
        public void Combo_NoMatch_StaysBuffered_UntilExpiry()
        {
            ActionDefinition a1 = A(1, 40, ActionTier.Basic, W(ActionWindowType.InputBuffer, 0, 39),
                W(ActionWindowType.Cancel, 0, 39, CancelCategoryMask.Skill));
            var sink = new Sink();
            Rig(Bake(new[] { a1 }, new[] { T(a1) }), sink: sink);
            Step(InputButton.LightAttack);
            Step(InputButton.SkillSlot2);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.IsTrue(C.Buffer.HasIntent);
            Assert.IsTrue(sink.Has(SimTransitionReason.NoMatch));
            Steps(12);
            Assert.IsFalse(C.Buffer.HasIntent);
            Assert.IsTrue(sink.Has(SimTransitionReason.Expired));
        }

        [Test]
        public void Combo_FourHitLightString_ChainsWhenPressingOncePerAction()
        {
            ActionDefinition[] a =
            {
                A(1, 12, ActionTier.Basic, W(ActionWindowType.InputBuffer, 4, 11), W(ActionWindowType.Cancel, 6, 11, CancelCategoryMask.Basic)),
                A(2, 12, ActionTier.Basic, W(ActionWindowType.InputBuffer, 4, 11), W(ActionWindowType.Cancel, 6, 11, CancelCategoryMask.Basic)),
                A(3, 12, ActionTier.Basic, W(ActionWindowType.InputBuffer, 4, 11), W(ActionWindowType.Cancel, 6, 11, CancelCategoryMask.Basic)),
                A(4, 12, ActionTier.Basic, W(ActionWindowType.InputBuffer, 4, 11), W(ActionWindowType.Cancel, 6, 11, CancelCategoryMask.Basic)),
            };
            SimTables t = Bake(a, new[] { T(a[0]) }, From(a[0], T(a[1])), From(a[1], T(a[2])), From(a[2], T(a[3])));
            Rig(t);
            Step(InputButton.LightAttack);
            int pressedIn = -1;
            for (int k = 0; k < 120; k++)
            {
                bool press = C.Action.ActionId != 0 && C.Action.ActionId < 4 && C.Action.ActionId != pressedIn && CurTick == 5;
                if (press) pressedIn = C.Action.ActionId;
                Step(press ? InputButton.LightAttack : InputButton.None);
            }

            Assert.AreEqual(new List<int> { 1, 2, 3, 4 }, Started());
            Assert.AreEqual(1, Count(SimEventType.ActionEnded)); // only the last ends without a follow-up
            Assert.AreEqual(0, C.Action.ActionId);
        }

        [Test]
        public void NoMoveset_CharacterIgnoresActionPhases()
        {
            ActionDefinition a1 = A(1);
            Rig(Bake(new[] { a1 }, new[] { T(a1) }), movesetId: 0);
            Steps(5, InputButton.LightAttack | InputButton.Dodge | InputButton.SkillSlot0);
            Assert.AreEqual(0, C.Action.ActionId);
            Assert.IsFalse(C.Buffer.HasIntent);
            Assert.AreEqual(0, Count(SimEventType.ActionStarted));
        }

        // ---------------- determinism / diagnostics ----------------

        private static InputButton ScriptedButtons(int t)
        {
            uint x = (uint)(t * 2654435761u + 12345u);
            x ^= x >> 13;
            InputButton b = InputButton.None;
            if ((x & 7) < 3) b |= InputButton.LightAttack;
            if (((x >> 3) & 15) == 0) b |= InputButton.HeavyAttack;
            if (((x >> 7) & 31) == 0) b |= InputButton.Dodge;
            if (((x >> 11) & 31) == 0) b |= InputButton.SkillSlot0;
            return b;
        }

        private SimTables ScriptTables()
        {
            ActionDefinition[] a =
            {
                A(1, 12, ActionTier.Basic, W(ActionWindowType.InputBuffer, 3, 11), W(ActionWindowType.Cancel, 5, 11, CancelCategoryMask.Basic | CancelCategoryMask.Evade),
                    W(ActionWindowType.Event, 4, 4, param: 5)),
                A(2, 14, ActionTier.Basic, W(ActionWindowType.InputBuffer, 3, 13), W(ActionWindowType.Cancel, 6, 13, CancelCategoryMask.Basic | CancelCategoryMask.Evade | CancelCategoryMask.Locomotion)),
                A(3, 20, ActionTier.Basic, W(ActionWindowType.InputBuffer, 2, 19), W(ActionWindowType.Cancel, 10, 19, CancelCategoryMask.Basic)),
                A(4, 16, ActionTier.Evade, W(ActionWindowType.Cancel, 8, 15, CancelCategoryMask.Basic)),
            };
            return Bake(a, new[] { T(a[0]), T(a[2], AuthoringButton.HeavyAttack), T(a[3], AuthoringButton.Dodge) },
                From(a[0], T(a[1])), From(a[1], T(a[0])), From(a[2], T(a[0])));
        }

        private List<ulong> RunScript(SimTables tables, ISimDiagnosticsSink sink, int ticks, out SimRunner runner)
        {
            Rig(tables, sink: sink);
            C.TimeScale.ScaleFx = Fixed16.One * 3 / 2;
            _r.SaveSnapshot();
            var hashes = new List<ulong>();
            for (int t = 0; t < ticks; t++)
            {
                if (t == 100) C.TimeScale.HitStopTicks = 4;
                Step(ScriptedButtons(t), t % 50 > 40 ? Vector2.up : Vector2.zero);
                hashes.Add(_r.Hash());
            }

            runner = _r;
            return hashes;
        }

        [Test]
        public void Determinism_SameInputsTwice_SameHashes_AndDiagnosticsDoNotChangeResults()
        {
            SimTables t = ScriptTables();
            List<ulong> a = RunScript(t, null, 300, out _);
            int started = Count(SimEventType.ActionStarted);
            List<ulong> b = RunScript(t, new Sink(), 300, out _);
            CollectionAssert.AreEqual(a, b);
            Assert.AreEqual(started, Count(SimEventType.ActionStarted));
        }

        [Test]
        public void Determinism_Rollback_Replay_ReproducesTheSameHash()
        {
            SimTables t = ScriptTables();
            RunScript(t, null, 200, out SimRunner r);
            Assert.Greater(Count(SimEventType.ActionStarted), 5, "script should exercise actions");
            ulong live = r.Hash();
            for (int depth = 1; depth <= 8; depth++)
            {
                Assert.IsTrue(r.RollbackAndReplay(r.Tick - depth));
                Assert.AreEqual(live, r.Hash(), "depth " + depth);
            }
        }
    }
}
