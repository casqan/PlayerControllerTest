using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.DebugTools;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>
    /// Replay audit (M2 task 06) on the real sword content: scripted mashed light presses, light -> heavy-hold charge,
    /// a dodge mid-string and a sprint -> dash attack run through a SimRunner with a diagnostics sink; every buffered
    /// intent must end Accepted / Replaced / Expired and fire on the first legal tick.
    /// </summary>
    public class IntentAuditTests
    {
        private const string RegistryPath = "Assets/Game/Content/DefinitionRegistry.asset";
        private const string TuningPath = "Assets/Game/Content/SimTuning.asset";
        private const string MovesetPath = "Assets/Game/Content/Actions/Sword_Moveset.asset";
        private const int Ticks = 900;

        private DefinitionRegistry _registry;

        private static int PlayerArchetypeId() =>
            AssetDatabase.LoadAssetAtPath<CharacterArchetypeDefinition>("Assets/Game/Content/Combat/Archetypes/Archetype_Player.asset").StableId;
        private SimTables _tables;
        private int _movesetId;
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>();

        [SetUp]
        public void SetUp()
        {
            _registry = AssetDatabase.LoadAssetAtPath<DefinitionRegistry>(RegistryPath);
            Assert.NotNull(_registry, "DefinitionRegistry missing");
            _tables = SimTablesBaker.Bake(_registry, AssetDatabase.LoadAssetAtPath<SimTuningAsset>(TuningPath));
            var moveset = AssetDatabase.LoadAssetAtPath<MovesetDefinition>(MovesetPath);
            Assert.NotNull(moveset, "Sword_Moveset missing");
            _movesetId = moveset.StableId;
            Assert.Greater(_movesetId, 0);
            foreach (RegistryEntry e in _registry.Data.Entries)
                if (e.Asset != null) _ids[e.Asset.name] = e.Id;
        }

        private SimRunner NewRunner()
        {
            var r = new SimRunner(new FlatGroundTestMotor(), _tables, 2048, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, MovesetId = _movesetId, ArchetypeId = PlayerArchetypeId() }, _tables);
            r.World.Character(1).Motor.IsStableOnGround = 1;
            r.World.Character(1).Motor.FoundAnyGround = 1;
            r.SaveSnapshot();
            return r;
        }

        private struct Seg
        {
            public int From, To;
            public InputButton Held;
            public Vector2 Move;
        }

        private static List<Seg> Script()
        {
            var s = new List<Seg>();
            // A. mashed light presses (2 ticks down, 3 up) for ~170 ticks.
            for (int t = 10; t < 180; t += 5) s.Add(new Seg { From = t, To = t + 2, Held = InputButton.LightAttack });
            // C. Light, then Heavy held for a charge.
            s.Add(new Seg { From = 320, To = 322, Held = InputButton.LightAttack });
            s.Add(new Seg { From = 335, To = 395, Held = InputButton.HeavyAttack });
            // D. dodge mid-string (stick forward), later a backstep (neutral stick).
            s.Add(new Seg { From = 480, To = 482, Held = InputButton.LightAttack });
            s.Add(new Seg { From = 492, To = 494, Held = InputButton.Dodge, Move = new Vector2(0f, 1f) });
            s.Add(new Seg { From = 560, To = 562, Held = InputButton.Dodge });
            // E. dodge, keep Dodge + stick held -> sprint, then Light -> dash attack.
            s.Add(new Seg { From = 640, To = 740, Held = InputButton.Dodge, Move = new Vector2(0f, 1f) });
            s.Add(new Seg { From = 735, To = 738, Held = InputButton.LightAttack | InputButton.Dodge, Move = new Vector2(0f, 1f) });
            return s;
        }

        private static TickInputs InputsAt(List<Seg> script, int tick)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            foreach (Seg g in script)
            {
                if (tick < g.From || tick >= g.To) continue;
                i.ButtonsHeld |= (uint)g.Held;
                if (g.Move != Vector2.zero) i.Move = g.Move;
            }

            return inputs;
        }

        private IntentAuditResult RunAudit(bool torture, out ulong finalHash, out long divergences, out List<int> started)
        {
            SimRunner r = NewRunner();
            List<Seg> script = Script();
            RollbackTorture t = torture ? new RollbackTorture(r, 0xC0FFEE) : null;
            IntentAuditResult res = IntentAudit.Run(r, Ticks, tick => InputsAt(script, tick), _ => t?.Step());
            finalHash = r.Hash();
            divergences = t?.Divergences ?? 0;
            started = res.StartedActions;
            return res;
        }

        [Test]
        public void ScriptedSession_AllIntentsFireOnFirstLegalTick()
        {
            IntentAuditResult res = RunAudit(false, out _, out _, out List<int> started);
            TestContext.WriteLine(res.ToString());
            Assert.AreEqual(0, res.FiredLate, res.ToString());
            Assert.AreEqual(0, res.FiredIllegal, res.ToString());
            Assert.AreEqual(0, res.SilentDrops, res.ToString());
            Assert.Greater(res.Intents, 10);
            Assert.AreEqual(res.Intents, res.Accepted + res.Replaced + res.Expired + res.PendingAtEnd, res.ToString());
            Assert.AreEqual(res.Accepted, res.FiredFirstLegal);
            Assert.Greater(res.DroppedNoBufferWindow, 0, "mashing should drop some early presses by design");

            foreach (string n in new[] { "Sword_Light_1", "Sword_Light_2", "Sword_Light_3", "Sword_Light_4", "Sword_Charge_Slash", "Ground_Dodge", "Backstep" })
                Assert.Contains(_ids[n], started, n + " never started. " + res);
            Assert.Contains(_ids["Sword_Dash_Attack"], started, "dash attack never started (sprint -> light). " + res);
        }

        [Test]
        public void ScriptedSession_FourHitStringIsReachedInOrder()
        {
            RunAudit(false, out _, out _, out List<int> started);
            int i1 = started.IndexOf(_ids["Sword_Light_1"]);
            Assert.GreaterOrEqual(i1, 0);
            Assert.AreEqual(_ids["Sword_Light_2"], started[i1 + 1]);
            Assert.AreEqual(_ids["Sword_Light_3"], started[i1 + 2]);
            Assert.AreEqual(_ids["Sword_Light_4"], started[i1 + 3]);
        }

        [Test]
        public void ScriptedSession_RollbackTortureHasZeroDivergences_AndMatchesPlainRun()
        {
            RunAudit(false, out ulong plain, out _, out _);
            IntentAuditResult res = RunAudit(true, out ulong tortured, out long divergences, out _);
            Assert.AreEqual(0, divergences, "rollback torture diverged");
            Assert.AreEqual(plain, tortured, "torture run changed the final state");
            Assert.AreEqual(0, res.FiredLate, res.ToString());
            Assert.AreEqual(0, res.SilentDrops, res.ToString());
        }
    }
}
