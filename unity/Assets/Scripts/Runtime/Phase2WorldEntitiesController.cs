using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.World;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Phase 2 Unity runtime host for live AI vehicles:
    /// - Police pursuit cruisers (up to 6) driven by AiVehicleDriverController + PursuitEncounterRuntime (POLICE-01/02).
    /// - Vehicle-action heist Armored Convoy Van + Escort SUV driven around the 210 m ring + HeistMissionRuntime (HEIST-01).
    /// - Spawns AI vehicles with UnityPhysxVehicleController (Rigidbody + BoxCollider on DefaultLayer = 0),
    ///   drives inputs at 100 Hz in FixedUpdate(), and publishes immutable VehicleCollisionFact payloads
    ///   from OnPhysxCollision onto Phase2DomainSessionController.FactBus (ARCH-01).
    /// Zero colliders on decorative AI child visuals/wheels (IgnoreRaycastLayer = 2), zero ParticleSystem usage.
    /// </summary>
    public sealed class Phase2WorldEntitiesController : MonoBehaviour
    {
        private const int DefaultLayer = 0;
        private const int IgnoreRaycastLayer = 2;
        private const int MaxPoliceUnits = 6;
        private const int MaxRaceRivals = 6;
        private const double CollisionFactCooldownSeconds = 0.35;
        private const double CollisionFactMinImpulseNewtonSec = 800.0;
        private const string FallbackPlayerVehicleId = "veh_player";

        [Header("References")]
        public VehicleSimulationBridge bridge;
        public Phase2DomainSessionController domainController;

        private sealed class AiEntity
        {
            public string EntityId;
            public string Label;
            public ActorRole Role;
            public VehicleSimulation Simulation;
            public UnityPhysxVehicleController PhysxVehicle;
            public GameObject RootObject;
            public Transform ChassisRoot;
            public Transform WheelFL;
            public Transform WheelFR;
            public Transform WheelRL;
            public Transform WheelRR;
            public VehicleDamageVisualController DamageVisuals;
            public List<Mesh> CreatedMeshes;
            public double EmpRemainingSeconds;
            public double LateralOffsetMeters;
            public double TargetSpeedKph;
        }

        private sealed class CheckpointGate
        {
            public GameObject Root;
            public Vector3 WorldPosition;
            public float ThetaDeg;
            public readonly List<Renderer> Renderers = new List<Renderer>(4);
        }

        private readonly PursuitEncounterRuntime _pursuitRuntime = new PursuitEncounterRuntime();
        private readonly HeistMissionRuntime _heistRuntime = new HeistMissionRuntime();

        private readonly List<AiEntity> _policeEntities = new List<AiEntity>(MaxPoliceUnits);
        private readonly List<VehicleSimulation> _policeSimulations = new List<VehicleSimulation>(MaxPoliceUnits);
        private readonly List<AiEntity> _raceEntities = new List<AiEntity>(MaxRaceRivals);
        private readonly List<VehicleSimulation> _raceSimulations = new List<VehicleSimulation>(MaxRaceRivals);
        private readonly List<CheckpointGate> _checkpointGates = new List<CheckpointGate>(16);
        private readonly List<Material> _createdMaterials = new List<Material>();
        private readonly Dictionary<string, double> _pairCooldownEndTime = new Dictionary<string, double>(StringComparer.Ordinal);

        private readonly FactEventBus _fallbackFactBus = new FactEventBus();
        private readonly StreetNotorietyState _fallbackNotoriety = new StreetNotorietyState(Phase2DomainSessionController.PlayerDriverId);
        private readonly PlayerGarageState _fallbackGarage = new PlayerGarageState(Phase2DomainSessionController.PlayerDriverId, 5000);
        private static readonly IReadOnlyList<PursuitTargetSnapshot> EmptyRivals = Array.Empty<PursuitTargetSnapshot>();

        private AiEntity _convoyEntity;
        private AiEntity _escortEntity;

        // U-05: civilian traffic pool driven by the core CivilianTrafficScheduler (Free Roam only).
        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED] count, seed, lanes and colours.
        public const int DefaultCivilianCount = 8;
        private const ulong CivilianTrafficSeed = 20261219UL;
        private readonly Dictionary<string, AiEntity> _civilianEntities = new Dictionary<string, AiEntity>(StringComparer.Ordinal);
        private List<TrafficLane> _civilianLanes;
        private CivilianTrafficScheduler _civilianScheduler;
        private bool _civilianTrafficEnabled;
        private VehicleSpec _civilianSpec;
        private VehicleSetup _civilianSetup;
        private Material[] _civilianBodyMats;
        private int _civilianRecycleCount;

        private UnityWorldCollisionQueryAdapter _worldQuery;
        private VehicleGadgetController _gadgetController;
        private PhysicsProfile _aiStreetProfile;
        private PhysicsProfile _aiCompetitiveProfile;
        private VehicleSpec _policeSpec;
        private VehicleSetup _policeSetup;
        private VehicleSpec _convoySpec;
        private VehicleSetup _convoySetup;
        private VehicleSpec _escortSpec;
        private VehicleSetup _escortSetup;
        private VehicleSpec _raceRivalSpec;
        private VehicleSetup _raceRivalSetup;

        // Shared procedural materials (all destroyed cleanly in OnDestroy)
        private bool _materialsBuilt;
        private Material _policeBlackMat;
        private Material _policeWhiteMat;
        private Material _policeLightRedMat;
        private Material _policeLightBlueMat;
        private Material _convoySteelMat;
        private Material _convoyGoldMat;
        private Material _escortCharcoalMat;
        private Material _escortAccentMat;
        private Material[] _raceRivalBodyMats;
        private Material _cabinGlassMat;
        private Material _bumperSteelMat;
        private Material _tailLightMat;
        private Material _tireMat;
        private Material _rimMat;
        private Material _gateIdleMat;
        private Material _gateActiveMat;
        private Material _gateStartIdleMat;
        private Material _gateStartActiveMat;
        private Material _objectiveBeaconMat;

        private UnityPhysxVehicleController _subscribedPlayerPhysx;
        private bool _subscribed;
        private int _spawnSeq;
        private long _nextCollisionFactId;
        private bool _convoyReachedCruiseSpeed;
        private int _highlightedGateIndex = -1;
        private bool _countdownHold;
        private Vector3 _activeObjectiveWorldPosition;
        private string _activeObjectiveLabel = string.Empty;
        private bool _hasActiveObjective;
        private GameObject _objectiveBeaconRoot;
        private Transform _objectiveBeaconDiamond;

        public PursuitEncounterRuntime PursuitRuntime => _pursuitRuntime;
        public HeistMissionRuntime HeistRuntime => _heistRuntime;
        public int ActivePoliceCount => _policeEntities.Count;
        public int ActiveRaceRivalCount => _raceEntities.Count;
        public int ActiveCivilianCount => _civilianEntities.Count;
        public int CivilianRecycleCount => _civilianRecycleCount;
        public bool CivilianTrafficEnabled => _civilianTrafficEnabled;
        public bool HasActiveHeistConvoy => _convoyEntity != null && _heistRuntime.Status == HeistMissionStatus.InProgress;
        public Vector3 ActiveObjectiveWorldPosition => _activeObjectiveWorldPosition;
        public string ActiveObjectiveLabel => _activeObjectiveLabel;
        public double NearestPoliceDistanceMeters => ComputeNearestPoliceDistanceMeters();
        public double EscapeProgressNormalized =>
            (_pursuitRuntime.IsActive && _pursuitRuntime.SearchEscapeSeconds > 0.0)
                ? MathUtil.Clamp01(_pursuitRuntime.SearchEscapeProgressSeconds / _pursuitRuntime.SearchEscapeSeconds)
                : 0.0;

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            EnsureInitialized();
        }

        private void OnDisable()
        {
            UnsubscribeBridge();
        }

        private void OnDestroy()
        {
            UnsubscribeBridge();
            ClearPoliceEntities();
            ClearHeistEntities();
            _convoyReachedCruiseSpeed = false;
            ClearRaceOpponents();
            ClearCheckpointGates();
            ClearCivilianTraffic();
            _pairCooldownEndTime.Clear();

            if (_objectiveBeaconRoot != null)
            {
                Destroy(_objectiveBeaconRoot);
                _objectiveBeaconRoot = null;
                _objectiveBeaconDiamond = null;
            }

            for (int i = 0; i < _createdMaterials.Count; i++)
            {
                if (_createdMaterials[i] != null)
                    Destroy(_createdMaterials[i]);
            }
            _createdMaterials.Clear();
        }

        private void FixedUpdate()
        {
            EnsurePlayerPhysxSubscribed();
            if (bridge == null || bridge.Simulation == null)
                return;

            SyncPlayerPhysxMetadata();

            double fixedDt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : VehicleSimulation.DefaultFixedDeltaTime;
            if (_civilianTrafficEnabled)
                StepCivilianTraffic(bridge.Simulation, fixedDt);

            if (_policeEntities.Count == 0 && _convoyEntity == null && _escortEntity == null && _raceEntities.Count == 0)
                return;

            StepAiFixedTick(bridge.Simulation, fixedDt);
        }

        private void Update()
        {
            if (!_subscribed || _subscribedPlayerPhysx == null)
                EnsureInitialized();

            if (_materialsBuilt && _policeEntities.Count > 0)
            {
                bool flashPhase = (Mathf.FloorToInt(Time.time * 6f) % 2) == 0;
                if (_policeLightRedMat != null)
                {
                    _policeLightRedMat.color = flashPhase
                        ? new Color(1.0f, 0.14f, 0.12f)
                        : new Color(0.26f, 0.04f, 0.04f);
                }
                if (_policeLightBlueMat != null)
                {
                    _policeLightBlueMat.color = flashPhase
                        ? new Color(0.06f, 0.14f, 0.36f)
                        : new Color(0.16f, 0.58f, 1.0f);
                }
            }

            if (_materialsBuilt && _checkpointGates.Count > 0)
            {
                float pulse = 0.78f + 0.22f * Mathf.Sin(Time.time * 5.0f);
                if (_gateActiveMat != null)
                    _gateActiveMat.color = new Color(0.16f * pulse, 1.0f * pulse, 0.52f * pulse);
                if (_gateStartActiveMat != null)
                    _gateStartActiveMat.color = new Color(1.0f * pulse, 0.84f * pulse, 0.14f * pulse);
            }
        }

        private void LateUpdate()
        {
            UpdateObjectiveStateAndBeacon();
        }

        public void StartLivePursuit(int unitCount)
        {
            EnsureInitialized();
            if (bridge == null || bridge.Simulation == null || _worldQuery == null)
                return;

            ClearPoliceEntities();

            int clampedCount = Mathf.Clamp(unitCount, 1, MaxPoliceUnits);
            Vector3 playerPos = bridge.Simulation.CurrentState.Position.ToUnity();
            float playerThetaDeg = ComputeClockwiseAngleDeg(playerPos.x, playerPos.z);

            float[] angleOffsets = { 7f, -7f, 12f, -11f, 17f, -15f };
            float[] ringRadii = { 206f, 214f, 214f, 206f, 208f, 212f };
            double[] lateralOffsets = { -2.4, 2.4, -4.6, 4.6, 0.0, -3.2 };

            for (int i = 0; i < clampedCount; i++)
            {
                float spawnThetaDeg = AvoidJumpRampAngle(playerThetaDeg + angleOffsets[i]);
                Vector3 spawnPos = ComputeRingPosition(spawnThetaDeg, ringRadii[i], 0.65f);
                Quaternion spawnRot = Quaternion.Euler(0f, spawnThetaDeg, 0f);

                string unitId = $"police_{++_spawnSeq:D3}_{i + 1}";
                string label = $"Police Unit #{i + 1}";
                ActorContext actorCtx = new ActorContext(unitId, "unity_pursuit", SessionType.OpenWorld, ActorRole.PoliceUnit);

                VehicleSimulation sim = new VehicleSimulation(
                    _policeSpec,
                    _policeSetup,
                    _aiStreetProfile,
                    SessionCapabilityFlags.OpenWorldAndHeistDirection,
                    _worldQuery,
                    spawnPos.ToCore(),
                    spawnRot.ToCore());

                GameObject root = BuildPoliceCruiserVisual(
                    unitId,
                    sim,
                    out Transform chassis,
                    out Transform wFl,
                    out Transform wFr,
                    out Transform wRl,
                    out Transform wRr,
                    out VehicleDamageVisualController dmgCtrl,
                    out List<Mesh> createdMeshes);

                UnityPhysxVehicleController aiPhysx = AttachAndInitializeAiPhysx(
                    chassis,
                    sim,
                    wFl,
                    wFr,
                    wRl,
                    wRr,
                    unitId,
                    actorCtx,
                    frontalDamageAttenuation: 0.75,
                    spawnPos,
                    spawnRot);

                AiEntity entity = new AiEntity
                {
                    EntityId = unitId,
                    Label = label,
                    Role = ActorRole.PoliceUnit,
                    Simulation = sim,
                    PhysxVehicle = aiPhysx,
                    RootObject = root,
                    ChassisRoot = chassis,
                    WheelFL = wFl,
                    WheelFR = wFr,
                    WheelRL = wRl,
                    WheelRR = wRr,
                    DamageVisuals = dmgCtrl,
                    CreatedMeshes = createdMeshes,
                    EmpRemainingSeconds = 0.0,
                    LateralOffsetMeters = lateralOffsets[i],
                    TargetSpeedKph = 192.0
                };

                _policeEntities.Add(entity);
                _policeSimulations.Add(sim);
            }

            _pursuitRuntime.StartEncounter("enc_live_01");
            UpdateObjectiveStateAndBeacon();
        }

        public void StopLivePursuit()
        {
            _pursuitRuntime.StopEncounter();
            ClearPoliceEntities();
            UpdateObjectiveStateAndBeacon();
        }

        public void StartHeistMission(bool withPoliceEscort = true)
        {
            EnsureInitialized();
            if (bridge == null || bridge.Simulation == null || _worldQuery == null)
                return;

            ClearHeistEntities();
            _convoyReachedCruiseSpeed = false;

            Vector3 playerPos = bridge.Simulation.CurrentState.Position.ToUnity();
            float playerThetaDeg = ComputeClockwiseAngleDeg(playerPos.x, playerPos.z);

            // Spawn Armored Convoy Van ahead on the 210 m ring
            float convoyThetaDeg = AvoidJumpRampAngle(playerThetaDeg + 12f);
            Vector3 convoyPos = ComputeRingPosition(convoyThetaDeg, PrototypeTrackBootstrap.RingRadiusMeters, 0.74f);
            Quaternion convoyRot = Quaternion.Euler(0f, convoyThetaDeg, 0f);
            string convoyId = $"heist_armored_van_{++_spawnSeq:D3}";
            ActorContext convoyCtx = new ActorContext("heist_armored_van", "unity_heist", SessionType.VehicleActionHeist, ActorRole.HeistTargetNpc);

            VehicleSimulation convoySim = new VehicleSimulation(
                _convoySpec,
                _convoySetup,
                _aiStreetProfile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                _worldQuery,
                convoyPos.ToCore(),
                convoyRot.ToCore());

            GameObject convoyRoot = BuildConvoyVanVisual(
                convoyId,
                convoySim,
                out Transform cChassis,
                out Transform cFl,
                out Transform cFr,
                out Transform cRl,
                out Transform cRr,
                out VehicleDamageVisualController cDmgCtrl,
                out List<Mesh> cMeshes);

            UnityPhysxVehicleController convoyPhysx = AttachAndInitializeAiPhysx(
                cChassis,
                convoySim,
                cFl,
                cFr,
                cRl,
                cRr,
                convoyId,
                convoyCtx,
                frontalDamageAttenuation: 0.70,
                convoyPos,
                convoyRot);

            _convoyEntity = new AiEntity
            {
                EntityId = convoyId,
                Label = "Armored Convoy",
                Role = ActorRole.HeistTargetNpc,
                Simulation = convoySim,
                PhysxVehicle = convoyPhysx,
                RootObject = convoyRoot,
                ChassisRoot = cChassis,
                WheelFL = cFl,
                WheelFR = cFr,
                WheelRL = cRl,
                WheelRR = cRr,
                DamageVisuals = cDmgCtrl,
                CreatedMeshes = cMeshes,
                EmpRemainingSeconds = 0.0,
                LateralOffsetMeters = 0.0,
                TargetSpeedKph = 86.0
            };

            // Spawn Heist Escort SUV shadowing slightly behind/inside the armored van
            float escortThetaDeg = AvoidJumpRampAngle(convoyThetaDeg - 3.5f);
            Vector3 escortPos = ComputeRingPosition(escortThetaDeg, PrototypeTrackBootstrap.RingRadiusMeters - 5.0f, 0.70f);
            Quaternion escortRot = Quaternion.Euler(0f, escortThetaDeg, 0f);
            string escortId = $"heist_escort_suv_{_spawnSeq:D3}";
            ActorContext escortCtx = new ActorContext("heist_escort_suv", "unity_heist", SessionType.VehicleActionHeist, ActorRole.HeistEscortNpc);

            VehicleSimulation escortSim = new VehicleSimulation(
                _escortSpec,
                _escortSetup,
                _aiStreetProfile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                _worldQuery,
                escortPos.ToCore(),
                escortRot.ToCore());

            GameObject escortRoot = BuildEscortSuvVisual(
                escortId,
                escortSim,
                out Transform eChassis,
                out Transform eFl,
                out Transform eFr,
                out Transform eRl,
                out Transform eRr,
                out VehicleDamageVisualController eDmgCtrl,
                out List<Mesh> eMeshes);

            UnityPhysxVehicleController escortPhysx = AttachAndInitializeAiPhysx(
                eChassis,
                escortSim,
                eFl,
                eFr,
                eRl,
                eRr,
                escortId,
                escortCtx,
                frontalDamageAttenuation: 0.80,
                escortPos,
                escortRot);

            _escortEntity = new AiEntity
            {
                EntityId = escortId,
                Label = "Convoy Escort",
                Role = ActorRole.HeistEscortNpc,
                Simulation = escortSim,
                PhysxVehicle = escortPhysx,
                RootObject = escortRoot,
                ChassisRoot = eChassis,
                WheelFL = eFl,
                WheelFR = eFr,
                WheelRL = eRl,
                WheelRR = eRr,
                DamageVisuals = eDmgCtrl,
                CreatedMeshes = eMeshes,
                EmpRemainingSeconds = 0.0,
                LateralOffsetMeters = 0.0,
                TargetSpeedKph = 88.0
            };

            _heistRuntime.StartMission();

            if (withPoliceEscort && !_pursuitRuntime.IsActive)
                StartLivePursuit(2);

            UpdateObjectiveStateAndBeacon();
        }

        public void AbortHeistMission()
        {
            _heistRuntime.AbortMission();
            ClearHeistEntities();
            _convoyReachedCruiseSpeed = false;
            UpdateObjectiveStateAndBeacon();
        }

        public void ResetHeistRuntimeToInactive()
        {
            _heistRuntime.ResetToInactive();
            ClearHeistEntities();
            _convoyReachedCruiseSpeed = false;
            UpdateObjectiveStateAndBeacon();
        }

        public void SetCountdownHold(bool hold) => _countdownHold = hold;

        public void StartRaceOpponents(int count, bool competitiveProfile)
        {
            EnsureInitialized();
            if (bridge == null || bridge.Simulation == null || _worldQuery == null)
                return;

            ClearRaceOpponents();

            int clampedCount = Mathf.Clamp(count, 1, MaxRaceRivals);
            PhysicsProfile profile = competitiveProfile ? _aiCompetitiveProfile : _aiStreetProfile;
            SessionCapabilityFlags caps = competitiveProfile
                ? SessionCapabilityFlags.OfficialRaceDirection
                : SessionCapabilityFlags.OpenWorldAndHeistDirection;
            SessionType sessionType = competitiveProfile ? SessionType.OfficialRace : SessionType.IllegalRace;
            string sessionId = competitiveProfile ? "unity_official_race" : "unity_illegal_race";

            float[] gridThetas = { 1.8f, 1.8f, 0.0f, 3.6f, 3.6f, 5.4f };
            float[] gridRadii = { 213.6f, 206.4f, 214.2f, 213.6f, 206.4f, 210.0f };
            double[] lateralOffsets = { 3.5, -3.5, 4.0, 2.5, -2.5, 0.0 };
            double[] targetSpeedsKph = { 178.0, 166.0, 156.0, 162.0, 170.0, 148.0 };
            string[] rivalNames = { "Rival Kuro", "Rival Vera", "Rival Jin", "Rival Sora", "Rival Rex", "Rival Nao" };

            for (int i = 0; i < clampedCount; i++)
            {
                float spawnThetaDeg = gridThetas[i];
                Vector3 spawnPos = ComputeRingPosition(spawnThetaDeg, gridRadii[i], 0.62f);
                Quaternion spawnRot = Quaternion.Euler(0f, spawnThetaDeg, 0f);

                string rivalId = $"race_rival_{++_spawnSeq:D3}_{i + 1}";
                string label = rivalNames[i % rivalNames.Length];
                ActorContext actorCtx = new ActorContext(rivalId, sessionId, sessionType, ActorRole.RaceParticipant);

                VehicleSimulation sim = new VehicleSimulation(
                    _raceRivalSpec,
                    _raceRivalSetup,
                    profile,
                    caps,
                    _worldQuery,
                    spawnPos.ToCore(),
                    spawnRot.ToCore());

                Material bodyMat = _raceRivalBodyMats[i % _raceRivalBodyMats.Length];
                GameObject root = BuildRaceRivalVisual(
                    rivalId,
                    sim,
                    bodyMat,
                    out Transform chassis,
                    out Transform wFl,
                    out Transform wFr,
                    out Transform wRl,
                    out Transform wRr,
                    out VehicleDamageVisualController dmgCtrl,
                    out List<Mesh> createdMeshes);

                UnityPhysxVehicleController rivalPhysx = AttachAndInitializeAiPhysx(
                    chassis,
                    sim,
                    wFl,
                    wFr,
                    wRl,
                    wRr,
                    rivalId,
                    actorCtx,
                    frontalDamageAttenuation: 0.90,
                    spawnPos,
                    spawnRot);

                AiEntity entity = new AiEntity
                {
                    EntityId = rivalId,
                    Label = label,
                    Role = ActorRole.RaceParticipant,
                    Simulation = sim,
                    PhysxVehicle = rivalPhysx,
                    RootObject = root,
                    ChassisRoot = chassis,
                    WheelFL = wFl,
                    WheelFR = wFr,
                    WheelRL = wRl,
                    WheelRR = wRr,
                    DamageVisuals = dmgCtrl,
                    CreatedMeshes = createdMeshes,
                    EmpRemainingSeconds = 0.0,
                    LateralOffsetMeters = lateralOffsets[i],
                    TargetSpeedKph = targetSpeedsKph[i]
                };

                _raceEntities.Add(entity);
                _raceSimulations.Add(sim);
            }
        }

        public void ClearRaceOpponents()
        {
            for (int i = 0; i < _raceEntities.Count; i++)
            {
                DestroyEntity(_raceEntities[i]);
            }
            _raceEntities.Clear();
            _raceSimulations.Clear();
        }

        public IReadOnlyList<VehicleSimulation> GetActiveRaceRivalSimulations() => _raceSimulations;

        public void SpawnCheckpointGates(int gateCount)
        {
            EnsureInitialized();
            ClearCheckpointGates();

            int count = Mathf.Clamp(gateCount, 2, 24);
            float stepDeg = 360f / count;

            for (int i = 0; i < count; i++)
            {
                float thetaDeg = i * stepDeg;
                Vector3 pos = ComputeRingPosition(thetaDeg, PrototypeTrackBootstrap.RingRadiusMeters, 0f);
                Quaternion rot = Quaternion.Euler(0f, thetaDeg, 0f);

                GameObject gateRoot = new GameObject($"CheckpointGate_{i:D2}");
                gateRoot.layer = IgnoreRaycastLayer;
                gateRoot.transform.SetParent(transform, false);
                gateRoot.transform.SetPositionAndRotation(pos, rot);

                CheckpointGate gate = new CheckpointGate
                {
                    Root = gateRoot,
                    WorldPosition = pos,
                    ThetaDeg = thetaDeg
                };

                GameObject leftPillar = CreateVisualBox("PillarL", gateRoot.transform, new Vector3(-12.8f, 3.2f, 0f), new Vector3(0.55f, 6.4f, 0.55f), _gateIdleMat);
                GameObject rightPillar = CreateVisualBox("PillarR", gateRoot.transform, new Vector3(12.8f, 3.2f, 0f), new Vector3(0.55f, 6.4f, 0.55f), _gateIdleMat);
                GameObject crossbeam = CreateVisualBox("Crossbeam", gateRoot.transform, new Vector3(0f, 6.6f, 0f), new Vector3(26.2f, 0.78f, 0.78f), _gateIdleMat);
                GameObject crown = CreateVisualBox("CrownMarker", gateRoot.transform, new Vector3(0f, 7.35f, 0f), new Vector3(2.4f, 0.65f, 1.1f), _gateIdleMat);

                gate.Renderers.Add(leftPillar.GetComponent<Renderer>());
                gate.Renderers.Add(rightPillar.GetComponent<Renderer>());
                gate.Renderers.Add(crossbeam.GetComponent<Renderer>());
                gate.Renderers.Add(crown.GetComponent<Renderer>());

                _checkpointGates.Add(gate);
            }

            HighlightCheckpointGate(1 % count);
        }

        public void HighlightCheckpointGate(int nextGateIndex)
        {
            if (_checkpointGates.Count == 0)
            {
                _highlightedGateIndex = -1;
                UpdateObjectiveStateAndBeacon();
                return;
            }

            int count = _checkpointGates.Count;
            int wrapped = ((nextGateIndex % count) + count) % count;
            _highlightedGateIndex = wrapped;

            for (int i = 0; i < count; i++)
            {
                bool isNext = i == wrapped;
                Material mat = isNext
                    ? (i == 0 ? _gateStartActiveMat : _gateActiveMat)
                    : (i == 0 ? _gateStartIdleMat : _gateIdleMat);

                CheckpointGate gate = _checkpointGates[i];
                for (int r = 0; r < gate.Renderers.Count; r++)
                {
                    if (gate.Renderers[r] != null)
                        gate.Renderers[r].sharedMaterial = mat;
                }
            }

            UpdateObjectiveStateAndBeacon();
        }

        public void ClearCheckpointGates()
        {
            for (int i = 0; i < _checkpointGates.Count; i++)
            {
                if (_checkpointGates[i].Root != null)
                    Destroy(_checkpointGates[i].Root);
            }
            _checkpointGates.Clear();
            _highlightedGateIndex = -1;
            UpdateObjectiveStateAndBeacon();
        }

        public void ResetAllAiDamageVisuals()
        {
            for (int i = 0; i < _policeEntities.Count; i++)
                _policeEntities[i].DamageVisuals?.ResetDamageVisuals();

            _convoyEntity?.DamageVisuals?.ResetDamageVisuals();
            _escortEntity?.DamageVisuals?.ResetDamageVisuals();

            for (int i = 0; i < _raceEntities.Count; i++)
                _raceEntities[i].DamageVisuals?.ResetDamageVisuals();
        }

        public bool TryFindNearestAiRigidbody(
            Vector3 fromWorldPos,
            Vector3 forwardWorld,
            float maxRangeMeters,
            out Rigidbody targetBody,
            out VehicleSimulation targetSim,
            out Transform targetTransform,
            out string targetLabel)
        {
            targetBody = null;
            targetSim = null;
            targetTransform = null;
            targetLabel = string.Empty;

            if (!TryFindNearestAiEntity(fromWorldPos, forwardWorld, maxRangeMeters, requireRigidbody: true, out AiEntity chosen))
                return false;

            targetBody = ResolveEntityRigidbody(chosen);
            targetSim = chosen.Simulation;
            targetTransform = chosen.ChassisRoot;
            targetLabel = chosen.Label;
            return targetBody != null;
        }

        public bool TryFindNearestAiVehicle(
            Vector3 fromWorldPos,
            Vector3 forwardWorld,
            float maxRangeMeters,
            out VehicleSimulation targetSim,
            out Transform targetTransform,
            out string targetLabel)
        {
            targetSim = null;
            targetTransform = null;
            targetLabel = string.Empty;

            if (!TryFindNearestAiEntity(fromWorldPos, forwardWorld, maxRangeMeters, requireRigidbody: false, out AiEntity chosen))
                return false;

            targetSim = chosen.Simulation;
            targetTransform = chosen.ChassisRoot;
            targetLabel = chosen.Label;
            return true;
        }

        private bool TryFindNearestAiEntity(
            Vector3 fromWorldPos,
            Vector3 forwardWorld,
            float maxRangeMeters,
            bool requireRigidbody,
            out AiEntity chosen)
        {
            chosen = null;
            if (maxRangeMeters <= 0f)
                return false;

            Vector3 flatForward = new Vector3(forwardWorld.x, 0f, forwardWorld.z);
            if (flatForward.sqrMagnitude > 1e-4f)
                flatForward.Normalize();
            else
                flatForward = Vector3.forward;

            AiEntity bestForward = null;
            float bestForwardDist = float.PositiveInfinity;
            AiEntity bestAny = null;
            float bestAnyDist = float.PositiveInfinity;

            EvaluateCandidate(_convoyEntity, fromWorldPos, flatForward, maxRangeMeters, requireRigidbody, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);
            EvaluateCandidate(_escortEntity, fromWorldPos, flatForward, maxRangeMeters, requireRigidbody, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);

            for (int i = 0; i < _policeEntities.Count; i++)
            {
                EvaluateCandidate(_policeEntities[i], fromWorldPos, flatForward, maxRangeMeters, requireRigidbody, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);
            }

            for (int i = 0; i < _raceEntities.Count; i++)
            {
                EvaluateCandidate(_raceEntities[i], fromWorldPos, flatForward, maxRangeMeters, requireRigidbody, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);
            }

            chosen = bestForward ?? bestAny;
            return chosen != null && chosen.Simulation != null && chosen.ChassisRoot != null;
        }

        public int ApplyEmpPulseAt(Vector3 originWorld, float radiusMeters, double durationSeconds)
        {
            if (radiusMeters <= 0f || durationSeconds <= 0.0)
                return 0;

            float radiusSq = radiusMeters * radiusMeters;
            int hitCount = 0;

            if (TryApplyEmpToEntity(_convoyEntity, originWorld, radiusSq, durationSeconds))
                hitCount++;
            if (TryApplyEmpToEntity(_escortEntity, originWorld, radiusSq, durationSeconds))
                hitCount++;

            for (int i = 0; i < _policeEntities.Count; i++)
            {
                if (TryApplyEmpToEntity(_policeEntities[i], originWorld, radiusSq, durationSeconds))
                    hitCount++;
            }

            for (int i = 0; i < _raceEntities.Count; i++)
            {
                if (TryApplyEmpToEntity(_raceEntities[i], originWorld, radiusSq, durationSeconds))
                    hitCount++;
            }

            return hitCount;
        }

        private static bool TryApplyEmpToEntity(AiEntity entity, Vector3 originWorld, float radiusSq, double durationSeconds)
        {
            if (entity == null || entity.Simulation == null)
                return false;

            Vector3 pos = entity.ChassisRoot != null
                ? entity.ChassisRoot.position
                : entity.Simulation.CurrentState.Position.ToUnity();
            if ((pos - originWorld).sqrMagnitude > radiusSq)
                return false;

            entity.EmpRemainingSeconds = System.Math.Max(entity.EmpRemainingSeconds, durationSeconds);
            return true;
        }

        private static Rigidbody ResolveEntityRigidbody(AiEntity entity)
        {
            if (entity == null)
                return null;
            if (entity.PhysxVehicle != null && entity.PhysxVehicle.Body != null)
                return entity.PhysxVehicle.Body;
            return entity.ChassisRoot != null ? entity.ChassisRoot.GetComponent<Rigidbody>() : null;
        }

        private static void EvaluateCandidate(
            AiEntity candidate,
            Vector3 fromWorldPos,
            Vector3 flatForward,
            float maxRangeMeters,
            bool requireRigidbody,
            ref AiEntity bestForward,
            ref float bestForwardDist,
            ref AiEntity bestAny,
            ref float bestAnyDist)
        {
            if (candidate == null || candidate.Simulation == null || candidate.ChassisRoot == null)
                return;
            if (requireRigidbody && ResolveEntityRigidbody(candidate) == null)
                return;

            Vector3 pos = candidate.ChassisRoot.position;
            Vector3 delta = pos - fromWorldPos;
            float dist = delta.magnitude;
            if (dist > maxRangeMeters)
                return;

            if (dist < bestAnyDist)
            {
                bestAnyDist = dist;
                bestAny = candidate;
            }

            Vector3 flatDir = new Vector3(delta.x, 0f, delta.z);
            if (flatDir.sqrMagnitude > 1e-4f && Vector3.Dot(flatForward, flatDir.normalized) > 0.15f)
            {
                if (dist < bestForwardDist)
                {
                    bestForwardDist = dist;
                    bestForward = candidate;
                }
            }
        }

        /// <summary>
        /// U-05: turns Free Roam civilian traffic on/off. On: a pool of <see cref="DefaultCivilianCount"/> light PhysX
        /// cars (C-16 compact spec) is spawned / recycled from <see cref="CivilianTrafficScheduler"/> events and drives
        /// the district lanes with <see cref="AiVehicleDriverController.ComputeLaneFollowInput"/>. Each car carries an
        /// <see cref="ActorRole.CivilianNpc"/> context, so V2V hits publish civilian collision facts (INS-01: insurance
        /// risk unchanged, no-accident distance reset). Off: the pool is destroyed.
        /// </summary>
        public void SetCivilianTrafficEnabled(bool enabled)
        {
            if (enabled == _civilianTrafficEnabled)
                return;
            _civilianTrafficEnabled = enabled;
            if (!enabled)
            {
                ClearCivilianTraffic();
                return;
            }

            EnsureInitialized();
            if (_civilianLanes == null)
                _civilianLanes = PrototypeCivilianLanes.CreateRingCircuitDistrictLanes();
            _civilianScheduler = new CivilianTrafficScheduler(_civilianLanes, DefaultCivilianCount, CivilianTrafficSeed);
        }

        /// <summary>Nearest live civilian car to <paramref name="from"/> (test / HUD helper).</summary>
        public bool TryGetNearestCivilian(Vector3 from, out Vector3 position, out Vector3 forward, out float distance)
        {
            position = Vector3.zero;
            forward = Vector3.forward;
            distance = float.MaxValue;
            bool found = false;
            foreach (KeyValuePair<string, AiEntity> kv in _civilianEntities)
            {
                if (kv.Value.Simulation == null)
                    continue;
                VehiclePhysicalState st = kv.Value.Simulation.CurrentState;
                Vector3 p = st.Position.ToUnity();
                float d = Vector3.Distance(new Vector3(p.x, 0f, p.z), new Vector3(from.x, 0f, from.z));
                if (d < distance)
                {
                    distance = d;
                    position = p;
                    forward = st.Orientation.Forward.ToUnity();
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Largest flat distance from <paramref name="from"/> to any live civilian car (0 when none).</summary>
        public float MaxCivilianDistanceFrom(Vector3 from)
        {
            float max = 0f;
            foreach (KeyValuePair<string, AiEntity> kv in _civilianEntities)
            {
                if (kv.Value.Simulation == null)
                    continue;
                Vector3 p = kv.Value.Simulation.CurrentState.Position.ToUnity();
                max = Mathf.Max(max, Vector3.Distance(new Vector3(p.x, 0f, p.z), new Vector3(from.x, 0f, from.z)));
            }
            return max;
        }

        public void ClearCivilianTraffic()
        {
            foreach (KeyValuePair<string, AiEntity> kv in _civilianEntities)
                DestroyEntity(kv.Value);
            _civilianEntities.Clear();
            _civilianScheduler = null;
        }

        private void StepCivilianTraffic(VehicleSimulation playerSim, double fixedDt)
        {
            if (_civilianScheduler == null || _worldQuery == null)
                return;

            Vec3 playerPos = playerSim.CurrentState.Position;
            IReadOnlyList<TrafficSlotEvent> events = _civilianScheduler.Step(in playerPos, fixedDt);
            for (int i = 0; i < events.Count; i++)
            {
                TrafficSlotEvent ev = events[i];
                Vector3 pos = ev.Position.ToUnity() + Vector3.up * 0.7f;
                Vector3 fwd = ev.Forward.ToUnity();
                Quaternion rot = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(new Vector3(fwd.x, 0f, fwd.z).normalized, Vector3.up) : Quaternion.identity;

                if (_civilianEntities.TryGetValue(ev.VehicleId, out AiEntity existing) && existing.PhysxVehicle != null)
                {
                    existing.PhysxVehicle.TeleportAndReset(pos, rot);
                    _civilianRecycleCount++;
                }
                else
                {
                    _civilianEntities[ev.VehicleId] = SpawnCivilianEntity(ev.VehicleId, pos, rot);
                }
            }

            IReadOnlyList<CivilianTrafficSlot> slots = _civilianScheduler.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!_civilianEntities.TryGetValue(slots[i].VehicleId, out AiEntity civ) || civ.PhysxVehicle == null)
                    continue;

                TrafficLane lane = _civilianLanes[slots[i].LaneIndex];
                VehiclePhysicalState st = civ.Simulation.CurrentState;
                VehicleInputFrame input = AiVehicleDriverController.ComputeLaneFollowInput(in st, lane, slots[i].CruiseSpeedMps * 3.6);
                civ.PhysxVehicle.SetInput(in input);
            }
        }

        private AiEntity SpawnCivilianEntity(string slotId, Vector3 spawnPos, Quaternion spawnRot)
        {
            EnsureSpecsAndMaterials();
            if (_civilianSpec == null)
            {
                _civilianSpec = PrototypeVehicleCatalog.CreateCompactFwdEntryCoupeSpec();
                _civilianSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
                _civilianBodyMats = new[]
                {
                    TrackMaterial(CreateLitMaterial("CivSilverMat", new Color(0.70f, 0.72f, 0.75f))),
                    TrackMaterial(CreateLitMaterial("CivTealMat", new Color(0.20f, 0.55f, 0.58f))),
                    TrackMaterial(CreateLitMaterial("CivCreamMat", new Color(0.86f, 0.80f, 0.64f))),
                    TrackMaterial(CreateLitMaterial("CivNavyMat", new Color(0.16f, 0.20f, 0.36f)))
                };
            }

            string entityId = "civ_npc_" + slotId;
            ActorContext ctx = new ActorContext(entityId, "unity_open", SessionType.OpenWorld, ActorRole.CivilianNpc);
            VehicleSimulation sim = new VehicleSimulation(
                _civilianSpec,
                _civilianSetup,
                _aiStreetProfile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                _worldQuery,
                spawnPos.ToCore(),
                spawnRot.ToCore());

            Material bodyMat = _civilianBodyMats[_civilianEntities.Count % _civilianBodyMats.Length];
            GameObject root = BuildRaceRivalVisual(
                entityId, sim, bodyMat,
                out Transform chassis, out Transform wFl, out Transform wFr, out Transform wRl, out Transform wRr,
                out VehicleDamageVisualController dmgCtrl, out List<Mesh> createdMeshes);

            UnityPhysxVehicleController physx = AttachAndInitializeAiPhysx(
                chassis, sim, wFl, wFr, wRl, wRr, entityId, ctx,
                frontalDamageAttenuation: 1.0, spawnPos, spawnRot);

            return new AiEntity
            {
                EntityId = entityId,
                Label = "Civilian",
                Role = ActorRole.CivilianNpc,
                Simulation = sim,
                PhysxVehicle = physx,
                RootObject = root,
                ChassisRoot = chassis,
                WheelFL = wFl,
                WheelFR = wFr,
                WheelRL = wRl,
                WheelRR = wRr,
                DamageVisuals = dmgCtrl,
                CreatedMeshes = createdMeshes
            };
        }

        private UnityPhysxVehicleController AttachAndInitializeAiPhysx(
            Transform chassisRoot,
            VehicleSimulation sim,
            Transform wFl,
            Transform wFr,
            Transform wRl,
            Transform wRr,
            string entityId,
            ActorContext actorCtx,
            double frontalDamageAttenuation,
            Vector3 spawnPos,
            Quaternion spawnRot)
        {
            chassisRoot.SetPositionAndRotation(spawnPos, spawnRot);
            ApplyInitialWheelPoses(sim.CurrentVisualSnapshot, wFl, wFr, wRl, wRr);

            UnityPhysxVehicleController aiPhysx = chassisRoot.gameObject.AddComponent<UnityPhysxVehicleController>();
            aiPhysx.Initialize(sim, wFl, wFr, wRl, wRr, entityId, actorCtx);
            aiPhysx.FrontalDamageAttenuation = frontalDamageAttenuation;
            aiPhysx.OnPhysxCollision += HandlePhysxCollision;

            if (_countdownHold)
            {
                VehicleInputFrame holdBrakeInput = new VehicleInputFrame(
                    throttle: 0.0,
                    brake: 1.0,
                    steer: 0.0,
                    handbrake: 1.0,
                    autoShiftAssist: true);
                aiPhysx.SetInput(in holdBrakeInput);
            }

            return aiPhysx;
        }

        private void StepAiFixedTick(VehicleSimulation playerSim, double fixedDt)
        {
            VehiclePhysicalState playerState = playerSim.CurrentState;
            VehicleInputFrame holdBrakeInput = new VehicleInputFrame(
                throttle: 0.0,
                brake: 1.0,
                steer: 0.0,
                handbrake: 1.0,
                autoShiftAssist: true);

            for (int i = 0; i < _policeEntities.Count; i++)
            {
                AiEntity unit = _policeEntities[i];
                if (unit.PhysxVehicle == null)
                    continue;

                if (_countdownHold)
                {
                    unit.PhysxVehicle.SetInput(in holdBrakeInput);
                    continue;
                }

                if (unit.EmpRemainingSeconds > 0.0)
                    unit.EmpRemainingSeconds = System.Math.Max(0.0, unit.EmpRemainingSeconds - fixedDt);

                VehiclePhysicalState aiState = unit.Simulation.CurrentState;
                VehicleInputFrame rawInput = AiVehicleDriverController.ComputePursuitInput(
                    in aiState,
                    in playerState,
                    maxSpeedKph: unit.TargetSpeedKph,
                    maxThrottleScale: 1.0,
                    lateralOffsetMeters: unit.LateralOffsetMeters);

                VehicleInputFrame effectiveInput = EmpEmitterController.ApplyDisruptionToInput(in rawInput, unit.EmpRemainingSeconds);
                unit.PhysxVehicle.SetInput(in effectiveInput);
            }

            if (_convoyEntity != null && _convoyEntity.PhysxVehicle != null)
            {
                if (_countdownHold)
                    _convoyEntity.PhysxVehicle.SetInput(in holdBrakeInput);
                else
                    DriveConvoyEntity(_convoyEntity, fixedDt);
            }

            if (_escortEntity != null && _escortEntity.PhysxVehicle != null)
            {
                if (_countdownHold)
                    _escortEntity.PhysxVehicle.SetInput(in holdBrakeInput);
                else
                    DriveEscortEntity(_escortEntity, fixedDt);
            }

            for (int i = 0; i < _raceEntities.Count; i++)
            {
                AiEntity rival = _raceEntities[i];
                if (rival.PhysxVehicle == null)
                    continue;

                if (_countdownHold)
                {
                    rival.PhysxVehicle.SetInput(in holdBrakeInput);
                    continue;
                }

                if (rival.EmpRemainingSeconds > 0.0)
                    rival.EmpRemainingSeconds = System.Math.Max(0.0, rival.EmpRemainingSeconds - fixedDt);

                VehiclePhysicalState rivalState = rival.Simulation.CurrentState;
                VehicleInputFrame rawInput = AiVehicleDriverController.ComputeRingCruiseInput(
                    in rivalState,
                    ringRadiusMeters: PrototypeTrackBootstrap.RingRadiusMeters + rival.LateralOffsetMeters,
                    targetSpeedKph: rival.TargetSpeedKph,
                    maxThrottleScale: 0.96);

                VehicleInputFrame effectiveInput = EmpEmitterController.ApplyDisruptionToInput(in rawInput, rival.EmpRemainingSeconds);
                rival.PhysxVehicle.SetInput(in effectiveInput);
            }

            if (!_countdownHold && _pursuitRuntime.IsActive && _policeSimulations.Count > 0)
            {
                string playerVehicleId = domainController != null && !string.IsNullOrEmpty(domainController.ActiveVehicleId)
                    ? domainController.ActiveVehicleId
                    : FallbackPlayerVehicleId;
                IReadOnlyList<PursuitTargetSnapshot> rivals = domainController != null ? domainController.RivalSnapshots : EmptyRivals;
                StreetNotorietyState notoriety = domainController != null ? domainController.PlayerNotoriety : _fallbackNotoriety;
                IFactEventBus bus = domainController != null ? domainController.FactBus : _fallbackFactBus;

                PursuitRuntimeOutcome outcome = _pursuitRuntime.StepEncounter(
                    playerSimulation: playerSim,
                    playerVehicleId: playerVehicleId,
                    policeSimulations: _policeSimulations,
                    rivalTargets: rivals,
                    playerNotoriety: notoriety,
                    factBus: bus,
                    fixedDt: fixedDt,
                    legalFineCredits: Phase2DomainSessionController.DefaultLegalFineCredits,
                    impoundReleaseFeeCredits: Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits);

                if (outcome == PursuitRuntimeOutcome.Escaped || outcome == PursuitRuntimeOutcome.Arrested)
                {
                    ClearPoliceEntities();
                }
            }

            if (!_countdownHold && _convoyEntity != null && _heistRuntime.Status == HeistMissionStatus.InProgress)
            {
                if (!_convoyReachedCruiseSpeed && _convoyEntity.Simulation.CurrentState.SpeedKph > _heistRuntime.TargetImmobilizeSpeedKph)
                    _convoyReachedCruiseSpeed = true;

                if (_convoyReachedCruiseSpeed || _convoyEntity.Simulation.CurrentState.CumulativeStructuralDamageNormalized >= HeistMissionRuntime.DefaultDestroyDamageThreshold)
                {
                    PlayerGarageState garage = domainController != null ? domainController.PlayerGarage : _fallbackGarage;
                    _heistRuntime.StepMission(_convoyEntity.Simulation, garage, fixedDt);
                }
            }
        }

        private void DriveConvoyEntity(AiEntity convoy, double fixedDt)
        {
            if (convoy.EmpRemainingSeconds > 0.0)
                convoy.EmpRemainingSeconds = System.Math.Max(0.0, convoy.EmpRemainingSeconds - fixedDt);

            VehiclePhysicalState state = convoy.Simulation.CurrentState;
            VehicleInputFrame rawInput;
            if (_heistRuntime.Status == HeistMissionStatus.InProgress)
            {
                rawInput = AiVehicleDriverController.ComputeRingCruiseInput(
                    in state,
                    ringRadiusMeters: PrototypeTrackBootstrap.RingRadiusMeters,
                    targetSpeedKph: convoy.TargetSpeedKph,
                    maxThrottleScale: 0.88);
            }
            else
            {
                rawInput = new VehicleInputFrame(
                    throttle: 0.0,
                    brake: state.SpeedKph > 2.0 ? 0.90 : 0.35,
                    steer: 0.0,
                    handbrake: state.SpeedKph <= 4.0 ? 0.8 : 0.0,
                    autoShiftAssist: true);
            }

            VehicleInputFrame effectiveInput = EmpEmitterController.ApplyDisruptionToInput(in rawInput, convoy.EmpRemainingSeconds);
            convoy.PhysxVehicle.SetInput(in effectiveInput);
        }

        private void DriveEscortEntity(AiEntity escort, double fixedDt)
        {
            if (escort.EmpRemainingSeconds > 0.0)
                escort.EmpRemainingSeconds = System.Math.Max(0.0, escort.EmpRemainingSeconds - fixedDt);

            VehiclePhysicalState state = escort.Simulation.CurrentState;
            VehicleInputFrame rawInput;
            if (_heistRuntime.Status == HeistMissionStatus.InProgress)
            {
                double targetSpeed = escort.TargetSpeedKph;
                if (_convoyEntity != null)
                {
                    Vector3 ePos = state.Position.ToUnity();
                    Vector3 cPos = _convoyEntity.Simulation.CurrentState.Position.ToUnity();
                    float eTheta = ComputeClockwiseAngleDeg(ePos.x, ePos.z);
                    float cTheta = ComputeClockwiseAngleDeg(cPos.x, cPos.z);
                    float leadDeg = Mathf.DeltaAngle(cTheta, eTheta);
                    // Stay slightly behind/flanking the armored van
                    if (leadDeg > 1.5f)
                        targetSpeed = System.Math.Max(50.0, _convoyEntity.Simulation.CurrentState.SpeedKph - 12.0);
                    else if (leadDeg < -6.0f)
                        targetSpeed = System.Math.Min(130.0, _convoyEntity.Simulation.CurrentState.SpeedKph + 18.0);
                    else
                        targetSpeed = System.Math.Max(65.0, _convoyEntity.Simulation.CurrentState.SpeedKph + 2.0);
                }

                rawInput = AiVehicleDriverController.ComputeRingCruiseInput(
                    in state,
                    ringRadiusMeters: PrototypeTrackBootstrap.RingRadiusMeters - 5.0,
                    targetSpeedKph: targetSpeed,
                    maxThrottleScale: 0.95);
            }
            else
            {
                rawInput = new VehicleInputFrame(
                    throttle: 0.0,
                    brake: state.SpeedKph > 2.0 ? 0.85 : 0.30,
                    steer: 0.0,
                    handbrake: state.SpeedKph <= 4.0 ? 0.7 : 0.0,
                    autoShiftAssist: true);
            }

            VehicleInputFrame effectiveInput = EmpEmitterController.ApplyDisruptionToInput(in rawInput, escort.EmpRemainingSeconds);
            escort.PhysxVehicle.SetInput(in effectiveInput);
        }

        private void HandlePhysxCollision(UnityPhysxVehicleController self, Collision collision)
        {
            if (self == null || collision == null || self.Simulation == null)
                return;

            UnityPhysxVehicleController other = null;
            if (collision.rigidbody != null)
            {
                other = collision.rigidbody.GetComponent<UnityPhysxVehicleController>()
                    ?? collision.rigidbody.GetComponentInParent<UnityPhysxVehicleController>();
            }
            if (other == null && collision.collider != null)
                other = collision.collider.GetComponentInParent<UnityPhysxVehicleController>();

            if (other == null || other == self || other.Simulation == null)
                return;

            double impulseMag = collision.impulse.magnitude;
            if (impulseMag < 1.0 && self.Body != null)
                impulseMag = collision.relativeVelocity.magnitude * self.Body.mass * 0.5;
            if (impulseMag <= CollisionFactMinImpulseNewtonSec)
                return;

            string selfKey = !string.IsNullOrEmpty(self.EntityId)
                ? self.EntityId
                : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(self).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string otherKey = !string.IsNullOrEmpty(other.EntityId)
                ? other.EntityId
                : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(other).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string pairKey = string.CompareOrdinal(selfKey, otherKey) <= 0
                ? $"{selfKey}|{otherKey}"
                : $"{otherKey}|{selfKey}";

            double now = Time.fixedTimeAsDouble;
            if (_pairCooldownEndTime.TryGetValue(pairKey, out double cooldownUntil) && now < cooldownUntil)
                return;

            _pairCooldownEndTime[pairKey] = now + CollisionFactCooldownSeconds;

            VehiclePhysicalState sa = self.Simulation.CurrentState;
            VehiclePhysicalState sb = other.Simulation.CurrentState;

            Vec3 delta = sb.Position - sa.Position;
            Vec3 flatDelta = new Vec3(delta.X, 0.0, delta.Z);
            Vec3 normalAtoB = flatDelta.LengthSquared > MathUtil.Epsilon
                ? flatDelta.Normalized()
                : sa.Orientation.Forward;

            double approachA = Vec3.Dot(sa.LinearVelocity, normalAtoB);
            double approachB = Vec3.Dot(sb.LinearVelocity, -normalAtoB);
            bool selfIsSource = approachA >= approachB;

            UnityPhysxVehicleController source = selfIsSource ? self : other;
            UnityPhysxVehicleController target = selfIsSource ? other : self;
            VehiclePhysicalState sSrc = source.Simulation.CurrentState;
            VehiclePhysicalState sTgt = target.Simulation.CurrentState;

            double relSpeed = System.Math.Max(
                collision.relativeVelocity.magnitude,
                (sSrc.LinearVelocity - sTgt.LinearVelocity).Length);

            PreImpactKinematicsSummary preImpact = source.PreImpactRecorder != null
                ? source.PreImpactRecorder.BuildSummary(sTgt.Position, sTgt.LinearVelocity, relSpeed)
                : new PreImpactKinematicsSummary(0.0, 0.0, 0.0, 0.0, 0.0, relSpeed, false);

            IFactEventBus bus = domainController != null ? domainController.FactBus : _fallbackFactBus;
            bus.Publish(new VehicleCollisionFact(
                eventId: $"v2v_col_{++_nextCollisionFactId:D6}",
                tick: sSrc.Tick,
                elapsedSeconds: sSrc.ElapsedSeconds,
                sourceActor: source.ActorContext,
                targetActor: target.ActorContext,
                sourceVehicleId: ResolveCollisionVehicleId(source),
                targetVehicleId: ResolveCollisionVehicleId(target),
                impactImpulseNewtonSec: impulseMag,
                relativeSpeedMps: relSpeed,
                preImpactKinematics: preImpact));
        }

        private string ResolveCollisionVehicleId(UnityPhysxVehicleController ctrl)
        {
            if (ctrl == null)
                return string.Empty;
            if (bridge != null && ctrl == bridge.PhysxVehicle && domainController != null && !string.IsNullOrEmpty(domainController.ActiveVehicleId))
                return domainController.ActiveVehicleId;
            return !string.IsNullOrEmpty(ctrl.EntityId) ? ctrl.EntityId : FallbackPlayerVehicleId;
        }

        private void HandleVehicleReset()
        {
            StopLivePursuit();
            ClearHeistEntities();
            _convoyReachedCruiseSpeed = false;
            _heistRuntime.ResetToInactive();
            ClearRaceOpponents();
            ClearCheckpointGates();
            _countdownHold = false;
            _pairCooldownEndTime.Clear();
            UpdateObjectiveStateAndBeacon();
        }

        private void SyncPlayerPhysxMetadata()
        {
            if (bridge == null || bridge.PhysxVehicle == null || bridge.Simulation == null)
                return;

            bool heistActive = HasActiveHeistConvoy;
            SessionType sessionType = heistActive
                ? SessionType.VehicleActionHeist
                : (bridge.IsStreetActionActive ? SessionType.OpenWorld : SessionType.OfficialRace);
            if (!heistActive && domainController != null && domainController.IsIllegalRaceActive)
                sessionType = SessionType.IllegalRace;

            ActorRole role = heistActive
                ? ActorRole.HeistCrew
                : (domainController != null && (domainController.IsOfficialRaceActive || domainController.IsIllegalRaceActive)
                    ? ActorRole.RaceParticipant
                    : ActorRole.UninvolvedPlayer);

            bridge.PhysxVehicle.ActorContext = new ActorContext(
                actorId: Phase2DomainSessionController.PlayerDriverId,
                sessionId: heistActive ? "unity_heist" : (domainController != null && domainController.IsIllegalRaceActive ? "unity_illegal_race" : "unity_track"),
                sessionType: sessionType,
                role: role);

            double frontalAttenuation = 1.0;
            if (_gadgetController != null)
            {
                frontalAttenuation = RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                    _gadgetController.GetActiveMountedSpecsSnapshot(),
                    bridge.Simulation.SessionCapabilities);
            }
            bridge.PhysxVehicle.FrontalDamageAttenuation = frontalAttenuation;
        }

        private void EnsureInitialized()
        {
            ResolveReferences();
            EnsureSpecsAndMaterials();
            SubscribeBridge();
            EnsurePlayerPhysxSubscribed();
        }

        private void ResolveReferences()
        {
            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();
            if (domainController == null)
                domainController = GetComponent<Phase2DomainSessionController>();
            if (_gadgetController == null)
                _gadgetController = GetComponent<VehicleGadgetController>();
            if (_gadgetController == null && bridge != null)
                _gadgetController = bridge.GetComponent<VehicleGadgetController>();

            if (bridge != null && _worldQuery == null)
            {
                _worldQuery = bridge.GetComponent<UnityWorldCollisionQueryAdapter>();
                if (_worldQuery == null)
                    _worldQuery = bridge.gameObject.AddComponent<UnityWorldCollisionQueryAdapter>();
            }
        }

        private void EnsurePlayerPhysxSubscribed()
        {
            UnityPhysxVehicleController current = bridge != null ? bridge.PhysxVehicle : null;
            if (current == _subscribedPlayerPhysx)
                return;

            if (_subscribedPlayerPhysx != null)
                _subscribedPlayerPhysx.OnPhysxCollision -= HandlePhysxCollision;

            _subscribedPlayerPhysx = current;
            if (_subscribedPlayerPhysx != null)
                _subscribedPlayerPhysx.OnPhysxCollision += HandlePhysxCollision;
        }

        private void SubscribeBridge()
        {
            if (_subscribed || bridge == null)
                return;

            bridge.OnVehicleReset += HandleVehicleReset;
            _subscribed = true;
        }

        private void UnsubscribeBridge()
        {
            if (_subscribedPlayerPhysx != null)
            {
                _subscribedPlayerPhysx.OnPhysxCollision -= HandlePhysxCollision;
                _subscribedPlayerPhysx = null;
            }

            if (!_subscribed || bridge == null)
                return;

            bridge.OnVehicleReset -= HandleVehicleReset;
            _subscribed = false;
        }

        private void ClearPoliceEntities()
        {
            for (int i = 0; i < _policeEntities.Count; i++)
            {
                DestroyEntity(_policeEntities[i]);
            }
            _policeEntities.Clear();
            _policeSimulations.Clear();
        }

        private void ClearHeistEntities()
        {
            if (_convoyEntity != null)
            {
                DestroyEntity(_convoyEntity);
                _convoyEntity = null;
            }
            if (_escortEntity != null)
            {
                DestroyEntity(_escortEntity);
                _escortEntity = null;
            }
        }

        private void DestroyEntity(AiEntity entity)
        {
            if (entity == null)
                return;

            if (entity.PhysxVehicle != null)
                entity.PhysxVehicle.OnPhysxCollision -= HandlePhysxCollision;

            if (entity.RootObject != null)
                Destroy(entity.RootObject);

            if (entity.CreatedMeshes != null)
            {
                for (int i = 0; i < entity.CreatedMeshes.Count; i++)
                {
                    if (entity.CreatedMeshes[i] != null)
                        Destroy(entity.CreatedMeshes[i]);
                }
                entity.CreatedMeshes.Clear();
            }
        }

        private double ComputeNearestPoliceDistanceMeters()
        {
            if (_policeEntities.Count == 0 || bridge == null || bridge.Simulation == null)
                return double.PositiveInfinity;

            if (_pursuitRuntime.IsActive && !double.IsInfinity(_pursuitRuntime.NearestPoliceDistanceMeters))
                return _pursuitRuntime.NearestPoliceDistanceMeters;

            Vec3 playerPos = bridge.Simulation.CurrentState.Position;
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < _policeEntities.Count; i++)
            {
                double dist = (_policeEntities[i].Simulation.CurrentState.Position - playerPos).Length;
                if (dist < nearest)
                    nearest = dist;
            }
            return nearest;
        }

        private void UpdateObjectiveStateAndBeacon()
        {
            float beaconBaseHeight = 4.2f;
            Color beaconColor = new Color(1.0f, 0.84f, 0.14f);

            if (HasActiveHeistConvoy && _convoyEntity != null && _convoyEntity.Simulation != null)
            {
                _hasActiveObjective = true;
                _activeObjectiveWorldPosition = _convoyEntity.ChassisRoot != null
                    ? _convoyEntity.ChassisRoot.position
                    : _convoyEntity.Simulation.CurrentState.Position.ToUnity();
                _activeObjectiveLabel = "Armored Convoy";
                beaconBaseHeight = 4.3f;
                beaconColor = new Color(1.0f, 0.78f, 0.16f);
            }
            else if (_checkpointGates.Count > 0 && _highlightedGateIndex >= 0 && _highlightedGateIndex < _checkpointGates.Count)
            {
                _hasActiveObjective = true;
                _activeObjectiveWorldPosition = _checkpointGates[_highlightedGateIndex].WorldPosition;
                _activeObjectiveLabel = _highlightedGateIndex == 0
                    ? "Finish Gate"
                    : $"Checkpoint {_highlightedGateIndex}/{_checkpointGates.Count}";
                beaconBaseHeight = 8.4f;
                beaconColor = _highlightedGateIndex == 0
                    ? new Color(1.0f, 0.84f, 0.14f)
                    : new Color(0.18f, 1.0f, 0.50f);
            }
            else if (_pursuitRuntime.IsActive && _policeEntities.Count > 0 && bridge != null && bridge.Simulation != null)
            {
                Vec3 playerPos = bridge.Simulation.CurrentState.Position;
                AiEntity nearestUnit = null;
                double nearestSq = double.PositiveInfinity;
                for (int i = 0; i < _policeEntities.Count; i++)
                {
                    AiEntity unit = _policeEntities[i];
                    if (unit == null || unit.Simulation == null)
                        continue;
                    double dSq = (unit.Simulation.CurrentState.Position - playerPos).LengthSquared;
                    if (dSq < nearestSq)
                    {
                        nearestSq = dSq;
                        nearestUnit = unit;
                    }
                }

                if (nearestUnit != null)
                {
                    _hasActiveObjective = true;
                    _activeObjectiveWorldPosition = nearestUnit.ChassisRoot != null
                        ? nearestUnit.ChassisRoot.position
                        : nearestUnit.Simulation.CurrentState.Position.ToUnity();
                    _activeObjectiveLabel = "Evade Police";
                    beaconBaseHeight = 3.8f;
                    beaconColor = new Color(1.0f, 0.24f, 0.20f);
                }
                else
                {
                    _hasActiveObjective = false;
                    _activeObjectiveWorldPosition = Vector3.zero;
                    _activeObjectiveLabel = string.Empty;
                }
            }
            else
            {
                _hasActiveObjective = false;
                _activeObjectiveWorldPosition = Vector3.zero;
                _activeObjectiveLabel = string.Empty;
            }

            if (!_hasActiveObjective)
            {
                if (_objectiveBeaconRoot != null && _objectiveBeaconRoot.activeSelf)
                    _objectiveBeaconRoot.SetActive(false);
                return;
            }

            EnsureObjectiveBeaconVisual();
            if (_objectiveBeaconRoot != null)
            {
                if (!_objectiveBeaconRoot.activeSelf)
                    _objectiveBeaconRoot.SetActive(true);

                float bob = Mathf.Sin(Time.time * 4.2f) * 0.35f;
                _objectiveBeaconRoot.transform.position = _activeObjectiveWorldPosition + Vector3.up * (beaconBaseHeight + bob);
                if (_objectiveBeaconDiamond != null)
                    _objectiveBeaconDiamond.rotation = Quaternion.Euler(35f, Time.time * 110f, 35f);
                if (_objectiveBeaconMat != null)
                    _objectiveBeaconMat.color = beaconColor;
            }
        }

        private void EnsureObjectiveBeaconVisual()
        {
            if (_objectiveBeaconRoot != null || !_materialsBuilt)
                return;

            GameObject root = new GameObject("ObjectiveTargetBeacon");
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject diamond = CreateVisualBox("BeaconDiamond", root.transform, Vector3.zero, new Vector3(1.1f, 1.1f, 1.1f), _objectiveBeaconMat);
            diamond.transform.localRotation = Quaternion.Euler(35f, 45f, 35f);
            CreateVisualBox("BeaconStem", root.transform, new Vector3(0f, -1.15f, 0f), new Vector3(0.26f, 1.3f, 0.26f), _objectiveBeaconMat);

            _objectiveBeaconRoot = root;
            _objectiveBeaconDiamond = diamond.transform;
        }

        private static void ApplyInitialWheelPoses(
            in VehicleVisualSnapshot pose,
            Transform wFl,
            Transform wFr,
            Transform wRl,
            Transform wRr)
        {
            if (wFl != null)
                wFl.SetPositionAndRotation(pose.FrontLeftWheel.CenterWorld.ToUnity(), pose.FrontLeftWheel.OrientationWorld.ToUnity());
            if (wFr != null)
                wFr.SetPositionAndRotation(pose.FrontRightWheel.CenterWorld.ToUnity(), pose.FrontRightWheel.OrientationWorld.ToUnity());
            if (wRl != null)
                wRl.SetPositionAndRotation(pose.RearLeftWheel.CenterWorld.ToUnity(), pose.RearLeftWheel.OrientationWorld.ToUnity());
            if (wRr != null)
                wRr.SetPositionAndRotation(pose.RearRightWheel.CenterWorld.ToUnity(), pose.RearRightWheel.OrientationWorld.ToUnity());
        }

        private void EnsureSpecsAndMaterials()
        {
            if (_aiStreetProfile == null)
                _aiStreetProfile = PhysicsProfilePresets.CreatePrototypeStreetAction();
            if (_aiCompetitiveProfile == null)
                _aiCompetitiveProfile = PhysicsProfilePresets.CreatePrototypeCompetitive();

            if (_policeSpec == null)
            {
                _policeSpec = CreatePoliceCruiserSpec();
                _policeSetup = CreateScaledSetup(massRatio: 1620.0 / 1420.0);
                _convoySpec = CreateArmoredConvoySpec();
                _convoySetup = CreateScaledSetup(massRatio: 3200.0 / 1420.0, finalDrive: 3.90);
                _escortSpec = CreateEscortSuvSpec();
                _escortSetup = CreateScaledSetup(massRatio: 2100.0 / 1420.0);
                _raceRivalSpec = CreateRaceRivalSpec();
                _raceRivalSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
            }

            if (_materialsBuilt)
                return;

            _policeBlackMat = TrackMaterial(CreateLitMaterial("PoliceBlackMat", new Color(0.08f, 0.09f, 0.11f)));
            _policeWhiteMat = TrackMaterial(CreateLitMaterial("PoliceWhiteMat", new Color(0.92f, 0.94f, 0.96f)));
            _policeLightRedMat = TrackMaterial(CreateUnlitMaterial("PoliceLightRedMat", new Color(1.0f, 0.14f, 0.12f)));
            _policeLightBlueMat = TrackMaterial(CreateUnlitMaterial("PoliceLightBlueMat", new Color(0.16f, 0.58f, 1.0f)));
            _convoySteelMat = TrackMaterial(CreateLitMaterial("ConvoySteelMat", new Color(0.18f, 0.21f, 0.25f)));
            _convoyGoldMat = TrackMaterial(CreateLitMaterial("ConvoyGoldMat", new Color(0.88f, 0.68f, 0.18f)));
            _escortCharcoalMat = TrackMaterial(CreateLitMaterial("EscortCharcoalMat", new Color(0.14f, 0.15f, 0.17f)));
            _escortAccentMat = TrackMaterial(CreateLitMaterial("EscortAccentMat", new Color(0.75f, 0.52f, 0.16f)));
            _raceRivalBodyMats = new[]
            {
                TrackMaterial(CreateLitMaterial("RivalCrimsonMat", new Color(0.84f, 0.14f, 0.18f))),
                TrackMaterial(CreateLitMaterial("RivalEmeraldMat", new Color(0.12f, 0.68f, 0.36f))),
                TrackMaterial(CreateLitMaterial("RivalAmberMat", new Color(0.90f, 0.58f, 0.10f))),
                TrackMaterial(CreateLitMaterial("RivalVioletMat", new Color(0.54f, 0.22f, 0.82f)))
            };
            _cabinGlassMat = TrackMaterial(CreateLitMaterial("AiCabinGlassMat", new Color(0.06f, 0.08f, 0.10f)));
            _bumperSteelMat = TrackMaterial(CreateLitMaterial("AiBumperSteelMat", new Color(0.24f, 0.26f, 0.29f)));
            _tailLightMat = TrackMaterial(CreateUnlitMaterial("AiTailLightMat", new Color(0.85f, 0.12f, 0.10f)));
            _tireMat = TrackMaterial(CreateLitMaterial("AiTireMat", new Color(0.11f, 0.11f, 0.12f)));
            _rimMat = TrackMaterial(CreateLitMaterial("AiRimMat", new Color(0.78f, 0.80f, 0.84f)));
            _gateIdleMat = TrackMaterial(CreateUnlitMaterial("GateIdleMat", new Color(0.20f, 0.38f, 0.54f)));
            _gateActiveMat = TrackMaterial(CreateUnlitMaterial("GateActiveMat", new Color(0.16f, 1.0f, 0.52f)));
            _gateStartIdleMat = TrackMaterial(CreateUnlitMaterial("GateStartIdleMat", new Color(0.86f, 0.86f, 0.90f)));
            _gateStartActiveMat = TrackMaterial(CreateUnlitMaterial("GateStartActiveMat", new Color(1.0f, 0.84f, 0.14f)));
            _objectiveBeaconMat = TrackMaterial(CreateUnlitMaterial("ObjectiveBeaconMat", new Color(1.0f, 0.84f, 0.14f)));
            _materialsBuilt = true;
        }

        private Material TrackMaterial(Material mat)
        {
            if (mat != null)
                _createdMaterials.Add(mat);
            return mat;
        }

        private GameObject BuildPoliceCruiserVisual(
            string name,
            VehicleSimulation sim,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr,
            out VehicleDamageVisualController damageVisuals,
            out List<Mesh> createdMeshes)
        {
            createdMeshes = new List<Mesh>(4);
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = DefaultLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            // Classic black-and-white interceptor cruiser with subdivided deformable body meshes
            CreateSubdividedVisualBox("LowerBodyBlack", chassisRoot, new Vector3(0f, 0.08f, 0f), new Vector3(1.86f, 0.56f, 4.54f), 4, 2, 8, _policeBlackMat, createdMeshes, out MeshFilter bodyMf);
            CreateSubdividedVisualBox("RoofWhite", chassisRoot, new Vector3(0f, 0.78f, -0.20f), new Vector3(1.44f, 0.08f, 1.85f), 3, 1, 4, _policeWhiteMat, createdMeshes, out MeshFilter roofMf);
            CreateSubdividedVisualBox("CabinGlass", chassisRoot, new Vector3(0f, 0.54f, -0.18f), new Vector3(1.46f, 0.42f, 2.02f), 3, 2, 4, _cabinGlassMat, createdMeshes, out MeshFilter cabinMf);

            GameObject leftDoor = CreateVisualBox("DoorLeftWhite", chassisRoot, new Vector3(-0.92f, 0.12f, -0.05f), new Vector3(0.06f, 0.44f, 1.90f), _policeWhiteMat);
            GameObject rightDoor = CreateVisualBox("DoorRightWhite", chassisRoot, new Vector3(0.92f, 0.12f, -0.05f), new Vector3(0.06f, 0.44f, 1.90f), _policeWhiteMat);
            GameObject hoodPanel = CreateVisualBox("HoodPanel", chassisRoot, new Vector3(0f, 0.38f, 1.32f), new Vector3(1.52f, 0.06f, 1.38f), _policeBlackMat);
            GameObject frontBumper = CreateVisualBox("Pushbar", chassisRoot, new Vector3(0f, -0.04f, 2.34f), new Vector3(1.42f, 0.34f, 0.18f), _bumperSteelMat);
            GameObject rearSpoiler = CreateVisualBox("RearDeckLip", chassisRoot, new Vector3(0f, 0.40f, -2.14f), new Vector3(1.56f, 0.06f, 0.22f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.20f, -2.28f), new Vector3(1.56f, 0.11f, 0.05f), _tailLightMat);

            // Roof lightbar (flashing red/blue)
            CreateVisualBox("LightbarMount", chassisRoot, new Vector3(0f, 0.85f, -0.10f), new Vector3(1.18f, 0.08f, 0.28f), _bumperSteelMat);
            CreateVisualBox("LightbarRedL", chassisRoot, new Vector3(-0.34f, 0.90f, -0.10f), new Vector3(0.46f, 0.11f, 0.24f), _policeLightRedMat);
            CreateVisualBox("LightbarBlueR", chassisRoot, new Vector3(0.34f, 0.90f, -0.10f), new Vector3(0.46f, 0.11f, 0.24f), _policeLightBlueMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);

            damageVisuals = AttachAndBindDamageVisuals(
                root,
                chassisRoot,
                sim,
                new[] { bodyMf, roofMf, cabinMf },
                frontBumper,
                hoodPanel,
                rearSpoiler,
                leftDoor,
                rightDoor,
                wFl,
                wFr,
                wRl,
                wRr);

            return root;
        }

        private GameObject BuildConvoyVanVisual(
            string name,
            VehicleSimulation sim,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr,
            out VehicleDamageVisualController damageVisuals,
            out List<Mesh> createdMeshes)
        {
            createdMeshes = new List<Mesh>(4);
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = DefaultLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            // Dark-steel armored bank/convoy truck with gold security stripe
            CreateSubdividedVisualBox("ArmoredHull", chassisRoot, new Vector3(0f, 0.52f, -0.45f), new Vector3(2.14f, 1.52f, 4.30f), 4, 3, 8, _convoySteelMat, createdMeshes, out MeshFilter hullMf);
            CreateSubdividedVisualBox("ArmoredCab", chassisRoot, new Vector3(0f, 0.34f, 2.05f), new Vector3(2.04f, 1.12f, 1.35f), 4, 2, 4, _convoySteelMat, createdMeshes, out MeshFilter cabMf);
            CreateVisualBox("Windshield", chassisRoot, new Vector3(0f, 0.62f, 2.62f), new Vector3(1.78f, 0.42f, 0.28f), _cabinGlassMat);
            CreateVisualBox("GoldSideStripe", chassisRoot, new Vector3(0f, 0.42f, -0.10f), new Vector3(2.18f, 0.24f, 4.95f), _convoyGoldMat);
            CreateVisualBox("GoldRoofBeacon", chassisRoot, new Vector3(0f, 1.32f, 1.25f), new Vector3(0.95f, 0.12f, 0.45f), _convoyGoldMat);

            GameObject leftDoor = CreateVisualBox("CabDoorLeft", chassisRoot, new Vector3(-1.03f, 0.30f, 1.95f), new Vector3(0.06f, 0.88f, 1.05f), _convoySteelMat);
            GameObject rightDoor = CreateVisualBox("CabDoorRight", chassisRoot, new Vector3(1.03f, 0.30f, 1.95f), new Vector3(0.06f, 0.88f, 1.05f), _convoySteelMat);
            GameObject hoodPanel = CreateVisualBox("CabHood", chassisRoot, new Vector3(0f, 0.92f, 2.05f), new Vector3(1.78f, 0.08f, 1.05f), _convoyGoldMat);
            GameObject frontBumper = CreateVisualBox("HeavyRamBumper", chassisRoot, new Vector3(0f, -0.05f, 2.82f), new Vector3(2.16f, 0.38f, 0.24f), _bumperSteelMat);
            GameObject rearSpoiler = CreateVisualBox("RearRoofTrim", chassisRoot, new Vector3(0f, 1.30f, -2.52f), new Vector3(2.04f, 0.10f, 0.20f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.18f, -2.62f), new Vector3(1.86f, 0.14f, 0.06f), _tailLightMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);

            damageVisuals = AttachAndBindDamageVisuals(
                root,
                chassisRoot,
                sim,
                new[] { hullMf, cabMf },
                frontBumper,
                hoodPanel,
                rearSpoiler,
                leftDoor,
                rightDoor,
                wFl,
                wFr,
                wRl,
                wRr);

            return root;
        }

        private GameObject BuildEscortSuvVisual(
            string name,
            VehicleSimulation sim,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr,
            out VehicleDamageVisualController damageVisuals,
            out List<Mesh> createdMeshes)
        {
            createdMeshes = new List<Mesh>(4);
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = DefaultLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            CreateSubdividedVisualBox("SuvLowerBody", chassisRoot, new Vector3(0f, 0.14f, 0f), new Vector3(1.94f, 0.68f, 4.72f), 4, 2, 8, _escortCharcoalMat, createdMeshes, out MeshFilter bodyMf);
            CreateSubdividedVisualBox("SuvWagonRoof", chassisRoot, new Vector3(0f, 0.72f, -0.42f), new Vector3(1.66f, 0.56f, 2.65f), 3, 2, 5, _cabinGlassMat, createdMeshes, out MeshFilter cabinMf);
            CreateVisualBox("SuvRoofTrim", chassisRoot, new Vector3(0f, 1.02f, -0.42f), new Vector3(1.68f, 0.08f, 2.58f), _escortAccentMat);

            GameObject leftDoor = CreateVisualBox("SuvDoorLeft", chassisRoot, new Vector3(-0.98f, 0.16f, -0.10f), new Vector3(0.06f, 0.54f, 1.95f), _escortCharcoalMat);
            GameObject rightDoor = CreateVisualBox("SuvDoorRight", chassisRoot, new Vector3(0.98f, 0.16f, -0.10f), new Vector3(0.06f, 0.54f, 1.95f), _escortCharcoalMat);
            GameObject hoodPanel = CreateVisualBox("SuvHoodPanel", chassisRoot, new Vector3(0f, 0.50f, 1.48f), new Vector3(1.62f, 0.06f, 1.38f), _escortAccentMat);
            GameObject frontBumper = CreateVisualBox("SuvBullbar", chassisRoot, new Vector3(0f, 0.02f, 2.42f), new Vector3(1.64f, 0.34f, 0.20f), _bumperSteelMat);
            GameObject rearSpoiler = CreateVisualBox("SuvRearWing", chassisRoot, new Vector3(0f, 1.04f, -1.86f), new Vector3(1.62f, 0.08f, 0.24f), _escortAccentMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.24f, -2.37f), new Vector3(1.64f, 0.12f, 0.05f), _tailLightMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);

            damageVisuals = AttachAndBindDamageVisuals(
                root,
                chassisRoot,
                sim,
                new[] { bodyMf, cabinMf },
                frontBumper,
                hoodPanel,
                rearSpoiler,
                leftDoor,
                rightDoor,
                wFl,
                wFr,
                wRl,
                wRr);

            return root;
        }

        private GameObject BuildRaceRivalVisual(
            string name,
            VehicleSimulation sim,
            Material bodyMat,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr,
            out VehicleDamageVisualController damageVisuals,
            out List<Mesh> createdMeshes)
        {
            createdMeshes = new List<Mesh>(4);
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = DefaultLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            CreateSubdividedVisualBox("RivalLowerBody", chassisRoot, new Vector3(0f, 0.08f, 0f), new Vector3(1.82f, 0.54f, 4.44f), 4, 2, 8, bodyMat, createdMeshes, out MeshFilter bodyMf);
            CreateSubdividedVisualBox("RivalCabinGlass", chassisRoot, new Vector3(0f, 0.54f, -0.18f), new Vector3(1.48f, 0.44f, 2.04f), 3, 2, 4, _cabinGlassMat, createdMeshes, out MeshFilter cabinMf);

            GameObject leftDoor = CreateVisualBox("RivalDoorLeft", chassisRoot, new Vector3(-0.92f, 0.10f, -0.04f), new Vector3(0.06f, 0.42f, 1.78f), bodyMat);
            GameObject rightDoor = CreateVisualBox("RivalDoorRight", chassisRoot, new Vector3(0.92f, 0.10f, -0.04f), new Vector3(0.06f, 0.42f, 1.78f), bodyMat);
            GameObject hoodPanel = CreateVisualBox("RivalHoodPanel", chassisRoot, new Vector3(0f, 0.36f, 1.28f), new Vector3(1.48f, 0.05f, 1.32f), bodyMat);
            GameObject frontBumper = CreateVisualBox("RivalFrontSplitter", chassisRoot, new Vector3(0f, -0.15f, 2.18f), new Vector3(1.84f, 0.10f, 0.26f), _bumperSteelMat);
            GameObject rearSpoiler = CreateVisualBox("RivalRearSpoiler", chassisRoot, new Vector3(0f, 0.54f, -2.06f), new Vector3(1.68f, 0.07f, 0.30f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.22f, -2.23f), new Vector3(1.56f, 0.10f, 0.05f), _tailLightMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);

            damageVisuals = AttachAndBindDamageVisuals(
                root,
                chassisRoot,
                sim,
                new[] { bodyMf, cabinMf },
                frontBumper,
                hoodPanel,
                rearSpoiler,
                leftDoor,
                rightDoor,
                wFl,
                wFr,
                wRl,
                wRr);

            return root;
        }

        private static VehicleDamageVisualController AttachAndBindDamageVisuals(
            GameObject root,
            Transform chassisRoot,
            VehicleSimulation sim,
            MeshFilter[] deformableMeshes,
            GameObject frontBumper,
            GameObject hoodPanel,
            GameObject rearSpoiler,
            GameObject leftDoor,
            GameObject rightDoor,
            Transform wFl,
            Transform wFr,
            Transform wRl,
            Transform wRr)
        {
            VehicleDamageVisualController dmgCtrl = root.AddComponent<VehicleDamageVisualController>();
            VehicleSimulation capturedSim = sim;
            dmgCtrl.Bind(
                () => capturedSim,
                chassisRoot,
                deformableMeshes,
                frontBumper,
                hoodPanel,
                rearSpoiler,
                leftDoor,
                rightDoor,
                wFl,
                wFr,
                wRl,
                wRr);
            return dmgCtrl;
        }

        private static GameObject CreateSubdividedVisualBox(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 size,
            int segX,
            int segY,
            int segZ,
            Material mat,
            List<Mesh> createdMeshes,
            out MeshFilter meshFilter)
        {
            GameObject box = new GameObject(name);
            box.layer = IgnoreRaycastLayer;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPos;
            box.transform.localRotation = Quaternion.identity;
            box.transform.localScale = Vector3.one;

            Mesh mesh = VehicleDamageVisualController.CreateSubdividedBoxMesh(size, segX, segY, segZ);
            if (createdMeshes != null && mesh != null)
                createdMeshes.Add(mesh);

            meshFilter = box.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = mesh;
            MeshRenderer mr = box.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            return box;
        }

        private Transform BuildWheelVisual(string name, Transform parent, float tireDiam, float tireWidth)
        {
            GameObject wheelRoot = new GameObject(name);
            wheelRoot.layer = IgnoreRaycastLayer;
            wheelRoot.transform.SetParent(parent, false);

            GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = "TireCylinder";
            cylinder.layer = IgnoreRaycastLayer;
            Destroy(cylinder.GetComponent<Collider>());
            cylinder.transform.SetParent(wheelRoot.transform, false);
            cylinder.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            cylinder.transform.localScale = new Vector3(tireDiam, tireWidth, tireDiam);
            cylinder.GetComponent<Renderer>().sharedMaterial = _tireMat;

            CreateVisualBox("RimSpokeIndicator", wheelRoot.transform, Vector3.zero, new Vector3(tireWidth * 2.15f, tireDiam * 0.68f, 0.08f), _rimMat);
            return wheelRoot.transform;
        }

        private static GameObject CreateVisualBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.layer = IgnoreRaycastLayer;
            Collider col = box.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPos;
            box.transform.localRotation = Quaternion.identity;
            box.transform.localScale = scale;
            box.GetComponent<Renderer>().sharedMaterial = mat;
            return box;
        }

        private static Material CreateLitMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            return new Material(shader) { name = name, color = color };
        }

        private static Material CreateUnlitMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                shader = Shader.Find("Standard");
            return new Material(shader) { name = name, color = color };
        }

        private static float ComputeClockwiseAngleDeg(float x, float z)
        {
            if (x * x + z * z < 1f)
                return 0f;
            float deg = Mathf.Atan2(z, -x) * Mathf.Rad2Deg;
            if (deg < 0f)
                deg += 360f;
            return deg;
        }

        private static float AvoidJumpRampAngle(float thetaDeg)
        {
            float wrapped = Mathf.Repeat(thetaDeg, 360f);
            float diff = Mathf.DeltaAngle(wrapped, PrototypeTrackBootstrap.JumpRampAngleDeg);
            if (Mathf.Abs(diff) < 5.5f)
                wrapped = Mathf.Repeat(wrapped + (diff >= 0f ? 6f : -6f), 360f);
            return wrapped;
        }

        private static Vector3 ComputeRingPosition(float thetaDeg, float radiusMeters, float y)
        {
            float rad = thetaDeg * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Cos(rad) * radiusMeters, y, Mathf.Sin(rad) * radiusMeters);
        }

        private static VehicleSpec CreatePoliceCruiserSpec() =>
            new VehicleSpec(
                vehicleId: "ai_police_interceptor",
                displayName: "Blacktop Police Interceptor",
                baseMassKg: 1620.0,
                chassisHalfExtents: new Vec3(0.95, 0.58, 2.32),
                localCenterOfMassOffset: new Vec3(0.0, -0.08, 0.04),
                principalInertiaKgM2: new Vec3(2680.0, 2560.0, 690.0),
                wheelbaseMeters: 2.74,
                frontTrackWidthMeters: 1.58,
                rearTrackWidthMeters: 1.60,
                wheelMountHeightLocalY: -0.10,
                wheelRadiusMeters: 0.335,
                wheelRotationalInertiaKgM2: 1.40,
                maxSteerAngleDegrees: 36.0,
                frontalAreaTimesCd: 0.70,
                frontDownforceAreaTimesCl: 0.32,
                rearDownforceAreaTimesCl: 0.44,
                idleRpm: 900.0,
                redlineRpm: 7400.0,
                engineInertiaKgM2: 0.25,
                engineFrictionTorqueNmPerKRpm: 11.5,
                torqueCurveRpmPoints: new[] { 900.0, 2000.0, 3200.0, 4600.0, 5800.0, 6800.0, 7400.0, 7800.0 },
                torqueCurveNmValues: new[] { 255.0, 365.0, 495.0, 550.0, 535.0, 485.0, 415.0, 140.0 },
                nitrousBonusTorqueNm: 0.0,
                nitrousCapacitySeconds: 0.0,
                nitrousThermalPowerScale: 1.0,
                maxTotalBrakeTorqueNm: 7600.0,
                handbrakeRearTorqueNm: 3600.0,
                baseTireFrictionMu: 1.30,
                tireLoadSensitivity: 0.14,
                nominalCornerLoadNewton: 3970.0);

        private static VehicleSpec CreateArmoredConvoySpec() =>
            new VehicleSpec(
                vehicleId: "ai_heist_armored_van",
                displayName: "Syndicate Armored Convoy Van",
                baseMassKg: 3200.0,
                chassisHalfExtents: new Vec3(1.08, 0.88, 2.85),
                localCenterOfMassOffset: new Vec3(0.0, -0.10, 0.0),
                principalInertiaKgM2: new Vec3(5200.0, 5600.0, 1750.0),
                wheelbaseMeters: 3.35,
                frontTrackWidthMeters: 1.82,
                rearTrackWidthMeters: 1.82,
                wheelMountHeightLocalY: -0.16,
                wheelRadiusMeters: 0.38,
                wheelRotationalInertiaKgM2: 2.10,
                maxSteerAngleDegrees: 32.0,
                frontalAreaTimesCd: 1.25,
                frontDownforceAreaTimesCl: 0.15,
                rearDownforceAreaTimesCl: 0.20,
                idleRpm: 750.0,
                redlineRpm: 5600.0,
                engineInertiaKgM2: 0.42,
                engineFrictionTorqueNmPerKRpm: 16.0,
                torqueCurveRpmPoints: new[] { 750.0, 1400.0, 2200.0, 3200.0, 4200.0, 5000.0, 5600.0, 6000.0 },
                torqueCurveNmValues: new[] { 460.0, 740.0, 920.0, 890.0, 810.0, 690.0, 540.0, 180.0 },
                nitrousBonusTorqueNm: 0.0,
                nitrousCapacitySeconds: 0.0,
                nitrousThermalPowerScale: 1.0,
                maxTotalBrakeTorqueNm: 13500.0,
                handbrakeRearTorqueNm: 6200.0,
                baseTireFrictionMu: 1.20,
                tireLoadSensitivity: 0.12,
                nominalCornerLoadNewton: 7850.0);

        private static VehicleSpec CreateEscortSuvSpec() =>
            new VehicleSpec(
                vehicleId: "ai_heist_escort_suv",
                displayName: "Convoy Escort SUV",
                baseMassKg: 2100.0,
                chassisHalfExtents: new Vec3(0.98, 0.68, 2.38),
                localCenterOfMassOffset: new Vec3(0.0, -0.09, 0.02),
                principalInertiaKgM2: new Vec3(3450.0, 3300.0, 980.0),
                wheelbaseMeters: 2.85,
                frontTrackWidthMeters: 1.66,
                rearTrackWidthMeters: 1.66,
                wheelMountHeightLocalY: -0.13,
                wheelRadiusMeters: 0.36,
                wheelRotationalInertiaKgM2: 1.65,
                maxSteerAngleDegrees: 35.0,
                frontalAreaTimesCd: 0.92,
                frontDownforceAreaTimesCl: 0.22,
                rearDownforceAreaTimesCl: 0.28,
                idleRpm: 850.0,
                redlineRpm: 6800.0,
                engineInertiaKgM2: 0.30,
                engineFrictionTorqueNmPerKRpm: 13.0,
                torqueCurveRpmPoints: new[] { 850.0, 1800.0, 2900.0, 4200.0, 5400.0, 6200.0, 6800.0, 7200.0 },
                torqueCurveNmValues: new[] { 340.0, 490.0, 630.0, 660.0, 620.0, 540.0, 440.0, 150.0 },
                nitrousBonusTorqueNm: 0.0,
                nitrousCapacitySeconds: 0.0,
                nitrousThermalPowerScale: 1.0,
                maxTotalBrakeTorqueNm: 9600.0,
                handbrakeRearTorqueNm: 4500.0,
                baseTireFrictionMu: 1.24,
                tireLoadSensitivity: 0.13,
                nominalCornerLoadNewton: 5150.0);

        private static VehicleSpec CreateRaceRivalSpec() =>
            PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();

        private static VehicleSetup CreateScaledSetup(double massRatio, double finalDrive = 3.69) =>
            new VehicleSetup(
                frontSpringRateNPerM: 36000.0 * massRatio,
                rearSpringRateNPerM: 34000.0 * massRatio,
                frontDamperNSecPerM: 4200.0 * massRatio,
                rearDamperNSecPerM: 4000.0 * massRatio,
                suspensionRestLengthMeters: 0.34,
                suspensionMaxTravelMeters: 0.20,
                frontAntiRollStiffnessNPerM: 14500.0 * massRatio,
                rearAntiRollStiffnessNPerM: 12500.0 * massRatio,
                frontCamberDegrees: -1.6,
                rearCamberDegrees: -1.1,
                brakeBiasFront: 0.62,
                finalDriveRatio: finalDrive,
                reverseGearRatio: -3.20,
                forwardGearRatios: new[] { 3.54, 2.19, 1.54, 1.19, 0.96, 0.79 },
                lsdLockingCoefficient: 0.45);
    }
}
