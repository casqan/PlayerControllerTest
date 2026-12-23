using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>M3 task 07b: ActionRejectedResource is emitted once when a fired intent fails only on a resource / cooldown requirement.</summary>
    public class ActionRejectedResourceTests
    {
        private const int Moveset = 10;
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
        }

        private SimRunner Rig(float cost, int cooldownSlot = 0, int cooldownTicks = 0)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Costly";
            a.SetStableId(1);
            a.lengthTicks = 6;
            a.stopAtLedge = false;
            a.startCostResource = ResourceKind.Stamina;
            a.startCostAmount = cost;
            a.cooldownSlot = cooldownSlot;
            a.cooldownTicks = cooldownTicks;
            var m = ScriptableObject.CreateInstance<MovesetDefinition>();
            m.name = "Moveset";
            m.SetStableId(Moveset);
            m.actions.Add(a);
            m.entryTransitions.Add(new TransitionAuthoring { target = a, button = AuthoringButton.LightAttack });
            _created.Add(a);
            _created.Add(m);
            SimTables t = SimTablesBaker.Bake(new List<IdentifiedDefinition> { a, m });
            var r = new SimRunner(new FlatGroundTestMotor(), t, SimConstants.DefaultHistoryTicks, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, MovesetId = Moveset }, t);
            ref CharacterState c = ref r.World.Character(1);
            c.Motor.IsStableOnGround = 1;
            c.Motor.FoundAnyGround = 1;
            c.Resources.Stamina.Max = 100f;
            c.Resources.Stamina.Current = 5f;
            r.SaveSnapshot();
            return r;
        }

        private static List<SimEvent> Step(SimRunner r, bool held)
        {
            var inputs = new TickInputs();
            inputs.AtSlot(0).ButtonsHeld = held ? (uint)InputButton.LightAttack : 0u;
            r.Step(in inputs);
            var l = new List<SimEvent>();
            for (int i = 0; i < r.World.Events.Count; i++)
                if (r.World.Events.Get(i).Type == SimEventType.ActionRejectedResource) l.Add(r.World.Events.Get(i));
            return l;
        }

        [Test]
        public void InsufficientStamina_EmitsOnce_WithAmountAndKind()
        {
            SimRunner r = Rig(30f);
            List<SimEvent> first = Step(r, true);
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(30f, first[0].ParamF0);
            Assert.AreEqual((int)ResourceKind.Stamina, first[0].Param1);
            Assert.AreEqual(1, first[0].EntityId);
            Assert.AreEqual(0, r.World.Character(1).Action.ActionId);
            Assert.AreNotEqual(0u, first[0].EventId);
            int more = 0;
            for (int i = 0; i < 12; i++) more += Step(r, true).Count; // intent stays buffered and retries
            Assert.AreEqual(0, more, "retries of the same buffered intent do not re-emit");
        }

        [Test]
        public void NewPressAfterRelease_EmitsAgain_WithDifferentId()
        {
            SimRunner r = Rig(30f);
            SimEvent a = Step(r, true)[0];
            Step(r, false);
            List<SimEvent> again = Step(r, true);
            Assert.AreEqual(1, again.Count);
            Assert.AreNotEqual(a.EventId, again[0].EventId);
        }

        [Test]
        public void EnoughStamina_NoEvent_AndActionStarts()
        {
            SimRunner r = Rig(30f);
            r.World.Character(1).Resources.Stamina.Current = 100f;
            r.SaveSnapshot();
            Assert.AreEqual(0, Step(r, true).Count);
            Assert.AreEqual(1, r.World.Character(1).Action.ActionId);
        }

        [Test]
        public void OnCooldown_EmitsKindZero_WithRemainingTicks()
        {
            SimRunner r = Rig(0.0001f, cooldownSlot: 1, cooldownTicks: 60);
            r.World.Character(1).Resources.Stamina.Current = 100f;
            r.SaveSnapshot();
            Step(r, true); // starts, arms the cooldown
            for (int i = 0; i < 12; i++) Step(r, false); // action ends
            List<SimEvent> ev = Step(r, true);
            Assert.AreEqual(1, ev.Count);
            Assert.AreEqual(0, ev[0].Param1, "cooldown = ResourceKind.None");
            Assert.Greater(ev[0].ParamF0, 0f);
        }
    }
}
