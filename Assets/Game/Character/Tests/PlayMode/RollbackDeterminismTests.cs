using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using Game.Character.DebugTools;
using Game.Character.Runtime;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>
    /// M1 done criteria (Implementation-Order): "the determinism test replays a recorded input log to an identical
    /// hash" and "rollback torture mode reports zero divergences over a 10-minute session", in the M1_Movement scene with
    /// real KCC and 3 characters driven by seeded scripted input (run, walk, sprint, jumps, turns, idle, camera yaw).
    /// Ticks are stepped as fast as possible (not real time).
    /// </summary>
    public class RollbackDeterminismTests
    {
        private const string SceneName = "M1_Movement";

        /// <summary>CI length of the soak test (100 s of sim). The explicit test runs the full 10 minutes.</summary>
        public const int CiSoakTicks = 6000;
        public const int TenMinuteTicks = 36000;

        private Scene _scene;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Scene empty = SceneManager.CreateScene("Empty_" + Guid.NewGuid().ToString("N"));
            SceneManager.SetActiveScene(empty);
            if (_scene.IsValid() && _scene.isLoaded) yield return SceneManager.UnloadSceneAsync(_scene);
        }

        private IEnumerator LoadScene(Action<LocalTickRunner> done)
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            _scene = SceneManager.GetSceneByName(SceneName);
            Assert.IsTrue(_scene.isLoaded, "M1 scene must be in the build settings");
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            Assert.IsNotNull(runner);
            Assert.IsTrue(runner.IsInitialized);
            runner.Paused = true;
            Assert.IsFalse(runner.TortureMode, "torture mode is off by default");

            // Player + 2 dummies, all on seeded scripted input. Spawning raises the history floor (no rollback across it).
            runner.InputSource = new SeededInputScript(11);
            int a = runner.SpawnCharacter(new Vector3(-4f, 0.05f, 3f), Quaternion.identity);
            int b = runner.SpawnCharacter(new Vector3(4f, 0.05f, -3f), Quaternion.Euler(0f, 90f, 0f));
            runner.SetInputSource(a, new SeededInputScript(22));
            runner.SetInputSource(b, new SeededInputScript(33));
            done(runner);
        }

        private static IEnumerator Step(LocalTickRunner runner, int ticks, int perFrame = 300)
        {
            for (int done = 0; done < ticks; done += perFrame)
            {
                runner.StepTicks(Math.Min(perFrame, ticks - done));
                yield return null;
            }
        }

        private static void AssertSane(LocalTickRunner runner)
        {
            ref WorldState w = ref runner.Runner.World;
            for (int id = 1; id <= 3; id++)
            {
                Vector3 p = w.Character(id).Motor.Position;
                Assert.IsFalse(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z), $"entity {id} NaN");
                Assert.Greater(p.y, -0.5f, $"entity {id} fell through the ground");
            }
        }

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator InputLog_RecordedInScene_ReplaysToIdenticalHash_TwiceAndUnderTorture()
        {
            LocalTickRunner runner = null;
            yield return LoadScene(r => runner = r);

            yield return Step(runner, 30); // settle, then record from mid-session
            runner.StartRecording();
            Assert.IsTrue(runner.IsRecording);
            yield return Step(runner, 1800);
            string path = Path.Combine(LocalTickRunner.DefaultLogFolder, "test_determinism.gcil");
            InputLog recorded = runner.StopRecording(path);
            Assert.IsNotNull(recorded);
            Assert.AreEqual(1800, recorded.TickCount);
            Assert.AreEqual(runner.Runner.Hash(), recorded.FinalHash);
            Assert.IsTrue(File.Exists(path));
            AssertSane(runner);

            // Every character actually did things (sprint, jump) – otherwise the test proves little.
            int jumps = 0, sprints = 0;
            InputLog log = InputLog.Load(path);
            for (int i = 0; i < log.TickCount; i++)
                foreach (TickInput ti in log.Frames[i].Inputs)
                {
                    if (ti.IsHeld(InputButton.Jump)) jumps++;
                    if (ti.IsHeld(InputButton.Dodge)) sprints++;
                }
            Assert.Greater(jumps, 50);
            Assert.Greater(sprints, 200);

            InputLogReplayResult first = runner.ReplayLog(log);
            yield return null;
            InputLogReplayResult second = runner.ReplayLog(log);
            yield return null;
            InputLogReplayResult tortured = runner.ReplayLog(log, torture: true, replayTortureSeed: 99);

            Debug.Log($"Determinism: recorded {recorded.FinalHash:X16}\n  replay 1: {first}\n  replay 2: {second}\n  torture: {tortured}");
            Assert.IsTrue(first.Success, first.ToString());
            Assert.IsTrue(second.Success, second.ToString());
            Assert.IsTrue(tortured.Success, tortured.ToString());
            Assert.AreEqual(recorded.FinalHash, first.FinalHash);
            Assert.AreEqual(first.FinalHash, second.FinalHash);
            Assert.AreEqual(first.FinalHash, tortured.FinalHash);
            Assert.AreEqual(30, first.CheckpointsVerified);
            Assert.Greater(tortured.TortureRollbacks, 1700);
            Assert.AreEqual(0, tortured.TortureDivergences);
        }

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator Soak_TortureEveryTick_ZeroDivergences()
        {
            yield return Soak(CiSoakTicks);
        }

        /// <summary>The full "10-minute session" (36,000 ticks). Explicit: run it by name.</summary>
        [UnityTest]
        [Explicit("Long soak (several minutes); run by name")]
        [Timeout(3600000)]
        public IEnumerator Soak_TenMinuteSession_36000Ticks_ZeroDivergences()
        {
            yield return Soak(TenMinuteTicks);
        }

        private IEnumerator Soak(int ticks)
        {
            LocalTickRunner runner = null;
            yield return LoadScene(r => runner = r);

            runner.ConfigureTorture(0x5EED);
            runner.TortureMode = true;
            RollbackTorture torture = runner.Torture;
            Assert.IsNotNull(torture);

            int jumpsSeen = 0, sprintsSeen = 0;
            runner.TickSimulated += _ =>
            {
                ref WorldState w = ref runner.Runner.World;
                for (int id = 1; id <= 3; id++)
                {
                    ref CharacterState c = ref w.Character(id);
                    if (c.Movement.ModeId == MovementModeId.Sprint) sprintsSeen++;
                    if (c.Movement.JumpCount > 0) jumpsSeen++;
                }
            };

            var sw = Stopwatch.StartNew();
            int start = runner.Tick;
            yield return Step(runner, ticks, 600);
            sw.Stop();
            AssertSane(runner);

            double ms = sw.Elapsed.TotalMilliseconds;
            Debug.Log($"Soak: {runner.Tick - start} ticks ({(runner.Tick - start) / 60f / 60f:0.0} min of sim) with torture every tick " +
                      $"in {ms / 1000.0:0.0} s wall ({ms / ticks:0.000} ms/tick incl. replays); rollbacks {torture.Rollbacks}, " +
                      $"replayed ticks {torture.ReplayedTicks}, skipped {torture.Skipped}, divergences {torture.Divergences}; " +
                      $"sprint-ticks {sprintsSeen}, airborne-jump-ticks {jumpsSeen}; final hash {runner.Runner.Hash():X16}");

            Assert.AreEqual(0, torture.Divergences, torture.FirstDivergence?.ToString());
            Assert.Greater(torture.Rollbacks, ticks - 16);
            Assert.Greater(sprintsSeen, 0);
            Assert.Greater(jumpsSeen, 0);
            runner.TortureMode = false;
        }
    }
}
