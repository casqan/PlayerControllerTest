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

        /// <summary>Walk/run then Light press: scripted tick of each phase (ticks since start).</summary>
        private sealed class MoveThenAttackInput : IInputSource
        {
            public const int RunFrom = 30, RunUntil = 150, AttackAt = 180;
            public int StartTick = -1;

            public TickInput Sample(int tick)
            {
                if (StartTick < 0) StartTick = tick;
                int t = tick - StartTick;
                var i = new TickInput();
                i.CameraYawDegrees = 180f;
                if (t >= RunFrom && t < RunUntil) i.Move = new Vector2(0f, 1f);
                i.SetHeld(InputButton.LightAttack, t >= AttackAt && t < AttackAt + 2);
                return i;
            }
        }

        private static float MaxAngle(Animator a, HumanBodyBones bone, Quaternion reference, ref float best)
        {
            float ang = Quaternion.Angle(a.GetBoneTransform(bone).localRotation, reference);
            if (ang > best) best = ang;
            return ang;
        }

        [UnityTest]
        public IEnumerator M2Scene_Bones_AnimateForLocomotionAndAttack()
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            _scene = SceneManager.GetSceneByName(SceneName);
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            var presenter = Object.FindFirstObjectByType<CharacterPresenter>();
            Assert.IsNotNull(presenter.Graph, "graph exists");
            Animator anim = presenter.Animator;
            Assert.IsNotNull(anim.GetBoneTransform(HumanBodyBones.RightUpperArm), "humanoid avatar bound");

            var script = new MoveThenAttackInput();
            runner.InputSource = script;

            // Settle into idle and take reference poses.
            yield return null;
            while (script.StartTick < 0 || runner.Tick - script.StartTick < 20) yield return null;
            Quaternion idleLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg).localRotation;
            Quaternion idleArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm).localRotation;
            Quaternion idleSpine = anim.GetBoneTransform(HumanBodyBones.Spine).localRotation;

            float runLeg = 0f, runArm = 0f, attackArm = 0f, attackSpine = 0f, attackLeg = 0f, maxActionWeight = 0f;
            int safety = 0;
            while (runner.Tick - script.StartTick < MoveThenAttackInput.AttackAt + 90 && safety++ < 2000)
            {
                int t = runner.Tick - script.StartTick;
                if (t >= MoveThenAttackInput.RunFrom + 40 && t < MoveThenAttackInput.RunUntil)
                {
                    MaxAngle(anim, HumanBodyBones.LeftUpperLeg, idleLeg, ref runLeg);
                    MaxAngle(anim, HumanBodyBones.RightUpperArm, idleArm, ref runArm);
                }
                else if (t >= MoveThenAttackInput.AttackAt)
                {
                    MaxAngle(anim, HumanBodyBones.RightUpperArm, idleArm, ref attackArm);
                    MaxAngle(anim, HumanBodyBones.Spine, idleSpine, ref attackSpine);
                    MaxAngle(anim, HumanBodyBones.LeftUpperLeg, idleLeg, ref attackLeg);
                    maxActionWeight = Mathf.Max(maxActionWeight, presenter.Graph.ActionLayerWeight);
                }

                yield return null;
            }

            Debug.Log($"M2 anim bones: runLeg={runLeg:F1} runArm={runArm:F1} attackArm={attackArm:F1} attackSpine={attackSpine:F1} attackLeg={attackLeg:F1} actionW={maxActionWeight:F2}");
            Assert.Greater(runLeg, 15f, "left upper leg swings while running (locomotion clips play)");
            Assert.Greater(runArm, 10f, "right upper arm swings while running");
            Assert.Greater(maxActionWeight, 0.5f, "action layer weight > 0.5 during the attack");
            Assert.Greater(Mathf.Max(attackArm, attackSpine, attackLeg), 20f, "attack clip moves the body away from idle");
        }
    }
}
