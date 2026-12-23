using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Game.Character.Data;
using Game.Character.DebugTools;
using Game.Character.Motor.KCC;
using Game.Character.Presentation;
using Game.Character.Sim;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Local-only (prototype) composition root and 60 Hz tick driver (Design/00, 01; M1 "LocalTickRunner").
    /// <para>Outside the sim: it reads real frame time only to decide <i>how many</i> fixed ticks of
    /// <see cref="SimConstants.FixedDt"/> to run this frame (accumulator, capped by <see cref="maxTicksPerFrame"/> as a
    /// spiral-of-death guard). Per tick it samples every registered <see cref="IInputSource"/> exactly once (in entity-id
    /// order), writes them into a <see cref="TickInputs"/> and calls <see cref="SimRunner.Step"/> (which records the
    /// input history, simulates via SimulateWorld and stores the snapshot). After the ticks it presents events and
    /// renders presenters with the accumulator alpha (render interpolation).</para>
    /// <para>Owns: baked <see cref="SimTables"/>, one <see cref="KccCharacterMotor"/> per session (KCC is stepped manually
    /// inside the Motor phase), the <see cref="SimRunner"/> (world + snapshot / input rings) and the
    /// <see cref="SimEventPresenter"/>. Holds no gameplay state of its own: everything that affects the sim is in
    /// <see cref="SimRunner.World"/>.</para>
    /// <para>Debug (task 07): rollback torture mode (<see cref="TortureMode"/>, off by default), input-log recording and
    /// replay (<see cref="StartRecording"/>, <see cref="StopRecording"/>, <see cref="ReplayLog"/>) and the
    /// <see cref="ISimDebugSource"/> feed for the <see cref="SimDebugOverlay"/>.</para>
    /// </summary>
    [DefaultExecutionOrder(-50)] // after PlayerInputSource (-100) and CameraInputBridge (-75), before presenters / Cinemachine
    public sealed class LocalTickRunner : MonoBehaviour, ISimDebugSource
    {
        [Header("Data")] [Tooltip("ID registry the SimTables are baked from (null = no definitions).")] [SerializeField]
        private DefinitionRegistry registry;

        [Tooltip("Tuning baked into SimTables (null = SimTuning.Default).")] [SerializeField]
        private SimTuningAsset tuning;

        [Tooltip("KCC capsule / layers / slope config (null = defaults).")] [SerializeField]
        private KccMotorConfig motorConfig;

        [Header("Player")] [Tooltip("Moveset of the player (its stable id goes into CharacterSpawn.MovesetId). Null = none, M1 behaviour.")] [SerializeField]
        private MovesetDefinition playerMoveset;

        [Tooltip("Archetype of the player (pools, thresholds, reaction set). Null = none, M2 behaviour.")] [SerializeField]
        private CharacterArchetypeDefinition playerArchetype;

        [Tooltip("Team of the player (PvPRules: same team never hits; 0 = none).")] [SerializeField]
        private byte playerTeam = 1;

        [Tooltip("Component implementing IInputSource (PlayerInputSource).")] [SerializeField]
        private MonoBehaviour playerInputSource;

        [Tooltip("Scene presenter bound to the player entity.")] [SerializeField]
        private CharacterPresenter playerPresenter;

        [Tooltip("Spawn pose (null = this transform).")] [SerializeField]
        private Transform playerSpawn;

        [Header("Ticking")]
        [Tooltip(
            "Max fixed ticks simulated in one frame. Excess frame time is dropped (the game slows down instead of spiralling).")]
        [Range(1, 30)]
        [SerializeField]
        private int maxTicksPerFrame = 6;

        [Tooltip("Snapshot / input history length in ticks (rollback window).")] [SerializeField]
        private int historyTicks = SimConstants.DefaultHistoryTicks;

        [SerializeField] private ulong seed = 1;

        [Tooltip("Stop advancing the sim (presentation keeps rendering). Use StepTicks to advance manually.")]
        [SerializeField]
        private bool paused;

        [Header("Rollback torture (debug)")]
        [Tooltip("Every live tick: roll back a random depth, replay, verify hashes. Off by default (F2 toggles).")]
        [SerializeField]
        private bool tortureMode;

        [Tooltip("Seed of the torture depth sequence (reproducible).")] [SerializeField]
        private ulong tortureSeed = 0xC0FFEE;

        [Range(1, 32)] [SerializeField] private int tortureMinDepth = 1;
        [Range(1, 32)] [SerializeField] private int tortureMaxDepth = 8;

        [Tooltip("Detailed divergence reports logged to the console (the counter keeps counting).")] [SerializeField]
        private int maxLoggedDivergences = 5;

        [Header("Input log (debug)")]
        [Tooltip("Ticks between hash checkpoints in recorded input logs.")]
        [SerializeField]
        private int checkpointInterval = 60;

        private SimRunner _runner;
        private KccCharacterMotor _motor;
        private SimEventPresenter _events;
        private ActionClipProvider _clips;
        private TickInputs _inputs;
        private IInputSource _input;

        private readonly List<KeyValuePair<int, IInputSource>> _extraInputs =
            new List<KeyValuePair<int, IInputSource>>();

        private readonly List<CharacterPresenter> _presenters = new List<CharacterPresenter>();
        private double _accumulator;
        private float _fpsSmoothed;
        private RollbackTorture _torture;
        private InputLogRecorder _recorder;
        private readonly Stopwatch _tickWatch = new Stopwatch();
        private float _rateWindowTime;
        private int _rateWindowTicks;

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
        public float FramesPerSecond => _fpsSmoothed;
        public float TicksPerSecond { get; private set; }
        public float LastTickMilliseconds { get; private set; }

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

        /// <summary>Raised after every simulated tick (live, not replays) with the tick that was simulated, after the
        /// torture-mode check. Recorders hook here; handlers may call <see cref="RollbackAndReplay"/>.</summary>
        public event Action<int> TickSimulated;

        /// <summary>Raised after a successful <see cref="RollbackAndReplay"/> with (fromTick, presentTick).</summary>
        public event Action<int, int> Replayed;

        /// <summary>Raised for every divergence found by torture mode.</summary>
        public event Action<DivergenceReport> DivergenceDetected;

        private void Awake()
        {
            if (playerInputSource != null)
            {
                _input = playerInputSource as IInputSource;
                if (_input == null)
                    Debug.LogError(
                        $"{nameof(LocalTickRunner)}: {playerInputSource.GetType().Name} does not implement IInputSource.",
                        this);
            }

            Initialize();
        }

        private void Initialize()
        {
            SimLayout.AssertValid();

            SimTables tables = registry != null
                ? SimTablesBaker.Bake(registry, tuning)
                : SimTablesBaker.Bake(Array.Empty<IdentifiedDefinition>(), tuning);

            _clips = new ActionClipProvider(registry);
            _motor = new KccCharacterMotor(motorConfig);
            _runner = new SimRunner(_motor, tables, historyTicks, seed);
            _events = new SimEventPresenter(historyTicks);

            // Level is loaded (this runs in Awake of the scene): static colliders must be synced before the first query.
            SyncPhysics();

            Transform spawn = playerSpawn != null ? playerSpawn : transform;
            PlayerEntityId = SpawnCharacter(spawn.position, Quaternion.Euler(0f, spawn.eulerAngles.y, 0f),
                team: playerTeam, movesetId: playerMoveset != null ? playerMoveset.StableId : 0,
                archetypeId: playerArchetype != null ? playerArchetype.StableId : 0);

            if (playerPresenter != null) AddPresenter(playerPresenter, PlayerEntityId);
            if (tortureMode) EnableTorture();
            Debug.Log(
                $"{nameof(LocalTickRunner)}: tables {SimTablesBaker.FormatHash(tables.ContentHash)}, player entity {PlayerEntityId}.",
                this);
        }

        /// <summary>
        /// Out-of-tick spawn: adds the character, creates its KCC host and stores a fresh snapshot for the current tick
        /// (an out-of-tick mutation that is not snapshotted would be lost by the next rollback; the snapshot also raises
        /// <see cref="SimRunner.HistoryFloor"/>, so no rollback can cross the spawn).
        /// </summary>
        public int SpawnCharacter(Vector3 position, Quaternion rotation, byte team = 0, byte massClass = 0, int movesetId = 0,
            int archetypeId = 0)
        {
            if (_recorder != null)
            {
                Debug.LogWarning(
                    $"{nameof(LocalTickRunner)}: spawn during input-log recording; the recording is discarded.", this);
                _recorder = null;
                RecorderStatus = "recording discarded (out-of-tick spawn)";
            }

            int id = WorldStateOps.AddCharacter(ref _runner.World,
                new CharacterSpawn
                {
                    Position = position, Rotation = rotation, Team = team, MassClass = massClass, MovesetId = movesetId,
                    ArchetypeId = archetypeId,
                }, _runner.Tables);
            if (id == 0) throw new InvalidOperationException("No free character slot.");
            _motor.EnsureMotor(id);
            _runner.SaveSnapshot();
            return id;
        }

        /// <summary>
        /// Out-of-tick respawn of a (dead) character into the same entity id, so its presenter and listeners stay bound
        /// (debug / training dummy). Snapshots like <see cref="SpawnCharacter"/>. Returns false if the id could not be reused.
        /// </summary>
        public bool RespawnCharacter(int entityId, Vector3 position, Quaternion rotation, byte team, int movesetId, int archetypeId)
        {
            if (_runner == null || entityId < 1 || entityId > CharacterArray.Capacity) return false;
            if (_recorder != null) { _recorder = null; RecorderStatus = "recording discarded (out-of-tick respawn)"; }
            WorldStateOps.RemoveCharacter(ref _runner.World, entityId);
            int id = WorldStateOps.AddCharacter(ref _runner.World,
                new CharacterSpawn
                {
                    Position = position, Rotation = rotation, Team = team, MovesetId = movesetId, ArchetypeId = archetypeId,
                }, _runner.Tables);
            if (id != entityId)
            {
                Debug.LogError($"{nameof(LocalTickRunner)}: respawn of entity {entityId} got id {id}.", this);
                return false;
            }

            _motor.DestroyMotor(entityId);
            _motor.EnsureMotor(entityId);
            _runner.SaveSnapshot();
            return true;
        }

        /// <summary>
        /// Out-of-tick prop spawn (barrel): adds the sim prop and stores a fresh snapshot (like <see cref="SpawnCharacter"/>).
        /// Returns the prop id, 0 when the definition has no stable id or the world is full.
        /// </summary>
        public int SpawnProp(PropDefinition definition, Vector3 position, Quaternion rotation)
        {
            if (_runner == null || definition == null || definition.StableId <= 0 || definition.StableId > ushort.MaxValue) return 0;
            if (_recorder != null) { _recorder = null; RecorderStatus = "recording discarded (out-of-tick spawn)"; }
            int id = WorldStateOps.AddProp(ref _runner.World, (ushort)definition.StableId, position, rotation, _runner.Tables);
            if (id != 0) _runner.SaveSnapshot();
            return id;
        }

        /// <summary>Register a presentation listener for sim events (hit effects, ragdolls, flinch layers).</summary>
        public void AddEventListener(ISimEventListener listener) => _events.AddListener(listener);

        /// <summary>
        /// Input source for a non-player entity (scripted dummies, tests; AI later). Sampled once per live tick in
        /// entity-id order together with the player. Null removes it.
        /// </summary>
        public void SetInputSource(int entityId, IInputSource source)
        {
            if (entityId == PlayerEntityId)
            {
                _input = source;
                return;
            }

            _extraInputs.RemoveAll(p => p.Key == entityId);
            if (source != null) _extraInputs.Add(new KeyValuePair<int, IInputSource>(entityId, source));
            _extraInputs.Sort((a, b) => a.Key.CompareTo(b.Key));
        }

        public void AddPresenter(CharacterPresenter presenter, int entityId)
        {
            presenter.Bind(entityId);
            presenter.SetClipProvider(_clips);
            _presenters.Add(presenter);
            _events.AddListener(presenter);
            presenter.Present(in _runner.World, 1f, 0f);
        }

        /// <summary>Asset name of a registered definition (actions, movesets) for the debug overlay.</summary>
        public string DescribeDefinition(int stableId) => _clips?.NameOf(stableId);

        /// <summary>Physics.SyncTransforms: call after loading or moving static / sim-prop colliders.</summary>
        public void SyncPhysics() => KccCharacterMotor.SyncPhysics();

        private void Update()
        {
            if (_runner == null) return;
            // Inspector toggle during play (the property also writes the field back, so this is a no-op otherwise).
            if (tortureMode != TortureMode) TortureMode = tortureMode;
            float frameDt = Time.deltaTime;
            if (frameDt > 0f)
                _fpsSmoothed = _fpsSmoothed <= 0f ? 1f / frameDt : Mathf.Lerp(_fpsSmoothed, 1f / frameDt, 0.05f);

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

            _rateWindowTime += Time.unscaledDeltaTime;
            _rateWindowTicks += ticks;
            if (_rateWindowTime >= 1f)
            {
                TicksPerSecond = _rateWindowTicks / _rateWindowTime;
                _rateWindowTime = 0f;
                _rateWindowTicks = 0;
            }

            RenderPresenters(frameDt);
        }

        /// <summary>Advance exactly one tick now (sample input, step, torture check, present events). Usable while paused.</summary>
        public void StepOnce()
        {
            _tickWatch.Restart();
            int tick = _runner.Tick;
            _inputs.Clear();
            for (int i = 0; i < _extraInputs.Count; i++)
            {
                int id = _extraInputs[i].Key;
                if (id < PlayerEntityId) _inputs.ForEntity(id) = _extraInputs[i].Value.Sample(tick);
            }

            if (_input != null && PlayerEntityId != 0) _inputs.ForEntity(PlayerEntityId) = _input.Sample(tick);
            for (int i = 0; i < _extraInputs.Count; i++)
            {
                int id = _extraInputs[i].Key;
                if (id > PlayerEntityId) _inputs.ForEntity(id) = _extraInputs[i].Value.Sample(tick);
            }

            _runner.Step(in _inputs);
            _events.Present(in _runner.World);
            if (_torture != null && !_torture.Step()) OnDivergence(_torture.LastDivergence);
            _recorder?.Capture(tick);
            LastTickMilliseconds = (float)_tickWatch.Elapsed.TotalMilliseconds;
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
            for (int i = 0; i < _presenters.Count; i++)
                if (_presenters[i] != null) _presenters[i].NotifyReplayed();
            Replayed?.Invoke(tick, present);
            return true;
        }

        private void RenderPresenters(float frameDt)
        {
            float alpha = Alpha;
            for (int i = 0; i < _presenters.Count; i++)
                if (_presenters[i] != null)
                    _presenters[i].Present(in _runner.World, alpha, frameDt);
        }

        private void OnDestroy()
        {
            _motor?.Dispose();
            _motor = null;
            _runner = null;
            _torture = null;
            _recorder = null;
        }

        // ---------------- Rollback torture ----------------

        /// <summary>Rollback torture mode: every live tick rolls back 1–8 (seeded) ticks, replays and verifies hashes.</summary>
        public bool TortureMode
        {
            get => _torture != null;
            set
            {
                if (value == (_torture != null)) return;
                if (value) EnableTorture();
                else
                {
                    Debug.Log($"{nameof(LocalTickRunner)}: torture mode OFF after {_torture.Rollbacks} rollbacks, " +
                              $"{_torture.Divergences} divergences.", this);
                    _torture = null;
                    tortureMode = false;
                }
            }
        }

        public RollbackTorture Torture => _torture;

        /// <summary>Seed / depth range used the next time torture mode is enabled.</summary>
        public void ConfigureTorture(ulong newSeed, int minDepth = 1, int maxDepth = 8)
        {
            tortureSeed = newSeed;
            tortureMinDepth = minDepth;
            tortureMaxDepth = maxDepth;
        }

        private void EnableTorture()
        {
            if (_runner == null) return;
            _torture = new RollbackTorture(_runner, tortureSeed, RollbackAndReplay)
            {
                MinDepth = tortureMinDepth,
                MaxDepth = tortureMaxDepth,
            };
            tortureMode = true;
            Debug.Log(
                $"{nameof(LocalTickRunner)}: torture mode ON (seed {tortureSeed}, depth {tortureMinDepth}-{tortureMaxDepth}).",
                this);
        }

        private void OnDivergence(DivergenceReport report)
        {
            if (_torture.Divergences <= maxLoggedDivergences)
                Debug.LogError(report.ToString(), this);
            DivergenceDetected?.Invoke(report);
        }

        // ---------------- Input log ----------------

        public bool IsRecording => _recorder != null;
        public string RecorderStatus { get; private set; }
        public string LastLogPath { get; private set; }

        /// <summary>Default folder for recorded logs: &lt;project&gt;/Logs/InputLogs in the editor (gitignored),
        /// persistentDataPath/InputLogs in players.</summary>
        public static string DefaultLogFolder =>
            Application.isEditor
                ? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "InputLogs")
                : Path.Combine(Application.persistentDataPath, "InputLogs");

        /// <summary>Start recording from the current state (initial world + every following tick's inputs).</summary>
        public void StartRecording()
        {
            _recorder = new InputLogRecorder(_runner, checkpointInterval);
            RecorderStatus = $"recording from tick {_runner.Tick}";
        }

        /// <summary>Stop recording; saves the log to <paramref name="path"/> (or a timestamped file in
        /// <see cref="DefaultLogFolder"/>; pass "" to skip saving). Returns the log, or null if not recording.</summary>
        public InputLog StopRecording(string path = null)
        {
            if (_recorder == null) return null;
            InputLog log = _recorder.Finish();
            _recorder = null;
            if (path != "")
            {
                path ??= Path.Combine(DefaultLogFolder, $"input_{DateTime.Now:yyyyMMdd_HHmmss}.gcil");
                log.Save(path);
                LastLogPath = path;
            }

            RecorderStatus =
                $"recorded {log.TickCount} ticks ({log.StartTick}..{log.EndTick}), final {log.FinalHash:X16}" +
                (LastLogPath != null && path != "" ? $" -> {LastLogPath}" : "");
            Debug.Log($"{nameof(LocalTickRunner)}: {RecorderStatus}", this);
            return log;
        }

        public void ToggleRecording()
        {
            if (IsRecording) StopRecording();
            else StartRecording();
        }

        /// <summary>
        /// Replay <paramref name="log"/> from its initial state on a fresh SimRunner with its own KCC motor (separate
        /// motor hosts on the never-queried Character layer, so the live session is untouched) and verify every
        /// checkpoint and the final hash. Play mode only.
        /// </summary>
        public InputLogReplayResult ReplayLog(InputLog log, bool torture = false, ulong replayTortureSeed = 1)
        {
            using var motor = new KccCharacterMotor(motorConfig);
            InputLogReplayResult r =
                InputLogReplayer.Replay(log, motor, _runner.Tables, torture, replayTortureSeed, historyTicks);
            RecorderStatus = "replay " + r;
            if (r.Success) Debug.Log($"{nameof(LocalTickRunner)}: input-log replay {r}", this);
            else Debug.LogError($"{nameof(LocalTickRunner)}: input-log replay {r}", this);
            return r;
        }

        public void ReplayLastLog()
        {
            if (IsRecording) StopRecording();
            if (LastLogPath == null || !File.Exists(LastLogPath))
            {
                RecorderStatus = "no saved log to replay (F3 to record)";
                return;
            }

            InputLog log;
            try
            {
                log = InputLog.Load(LastLogPath);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                                       ex is UnauthorizedAccessException)
            {
                RecorderStatus = $"cannot load {LastLogPath}: {ex.Message}";
                Debug.LogWarning($"{nameof(LocalTickRunner)}: {RecorderStatus}", this);
                return;
            }

            ReplayLog(log);
        }
    }
}