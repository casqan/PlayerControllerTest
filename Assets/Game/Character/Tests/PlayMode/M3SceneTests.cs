using System.Collections;
using Game.Character.Runtime;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>M3 scene: the player walks to the training dummy and fights it; barrels and stamina work; no console errors.</summary>
    public class M3SceneTests
    {
        private const string SceneName = "M3_Combat";
        private Scene _scene;

        private sealed class FightInput : IInputSource
        {
            public LocalTickRunner Runner;
            public int Target;
            public InputButton Press = InputButton.LightAttack;
            public bool Attack;
            public bool Dodge;
            private int _t;

            public TickInput Sample(int tick)
            {
                var i = new TickInput();
                ref WorldState w = ref Runner.Runner.World;
                Vector3 p = w.Character(Runner.PlayerEntityId).Motor.Position;
                Vector3 d = w.Character(Target).Motor.Position - p;
                d.y = 0f;
                i.CameraYawDegrees = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                if (Dodge) { i.SetHeld(InputButton.Dodge, _t++ % 40 < 2); return i; }
                if (d.magnitude > 1.6f) i.Move = new Vector2(0f, 1f);
                else if (Attack) i.SetHeld(Press, _t++ % 14 < 2);
                return i;
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Scene empty = SceneManager.CreateScene("Empty_" + System.Guid.NewGuid().ToString("N"));
            SceneManager.SetActiveScene(empty);
            if (_scene.IsValid() && _scene.isLoaded) yield return SceneManager.UnloadSceneAsync(_scene);
        }

        private IEnumerator Load()
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName(SceneName);
            Assert.IsTrue(_scene.isLoaded, "M3 scene must be in the build settings");
        }

        [UnityTest]
        public IEnumerator Attacks_DamageDummy_ReactAndHitStop()
        {
            yield return Load();
            var setup = Object.FindFirstObjectByType<CombatSceneSetup>();
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            int dummy = setup.DummyEntityIds[0];
            var input = new FightInput { Runner = runner, Target = dummy, Attack = true };
            runner.InputSource = input;
            float h0 = runner.Runner.World.Character(dummy).Resources.Health.Current;
            bool reacted = false, frozen = false;
            runner.TickSimulated += _ =>
            {
                ref CharacterState c = ref runner.Runner.World.Character(dummy);
                if (c.Reaction.Tier >= ReactionTier.Stagger) reacted = true;
                if (runner.Runner.World.Character(runner.PlayerEntityId).TimeScale.DeltaFx == 0) frozen = true;
            };
            for (int f = 0; f < 900 && !(reacted && frozen); f++) yield return null;
            float h1 = runner.Runner.World.Character(dummy).Resources.Health.Current;
            Assert.Less(h1, h0, "dummy lost health");
            Assert.IsTrue(reacted, "dummy started a Stagger+ reaction");
            Assert.IsTrue(frozen, "attacker hit-stop (DeltaFx 0) happened");
        }

        [UnityTest]
        public IEnumerator Dodge_CostsStamina()
        {
            yield return Load();
            var setup = Object.FindFirstObjectByType<CombatSceneSetup>();
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            runner.InputSource = new FightInput { Runner = runner, Target = setup.DummyEntityIds[0], Dodge = true };
            float min = 1000f;
            runner.TickSimulated += _ => min = Mathf.Min(min, runner.Runner.World.Character(runner.PlayerEntityId).Resources.Stamina.Current);
            for (int f = 0; f < 90; f++) yield return null;
            Assert.Less(min, 100f - 5f, "dodge spent stamina");
        }

        [UnityTest]
        public IEnumerator Barrel_HitByAttack_DetonatesAndDamagesDummy()
        {
            yield return Load();
            var setup = Object.FindFirstObjectByType<CombatSceneSetup>();
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            int dummy = setup.DummyEntityIds[1];
            int barrel = setup.BarrelPropIds[0]; // next to dummy 2
            float h0 = runner.Runner.World.Character(dummy).Resources.Health.Current;
            // Face and walk to the barrel by targeting the dummy next to it; its swing reaches both.
            var input = new FightInput { Runner = runner, Target = dummy, Attack = true };
            runner.InputSource = input;
            bool detonated = false;
            runner.TickSimulated += _ =>
            {
                ref WorldState w = ref runner.Runner.World;
                for (int e = 0; e < w.Events.Count; e++)
                    if (w.Events.Get(e).Type == SimEventType.PropDetonated) detonated = true;
            };
            for (int f = 0; f < 1500 && !detonated; f++) yield return null;
            Assert.IsTrue(detonated, "a barrel detonated");
            for (int f = 0; f < 10; f++) yield return null;
            Assert.Less(runner.Runner.World.Character(dummy).Resources.Health.Current, h0);
            Assert.IsNotNull(setup);
            Assert.GreaterOrEqual(barrel, 1);
        }
    }
}
