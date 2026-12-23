using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Stateless helpers shared by the Edges / Buffer / Action phases (M2, Design/02, 04, 05): intent categories and
    /// tiers, same-tick priority, the per-tick <see cref="IntentContext"/>, stick direction classification and the
    /// diagnostics record helper.
    /// </summary>
    public static unsafe class ActionInput
    {
        /// <summary>Intent category of a single button; <see cref="CancelCategory.None"/> for buttons that start no action (Aim, LockOn, Interact).</summary>
        public static CancelCategory CategoryOf(InputButton button)
        {
            switch (button)
            {
                case InputButton.LightAttack:
                case InputButton.HeavyAttack:
                case InputButton.Fire:
                    return CancelCategory.Basic;
                case InputButton.Dodge: return CancelCategory.Evade;
                case InputButton.Ultimate: return CancelCategory.Ultimate;
                case InputButton.Jump: return CancelCategory.Jump;
                case InputButton.SkillSlot0:
                case InputButton.SkillSlot1:
                case InputButton.SkillSlot2:
                case InputButton.SkillSlot3:
                case InputButton.SkillSlot4:
                case InputButton.SkillSlot5:
                case InputButton.SkillSlot6:
                case InputButton.SkillSlot7:
                    return CancelCategory.Skill;
                default: return CancelCategory.None;
            }
        }

        /// <summary>Buffer tier of a category: Locomotion (Jump) &lt; Basic &lt; Skill &lt; Evade &lt; Ultimate. None = -1.</summary>
        public static int BufferTier(CancelCategory category)
        {
            switch (category)
            {
                case CancelCategory.Jump:
                case CancelCategory.Locomotion: return (int)ActionTier.Locomotion;
                case CancelCategory.Basic: return (int)ActionTier.Basic;
                case CancelCategory.Skill: return (int)ActionTier.Skill;
                case CancelCategory.Evade: return (int)ActionTier.Evade;
                case CancelCategory.Ultimate: return (int)ActionTier.Ultimate;
                default: return -1;
            }
        }

        /// <summary>Same-tier tie-break (higher wins): Evade &gt; Ultimate &gt; Skill (slot 0 first) &gt; Heavy &gt; Light &gt; Fire &gt; Jump.</summary>
        public static int Priority(InputButton button)
        {
            switch (button)
            {
                case InputButton.Dodge: return 100;
                case InputButton.Ultimate: return 90;
                case InputButton.HeavyAttack: return 40;
                case InputButton.LightAttack: return 30;
                case InputButton.Fire: return 20;
                case InputButton.Jump: return 10;
                default:
                    int bit = InputButtons.BitIndex(button);
                    int slot = bit - InputButtons.BitIndex(InputButton.SkillSlot0);
                    return slot >= 0 && slot < 8 ? 80 - slot : 0; // 80 .. 73
            }
        }

        /// <summary>The character's moveset row from <see cref="EquipmentState.ComposedMovesetId"/> (M2: the moveset id); false if none.</summary>
        public static bool TryGetMoveset(in CharacterState c, SimTables tables, out MovesetRow moveset)
        {
            int id = (int)c.Equipment.ComposedMovesetId;
            if (id == 0)
            {
                moveset = default;
                return false;
            }

            return tables.TryGetMoveset(id, out moveset);
        }

        /// <summary>
        /// Phase-2 context: Hold / Release transitions of the current action (or the entry table when there is no
        /// action, or the action has no transitions of its own and only the entry fallback can match).
        /// </summary>
        public static IntentContext BuildContext(in CharacterState c, SimTables tables)
        {
            IntentContext ctx = IntentContext.None;
            if (!TryGetMoveset(in c, tables, out MovesetRow ms)) return ctx;

            ReadOnlySpan<TransitionRow> list = default;
            if (c.Action.ActionId != 0) list = tables.TransitionsFor(in ms, c.Action.ActionId);
            if (list.Length == 0) list = tables.EntryTransitions(in ms);

            int defaultHold = tables.Tuning.Input.DefaultHoldThresholdTicks;
            for (int i = 0; i < list.Length; i++)
            {
                ref readonly TransitionRow tr = ref list[i];
                if (tr.Intent == IntentType.Release)
                {
                    ctx.ReleaseMask |= tr.Button;
                }
                else if (tr.Intent == IntentType.Hold)
                {
                    int bit = InputButtons.BitIndex((InputButton)tr.Button);
                    int eff = tr.HoldTicks > 0 ? tr.HoldTicks : defaultHold;
                    if (eff <= 0) eff = 1;
                    int existing = ctx.HoldThresholdTicks[bit];
                    ctx.HoldMask |= tr.Button;
                    if (existing == 0 || eff < existing) ctx.HoldThresholdTicks[bit] = (ushort)Math.Min(eff, ushort.MaxValue);
                }
            }

            return ctx;
        }

        /// <summary>True (and the world yaw in degrees) if the quantized stick is outside the dead zone.</summary>
        public static bool StickYaw(sbyte moveX, sbyte moveY, ushort cameraYaw, float deadZone, out float yawDegrees)
        {
            float x = TickInput.DequantizeAxis(moveX), y = TickInput.DequantizeAxis(moveY);
            float raw = Mathf.Sqrt(x * x + y * y);
            if (raw <= deadZone || raw <= 1e-6f)
            {
                yawDegrees = 0f;
                return false;
            }

            yawDegrees = TickInput.DequantizeYaw(cameraYaw) + Mathf.Atan2(x, y) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>Classify a stick against a facing: dead zone Neutral, |angle| ≤ 45° Forward, ≥ 135° Back, else Left / Right.</summary>
        public static TransitionDirection ClassifyDirection(sbyte moveX, sbyte moveY, ushort cameraYaw, float facingYaw,
            float deadZone)
        {
            if (!StickYaw(moveX, moveY, cameraYaw, deadZone, out float stickYaw)) return TransitionDirection.Neutral;
            float delta = Mathf.DeltaAngle(facingYaw, stickYaw);
            float abs = Mathf.Abs(delta);
            if (abs <= 45f) return TransitionDirection.Forward;
            if (abs >= 135f) return TransitionDirection.Back;
            return delta > 0f ? TransitionDirection.Right : TransitionDirection.Left;
        }

        /// <summary>Does <paramref name="actual"/> satisfy the transition's <paramref name="required"/> direction?</summary>
        public static bool DirectionMatches(TransitionDirection required, TransitionDirection actual)
        {
            switch (required)
            {
                case TransitionDirection.Any: return true;
                case TransitionDirection.AnyDirectional: return actual != TransitionDirection.Neutral;
                default: return required == actual;
            }
        }

        /// <summary>Yaw (degrees) the character faces: the action's motion yaw during an action, else the motor rotation.</summary>
        public static float FacingYaw(in CharacterState c) =>
            c.Action.ActionId != 0 ? c.Action.MotionYaw : c.Motor.Rotation.eulerAngles.y;

        /// <summary>Current action tick (whole scaled ticks since start); 0 when no action.</summary>
        public static int ActionTick(in CharacterState c) => c.Action.ElapsedTicksFx >> 16;

        // ---------------- Diagnostics ----------------

        /// <summary>Write-only; call only after checking <c>ctx.Diagnostics != null</c>.</summary>
        public static void Report(in SimContext ctx, int entityId, SimTransitionSubject subject,
            SimTransitionOutcome outcome, SimTransitionReason reason, int actionId = 0, int targetActionId = 0,
            uint button = 0, int a = 0, int b = 0, float valueA = 0f, float valueB = 0f)
        {
            ISimDiagnosticsSink sink = ctx.Diagnostics;
            if (sink == null) return;
            var r = new SimTransitionRecord
            {
                Tick = ctx.Tick, EntityId = entityId, Subject = subject, Outcome = outcome, Reason = reason,
                A = a, B = b, ActionId = actionId, TargetActionId = targetActionId, Button = button,
                ValueA = valueA, ValueB = valueB,
            };
            sink.Transition(in r);
        }
    }
}
