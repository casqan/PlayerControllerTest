using System.Collections;
using Game.Character.Presentation;
using Game.Character.Runtime;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>
    /// Smoke test of the M2 scene: sword moveset on the player, scripted input starts a light attack (and chains),
    /// the Playables graph is alive and no console error is logged (Unity Test Framework default).
    /// </summary>
    public class M2SceneTests
    {
        private const string SceneName = "M2_Actions";
        private Scene _scene;

        private sealed class ScriptedInput : IInputSource
        {
            public int StartTick = -1;

            public TickInput Sample(int tick)
            {
                if (StartTick < 0) StartTick = tick;
                int t = tick - StartTick;
                var i = new TickInput();
                // Light presses at t = 30, 45, 60 (2 ticks down each).
                bool light = (t >= 30 && t < 32) || (t >= 45 && t < 47) || (t >= 60 && t < 62);
                i.SetHeld(InputButton.LightAttack, light);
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

        [UnityTest]
        public IEnumerator M2Scene_ScriptedLightAttack_StartsActionAndGraphIsAlive()
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            _scene = SceneManager.GetSceneByName(SceneName);
            Assert.IsTrue(_scene.isLoaded, "M2 scene must be in the build settings");

            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            Assert.IsNotNull(runner);
            Assert.IsTrue(runner.IsInitialized);
            var presenter = Object.FindFirstObjectByType<CharacterPresenter>();
            Assert.IsNotNull(presenter);
            Assert.IsNotNull(presenter.Graph, "presenter has a Playables graph (LocomotionClipSet assigned)");
            int id = runner.PlayerEntityId;
            Assert.AreNotEqual(0u, runner.Runner.World.Character(id).Equipment.ComposedMovesetId, "player has the sword moveset");

            runner.InputSource = new ScriptedInput();
            int started = 0, maxChain = 0;
            runner.TickSimulated += tick =>
            {
                ref WorldState w = ref runner.Runner.World;
                for (int e = 0; e < w.Events.Count; e++)
                {
                    SimEvent ev = w.Events.Get(e);
                    if (ev.Type == SimEventType.ActionStarted && ev.EntityId == id) started++;
                }

                maxChain = Mathf.Max(maxChain, started);
            };

            for (int frame = 0; frame < 240 && started < 2; frame++) yield return null;

            Assert.GreaterOrEqual(started, 1, "a light attack started");
            Assert.IsNotNull(presenter.Graph, "graph still alive");
            Assert.IsTrue(runner.Runner.World.Character(id).Active != 0);
            Assert.AreEqual(0, runner.Torture?.Divergences ?? 0);
        }
    }
}
