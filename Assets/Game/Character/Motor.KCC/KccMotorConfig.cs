using UnityEngine;

namespace Game.Character.Motor.KCC
{
    /// <summary>
    /// Tuning / collision config for the KCC adapter (data, not state). Immutable at runtime: the adapter copies it into
    /// each KinematicCharacterMotor when the motor is created. Changing it mid-session is not rollback-safe.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/KCC Motor Config", fileName = "KccMotorConfig")]
    public sealed class KccMotorConfig : ScriptableObject
    {
        [Header("Capsule")]
        public float CapsuleRadius = 0.4f;
        public float CapsuleHeight = 1.8f;
        public float CapsuleYOffset = 0.9f;

        [Header("Collision layers")]
        [Tooltip("Static level geometry. Empty = Default + StaticWorld.")]
        public LayerMask StaticGeometryLayers;
        [Tooltip("Sim-owned kinematic props (WorldState.Props). Empty = SimProp.")]
        public LayerMask SimPropLayers;
        [Tooltip("Layer the motor capsule lives on. Never collidable. Empty name = \"Character\".")]
        public string CharacterLayerName = SimPhysicsLayers.CharacterName;

        [Header("Grounding")]
        [Range(0f, 89f)] public float MaxStableSlopeAngle = 50f;
        public float GroundDetectionExtraDistance = 0f;

        [Header("Steps / ledges")]
        public float MaxStepHeight = 0.35f;
        public bool LedgeAndDenivelationHandling = true;
        public float MaxStableDistanceFromLedge = 0.4f;
        [Range(1f, 180f)] public float MaxStableDenivelationAngle = 180f;

        [Header("Solver")]
        public int MaxMovementIterations = 5;
        public int MaxDecollisionIterations = 1;

        public static KccMotorConfig CreateDefault()
        {
            var c = CreateInstance<KccMotorConfig>();
            c.hideFlags = HideFlags.DontSave;
            return c;
        }

        public LayerMask ResolvedStaticLayers =>
            StaticGeometryLayers.value != 0 ? StaticGeometryLayers : SimPhysicsLayers.DefaultStaticGeometryMask;

        public LayerMask ResolvedSimPropLayers =>
            SimPropLayers.value != 0 ? SimPropLayers : SimPhysicsLayers.DefaultSimPropMask;

        /// <summary>Layer index of the motor capsule (-1 if undefined: falls back to Ignore Raycast).</summary>
        public int ResolvedCharacterLayer
        {
            get
            {
                int l = LayerMask.NameToLayer(string.IsNullOrEmpty(CharacterLayerName) ? SimPhysicsLayers.CharacterName : CharacterLayerName);
                return l >= 0 ? l : 2;
            }
        }

        /// <summary>What KCC may collide with: static geometry + sim props, never the character layer.</summary>
        public int CollidableMask => (ResolvedStaticLayers.value | ResolvedSimPropLayers.value) & ~(1 << ResolvedCharacterLayer);
    }
}
