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
    /// - Steps AI VehicleSimulation instances at 1/120 s, resolves V2V collisions via VehicleSimulationWorld,
    ///   and publishes unidirectional VehicleCollisionFact payloads onto Phase2DomainSessionController.FactBus (ARCH-01).
    /// Zero colliders on AI visuals (IgnoreRaycastLayer = 2), zero ParticleSystem usage.
    /// </summary>
    public sealed class Phase2WorldEntitiesController : MonoBehaviour
    {
        private const int IgnoreRaycastLayer = 2;
        private const int MaxPoliceUnits = 6;
        private const double FixedStepSeconds = VehicleSimulation.DefaultFixedDeltaTime;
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
            public WorldVehicleEntry WorldEntry;
            public GameObject RootObject;
            public Transform ChassisRoot;
            public Transform WheelFL;
            public Transform WheelFR;
            public Transform WheelRL;
            public Transform WheelRR;
            public VehicleVisualSnapshot PrevSnapshot;
            public VehicleVisualSnapshot CurrSnapshot;
            public double EmpRemainingSeconds;
            public double LateralOffsetMeters;
            public double TargetSpeedKph;
        }

        private readonly PursuitEncounterRuntime _pursuitRuntime = new PursuitEncounterRuntime();
        private readonly HeistMissionRuntime _heistRuntime = new HeistMissionRuntime();
        private readonly VehicleSimulationWorld _simWorld = new VehicleSimulationWorld();

        private readonly List<AiEntity> _policeEntities = new List<AiEntity>(MaxPoliceUnits);
        private readonly List<VehicleSimulation> _policeSimulations = new List<VehicleSimulation>(MaxPoliceUnits);
        private readonly List<Material> _createdMaterials = new List<Material>();

        private readonly FactEventBus _fallbackFactBus = new FactEventBus();
        private readonly StreetNotorietyState _fallbackNotoriety = new StreetNotorietyState(Phase2DomainSessionController.PlayerDriverId);
        private readonly PlayerGarageState _fallbackGarage = new PlayerGarageState(Phase2DomainSessionController.PlayerDriverId, 5000);
        private static readonly IReadOnlyList<PursuitTargetSnapshot> EmptyRivals = Array.Empty<PursuitTargetSnapshot>();

        private AiEntity _convoyEntity;
        private AiEntity _escortEntity;

        private UnityWorldCollisionQueryAdapter _worldQuery;
        private VehicleGadgetController _gadgetController;
        private PhysicsProfile _aiStreetProfile;
        private VehicleSpec _policeSpec;
        private VehicleSetup _policeSetup;
        private VehicleSpec _convoySpec;
        private VehicleSetup _convoySetup;
        private VehicleSpec _escortSpec;
        private VehicleSetup _escortSetup;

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
        private Material _cabinGlassMat;
        private Material _bumperSteelMat;
        private Material _tailLightMat;
        private Material _tireMat;
        private Material _rimMat;

        private string _registeredPlayerWorldId;
        private bool _subscribed;
        private int _spawnSeq;

        public PursuitEncounterRuntime PursuitRuntime => _pursuitRuntime;
        public HeistMissionRuntime HeistRuntime => _heistRuntime;
        public int ActivePoliceCount => _policeEntities.Count;
        public bool HasActiveHeistConvoy => _convoyEntity != null && _heistRuntime.Status == HeistMissionStatus.InProgress;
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

            for (int i = 0; i < _createdMaterials.Count; i++)
            {
                if (_createdMaterials[i] != null)
                    Destroy(_createdMaterials[i]);
            }
            _createdMaterials.Clear();
        }

        private void Update()
        {
            if (!_subscribed)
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
        }

        private void LateUpdate()
        {
            ApplyAllEntityVisualPoses();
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

                GameObject root = BuildPoliceCruiserVisual(unitId, out Transform chassis, out Transform wFl, out Transform wFr, out Transform wRl, out Transform wRr);
                WorldVehicleEntry entry = _simWorld.AddVehicle(unitId, sim, actorCtx, frontalDamageAttenuation: 0.75);

                AiEntity entity = new AiEntity
                {
                    EntityId = unitId,
                    Label = label,
                    Role = ActorRole.PoliceUnit,
                    Simulation = sim,
                    WorldEntry = entry,
                    RootObject = root,
                    ChassisRoot = chassis,
                    WheelFL = wFl,
                    WheelFR = wFr,
                    WheelRL = wRl,
                    WheelRR = wRr,
                    PrevSnapshot = sim.CurrentVisualSnapshot,
                    CurrSnapshot = sim.CurrentVisualSnapshot,
                    EmpRemainingSeconds = 0.0,
                    LateralOffsetMeters = lateralOffsets[i],
                    TargetSpeedKph = 192.0
                };

                ApplyEntityVisualPose(entity);
                _policeEntities.Add(entity);
                _policeSimulations.Add(sim);
            }

            _pursuitRuntime.StartEncounter("enc_live_01");
        }

        public void StopLivePursuit()
        {
            _pursuitRuntime.StopEncounter();
            ClearPoliceEntities();
        }

        public void StartHeistMission(bool withPoliceEscort = true)
        {
            EnsureInitialized();
            if (bridge == null || bridge.Simulation == null || _worldQuery == null)
                return;

            ClearHeistEntities();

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

            GameObject convoyRoot = BuildConvoyVanVisual(convoyId, out Transform cChassis, out Transform cFl, out Transform cFr, out Transform cRl, out Transform cRr);
            WorldVehicleEntry convoyEntry = _simWorld.AddVehicle(convoyId, convoySim, convoyCtx, frontalDamageAttenuation: 0.70);

            _convoyEntity = new AiEntity
            {
                EntityId = convoyId,
                Label = "Armored Convoy",
                Role = ActorRole.HeistTargetNpc,
                Simulation = convoySim,
                WorldEntry = convoyEntry,
                RootObject = convoyRoot,
                ChassisRoot = cChassis,
                WheelFL = cFl,
                WheelFR = cFr,
                WheelRL = cRl,
                WheelRR = cRr,
                PrevSnapshot = convoySim.CurrentVisualSnapshot,
                CurrSnapshot = convoySim.CurrentVisualSnapshot,
                EmpRemainingSeconds = 0.0,
                LateralOffsetMeters = 0.0,
                TargetSpeedKph = 86.0
            };
            ApplyEntityVisualPose(_convoyEntity);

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

            GameObject escortRoot = BuildEscortSuvVisual(escortId, out Transform eChassis, out Transform eFl, out Transform eFr, out Transform eRl, out Transform eRr);
            WorldVehicleEntry escortEntry = _simWorld.AddVehicle(escortId, escortSim, escortCtx, frontalDamageAttenuation: 0.80);

            _escortEntity = new AiEntity
            {
                EntityId = escortId,
                Label = "Convoy Escort",
                Role = ActorRole.HeistEscortNpc,
                Simulation = escortSim,
                WorldEntry = escortEntry,
                RootObject = escortRoot,
                ChassisRoot = eChassis,
                WheelFL = eFl,
                WheelFR = eFr,
                WheelRL = eRl,
                WheelRR = eRr,
                PrevSnapshot = escortSim.CurrentVisualSnapshot,
                CurrSnapshot = escortSim.CurrentVisualSnapshot,
                EmpRemainingSeconds = 0.0,
                LateralOffsetMeters = 0.0,
                TargetSpeedKph = 88.0
            };
            ApplyEntityVisualPose(_escortEntity);

            _heistRuntime.StartMission();

            if (withPoliceEscort && !_pursuitRuntime.IsActive)
                StartLivePursuit(2);
        }

        public void AbortHeistMission()
        {
            _heistRuntime.AbortMission();
            ClearHeistEntities();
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

            EvaluateCandidate(_convoyEntity, fromWorldPos, flatForward, maxRangeMeters, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);
            EvaluateCandidate(_escortEntity, fromWorldPos, flatForward, maxRangeMeters, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);

            for (int i = 0; i < _policeEntities.Count; i++)
            {
                EvaluateCandidate(_policeEntities[i], fromWorldPos, flatForward, maxRangeMeters, ref bestForward, ref bestForwardDist, ref bestAny, ref bestAnyDist);
            }

            AiEntity chosen = bestForward ?? bestAny;
            if (chosen == null || chosen.Simulation == null || chosen.ChassisRoot == null)
                return false;

            targetSim = chosen.Simulation;
            targetTransform = chosen.ChassisRoot;
            targetLabel = chosen.Label;
            return true;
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

            return hitCount;
        }

        private static bool TryApplyEmpToEntity(AiEntity entity, Vector3 originWorld, float radiusSq, double durationSeconds)
        {
            if (entity == null || entity.Simulation == null)
                return false;

            Vector3 pos = entity.Simulation.CurrentState.Position.ToUnity();
            if ((pos - originWorld).sqrMagnitude > radiusSq)
                return false;

            entity.EmpRemainingSeconds = System.Math.Max(entity.EmpRemainingSeconds, durationSeconds);
            return true;
        }

        private static void EvaluateCandidate(
            AiEntity candidate,
            Vector3 fromWorldPos,
            Vector3 flatForward,
            float maxRangeMeters,
            ref AiEntity bestForward,
            ref float bestForwardDist,
            ref AiEntity bestAny,
            ref float bestAnyDist)
        {
            if (candidate == null || candidate.Simulation == null || candidate.ChassisRoot == null)
                return;

            Vector3 pos = candidate.Simulation.CurrentState.Position.ToUnity();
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

        private void HandleSimulationStepped(VehicleSimulation playerSim, VehicleInputFrame playerInput)
        {
            if (playerSim == null)
                return;

            SyncPlayerEntry(playerSim, in playerInput);

            if (_policeEntities.Count == 0 && _convoyEntity == null && _escortEntity == null)
                return;

            VehiclePhysicalState playerState = playerSim.CurrentState;

            for (int i = 0; i < _policeEntities.Count; i++)
            {
                AiEntity unit = _policeEntities[i];
                if (unit.EmpRemainingSeconds > 0.0)
                    unit.EmpRemainingSeconds = System.Math.Max(0.0, unit.EmpRemainingSeconds - FixedStepSeconds);

                VehiclePhysicalState aiState = unit.Simulation.CurrentState;
                VehicleInputFrame rawInput = AiVehicleDriverController.ComputePursuitInput(
                    in aiState,
                    in playerState,
                    maxSpeedKph: unit.TargetSpeedKph,
                    maxThrottleScale: 1.0,
                    lateralOffsetMeters: unit.LateralOffsetMeters);

                VehicleInputFrame effectiveInput = EmpEmitterController.ApplyDisruptionToInput(in rawInput, unit.EmpRemainingSeconds);
                unit.PrevSnapshot = unit.CurrSnapshot;
                VehiclePhysicalState stepped = unit.Simulation.Step(in effectiveInput, FixedStepSeconds);
                unit.CurrSnapshot = unit.Simulation.CurrentVisualSnapshot;
                unit.WorldEntry.PreImpactRecorder.Record(in stepped, in effectiveInput);
            }

            if (_convoyEntity != null)
            {
                StepConvoyEntity(_convoyEntity);
            }

            if (_escortEntity != null)
            {
                StepEscortEntity(_escortEntity);
            }

            _simWorld.ResolveAllVehicleCollisions();

            if (_pursuitRuntime.IsActive && _policeSimulations.Count > 0)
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
                    fixedDt: FixedStepSeconds,
                    legalFineCredits: Phase2DomainSessionController.DefaultLegalFineCredits,
                    impoundReleaseFeeCredits: Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits);

                if (outcome == PursuitRuntimeOutcome.Escaped || outcome == PursuitRuntimeOutcome.Arrested)
                {
                    ClearPoliceEntities();
                }
            }

            if (_convoyEntity != null && _heistRuntime.Status == HeistMissionStatus.InProgress)
            {
                PlayerGarageState garage = domainController != null ? domainController.PlayerGarage : _fallbackGarage;
                _heistRuntime.StepMission(_convoyEntity.Simulation, garage, FixedStepSeconds);
            }
        }

        private void StepConvoyEntity(AiEntity convoy)
        {
            if (convoy.EmpRemainingSeconds > 0.0)
                convoy.EmpRemainingSeconds = System.Math.Max(0.0, convoy.EmpRemainingSeconds - FixedStepSeconds);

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
            convoy.PrevSnapshot = convoy.CurrSnapshot;
            VehiclePhysicalState stepped = convoy.Simulation.Step(in effectiveInput, FixedStepSeconds);
            convoy.CurrSnapshot = convoy.Simulation.CurrentVisualSnapshot;
            convoy.WorldEntry.PreImpactRecorder.Record(in stepped, in effectiveInput);
        }

        private void StepEscortEntity(AiEntity escort)
        {
            if (escort.EmpRemainingSeconds > 0.0)
                escort.EmpRemainingSeconds = System.Math.Max(0.0, escort.EmpRemainingSeconds - FixedStepSeconds);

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
            escort.PrevSnapshot = escort.CurrSnapshot;
            VehiclePhysicalState stepped = escort.Simulation.Step(in effectiveInput, FixedStepSeconds);
            escort.CurrSnapshot = escort.Simulation.CurrentVisualSnapshot;
            escort.WorldEntry.PreImpactRecorder.Record(in stepped, in effectiveInput);
        }

        private void HandleVehicleReset()
        {
            StopLivePursuit();
            ClearHeistEntities();
            _heistRuntime.ResetToInactive();
            if (!string.IsNullOrEmpty(_registeredPlayerWorldId))
            {
                _simWorld.RemoveVehicle(_registeredPlayerWorldId);
                _registeredPlayerWorldId = null;
            }
        }

        private void SyncPlayerEntry(VehicleSimulation playerSim, in VehicleInputFrame playerInput)
        {
            _simWorld.FactBus = domainController != null ? domainController.FactBus : _fallbackFactBus;

            string desiredVehicleId = domainController != null && !string.IsNullOrEmpty(domainController.ActiveVehicleId)
                ? domainController.ActiveVehicleId
                : FallbackPlayerVehicleId;

            bool heistActive = HasActiveHeistConvoy;
            ActorContext desiredCtx = new ActorContext(
                actorId: Phase2DomainSessionController.PlayerDriverId,
                sessionId: heistActive ? "unity_heist" : "unity_track",
                sessionType: heistActive
                    ? SessionType.VehicleActionHeist
                    : (bridge != null && bridge.IsStreetActionActive ? SessionType.OpenWorld : SessionType.OfficialRace),
                role: heistActive ? ActorRole.HeistCrew : ActorRole.UninvolvedPlayer);

            double frontalAttenuation = 1.0;
            if (_gadgetController != null)
            {
                frontalAttenuation = RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                    _gadgetController.GetActiveMountedSpecsSnapshot(),
                    playerSim.SessionCapabilities);
            }

            WorldVehicleEntry entry = null;
            if (!string.IsNullOrEmpty(_registeredPlayerWorldId))
            {
                entry = _simWorld.FindVehicle(_registeredPlayerWorldId);
                if (entry == null || entry.Simulation != playerSim || !string.Equals(_registeredPlayerWorldId, desiredVehicleId, StringComparison.Ordinal))
                {
                    _simWorld.RemoveVehicle(_registeredPlayerWorldId);
                    entry = null;
                }
            }

            if (entry == null)
            {
                entry = _simWorld.AddVehicle(desiredVehicleId, playerSim, desiredCtx, frontalAttenuation);
                _registeredPlayerWorldId = desiredVehicleId;
            }
            else
            {
                entry.ActorContext = desiredCtx;
                entry.FrontalDamageAttenuation = frontalAttenuation;
            }

            VehiclePhysicalState s = playerSim.CurrentState;
            entry.PreImpactRecorder.Record(in s, in playerInput);
        }

        private void EnsureInitialized()
        {
            ResolveReferences();
            EnsureSpecsAndMaterials();
            SubscribeBridge();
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

        private void SubscribeBridge()
        {
            if (_subscribed || bridge == null)
                return;

            bridge.OnSimulationStepped += HandleSimulationStepped;
            bridge.OnVehicleReset += HandleVehicleReset;
            _subscribed = true;
        }

        private void UnsubscribeBridge()
        {
            if (!_subscribed || bridge == null)
                return;

            bridge.OnSimulationStepped -= HandleSimulationStepped;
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

            _simWorld.RemoveVehicle(entity.EntityId);
            if (entity.RootObject != null)
                Destroy(entity.RootObject);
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

        private void ApplyAllEntityVisualPoses()
        {
            for (int i = 0; i < _policeEntities.Count; i++)
                ApplyEntityVisualPose(_policeEntities[i]);

            if (_convoyEntity != null)
                ApplyEntityVisualPose(_convoyEntity);
            if (_escortEntity != null)
                ApplyEntityVisualPose(_escortEntity);
        }

        private static void ApplyEntityVisualPose(AiEntity entity)
        {
            if (entity == null)
                return;

            VehicleVisualSnapshot pose = entity.CurrSnapshot;
            if (entity.ChassisRoot != null)
                entity.ChassisRoot.SetPositionAndRotation(pose.ChassisPosition.ToUnity(), pose.ChassisOrientation.ToUnity());
            if (entity.WheelFL != null)
                entity.WheelFL.SetPositionAndRotation(pose.FrontLeftWheel.CenterWorld.ToUnity(), pose.FrontLeftWheel.OrientationWorld.ToUnity());
            if (entity.WheelFR != null)
                entity.WheelFR.SetPositionAndRotation(pose.FrontRightWheel.CenterWorld.ToUnity(), pose.FrontRightWheel.OrientationWorld.ToUnity());
            if (entity.WheelRL != null)
                entity.WheelRL.SetPositionAndRotation(pose.RearLeftWheel.CenterWorld.ToUnity(), pose.RearLeftWheel.OrientationWorld.ToUnity());
            if (entity.WheelRR != null)
                entity.WheelRR.SetPositionAndRotation(pose.RearRightWheel.CenterWorld.ToUnity(), pose.RearRightWheel.OrientationWorld.ToUnity());
        }

        private void EnsureSpecsAndMaterials()
        {
            if (_aiStreetProfile == null)
                _aiStreetProfile = PhysicsProfilePresets.CreatePrototypeStreetAction();

            if (_policeSpec == null)
            {
                _policeSpec = CreatePoliceCruiserSpec();
                _policeSetup = CreateScaledSetup(massRatio: 1620.0 / 1420.0);
                _convoySpec = CreateArmoredConvoySpec();
                _convoySetup = CreateScaledSetup(massRatio: 3200.0 / 1420.0, finalDrive: 3.90);
                _escortSpec = CreateEscortSuvSpec();
                _escortSetup = CreateScaledSetup(massRatio: 2100.0 / 1420.0);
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
            _cabinGlassMat = TrackMaterial(CreateLitMaterial("AiCabinGlassMat", new Color(0.06f, 0.08f, 0.10f)));
            _bumperSteelMat = TrackMaterial(CreateLitMaterial("AiBumperSteelMat", new Color(0.24f, 0.26f, 0.29f)));
            _tailLightMat = TrackMaterial(CreateUnlitMaterial("AiTailLightMat", new Color(0.85f, 0.12f, 0.10f)));
            _tireMat = TrackMaterial(CreateLitMaterial("AiTireMat", new Color(0.11f, 0.11f, 0.12f)));
            _rimMat = TrackMaterial(CreateLitMaterial("AiRimMat", new Color(0.78f, 0.80f, 0.84f)));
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
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr)
        {
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = IgnoreRaycastLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            // Classic black-and-white interceptor cruiser
            CreateVisualBox("LowerBodyBlack", chassisRoot, new Vector3(0f, 0.08f, 0f), new Vector3(1.86f, 0.56f, 4.54f), _policeBlackMat);
            CreateVisualBox("DoorsWhite", chassisRoot, new Vector3(0f, 0.12f, -0.05f), new Vector3(1.89f, 0.44f, 1.95f), _policeWhiteMat);
            CreateVisualBox("RoofWhite", chassisRoot, new Vector3(0f, 0.78f, -0.20f), new Vector3(1.44f, 0.08f, 1.85f), _policeWhiteMat);
            CreateVisualBox("CabinGlass", chassisRoot, new Vector3(0f, 0.54f, -0.18f), new Vector3(1.46f, 0.42f, 2.02f), _cabinGlassMat);
            CreateVisualBox("Pushbar", chassisRoot, new Vector3(0f, -0.04f, 2.34f), new Vector3(1.42f, 0.34f, 0.18f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.20f, -2.28f), new Vector3(1.56f, 0.11f, 0.05f), _tailLightMat);

            // Roof lightbar (flashing red/blue)
            CreateVisualBox("LightbarMount", chassisRoot, new Vector3(0f, 0.85f, -0.10f), new Vector3(1.18f, 0.08f, 0.28f), _bumperSteelMat);
            CreateVisualBox("LightbarRedL", chassisRoot, new Vector3(-0.34f, 0.90f, -0.10f), new Vector3(0.46f, 0.11f, 0.24f), _policeLightRedMat);
            CreateVisualBox("LightbarBlueR", chassisRoot, new Vector3(0.34f, 0.90f, -0.10f), new Vector3(0.46f, 0.11f, 0.24f), _policeLightBlueMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.67f, tireWidth: 0.13f);
            return root;
        }

        private GameObject BuildConvoyVanVisual(
            string name,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr)
        {
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = IgnoreRaycastLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            // Dark-steel armored bank/convoy truck with gold security stripe
            CreateVisualBox("ArmoredHull", chassisRoot, new Vector3(0f, 0.52f, -0.45f), new Vector3(2.14f, 1.52f, 4.30f), _convoySteelMat);
            CreateVisualBox("ArmoredCab", chassisRoot, new Vector3(0f, 0.34f, 2.05f), new Vector3(2.04f, 1.12f, 1.35f), _convoySteelMat);
            CreateVisualBox("Windshield", chassisRoot, new Vector3(0f, 0.62f, 2.62f), new Vector3(1.78f, 0.42f, 0.28f), _cabinGlassMat);
            CreateVisualBox("GoldSideStripe", chassisRoot, new Vector3(0f, 0.42f, -0.10f), new Vector3(2.18f, 0.24f, 4.95f), _convoyGoldMat);
            CreateVisualBox("GoldRoofBeacon", chassisRoot, new Vector3(0f, 1.32f, 1.25f), new Vector3(0.95f, 0.12f, 0.45f), _convoyGoldMat);
            CreateVisualBox("HeavyRamBumper", chassisRoot, new Vector3(0f, -0.05f, 2.82f), new Vector3(2.16f, 0.38f, 0.24f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.18f, -2.62f), new Vector3(1.86f, 0.14f, 0.06f), _tailLightMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.76f, tireWidth: 0.16f);
            return root;
        }

        private GameObject BuildEscortSuvVisual(
            string name,
            out Transform chassisRoot,
            out Transform wFl,
            out Transform wFr,
            out Transform wRl,
            out Transform wRr)
        {
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(transform, false);

            GameObject chassis = new GameObject("ChassisVisual");
            chassis.layer = IgnoreRaycastLayer;
            chassis.transform.SetParent(root.transform, false);
            chassisRoot = chassis.transform;

            CreateVisualBox("SuvLowerBody", chassisRoot, new Vector3(0f, 0.14f, 0f), new Vector3(1.94f, 0.68f, 4.72f), _escortCharcoalMat);
            CreateVisualBox("SuvWagonRoof", chassisRoot, new Vector3(0f, 0.72f, -0.42f), new Vector3(1.66f, 0.56f, 2.65f), _cabinGlassMat);
            CreateVisualBox("SuvRoofTrim", chassisRoot, new Vector3(0f, 1.02f, -0.42f), new Vector3(1.68f, 0.08f, 2.58f), _escortAccentMat);
            CreateVisualBox("SuvBullbar", chassisRoot, new Vector3(0f, 0.02f, 2.42f), new Vector3(1.64f, 0.34f, 0.20f), _bumperSteelMat);
            CreateVisualBox("TailLights", chassisRoot, new Vector3(0f, 0.24f, -2.37f), new Vector3(1.64f, 0.12f, 0.05f), _tailLightMat);

            wFl = BuildWheelVisual("Wheel_FL", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wFr = BuildWheelVisual("Wheel_FR", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wRl = BuildWheelVisual("Wheel_RL", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            wRr = BuildWheelVisual("Wheel_RR", root.transform, tireDiam: 0.72f, tireWidth: 0.15f);
            return root;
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
