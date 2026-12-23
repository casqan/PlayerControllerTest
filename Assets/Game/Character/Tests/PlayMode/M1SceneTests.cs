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
    /// End-to-end smoke test of the M1 test scene: LocalTickRunner + KCC + presenter + camera, driven by a scripted
    /// <see cref="IInputSource"/> instead of devices (run → sprint → jump, camera yaw 180° so the stick is camera-relative).
    /// Any error/exception logged during the run fails the test (Unity Test Framework default).
    /// </summary>
    public class M1SceneTests
    {
        private const string SceneName = "M1_Movement";

        private Scene _scene;

        /// <summary>Scripted player input keyed by ticks since <see cref="StartTick"/>.</summary>
        private sealed class ScriptedInput : IInputSource
        {
            public int StartTick = -1;
            public const int RunFrom = 20, SprintFrom = 140, JumpFrom = 260, JumpUntil = 290, StopAt = 400;
            public int Calls;

            public TickInput Sample(int tick)
            {
                Calls++;
                if (StartTick < 0) StartTick = tick;
                int t = tick - StartTick;
                var i = new TickInput();
                i.CameraYawDegrees = 180f; // camera looks toward -Z: stick forward runs toward -Z
                if (t >= RunFrom && t < StopAt) i.Move = new Vector2(0f, 1f);
                i.SetHeld(InputButton.Dodge, t >= SprintFrom && t < StopAt);
                i.SetHeld(InputButton.Jump, t >= JumpFrom && t < JumpUntil);
                return i;
            }
        }

        private static CharacterState Get(LocalTickRunner runner, int id) => runner.Runner.World.Character(id);

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // Leave an empty scene so the level and runner don't leak into other PlayMode tests.
            Scene empty = SceneManager.CreateScene("Empty_" + System.Guid.NewGuid().ToString("N"));
            SceneManager.SetActiveScene(empty);
            if (_scene.IsValid() && _scene.isLoaded) yield return SceneManager.UnloadSceneAsync(_scene);
        }

        [UnityTest]
        public IEnumerator M1Scene_ScriptedRunSprintJump_MovesJumpsAndStaysAboveGround()
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            _scene = SceneManager.GetSceneByName(SceneName);
            Assert.IsTrue(_scene.isLoaded, "M1 scene must be in the build settings");

            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            Assert.IsNotNull(runner, "scene has a LocalTickRunner");
            Assert.IsTrue(runner.IsInitialized);
            var presenter = Object.FindFirstObjectByType<CharacterPresenter>();
            Assert.IsNotNull(presenter);
            Assert.AreEqual(runner.PlayerEntityId, presenter.EntityId, "presenter bound to the player entity");
            Assert.IsNotNull(Object.FindFirstObjectByType<FreeLookCameraRig>(), "camera rig present");

            var script = new ScriptedInput();
            runner.InputSource = script;
            int id = runner.PlayerEntityId;
            MovementTuning tuning = runner.Tables.Tuning.Movement;

            int jumped = 0, landedAfterJump = 0;
            bool sawSprint = false, sawAirborne = false, animatorLeftGround = false;
            float maxY = float.MinValue, minY = float.MaxValue;
            runner.TickSimulated += tick =>
            {
                ref WorldState w = ref runner.Runner.World;
                for (int e = 0; e < w.Events.Count; e++)
                {
                    SimEvent ev = w.Events.Get(e);
                    if (ev.EntityId != id) continue;
                    if (ev.Type == SimEventType.Jumped) jumped++;
                    if (ev.Type == SimEventType.Landed && jumped > 0) landedAfterJump++;
                }
            };

            // 1) Real-time ticking through Update for a moment (frame-time accumulator path).
            int startTick = runner.Tick;
            float deadline = Time.realtimeSinceStartup + 10f;
            while (runner.Tick < startTick + 30 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.GreaterOrEqual(runner.Tick, startTick + 30, "runner advances ticks in real time");
            Assert.Greater(script.Calls, 0, "runner samples the input source");

            // 2) Drive the rest deterministically: pause the accumulator and step a few ticks per rendered frame.
            runner.Paused = true;
            Vector3 runStart = default;
            while (script.StartTick < 0 || runner.Tick - script.StartTick < ScriptedInput.StopAt + 60)
            {
                runner.StepTicks(4);
                yield return null;

                CharacterState c = Get(runner, id);
                int t = runner.Tick - script.StartTick;
                Vector3 p = c.Motor.Position;
                Assert.IsFalse(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z), $"NaN position at t={t}");
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
                if (c.Movement.ModeId == MovementModeId.Sprint) sawSprint = true;
                if (c.Movement.ModeId == MovementModeId.Airborne && t > ScriptedInput.JumpFrom) sawAirborne = true;
                if (presenter.Animator != null && !presenter.Animator.GetBool(CharacterPresenter.GroundedParam)) animatorLeftGround = true;
                if (t >= ScriptedInput.RunFrom && t < ScriptedInput.RunFrom + 4) runStart = p;

                if (t >= ScriptedInput.SprintFrom - 4 && t < ScriptedInput.SprintFrom)
                {
                    Assert.AreEqual(tuning.RunSpeed, c.Motor.BaseVelocity.magnitude, 0.1f, "running at run speed");
                    Assert.Less(p.z, runStart.z - 0.5f * tuning.RunSpeed, "camera-relative stick moved toward -Z");
                    Assert.AreEqual(0f, p.x, 0.05f, "no sideways drift");
                }

                // Paused: presenter renders the latest tick exactly (alpha = 1).
                Assert.Less(Vector3.Distance(presenter.transform.position, p), 1e-3f, "presenter follows sim");
            }

            CharacterState end = Get(runner, id);
            Assert.IsTrue(sawSprint, "entered Sprint while holding Dodge");
            Assert.IsTrue(sawAirborne, "went airborne after the jump press");
            Assert.AreEqual(1, jumped, "exactly one Jumped event");
            Assert.AreEqual(1, landedAfterJump, "exactly one Landed after the jump");
            Assert.Greater(maxY, 0.8f * tuning.JumpHeight, "jump reached near the tuned height");
            Assert.Greater(minY, -0.05f, "never sank below the ground");
            Assert.IsTrue(end.Motor.IsGrounded, "grounded at the end");
            Assert.AreEqual(MovementModeId.Grounded, end.Movement.ModeId);
            Assert.Less(end.Motor.BaseVelocity.magnitude, 0.05f, "stopped after the stick was released");
            // The Playables graph (LocomotionClipSet on the prefab) drives the pose; Animator parameters only exist on the controller path.
            if (presenter.Graph == null) Assert.IsTrue(animatorLeftGround, "animator saw the airborne state");

            // 3) Rollback hook used by torture mode: replay the last 8 ticks and get the same state.
            ulong before = runner.Runner.Hash();
            Assert.IsTrue(runner.RollbackAndReplay(runner.Tick - 8));
            Assert.AreEqual(before, runner.Runner.Hash(), "rollback + replay reproduces the state");
        }
    }
}
