using System;
using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>Authoring mirror of <see cref="CancelCategory"/> (int-backed for serialization).</summary>
    [Flags]
    public enum CancelCategoryMask
    {
        None = 0,
        Locomotion = 1 << 0,
        Jump = 1 << 1,
        Basic = 1 << 2,
        Skill = 1 << 3,
        Evade = 1 << 4,
        Ultimate = 1 << 5,
    }

    /// <summary>Authoring mirror of a single <see cref="InputButton"/> (int-backed; values equal the bit values).</summary>
    public enum AuthoringButton
    {
        Jump = 1 << 0,
        Dodge = 1 << 1,
        LightAttack = 1 << 2,
        HeavyAttack = 1 << 3,
        Aim = 1 << 4,
        Fire = 1 << 5,
        LockOn = 1 << 6,
        Interact = 1 << 7,
        Ultimate = 1 << 8,
        SkillSlot0 = 1 << 9,
        SkillSlot1 = 1 << 10,
        SkillSlot2 = 1 << 11,
        SkillSlot3 = 1 << 12,
        SkillSlot4 = 1 << 13,
        SkillSlot5 = 1 << 14,
        SkillSlot6 = 1 << 15,
        SkillSlot7 = 1 << 16,
    }

    /// <summary>Authoring mirror of <see cref="InputButton"/> as a mask (held / not-held conditions).</summary>
    [Flags]
    public enum AuthoringButtonMask
    {
        None = 0,
        Jump = 1 << 0,
        Dodge = 1 << 1,
        LightAttack = 1 << 2,
        HeavyAttack = 1 << 3,
        Aim = 1 << 4,
        Fire = 1 << 5,
        LockOn = 1 << 6,
        Interact = 1 << 7,
        Ultimate = 1 << 8,
        SkillSlot0 = 1 << 9,
        SkillSlot1 = 1 << 10,
        SkillSlot2 = 1 << 11,
        SkillSlot3 = 1 << 12,
        SkillSlot4 = 1 << 13,
        SkillSlot5 = 1 << 14,
        SkillSlot6 = 1 << 15,
        SkillSlot7 = 1 << 16,
    }

    /// <summary>Authoring mirror of <see cref="CharacterFlags"/> (int-backed).</summary>
    [Flags]
    public enum CharacterFlagMask
    {
        None = 0,
        Sprinting = 1 << 0,
        Airborne = 1 << 1,
        LockedOn = 1 << 2,
        Aiming = 1 << 3,
        Dead = 1 << 4,
    }

    [Serializable]
    public class ActionWindowAuthoring
    {
        public ActionWindowType type = ActionWindowType.Active;
        [Min(0)] public int start;
        [Min(0)] public int end;
        [Tooltip("Cancel windows: which input categories may interrupt.")]
        public CancelCategoryMask allowMask;
        [Tooltip("Tracking: deg/tick. Locomotion: weight. SuperArmor: poise bonus.")]
        public float value;
        [Tooltip("Hitbox spec id, cue id, projectile id, perfect-defense kind.")]
        public int param;

        public ActionWindowAuthoring() { }

        public ActionWindowAuthoring(ActionWindowType type, int start, int end, CancelCategoryMask mask = CancelCategoryMask.None,
            float value = 0f, int param = 0)
        {
            this.type = type;
            this.start = start;
            this.end = end;
            allowMask = mask;
            this.value = value;
            this.param = param;
        }
    }

    /// <summary>One action (Design/04). Baked to an <see cref="ActionRow"/> + window / motion pool slices.</summary>
    [CreateAssetMenu(menuName = "Game/Character/Action", fileName = "Action")]
    public sealed class ActionDefinition : IdentifiedDefinition
    {
        [Header("Timing")]
        public ActionTier tier = ActionTier.Basic;
        [Min(1)] public int lengthTicks = 30;
        [Tooltip("Buffer expiry in scaled action ticks; 0 = tuning default.")]
        [Min(0)] public int bufferExpiryTicks;

        [Header("Flags")]
        public bool uncancellable;
        public bool canCancelAnything;
        public bool stopAtLedge = true;
        public bool stopOnTargetContact;
        public bool faceIntentDirection;
        public bool startsJump;
        public bool armsSprint;
        public bool overrideGravity;
        public float gravityScale = 1f;

        [Header("Combat (M3)")]
        [Tooltip("A Forced reaction action: wall / ground impacts apply only while it runs.")]
        public bool forcedReaction;
        [Tooltip("The reaction is airborne (launch).")]
        public bool ungrounded;
        public ResourceKind startCostResource = ResourceKind.None;
        [Min(0f)] public float startCostAmount;
        public ResourceKind perTickCostResource = ResourceKind.None;
        [Min(0f)] public float perTickCost;
        [Tooltip("1-based slot into the character's cooldown table; 0 = no cooldown.")]
        [Range(0, ResourceState.MaxCooldowns)] public int cooldownSlot;
        [Min(0)] public int cooldownTicks;
        [Tooltip("Energy the attacker gains per hit of this action.")]
        [Min(0f)] public float energyGainOnHit;

        [Header("Movement")]
        [Range(0f, 1f)] public float locomotionWeight;
        public ActionMotionKind motionKind = ActionMotionKind.None;
        [Tooltip("CodeCurve: total planar distance in metres.")]
        public float motionDistance;
        [Tooltip("CodeCurve: normalized time 0..1 -> normalized distance 0..1.")]
        public AnimationCurve motionCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [Tooltip("CodeCurve: local direction (x = right, y = forward).")]
        public Vector2 motionDirection = new Vector2(0f, 1f);
        [Tooltip("CodeCurve: total yaw in degrees, eased by the same curve.")]
        public float motionYawDegrees;
        [Tooltip("BakedRootMotion: curve asset.")]
        public ActionMotionCurve motionAsset;

        [Header("Windows")]
        public List<ActionWindowAuthoring> windows = new List<ActionWindowAuthoring>();

        [Header("Presentation (not baked)")]
        [SerializeField] private AnimationClip clip;
        [SerializeField] private float clipSpeed = 1f;
        [SerializeField] private int blendInTicks = 4;
        [SerializeField] private bool loopClip;

        public AnimationClip Clip => clip;
        public float ClipSpeed => clipSpeed;
        public int BlendInTicks => blendInTicks;
        public bool LoopClip => loopClip;

        public override DefinitionKind Kind => DefinitionKind.Action;

        public override void Bake(SimTablesBuilder builder)
        {
            if (lengthTicks < 1) throw new BakeException($"Action '{name}': lengthTicks must be >= 1.");

            var sorted = new List<ActionWindowRow>(windows.Count);
            foreach (ActionWindowAuthoring w in windows)
            {
                if (w.type == ActionWindowType.None) throw new BakeException($"Action '{name}': window with type None.");
                sorted.Add(new ActionWindowRow
                {
                    Type = w.type,
                    Mask = (ushort)(w.type == ActionWindowType.Cancel ? (int)w.allowMask : 0),
                    Start = (ushort)Mathf.Clamp(w.start, 0, ushort.MaxValue),
                    End = (ushort)Mathf.Clamp(w.end, 0, ushort.MaxValue),
                    Value = w.value,
                    Param = w.param,
                });
            }

            // Stable sort by (Start, Type): List.Sort is unstable, so break ties by authored index.
            var order = new int[sorted.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = sorted[a].Start.CompareTo(sorted[b].Start);
                if (c == 0) c = ((int)sorted[a].Type).CompareTo((int)sorted[b].Type);
                return c != 0 ? c : a.CompareTo(b);
            });
            var windowRows = new List<ActionWindowRow>(sorted.Count);
            foreach (int i in order) windowRows.Add(sorted[i]);

            var row = new ActionRow
            {
                LengthTicks = lengthTicks,
                Tier = tier,
                BufferExpiryTicks = (ushort)Mathf.Clamp(bufferExpiryTicks, 0, ushort.MaxValue),
                LocomotionWeight = locomotionWeight,
                GravityScale = gravityScale,
                Flags = BuildFlags(),
                MotionKind = ActionMotionKind.None,
                StartCostResource = startCostResource,
                StartCostAmount = startCostAmount,
                PerTickCostResource = perTickCostResource,
                PerTickCost = perTickCost,
                CooldownSlot = (byte)Mathf.Clamp(cooldownSlot, 0, ResourceState.MaxCooldowns),
                CooldownTicks = (ushort)Mathf.Clamp(cooldownTicks, 0, ushort.MaxValue),
                EnergyGainOnHit = energyGainOnHit,
            };
            row.WindowCount = windowRows.Count;
            row.WindowStart = windowRows.Count > 0 ? builder.AppendPool(PoolKind.ActionWindows, windowRows) : 0;

            List<ActionMotionSample> samples = BuildMotionSamples();
            if (samples != null)
            {
                row.MotionKind = motionKind;
                row.MotionCount = samples.Count;
                row.MotionStart = builder.AppendPool(PoolKind.ActionMotion, samples);
            }

            builder.AddRow(DefinitionKind.Action, StableId, row);
        }

        private ActionFlags BuildFlags()
        {
            ActionFlags f = ActionFlags.None;
            if (uncancellable) f |= ActionFlags.Uncancellable;
            if (canCancelAnything) f |= ActionFlags.CanCancelAnything;
            if (stopAtLedge) f |= ActionFlags.StopAtLedge;
            if (stopOnTargetContact) f |= ActionFlags.StopOnTargetContact;
            if (faceIntentDirection) f |= ActionFlags.FaceIntentDirection;
            if (startsJump) f |= ActionFlags.StartsJump;
            if (armsSprint) f |= ActionFlags.ArmsSprint;
            if (overrideGravity) f |= ActionFlags.OverrideGravityScale;
            if (forcedReaction) f |= ActionFlags.ForcedReaction;
            if (ungrounded) f |= ActionFlags.Ungrounded;
            return f;
        }

        /// <summary>Per-tick cumulative motion samples (lengthTicks + 1) for bake and tooling; null when motionKind is None.</summary>
        public List<ActionMotionSample> BuildMotionSamples()
        {
            int n = lengthTicks + 1;
            switch (motionKind)
            {
                case ActionMotionKind.None:
                    return null;
                case ActionMotionKind.CodeCurve:
                {
                    Vector2 dir = motionDirection.sqrMagnitude > 1e-8f ? motionDirection.normalized : Vector2.up;
                    AnimationCurve curve = motionCurve ?? AnimationCurve.Linear(0f, 0f, 1f, 1f);
                    var list = new List<ActionMotionSample>(n);
                    for (int k = 0; k < n; k++)
                    {
                        float v = curve.Evaluate((float)k / lengthTicks);
                        list.Add(new ActionMotionSample
                        {
                            Forward = v * motionDistance * dir.y,
                            Right = v * motionDistance * dir.x,
                            Yaw = v * motionYawDegrees,
                        });
                    }

                    return list;
                }
                case ActionMotionKind.BakedRootMotion:
                {
                    if (motionAsset == null) throw new BakeException($"Action '{name}': BakedRootMotion needs a motion asset.");
                    int count = motionAsset.SampleCount;
                    if (count == 0) throw new BakeException($"Action '{name}': motion asset '{motionAsset.name}' is empty.");
                    var list = new List<ActionMotionSample>(n);
                    for (int k = 0; k < n; k++)
                    {
                        motionAsset.Get(Mathf.Min(k, count - 1), out float f, out float r, out float y);
                        list.Add(new ActionMotionSample { Forward = f, Right = r, Yaw = y });
                    }

                    return list;
                }
                default:
                    throw new BakeException($"Action '{name}': unknown motion kind {motionKind}.");
            }
        }
    }
}
