using Game.Character.Input;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>Input-layer latching (Design/02), tested without devices through the pure C# core.</summary>
    public class PlayerInputLatchTests
    {
        private const uint J = (uint)InputButton.Jump;
        private const uint D = (uint)InputButton.Dodge;

        private static FrameInput Frame(uint held, uint pressed = 0, uint released = 0) =>
            new FrameInput { ButtonsHeld = held, ButtonsPressed = pressed, ButtonsReleased = released, FrameSeconds = 1f / 144f };

        private sealed class FixedCamera : ICameraAngleProvider
        {
            public float Yaw, Pitch;
            public bool Available = true;

            public bool TryGetCameraAngles(out float yawDegrees, out float pitchDegrees)
            {
                yawDegrees = Yaw;
                pitchDegrees = Pitch;
                return Available;
            }
        }

        [Test]
        public void ButtonLatch_PressAcrossManyFrames_DeliveredOnce()
        {
            var latch = new ButtonLatch();
            latch.Observe(0);
            latch.Observe(J);
            latch.Observe(J);
            latch.Consume(out uint held, out uint pressed, out uint released);
            Assert.AreEqual(J, held);
            Assert.AreEqual(J, pressed);
            Assert.AreEqual(0u, released);

            latch.Consume(out held, out pressed, out released);
            Assert.AreEqual(J, held, "second tick in the same frame: still held …");
            Assert.AreEqual(0u, pressed, "… but the press is not delivered twice");
        }

        [Test]
        public void ButtonLatch_TapBetweenTicks_IsPressedAndReleased()
        {
            var latch = new ButtonLatch();
            latch.Observe(J);
            latch.Observe(0);
            latch.Consume(out uint held, out uint pressed, out uint released);
            Assert.AreEqual(0u, held);
            Assert.AreEqual(J, pressed);
            Assert.AreEqual(J, released);
        }

        [Test]
        public void ButtonLatch_TapInsideOneFrame_UsesExtraMasks()
        {
            var latch = new ButtonLatch();
            latch.Observe(0, pressedExtra: J, releasedExtra: J);
            latch.Consume(out uint held, out uint pressed, out uint released);
            Assert.AreEqual(0u, held);
            Assert.AreEqual(J, pressed);
            Assert.AreEqual(J, released);
        }

        [Test]
        public void ButtonLatch_ReleaseAndRepress_BetweenTicks()
        {
            var latch = new ButtonLatch();
            latch.Observe(J);
            latch.Consume(out _, out _, out _);
            latch.Observe(0);
            latch.Observe(J);
            latch.Consume(out uint held, out uint pressed, out uint released);
            Assert.AreEqual(J, held);
            Assert.AreEqual(J, pressed);
            Assert.AreEqual(J, released);
        }

        [Test]
        public void Sampler_ToEdges_NoPressLost_ManyFramesPerTick_AndManyTicksPerFrame()
        {
            var sampler = new PlayerInputSampler();
            var edges = new InputEdgeState();
            IntentContext ctx = IntentContext.None;
            InputTuning tuning = InputTuning.Default;
            int pressIntents = 0;

            void Tick()
            {
                TickInput ti = sampler.BuildTick(Vector2.zero, null);
                InputEdgeSystem.Tick(ref edges, ti, ctx, tuning);
                if ((edges.PressIntents & J) != 0) pressIntents++;
            }

            // 1) High frame rate: 3 frames per tick, tap lasting 1 frame (between ticks).
            sampler.ObserveFrame(Frame(0));
            sampler.ObserveFrame(Frame(J, J));
            sampler.ObserveFrame(Frame(0, 0, J));
            Tick();
            Assert.AreEqual(1, pressIntents);
            Assert.IsTrue(edges.IsReleased(InputButton.Jump), "intra-tick tap is also a release");

            // 2) Low frame rate: one frame, then 3 ticks in a row.
            sampler.ObserveFrame(Frame(J, J));
            Tick();
            Tick();
            Tick();
            Assert.AreEqual(2, pressIntents, "press delivered on the first tick only");
            Assert.AreEqual(3, edges.GetHoldTicks(InputButton.Jump));

            // 3) Press + release inside a single frame (Input System WasPressed/WasReleasedThisFrame).
            sampler.ObserveFrame(Frame(0, 0, J));
            Tick();
            sampler.ObserveFrame(Frame(0, J, J));
            Tick();
            Assert.AreEqual(3, pressIntents);
        }

        [Test]
        public void Sampler_BuildTick_QuantizesMoveAndCamera_KeepsLastCameraWhenUnavailable()
        {
            var sampler = new PlayerInputSampler();
            var cam = new FixedCamera { Yaw = 90f, Pitch = 350f }; // euler-style pitch: -10°
            TickInput a = sampler.BuildTick(new Vector2(2f, 0f), cam);
            Assert.AreEqual(127, a.MoveX, "move is clamped to the unit circle");
            Assert.AreEqual(0, a.MoveY);
            Assert.AreEqual(TickInput.QuantizeYaw(90f), a.CameraYaw);
            Assert.AreEqual(TickInput.QuantizePitch(-10f), a.CameraPitch);

            cam.Available = false;
            cam.Yaw = 10f;
            TickInput b = sampler.BuildTick(Vector2.zero, cam);
            Assert.AreEqual(a.CameraYaw, b.CameraYaw);
            Assert.AreEqual(a.CameraPitch, b.CameraPitch);
        }

        [Test]
        public void Sampler_TargetSwitch_LatchedUntilConsumed_AndRearms()
        {
            var sampler = new PlayerInputSampler();
            sampler.ObserveFrame(new FrameInput { LookStick = new Vector2(0.95f, 0.1f), FrameSeconds = 0.01f });
            sampler.ObserveFrame(new FrameInput { LookStick = new Vector2(0.95f, 0.1f), FrameSeconds = 0.01f });
            Assert.AreEqual(TargetSwitchDirection.Right, sampler.BuildTick(Vector2.zero, null).TargetSwitchDir);
            Assert.AreEqual(TargetSwitchDirection.None, sampler.BuildTick(Vector2.zero, null).TargetSwitchDir,
                "held stick does not repeat");

            sampler.ObserveFrame(new FrameInput { LookStick = Vector2.zero, FrameSeconds = 0.01f });
            sampler.ObserveFrame(new FrameInput { LookStick = new Vector2(0f, -1f), FrameSeconds = 0.01f });
            Assert.AreEqual(TargetSwitchDirection.Down, sampler.BuildTick(Vector2.zero, null).TargetSwitchDir);

            // Mouse flick: 60 px in 10 ms = 6000 px/s.
            sampler.ObserveFrame(new FrameInput { MouseDelta = new Vector2(-60f, 5f), FrameSeconds = 0.01f });
            Assert.AreEqual(TargetSwitchDirection.Left, sampler.BuildTick(Vector2.zero, null).TargetSwitchDir);
        }

        [Test]
        public void SkillPages_ModifierSelectsSecondPage_SlotFixedUntilRelease()
        {
            var sampler = new PlayerInputSampler(skillButtonsPerPage: 4);
            uint slot1 = (uint)InputButton.SkillSlot1;
            uint slot5 = (uint)InputButton.SkillSlot5;

            // Physical skill button 1 on page 0 → SkillSlot1.
            sampler.ObserveFrame(new FrameInput { SkillHeld = 1u << 1, SkillPressed = 1u << 1 });
            TickInput a = sampler.BuildTick(Vector2.zero, null);
            Assert.AreEqual(slot1, a.ButtonsHeld);
            Assert.AreEqual(slot1, a.ButtonsLatched);

            // Modifier pressed mid-hold: the held button stays on SkillSlot1.
            sampler.ObserveFrame(new FrameInput { SkillHeld = 1u << 1, SkillPageModifierHeld = true });
            TickInput b = sampler.BuildTick(Vector2.zero, null);
            Assert.AreEqual(slot1, b.ButtonsHeld);
            Assert.AreEqual(0u, b.ButtonsLatched | b.ButtonsReleasedLatched);

            // Release, then press again with the modifier held → SkillSlot5 (page 1).
            sampler.ObserveFrame(new FrameInput { SkillPageModifierHeld = true, SkillReleased = 1u << 1 });
            TickInput c = sampler.BuildTick(Vector2.zero, null);
            Assert.AreEqual(slot1, c.ButtonsReleasedLatched);
            sampler.ObserveFrame(new FrameInput { SkillHeld = 1u << 1, SkillPressed = 1u << 1, SkillPageModifierHeld = true });
            TickInput d = sampler.BuildTick(Vector2.zero, null);
            Assert.AreEqual(slot5, d.ButtonsHeld);
            Assert.AreEqual(slot5, d.ButtonsLatched);
        }

        [Test]
        public void SkillPages_CyclingWrapsAndCapsAtEightSlots()
        {
            var r = new SkillPageResolver(3);
            Assert.AreEqual(2, r.PageCount, "3 buttons per page → 2 full pages within 8 slots");
            Assert.AreEqual(-1, r.SlotFor(1, 2), "page 2 does not exist");
            Assert.AreEqual(5, r.SlotFor(2, 1));
            r.CyclePage(1);
            Assert.AreEqual(1, r.BasePage);
            r.CyclePage(1);
            Assert.AreEqual(0, r.BasePage);
            r.CyclePage(-1);
            Assert.AreEqual(1, r.BasePage);
            Assert.AreEqual(0, r.ActivePage(modifierHeld: true));
        }

        [Test]
        public void Sampler_NonSkillFrameBits_CannotSpoofSkillSlots()
        {
            var sampler = new PlayerInputSampler();
            sampler.ObserveFrame(Frame(D | (uint)InputButton.SkillSlot3, D));
            TickInput t = sampler.BuildTick(Vector2.zero, null);
            Assert.AreEqual(D, t.ButtonsHeld);
        }
    }
}
