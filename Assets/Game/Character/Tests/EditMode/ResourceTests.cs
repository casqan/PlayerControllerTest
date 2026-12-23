using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>Resources (M3 task 04, Design/10): regen, costs, requirements, cooldowns, sprint drain.</summary>
    public unsafe class ResourceTests
    {
        private const int Moveset = 10;
        private readonly List<Object> _created = new List<Object>();
        private readonly List<SimEvent> _events = new List<SimEvent>();
        private SimRunner _r;

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
            _events.Clear();
        }

        private ActionDefinition A(int id, int len = 10, ActionTier tier = ActionTier.Basic, float cost = 0f,
            int cdSlot = 0, int cdTicks = 0)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Action" + id;
            a.SetStableId(id);
            a.lengthTicks = len;
            a.tier = tier;
            a.stopAtLedge = false;
            if (cost > 0f)
            {
                a.startCostResource = ResourceKind.Stamina;
                a.startCostAmount = cost;
            }

            a.cooldownSlot = cdSlot;
            a.cooldownTicks = cdTicks;
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 0, len - 1, CancelCategoryMask.Basic | CancelCategoryMask.Skill | CancelCategoryMask.Evade, 0f, 0));
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.InputBuffer, 0, len - 1, CancelCategoryMask.None, 0f, 0));
            _created.Add(a);
            return a;
        }

        private static TransitionAuthoring T(ActionDefinition target, AuthoringButton b = AuthoringButton.LightAttack) =>
            new TransitionAuthoring { target = target, button = b };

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

        private SimRunner Rig(SimTables tables, int movesetId = Moveset, float stamina = 100f, float regen = 0f,
            int delay = 0, ISimDiagnosticsSink sink = null)
        {
            var r = new SimRunner(new FlatGroundTestMotor(), tables, SimConstants.DefaultHistoryTicks, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, MovesetId = movesetId });
            ref CharacterState c = ref r.World.Character(1);
            c.Motor.IsStableOnGround = 1;
            c.Motor.FoundAnyGround = 1;
            c.Resources.Stamina = new ResourcePool
                { Current = stamina, Max = 100f, RegenPerTick = regen, RegenDelayTicks = delay, LastSpentTick = -1000 };
            r.Diagnostics = sink;
            r.SaveSnapshot();
            _r = r;
            _events.Clear();
            return r;
        }

        private ref CharacterState C => ref _r.World.Character(1);

        private void Step(InputButton held = InputButton.None, Vector2 move = default)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            i.ButtonsHeld = (uint)held;
            i.Move = move;
            _r.Step(in inputs);
            for (int k = 0; k < _r.World.Events.Count; k++) _events.Add(_r.World.Events.Get(k));
        }

        private void Steps(int n, InputButton held = InputButton.None, Vector2 move = default)
        {
            for (int k = 0; k < n; k++) Step(held, move);
        }

        // ---------------- regen ----------------

        [Test]
        public void Regen_WaitsForDelayThenRestoresAndClamps()
        {
            ActionDefinition a = A(1);
            Rig(Bake(new[] { a }, new[] { T(a) }), stamina: 50f, regen: 1f, delay: 5);
            C.Resources.Stamina.LastSpentTick = _r.Tick; // just spent
            Steps(4);
            Assert.AreEqual(50f, C.Resources.Stamina.Current, 1e-4f);
            Steps(10);
            Assert.Greater(C.Resources.Stamina.Current, 50f);
            Steps(200);
            Assert.AreEqual(100f, C.Resources.Stamina.Current, 1e-4f);
        }

        [Test]
        public void Regen_DelayRestartsOnEverySpend()
        {
            ActionDefinition a = A(1, 4, cost: 10f);
            Rig(Bake(new[] { a }, new[] { T(a) }), stamina: 50f, regen: 1f, delay: 20);
            Steps(30); // regenerating
            float before = C.Resources.Stamina.Current;
            Assert.Greater(before, 50f);
            Step(InputButton.LightAttack); // spend
            float afterSpend = C.Resources.Stamina.Current;
            Assert.AreEqual(before - 10f, afterSpend, 1.01f);
            Steps(10);
            Assert.AreEqual(afterSpend, C.Resources.Stamina.Current, 1.01f, "no regen inside the delay after a spend");
        }

        // ---------------- start cost ----------------

        [Test]
        public void StartCost_PaidOnceAtStart_NotRefundedOnCancel()
        {
            ActionDefinition d = A(1, 20, ActionTier.Evade, cost: 12f);
            ActionDefinition l = A(2, 10);
            Rig(Bake(new[] { d, l }, new[] { T(d, AuthoringButton.Dodge) }, (d, new[] { T(l) })));
            Step(InputButton.Dodge);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.AreEqual(88f, C.Resources.Stamina.Current, 1e-3f);
            Steps(5);
            Assert.AreEqual(88f, C.Resources.Stamina.Current, 1e-3f, "paid once");
            Step(InputButton.LightAttack); // cancel into the light attack
            Steps(3);
            Assert.AreEqual(2, C.Action.ActionId);
            Assert.AreEqual(88f, C.Resources.Stamina.Current, 1e-3f, "never refunded");
        }

        [Test]
        public void ZeroCostAction_DoesNotNeedStamina()
        {
            ActionDefinition a = A(1);
            Rig(Bake(new[] { a }, new[] { T(a) }), stamina: 0f);
            Step(InputButton.LightAttack);
            Assert.AreEqual(1, C.Action.ActionId);
        }

        [Test]
        public void Requirement_InsufficientStamina_SkipsToNextTransition_AndLogs()
        {
            ActionDefinition costly = A(1, 10, cost: 30f);
            ActionDefinition cheap = A(2, 10);
            var sink = new Sink();
            Rig(Bake(new[] { costly, cheap }, new[] { T(costly), T(cheap) }), stamina: 10f, sink: sink);
            Step(InputButton.LightAttack);
            Assert.AreEqual(2, C.Action.ActionId);
            Assert.AreEqual(10f, C.Resources.Stamina.Current, 1e-3f);
            Assert.IsTrue(sink.Has(SimTransitionReason.InsufficientResource));
        }

        [Test]
        public void Requirement_InsufficientStamina_ListSkipsToEntryFallback()
        {
            ActionDefinition first = A(1, 20);
            ActionDefinition costly = A(2, 10, cost: 30f);
            ActionDefinition entryAlt = A(3, 10);
            var sink = new Sink();
            // From action 1 the light transition is too expensive; the entry table's light (action 1 again is Basic) is the fallback.
            Rig(Bake(new[] { first, costly, entryAlt }, new[] { T(first), T(entryAlt, AuthoringButton.HeavyAttack) },
                (first, new[] { T(costly) })), stamina: 10f, sink: sink);
            Step(InputButton.LightAttack);
            Assert.AreEqual(1, C.Action.ActionId);
            Steps(3);
            Step(InputButton.None);
            Step(InputButton.LightAttack);
            Steps(3);
            Assert.AreNotEqual(2, C.Action.ActionId, "the costly combo link must not fire");
            Assert.IsTrue(sink.Has(SimTransitionReason.InsufficientResource));
        }

        [Test]
        public void BufferedIntent_RetriesAndFiresOnceStaminaRegens()
        {
            ActionDefinition costly = A(1, 10, cost: 20f);
            Rig(Bake(new[] { costly }, new[] { T(costly) }), stamina: 10f, regen: 1f, delay: 0);
            Step(InputButton.LightAttack);
            Assert.AreEqual(0, C.Action.ActionId);
            Steps(15);
            Assert.AreEqual(1, C.Action.ActionId);
        }

        // ---------------- cooldown ----------------

        [Test]
        public void Cooldown_BlocksThenFrees_InWorldTicks()
        {
            ActionDefinition a = A(1, 4, cdSlot: 1, cdTicks: 30);
            var sink = new Sink();
            Rig(Bake(new[] { a }, new[] { T(a) }), sink: sink);
            Step(InputButton.LightAttack);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.Greater(C.Resources.CooldownTicks[0], 20);
            Steps(8);
            Assert.AreEqual(0, C.Action.ActionId);
            Step(InputButton.None);
            Step(InputButton.LightAttack);
            Assert.AreEqual(0, C.Action.ActionId, "still on cooldown");
            Assert.IsTrue(sink.Has(SimTransitionReason.OnCooldown));
            Steps(40);
            Assert.AreEqual(0, C.Resources.CooldownTicks[0]);
            Step(InputButton.None);
            Step(InputButton.LightAttack);
            Assert.AreEqual(1, C.Action.ActionId);
        }

        [Test]
        public void Cooldown_CountsDownDuringHitStop()
        {
            ActionDefinition a = A(1, 4, cdSlot: 1, cdTicks: 30);
            Rig(Bake(new[] { a }, new[] { T(a) }));
            Step(InputButton.LightAttack);
            int cd = C.Resources.CooldownTicks[0];
            C.TimeScale.HitStopTicks = 10;
            Steps(5);
            Assert.AreEqual(cd - 5, C.Resources.CooldownTicks[0]);
        }

        // ---------------- dodge ----------------

        [Test]
        public void Dodge_CostsStamina_AndIsRejectedWhenTooLow()
        {
            float cost = ResourceTuning.Default.DodgeStaminaDefault;
            ActionDefinition d = A(1, 12, ActionTier.Evade, cost: cost);
            Rig(Bake(new[] { d }, new[] { T(d, AuthoringButton.Dodge) }), stamina: cost);
            Step(InputButton.Dodge);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.AreEqual(0f, C.Resources.Stamina.Current, 1e-3f);
            Steps(20);
            Step(InputButton.None);
            Step(InputButton.Dodge);
            Assert.AreEqual(0, C.Action.ActionId, "no stamina left for a second dodge");
        }

        // ---------------- sprint ----------------

        private SimRunner SprintRig(float stamina, float regen = 0f, int delay = 0)
        {
            var r = new SimRunner(new FlatGroundTestMotor(), null, SimConstants.DefaultHistoryTicks, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity });
            ref CharacterState c = ref r.World.Character(1);
            c.Motor.IsStableOnGround = 1;
            c.Motor.FoundAnyGround = 1;
            c.Resources.Stamina = new ResourcePool
                { Current = stamina, Max = 100f, RegenPerTick = regen, RegenDelayTicks = delay, LastSpentTick = -1000 };
            r.SaveSnapshot();
            _r = r;
            _events.Clear();
            return r;
        }

        [Test]
        public void Sprint_DrainsPerTick_EndsAtZero_AndCannotReenterBelowMinimum()
        {
            SimRunner r = SprintRig(20f, regen: 0.05f, delay: 10);
            int hold = r.Tables.Tuning.Movement.SprintHoldTicks;
            float drain = r.Tables.Tuning.Resource.SprintStaminaPerTick;
            float min = r.Tables.Tuning.Resource.SprintMinStamina;
            Steps(hold + 2, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(MovementModeId.Sprint, C.Movement.ModeId);
            float s0 = C.Resources.Stamina.Current;
            Steps(4, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(s0 - 4 * drain, C.Resources.Stamina.Current, 1e-3f);

            int guard = 0;
            while (C.Movement.ModeId == MovementModeId.Sprint && guard++ < 500)
                Step(InputButton.Dodge, Vector2.up);
            Assert.AreNotEqual(MovementModeId.Sprint, C.Movement.ModeId, "sprint ends when stamina is gone");
            Assert.AreEqual(0f, C.Resources.Stamina.Current, 1e-3f);
            int depleted = 0;
            foreach (SimEvent e in _events)
                if (e.Type == SimEventType.ResourceDepleted) depleted++;
            Assert.AreEqual(1, depleted);

            Steps(5, InputButton.Dodge, Vector2.up);
            Assert.Less(C.Resources.Stamina.Current, min);
            Assert.AreNotEqual(MovementModeId.Sprint, C.Movement.ModeId, "below SprintMinStamina cannot re-enter");
        }

        [Test]
        public void Sprint_WithoutStaminaPool_IsNotGated()
        {
            SimRunner r = SprintRig(0f);
            C.Resources.Stamina = default;
            int hold = r.Tables.Tuning.Movement.SprintHoldTicks;
            Steps(hold + 5, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(MovementModeId.Sprint, C.Movement.ModeId);
        }

        // ---------------- determinism ----------------

        [Test]
        public void SameInputs_SameStateHash()
        {
            ulong Run()
            {
                ActionDefinition d = A(1, 12, ActionTier.Evade, cost: 12f, cdSlot: 2, cdTicks: 20);
                ActionDefinition l = A(2, 8);
                Rig(Bake(new[] { d, l }, new[] { T(d, AuthoringButton.Dodge), T(l) }), regen: 0.5f, delay: 15);
                for (int t = 0; t < 200; t++)
                    Step(t % 37 < 3 ? InputButton.Dodge : t % 11 < 2 ? InputButton.LightAttack : InputButton.None);
                return (ulong)_r.Hash();
            }

            Assert.AreEqual(Run(), Run());
        }
    }
}
