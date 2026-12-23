using System;
using Game.Character.Sim;
using KinematicCharacterController;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Motor.KCC
{
    /// <summary>
    /// <see cref="ICharacterMotor"/> backed by Kinematic Character Controller in manual simulation (Design/03, AGENTS.md
    /// rule 9).
    /// <para>
    /// One motor host GameObject (CapsuleCollider + <see cref="KinematicCharacterMotor"/> + <see cref="KccMotorBridge"/>)
    /// per entity id, created lazily on the first <see cref="Move"/> (or explicitly with <see cref="EnsureMotor"/>). The
    /// entity → host table is runtime plumbing, not gameplay state: every <see cref="Move"/> fully loads the host from
    /// <see cref="MotorState"/> (<c>ApplyState</c>), steps it (<c>UpdatePhase1</c> + <c>UpdatePhase2</c>) and writes the
    /// full result back (<c>GetState</c>). The hosts are unregistered from <see cref="KinematicCharacterSystem"/> and the
    /// system's auto-simulation and interpolation are switched off, so KCC never moves them on its own.
    /// </para>
    /// <para>
    /// Physics: <c>Physics.simulationMode = Script</c>, <c>autoSyncTransforms = false</c>. KCC only issues scene queries
    /// against the collidable mask (static geometry + sim props), whose colliders are never moved by this adapter. Whoever
    /// moves static/sim-prop colliders (level load, the future props phase, prop restore on rollback) must call
    /// <see cref="SyncPhysics"/> (Physics.SyncTransforms) before the Motor phase. Character capsules are on the Character
    /// layer, which is never queried, so their stale broadphase poses are irrelevant.
    /// </para>
    /// Requires play mode (KCC's MonoBehaviour Awake/OnEnable must run).
    /// </summary>
    public sealed class KccCharacterMotor : ICharacterMotor, ISimWorldQuery, ISimPropColliders, IDisposable
    {
        private readonly KccMotorConfig _config;
        private readonly int _collidableMask;
        private readonly int _characterLayer;
        private readonly KccMotorBridge[] _hosts = new KccMotorBridge[SimConstants.MaxCharacters + 1];
        private readonly Rigidbody[] _movers = new Rigidbody[SimConstants.MaxProps + 1];

        public KccCharacterMotor(KccMotorConfig config = null)
        {
            _config = config != null ? config : KccMotorConfig.CreateDefault();
            _collidableMask = _config.CollidableMask;
            _characterLayer = _config.ResolvedCharacterLayer;
            ConfigureKccSystem();
        }

        public int CollidableMask => _collidableMask;

        /// <summary>Sync moved static / sim-prop colliders into the physics scene (call before the Motor phase).</summary>
        public static void SyncPhysics() => Physics.SyncTransforms();

        // ---------------- Hosts ----------------

        public bool HasMotor(int entityId) => entityId > 0 && entityId < _hosts.Length && _hosts[entityId] != null;

        /// <summary>The KCC motor for an entity (debug / presentation reads only; never mutate it outside Move).</summary>
        public KinematicCharacterMotor GetMotor(int entityId) => HasMotor(entityId) ? _hosts[entityId].Motor : null;

        public KinematicCharacterMotor EnsureMotor(int entityId) => GetOrCreateHost(entityId).Motor;

        public void DestroyMotor(int entityId)
        {
            if (!HasMotor(entityId)) return;
            DestroyHost(_hosts[entityId]);
            _hosts[entityId] = null;
        }

        public void Dispose()
        {
            for (int i = 0; i < _hosts.Length; i++)
            {
                if (_hosts[i] == null) continue;
                DestroyHost(_hosts[i]);
                _hosts[i] = null;
            }
            Array.Clear(_movers, 0, _movers.Length);
        }

        /// <summary>
        /// Map a sim prop id to the kinematic rigidbody KCC may attach to (moving platforms). Plumbing only, so
        /// <see cref="MotorState.AttachedMoverId"/> can round-trip KCC's AttachedRigidbody.
        /// </summary>
        public void RegisterMover(int propId, Rigidbody body)
        {
            if (propId <= 0 || propId >= _movers.Length) throw new ArgumentOutOfRangeException(nameof(propId));
            _movers[propId] = body;
        }

        public void UnregisterMover(int propId)
        {
            if (propId > 0 && propId < _movers.Length) _movers[propId] = null;
        }

        // ---------------- ISimWorldQuery ----------------

        private const float GroundProbeLift = 0.1f;

        /// <summary>Ray down from slightly above <paramref name="position"/> against static geometry / sim props (triggers ignored).</summary>
        public bool HasGround(Vector3 position, float maxDrop)
        {
            Vector3 origin = position + Vector3.up * GroundProbeLift;
            return Physics.Raycast(origin, Vector3.down, GroundProbeLift + Mathf.Max(0f, maxDrop), _collidableMask,
                QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// Explosion line of sight (M3): false if static geometry blocks the segment. Static layers only: sim props and
        /// characters never block. Triggers are ignored.
        /// </summary>
        public bool LineOfSight(Vector3 from, Vector3 to) =>
            !Physics.Linecast(from, to, _config.ResolvedStaticLayers.value, QueryTriggerInteraction.Ignore);

        // ---------------- ISimPropColliders ----------------

        private readonly SimPropColliderSync _propColliders = new SimPropColliderSync();

        /// <summary>Bind a sim prop id to its collider (SimProp layer). Done by the scene binder; the collider is driven from WorldState.Props only.</summary>
        public void RegisterPropCollider(int propId, Collider collider) => _propColliders.Register(propId, collider);

        public void UnregisterPropCollider(int propId) => _propColliders.Unregister(propId);

        /// <summary>Make every registered prop collider a pure function of <c>world.Props</c> (enabled = IsSolid, pose); syncs transforms only on change.</summary>
        public void SyncProps(in WorldState world) => _propColliders.Sync(in world);

        // ---------------- ICharacterMotor ----------------

        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)
        {
            KccMotorBridge host = GetOrCreateHost(entityId);
            KinematicCharacterMotor motor = host.Motor;
            bool wasGrounded = state.IsStableOnGround != 0;

            // 1. Load the complete state (overwrites every KCC field that carries over between updates).
            motor.ApplyState(ToKcc(in state), bypassInterpolation: true);
            // Sim-owned unground timing is in ticks (UngroundTicks); KCC's own timer is only mirrored, never armed here.
            if (state.UngroundTicks > 0) motor.ForceUnground(0f);

            // 2. Step (equivalent to KinematicCharacterSystem.Simulate for one motor, no movers).
            host.Begin(desiredVelocity, desiredRotation);
            motor.UpdatePhase1(dt);
            motor.UpdatePhase2(dt);
            motor.Transform.SetPositionAndRotation(motor.TransientPosition, motor.TransientRotation);

            // 3. Write the complete result back.
            FromKcc(motor.GetState(), ref state);

            hits = host.Hits;
            if (!wasGrounded && state.IsStableOnGround != 0)
            {
                hits.Landed = 1;
                hits.LandingSpeed = desiredVelocity.y < 0f ? -desiredVelocity.y : 0f;
            }
        }

        // ---------------- State mapping ----------------

        private KinematicCharacterMotorState ToKcc(in MotorState s)
        {
            var k = new KinematicCharacterMotorState
            {
                Position = s.Position,
                Rotation = s.Rotation,
                BaseVelocity = s.BaseVelocity,
                MustUnground = s.MustUnground != 0,
                MustUngroundTime = s.MustUngroundTime,
                LastMovementIterationFoundAnyGround = s.LastMovementIterationFoundAnyGround != 0,
                AttachedRigidbody = s.AttachedMoverId > 0 && s.AttachedMoverId < _movers.Length ? _movers[s.AttachedMoverId] : null,
                AttachedRigidbodyVelocity = s.AttachedRigidbodyVelocity,
            };
            k.GroundingStatus.FoundAnyGround = s.FoundAnyGround != 0;
            k.GroundingStatus.IsStableOnGround = s.IsStableOnGround != 0;
            k.GroundingStatus.SnappingPrevented = s.SnappingPrevented != 0;
            k.GroundingStatus.GroundNormal = s.GroundNormal;
            k.GroundingStatus.InnerGroundNormal = s.InnerGroundNormal;
            k.GroundingStatus.OuterGroundNormal = s.OuterGroundNormal;
            return k;
        }

        private void FromKcc(in KinematicCharacterMotorState k, ref MotorState s)
        {
            s.Position = k.Position;
            s.Rotation = k.Rotation;
            s.BaseVelocity = k.BaseVelocity;
            s.AttachedRigidbodyVelocity = k.AttachedRigidbodyVelocity;
            s.MustUnground = (byte)(k.MustUnground ? 1 : 0);
            s.MustUngroundTime = k.MustUngroundTime;
            s.LastMovementIterationFoundAnyGround = (byte)(k.LastMovementIterationFoundAnyGround ? 1 : 0);
            s.FoundAnyGround = (byte)(k.GroundingStatus.FoundAnyGround ? 1 : 0);
            s.IsStableOnGround = (byte)(k.GroundingStatus.IsStableOnGround ? 1 : 0);
            s.SnappingPrevented = (byte)(k.GroundingStatus.SnappingPrevented ? 1 : 0);
            s.GroundNormal = k.GroundingStatus.GroundNormal;
            s.InnerGroundNormal = k.GroundingStatus.InnerGroundNormal;
            s.OuterGroundNormal = k.GroundingStatus.OuterGroundNormal;
            s.AttachedMoverId = MoverIdOf(k.AttachedRigidbody);
        }

        private int MoverIdOf(Rigidbody body)
        {
            if (body == null) return 0;
            for (int i = 1; i < _movers.Length; i++)
                if (_movers[i] == body) return i;
            return 0; // unregistered body: not representable in state (cannot happen: dynamic bodies are filtered out)
        }

        // ---------------- Host creation ----------------

        private KccMotorBridge GetOrCreateHost(int entityId)
        {
            if (entityId <= 0 || entityId >= _hosts.Length) throw new ArgumentOutOfRangeException(nameof(entityId));
            KccMotorBridge host = _hosts[entityId];
            if (host != null) return host;

            if (!Application.isPlaying)
                throw new InvalidOperationException("KccCharacterMotor requires play mode (KCC components need Awake/OnEnable).");

            var go = new GameObject($"KccMotor_{entityId}") { layer = _characterLayer };
            go.hideFlags = HideFlags.DontSave;
            var motor = go.AddComponent<KinematicCharacterMotor>(); // RequireComponent adds the CapsuleCollider; Awake + OnEnable run here
            ConfigureKccSystem();
            KinematicCharacterSystem.UnregisterCharacterMotor(motor); // never stepped by KCC's own loop

            ApplyConfig(motor);
            host = go.AddComponent<KccMotorBridge>();
            host.Init(entityId, motor, _collidableMask);
            _hosts[entityId] = host;
            return host;
        }

        private void ApplyConfig(KinematicCharacterMotor m)
        {
            KccMotorConfig c = _config;
            m.SetCapsuleDimensions(c.CapsuleRadius, c.CapsuleHeight, c.CapsuleYOffset);
            m.CollidableLayers = _collidableMask;
            m.StableGroundLayers = _collidableMask;
            m.MaxStableSlopeAngle = c.MaxStableSlopeAngle;
            m.GroundDetectionExtraDistance = c.GroundDetectionExtraDistance;
            m.StepHandling = StepHandlingMethod.Standard;
            m.MaxStepHeight = c.MaxStepHeight;
            m.AllowSteppingWithoutStableGrounding = false;
            m.LedgeAndDenivelationHandling = c.LedgeAndDenivelationHandling;
            m.MaxStableDistanceFromLedge = Mathf.Clamp(c.MaxStableDistanceFromLedge, 0f, c.CapsuleRadius);
            m.MaxStableDenivelationAngle = c.MaxStableDenivelationAngle;
            m.MaxVelocityForLedgeSnap = 0f;
            // Kept on for sim-owned moving platforms (PhysicsMover). Dynamic bodies are rejected by the bridge's filter,
            // so KCC never pushes anything.
            m.InteractiveRigidbodyHandling = true;
            m.RigidbodyInteractionType = RigidbodyInteractionType.Kinematic;
            m.PreserveAttachedRigidbodyMomentum = true;
            m.HasPlanarConstraint = false;
            m.MaxMovementIterations = c.MaxMovementIterations;
            m.MaxDecollisionIterations = c.MaxDecollisionIterations;
            m.CheckMovementInitialOverlaps = true;
            m.KillVelocityWhenExceedMaxMovementIterations = true;
            m.KillRemainingMovementWhenExceedMaxMovementIterations = true;
            m.DiscreteCollisionEvents = false;
            m.AttachedRigidbodyOverride = null;
            m.Capsule.isTrigger = false;
        }

        private static void ConfigureKccSystem()
        {
            if (!Application.isPlaying) return;
            KinematicCharacterSystem.EnsureCreation();
            KinematicCharacterSystem.Settings.AutoSimulation = false;
            KinematicCharacterSystem.Settings.Interpolate = false;
        }

        private static void DestroyHost(KccMotorBridge host)
        {
            if (host == null) return;
            if (Application.isPlaying) Object.Destroy(host.gameObject);
            else Object.DestroyImmediate(host.gameObject);
        }
    }
}
