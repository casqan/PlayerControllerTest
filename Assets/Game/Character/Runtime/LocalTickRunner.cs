using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Motor.KCC;
using Game.Character.Presentation;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Local-only (prototype) composition root and 60 Hz tick driver (Design/00, 01; M1 "LocalTickRunner").
    /// <para>Outside the sim: it reads real frame time only to decide <i>how many</i> fixed ticks of
    /// <see cref="SimConstants.FixedDt"/> to run this frame (accumulator, capped by <see cref="maxTicksPerFrame"/> as a
    /// spiral-of-death guard). Per tick it samples the player <see cref="IInputSource"/> exactly once, writes it into a
    /// <see cref="TickInputs"/> and calls <see cref="SimRunner.Step"/> (which records the input history, simulates via
    /// SimulateWorld and stores the snapshot). After the ticks it presents events and renders presenters with the
    /// accumulator alpha (render interpolation).</para>
    /// <para>Owns: baked <see cref="SimTables"/>, one <see cref="KccCharacterMotor"/> per session (KCC is stepped manually
    /// inside the Motor phase), the <see cref="SimRunner"/> (world + snapshot / input rings) and the
    /// <see cref="SimEventPresenter"/>. Holds no gameplay state of its own: everything that affects the sim is in
    /// <see cref="SimRunner.World"/>.</para>
    /// </summary>
    [DefaultExecutionOrder(-50)] // after PlayerInputSource (-100), before presenters / Cinemachine (LateUpdate)
    public sealed class LocalTickRunner : MonoBehaviour
    {
        [Header("Data")]
        [Tooltip("ID registry the SimTables are baked from (null = no definitions).")]
        [SerializeField] private DefinitionRegistry registry;
        [Tooltip("Tuning baked into SimTables (null = SimTuning.Default).")]
        [SerializeField] private SimTuningAsset tuning;
        [Tooltip("KCC capsule / layers / slope config (null = defaults).")]
        [SerializeField] private KccMotorConfig motorConfig;

        [Header("Player")]
        [Tooltip("Component implementing IInputSource (PlayerInputSource).")]
        [SerializeField] private MonoBehaviour playerInputSource;
        [Tooltip("Scene presenter bound to the player entity.")]
        [SerializeField] private CharacterPresenter playerPresenter;
        [Tooltip("Spawn pose (null = this transform).")]
        [SerializeField] private Transform playerSpawn;

        [Header("Ticking")]
        [Tooltip("Max fixed ticks simulated in one frame. Excess frame time is dropped (the game slows down instead of spiralling).")]
        [Range(1, 30)] [SerializeField] private int maxTicksPerFrame = 6;
        [Tooltip("Snapshot / input history length in ticks (rollback window).")]
        [SerializeField] private int historyTicks = SimConstants.DefaultHistoryTicks;
        [SerializeField] private ulong seed = 1;
        [Tooltip("Stop advancing the sim (presentation keeps rendering). Use StepTicks to advance manually.")]
        [SerializeField] private bool paused;

        [Header("Debug")]
        [SerializeField] private bool showStats = true;

        private SimRunner _runner;
        private KccCharacterMotor _motor;
        private SimEventPresenter _events;
        private TickInputs _inputs;
        private IInputSource _input;
        private readonly List<CharacterPresenter> _presenters = new List<CharacterPresenter>();
        private double _accumulator;
        private float _fpsSmoothed;

        /// <summary>Pure C# runner: <c>ref World</c>, <c>Snapshots</c> (state at start of tick N), <c>Inputs</c> (inputs of tick N).</summary>
        public SimRunner Runner => _runner;
        public KccCharacterMotor Motor => _motor;
        public SimEventPresenter Events => _events;
        public SimTables Tables => _runner?.Tables;
        public int PlayerEntityId { get; private set; }
        public int Tick => _runner?.Tick ?? 0;
        /// <summary>Render interpolation factor between the last two simulated ticks, [0,1).</summary>
        public float Alpha { get; private set; }
        public int TicksLastFrame { get; private set; }
        /// <summary>Total ticks dropped by the catch-up cap (frames slower than maxTicksPerFrame × dt).</summary>
        public long DroppedTicks { get; private set; }
        public bool IsInitialized => _runner != null;

        public bool Paused
        {
            get => paused;
            set => paused = value;
        }

        /// <summary>Player input source. Replaceable (scripted input in tests, replay tools).</summary>
        public IInputSource InputSource
        {
            get => _input;
            set => _input = value;
        }

        /// <summary>Raised after every simulated tick (live, not replays) with the tick that was simulated.
        /// Torture mode / recorders hook here; they may call <see cref="RollbackAndReplay"/> from the handler.</summary>
        public event Action<int> TickSimulated;

        /// <summary>Raised after a successful <see cref="RollbackAndReplay"/> with (fromTick, presentTick).</summary>
        public event Action<int, int> Replayed;

        private void Awake()
        {
            if (playerInputSource != null)
            {
                _input = playerInputSource as IInputSource;
                if (_input == null)
                    Debug.LogError($"{nameof(LocalTickRunner)}: {playerInputSource.GetType().Name} does not implement IInputSource.", this);
            }
            Initialize();
        }

        private void Initialize()
        {
            SimLayout.AssertValid();

            SimTables tables = registry != null
                ? SimTablesBaker.Bake(registry, tuning)
                : SimTablesBaker.Bake(Array.Empty<IdentifiedDefinition>(), tuning);

            _motor = new KccCharacterMotor(motorConfig);
            _runner = new SimRunner(_motor, tables, historyTicks, seed);
            _events = new SimEventPresenter(historyTicks);

            // Level is loaded (this runs in Awake of the scene): static colliders must be synced before the first query.
            SyncPhysics();

            Transform spawn = playerSpawn != null ? playerSpawn : transform;
            PlayerEntityId = SpawnCharacter(spawn.position, Quaternion.Euler(0f, spawn.eulerAngles.y, 0f));

            if (playerPresenter != null) AddPresenter(playerPresenter, PlayerEntityId);
            Debug.Log($"{nameof(LocalTickRunner)}: tables {SimTablesBaker.FormatHash(tables.ContentHash)}, player entity {PlayerEntityId}.", this);
        }

        /// <summary>
        /// Out-of-tick spawn: adds the character, creates its KCC host and stores a fresh snapshot for the current tick
        /// (an out-of-tick mutation that is not snapshotted would be lost by the next rollback).
        /// </summary>
        public int SpawnCharacter(Vector3 position, Quaternion rotation, byte team = 0, byte massClass = 0)
        {
            int id = WorldStateOps.AddCharacter(ref _runner.World,
                new CharacterSpawn { Position = position, Rotation = rotation, Team = team, MassClass = massClass });
            if (id == 0) throw new InvalidOperationException("No free character slot.");
            _motor.EnsureMotor(id);
            _runner.SaveSnapshot();
            return id;
        }

        public void AddPresenter(CharacterPresenter presenter, int entityId)
        {
            presenter.Bind(entityId);
            _presenters.Add(presenter);
            _events.AddListener(presenter);
            presenter.Present(in _runner.World, 1f, 0f);
        }

        /// <summary>Physics.SyncTransforms: call after loading or moving static / sim-prop colliders.</summary>
        public void SyncPhysics() => KccCharacterMotor.SyncPhysics();

        private void Update()
        {
            if (_runner == null) return;
            float frameDt = Time.deltaTime;
            if (frameDt > 0f) _fpsSmoothed = _fpsSmoothed <= 0f ? 1f / frameDt : Mathf.Lerp(_fpsSmoothed, 1f / frameDt, 0.05f);

            int ticks = 0;
            if (!paused)
            {
                _accumulator += frameDt;
                while (_accumulator >= SimConstants.FixedDt && ticks < maxTicksPerFrame)
                {
                    StepOnce();
                    _accumulator -= SimConstants.FixedDt;
                    ticks++;
                }
                if (_accumulator >= SimConstants.FixedDt)
                {
                    long dropped = (long)(_accumulator / SimConstants.FixedDt);
                    DroppedTicks += dropped;
                    _accumulator -= dropped * (double)SimConstants.FixedDt;
                }
            }
            TicksLastFrame = ticks;
            Alpha = paused ? 1f : Mathf.Clamp01((float)(_accumulator / SimConstants.FixedDt));

            RenderPresenters(frameDt);
        }

        /// <summary>Advance exactly one tick now (sample input, step, present events). Usable while paused.</summary>
        public void StepOnce()
        {
            int tick = _runner.Tick;
            _inputs.Clear();
            if (_input != null && PlayerEntityId != 0) _inputs.ForEntity(PlayerEntityId) = _input.Sample(tick);
            _runner.Step(in _inputs);
            _events.Present(in _runner.World);
            TickSimulated?.Invoke(tick);
        }

        /// <summary>Advance <paramref name="count"/> ticks immediately (tests, frame-stepping) and re-render.</summary>
        public void StepTicks(int count)
        {
            for (int i = 0; i < count; i++) StepOnce();
            RenderPresenters(0f);
        }

        /// <summary>
        /// Restore the snapshot at <paramref name="tick"/>, re-simulate the recorded inputs to the present and diff the
        /// replayed event sets (new events fire, vanished ones are cancelled). False if outside the history window.
        /// </summary>
        public bool RollbackAndReplay(int tick)
        {
            int present = _runner.Tick;
            if (!_runner.RollbackAndReplay(tick)) return false;
            _events.PresentReplay(_runner.Snapshots, tick, present);
            Replayed?.Invoke(tick, present);
            return true;
        }

        private void RenderPresenters(float frameDt)
        {
            float alpha = Alpha;
            for (int i = 0; i < _presenters.Count; i++)
                if (_presenters[i] != null) _presenters[i].Present(in _runner.World, alpha, frameDt);
        }

        private void OnDestroy()
        {
            _motor?.Dispose();
            _motor = null;
            _runner = null;
        }

        private void OnGUI()
        {
            if (!showStats || _runner == null) return;
            GUI.Label(new Rect(10, 10, 420, 22),
                $"tick {_runner.Tick}  fps {_fpsSmoothed:0}  ticks/frame {TicksLastFrame}  alpha {Alpha:0.00}  dropped {DroppedTicks}");
        }
    }
}
