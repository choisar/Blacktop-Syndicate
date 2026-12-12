using System;
using System.Collections.Generic;
using System.Globalization;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    public enum CollisionScenarioKind
    {
        DeliberatePvpHarm,
        AggravatedIllegalRaceDisruption,
        HeistNpcAction,
        CivilianNpcTraffic
    }

    /// <summary>
    /// Live Unity session host for Phase 2 unidirectional Fact Events (ARCH-01),
    /// PreImpactKinematicsRecorder, Police pursuit allocation (POLICE-01/02),
    /// Insurance risk &amp; neglect claims (INS-01/02), and Garage recovery / ReliefGrant (VEHICLE-01).
    /// </summary>
    public sealed class Phase2DomainSessionController : MonoBehaviour
    {
        public const string PlayerDriverId = "driver_player";
        public const string PlayerAccountId = "acct_player";
        public const string PrimaryVehicleId = "veh_rs30t_01";
        public const double PrimaryVehicleBaseValueCredits = 25000.0;
        public const int DefaultLegalFineCredits = 600;
        public const int DefaultImpoundReleaseFeeCredits = 400;

        private const int MaxEventFeedEntries = 24;
        private const double WallCollisionFactThresholdNewtonSec = 1200.0;
        private const double WallCollisionFactCooldownSeconds = 0.60;
        private const double OverheatWarningThresholdCelsius = 108.0;

        public VehicleSimulationBridge bridge;

        private readonly FactEventBus _factBus = new FactEventBus();
        private readonly PreImpactKinematicsRecorder _preImpactRecorder = new PreImpactKinematicsRecorder();
        private readonly PursuitEncounterService _pursuitService = new PursuitEncounterService();
        private readonly InsuranceDomainService _insuranceService = new InsuranceDomainService();
        private readonly PrototypeCollisionIntentEvaluator _intentEvaluator = new PrototypeCollisionIntentEvaluator();
        private readonly GarageRecoveryAndReliefService _garageService = new GarageRecoveryAndReliefService();

        private readonly StreetNotorietyState _playerNotoriety = new StreetNotorietyState(PlayerDriverId);
        private readonly InsuranceRiskState _accountRisk = new InsuranceRiskState(PlayerAccountId);
        private readonly PlayerGarageState _playerGarage;

        private readonly List<PursuitTargetSnapshot> _rivalSnapshots = new List<PursuitTargetSnapshot>
        {
            new PursuitTargetSnapshot("rival_kuro", 40.0),
            new PursuitTargetSnapshot("rival_vera", 10.0)
        };

        private readonly List<MechanicalWarningRecord> _activeWarnings = new List<MechanicalWarningRecord>();
        private readonly List<MechanicalFailureFact> _failureFacts = new List<MechanicalFailureFact>();
        private readonly List<string> _eventFeed = new List<string>(MaxEventFeedEntries);

        private IReadOnlyDictionary<string, int> _lastPoliceAllocation;
        private CoverageClaimResult _lastClaimResult;

        private bool _initialized;
        private bool _subscribedToBridge;
        private bool _pursuitActive;
        private int _selectedTotalPoliceUnits = 6;
        private int _nextEventSeq;
        private int _reliefGrantCounter;
        private double _lastObservedDistanceMeters;
        private double _lastWallCollisionFactTime = -10.0;
        private bool _inDriveOverheatWarningIssued;

        public Phase2DomainSessionController()
        {
            _playerGarage = new PlayerGarageState(
                driverId: PlayerDriverId,
                initialCredits: 5000,
                initialVehicles: new[]
                {
                    new OwnedVehicleRecord(
                        vehicleId: PrimaryVehicleId,
                        vehicleSpecId: "proto_rs30t_coupe",
                        status: VehicleOperabilityStatus.Operable,
                        isReliefGrant: false,
                        resaleValueCredits: 18000,
                        scrapValueCredits: 6000,
                        repairCostCredits: 1200,
                        installedParts: new[]
                        {
                            new InstalledPartRecord("stock_2jz_i6", "Stock Twin-Turbo I6", PartOwnershipOrigin.Stock, 900),
                            new InstalledPartRecord("part_turbo_kit", "Twin-Scroll Turbo Kit", PartOwnershipOrigin.PlayerAftermarket, 1400)
                        })
                });
        }

        public FactEventBus FactBus => _factBus;
        public PreImpactKinematicsRecorder PreImpactRecorder => _preImpactRecorder;
        public StreetNotorietyState PlayerNotoriety => _playerNotoriety;
        public InsuranceRiskState AccountRisk => _accountRisk;
        public PlayerGarageState PlayerGarage => _playerGarage;
        public IReadOnlyList<PursuitTargetSnapshot> RivalSnapshots => _rivalSnapshots;
        public IReadOnlyList<MechanicalWarningRecord> ActiveWarnings => _activeWarnings;
        public IReadOnlyList<MechanicalFailureFact> FailureFacts => _failureFacts;
        public IReadOnlyList<string> EventFeed => _eventFeed;
        public IReadOnlyDictionary<string, int> LastPoliceAllocation => _lastPoliceAllocation;
        public CoverageClaimResult LastClaimResult => _lastClaimResult;

        public bool PursuitActive => _pursuitActive;
        public int SelectedTotalPoliceUnits
        {
            get => _selectedTotalPoliceUnits;
            set
            {
                int clamped = Mathf.Clamp(value, 1, 12);
                if (clamped != _selectedTotalPoliceUnits)
                {
                    _selectedTotalPoliceUnits = clamped;
                    RefreshPoliceAllocation();
                }
            }
        }

        public string ActiveVehicleId => ResolveActiveVehicleId();

        public void Initialize()
        {
            if (_initialized)
                return;

            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();

            SubscribeFactBus();
            _garageService.Subscribe(_factBus, _playerGarage);
            RefreshPoliceAllocation();
            SubscribeBridge();
            _initialized = true;
        }

        private void Start()
        {
            Initialize();
        }

        private void OnDestroy()
        {
            UnsubscribeBridge();
        }

        public void RefreshPoliceAllocation()
        {
            List<PursuitTargetSnapshot> targets = new List<PursuitTargetSnapshot>(1 + _rivalSnapshots.Count)
            {
                _playerNotoriety.ToSnapshot()
            };
            targets.AddRange(_rivalSnapshots);
            _lastPoliceAllocation = _pursuitService.AllocatePoliceUnits(_selectedTotalPoliceUnits, targets);
        }

        public void TogglePursuitActive()
        {
            _pursuitActive = !_pursuitActive;
            RefreshPoliceAllocation();
            AppendFeed(_pursuitActive
                ? $"[PURSUIT] Active with {_selectedTotalPoliceUnits} units across 3 targets."
                : "[PURSUIT] Pursuit stood down.");
        }

        public void TriggerPursuitEscape()
        {
            double elapsed = GetCurrentElapsedSeconds();
            PursuitAbandonedFact fact = new PursuitAbandonedFact(
                eventId: NextEventId("esc"),
                elapsedSeconds: elapsed,
                encounterId: "enc_live_01",
                driverId: PlayerDriverId);

            _factBus.Publish(fact);
            _pursuitService.HandlePursuitAbandoned(fact, _playerNotoriety);
            _pursuitActive = false;
            RefreshPoliceAllocation();
        }

        public void TriggerVehicleWreck(bool withinPoliceCaptureRange)
        {
            long tick = GetCurrentTick();
            double elapsed = GetCurrentElapsedSeconds();
            string vehicleId = ActiveVehicleId;
            if (string.IsNullOrEmpty(vehicleId))
            {
                AppendFeed("[GARAGE] No operable vehicle available to wreck.");
                return;
            }

            ActorContext actorCtx = new ActorContext(
                actorId: PlayerDriverId,
                sessionId: "unity_session",
                sessionType: SessionType.OpenWorld,
                role: ActorRole.UninvolvedPlayer);

            VehicleDestroyedFact destroyedFact = new VehicleDestroyedFact(
                eventId: NextEventId("dest"),
                tick: tick,
                elapsedSeconds: elapsed,
                driverId: PlayerDriverId,
                vehicleId: vehicleId,
                actorContext: actorCtx,
                withinPoliceCaptureRange: withinPoliceCaptureRange);

            _factBus.Publish(destroyedFact);

            if (withinPoliceCaptureRange)
            {
                PlayerArrestedFact arrestFact = new PlayerArrestedFact(
                    eventId: NextEventId("arr"),
                    elapsedSeconds: elapsed,
                    encounterId: "enc_live_01",
                    driverId: PlayerDriverId,
                    vehicleId: vehicleId,
                    triggeredByCaptureRangeWreck: true);

                _factBus.Publish(arrestFact);
                _pursuitService.HandlePlayerArrested(
                    arrestFact,
                    _playerNotoriety,
                    legalFineCredits: DefaultLegalFineCredits,
                    impoundReleaseFeeCredits: DefaultImpoundReleaseFeeCredits);

                _pursuitActive = false;
                RefreshPoliceAllocation();
            }
        }

        public CollisionIntentClassification SimulateCollisionScenario(CollisionScenarioKind scenario)
        {
            long tick = GetCurrentTick();
            double elapsed = GetCurrentElapsedSeconds();

            PreImpactKinematicsSummary preImpact;
            if (bridge != null && bridge.Simulation != null && bridge.Simulation.CurrentState.SpeedMetersPerSecond > 6.0 && _preImpactRecorder.Count > 2)
            {
                VehiclePhysicalState s = bridge.Simulation.CurrentState;
                Vec3 aheadTarget = s.Position + s.Orientation.Forward * 12.0;
                preImpact = _preImpactRecorder.BuildSummary(aheadTarget, Vec3.Zero, s.SpeedMetersPerSecond);
            }
            else
            {
                preImpact = new PreImpactKinematicsSummary(
                    windowSeconds: 1.5,
                    averageThrottle: 0.90,
                    averageBrake: 0.0,
                    averageSteer: 0.15,
                    approachSpeedMps: 24.0,
                    relativeImpactSpeedMps: 24.0,
                    steeredTowardTarget: true);
            }

            ActorContext source;
            ActorContext target;
            string targetVehicleId;

            switch (scenario)
            {
                case CollisionScenarioKind.DeliberatePvpHarm:
                    source = new ActorContext(PlayerDriverId, "unity_open", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
                    target = new ActorContext("player_victim_02", "unity_open", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
                    targetVehicleId = "veh_victim_02";
                    break;

                case CollisionScenarioKind.AggravatedIllegalRaceDisruption:
                    source = new ActorContext(PlayerDriverId, "unity_illegal", SessionType.IllegalRace, ActorRole.RaceNonParticipant);
                    target = new ActorContext("racer_alpha", "unity_illegal", SessionType.IllegalRace, ActorRole.RaceParticipant);
                    targetVehicleId = "veh_racer_alpha";
                    break;

                case CollisionScenarioKind.HeistNpcAction:
                    source = new ActorContext(PlayerDriverId, "unity_heist", SessionType.VehicleActionHeist, ActorRole.HeistCrew);
                    target = new ActorContext("heist_armored_van", "unity_heist", SessionType.VehicleActionHeist, ActorRole.HeistTargetNpc);
                    targetVehicleId = "veh_heist_target";
                    break;

                case CollisionScenarioKind.CivilianNpcTraffic:
                default:
                    source = new ActorContext(PlayerDriverId, "unity_open", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
                    target = new ActorContext("civ_sedan_07", "unity_open", SessionType.OpenWorld, ActorRole.CivilianNpc);
                    targetVehicleId = "veh_civ_07";
                    break;
            }

            VehicleCollisionFact fact = new VehicleCollisionFact(
                eventId: NextEventId("col"),
                tick: tick,
                elapsedSeconds: elapsed,
                sourceActor: source,
                targetActor: target,
                sourceVehicleId: ActiveVehicleId,
                targetVehicleId: targetVehicleId,
                impactImpulseNewtonSec: 8400.0,
                relativeSpeedMps: preImpact.RelativeImpactSpeedMps,
                preImpactKinematics: preImpact);

            _factBus.Publish(fact);
            CollisionIntentClassification cls = _insuranceService.ApplyCollisionFact(fact, _accountRisk, _intentEvaluator);
            AppendFeed($"[INS] Intent={cls} -> Risk={_accountRisk.InsuranceRiskScore:F1} ({_accountRisk.RiskTier})");
            return cls;
        }

        public bool HasPreDepartureWarning(MechanicalSubsystem subsystem)
        {
            for (int i = 0; i < _activeWarnings.Count; i++)
            {
                if (_activeWarnings[i].Subsystem == subsystem && _activeWarnings[i].IssuedInGarageBeforeDeparture)
                    return true;
            }
            return false;
        }

        public void TogglePreDepartureWarning(MechanicalSubsystem subsystem)
        {
            for (int i = _activeWarnings.Count - 1; i >= 0; i--)
            {
                if (_activeWarnings[i].Subsystem == subsystem && _activeWarnings[i].IssuedInGarageBeforeDeparture)
                {
                    _activeWarnings.RemoveAt(i);
                    AppendFeed($"[GARAGE] Cleared pre-departure {subsystem} warning.");
                    return;
                }
            }

            string mode = subsystem == MechanicalSubsystem.Brakes ? "BrakeFade" : "CoolantOverheat";
            MechanicalWarningRecord rec = new MechanicalWarningRecord(
                warningId: NextEventId("warn"),
                vehicleId: ActiveVehicleId,
                subsystem: subsystem,
                failureMode: mode,
                issuedInGarageBeforeDeparture: true,
                elapsedSeconds: GetCurrentElapsedSeconds());

            _activeWarnings.Add(rec);
            AppendFeed($"[GARAGE] Issued pre-departure warning: {subsystem} ({mode}).");
        }

        public CoverageClaimResult EvaluateSampleMixedClaim(bool includeMatchedFailure)
        {
            _failureFacts.Clear();

            if (includeMatchedFailure)
            {
                MechanicalSubsystem sub = MechanicalSubsystem.Cooling;
                string cause = "CoolantOverheat";
                if (_activeWarnings.Count > 0)
                {
                    sub = _activeWarnings[0].Subsystem;
                    cause = _activeWarnings[0].FailureMode;
                }

                MechanicalFailureFact fail = new MechanicalFailureFact(
                    eventId: NextEventId("fail"),
                    tick: GetCurrentTick(),
                    elapsedSeconds: GetCurrentElapsedSeconds(),
                    driverId: PlayerDriverId,
                    vehicleId: ActiveVehicleId,
                    subsystem: sub,
                    failureCause: cause,
                    sustainedHighLoadAfterWarning: true);

                _failureFacts.Add(fail);
                _factBus.Publish(fail);
            }

            _lastClaimResult = _insuranceService.EvaluateRepairClaim(
                accountRisk: _accountRisk,
                vehicleBaseValueCredits: PrimaryVehicleBaseValueCredits,
                activeWarnings: _activeWarnings,
                failureFacts: _failureFacts,
                externalCollisionRepairCredits: 3000.0,
                mechanicalSubsystemRepairCredits: 1500.0);

            AppendFeed(string.Format(
                CultureInfo.InvariantCulture,
                "[CLAIM] Covered={0:F0} Cr, OutOfPocket={1:F0} Cr{2}",
                _lastClaimResult.CoveredRepairCredits,
                _lastClaimResult.DriverOutOfPocketCredits,
                _lastClaimResult.NeglectExcludedSubsystem.HasValue
                    ? $" (Excluded: {_lastClaimResult.NeglectExcludedSubsystem.Value})"
                    : " (Full Eligible Coverage)"));

            return _lastClaimResult;
        }

        public VehicleInsuranceQuote ComputeActiveVehicleQuote() =>
            _insuranceService.ComputeVehicleQuote(_accountRisk, PrimaryVehicleBaseValueCredits, ActiveVehicleId);

        public bool ReleaseImpoundedVehicle(string vehicleId)
        {
            bool ok = _garageService.ReleaseImpoundedVehicle(
                _playerGarage,
                vehicleId,
                DefaultImpoundReleaseFeeCredits,
                _factBus,
                GetCurrentTick(),
                GetCurrentElapsedSeconds());
            if (!ok)
                AppendFeed($"[GARAGE] Release failed for {vehicleId} (credits or status).");
            return ok;
        }

        public bool RepairVehicle(string vehicleId)
        {
            bool ok = _garageService.RepairVehicle(
                _playerGarage,
                vehicleId,
                _factBus,
                GetCurrentTick(),
                GetCurrentElapsedSeconds());
            if (!ok)
                AppendFeed($"[GARAGE] Repair failed for {vehicleId} (credits or status).");
            return ok;
        }

        public void SalvageVehicle(string vehicleId)
        {
            var res = _garageService.SalvageAndScrapVehicle(
                _playerGarage,
                vehicleId,
                _factBus,
                GetCurrentTick(),
                GetCurrentElapsedSeconds());

            AppendFeed($"[GARAGE] Salvage {vehicleId}: Allowed={res.Allowed}, Payout={res.PayoutCredits} Cr, AftermarketRecovered={res.RecoveredAftermarketParts.Count}");
        }

        public OwnedVehicleRecord ClearLowestTierPveWithFreeLoaner()
        {
            string reliefId = $"veh_relief_{++_reliefGrantCounter:D2}";
            OwnedVehicleRecord granted = _garageService.RecordLowestTierPveClear(_playerGarage, reliefId);
            AppendFeed(granted != null
                ? $"[GARAGE] ReliefGrant awarded: {granted.VehicleId} (0 resale/scrap, non-transferable stock)."
                : "[GARAGE] PvE cleared (no ReliefGrant: operable owned vehicle already exists).");
            return granted;
        }

        private void HandleSimulationStepped(VehicleSimulation sim, VehicleInputFrame input)
        {
            VehiclePhysicalState state = sim.CurrentState;
            _preImpactRecorder.Record(in state, in input);

            double distDelta = state.CumulativeDistanceMeters - _lastObservedDistanceMeters;
            if (distDelta < 0.0)
                distDelta = 0.0;
            _lastObservedDistanceMeters = state.CumulativeDistanceMeters;

            if (distDelta > 0.0 && state.LastCollisionImpulseNewtonSec <= 0.0)
            {
                _insuranceService.ApplyCleanDrivingRecovery(_accountRisk, distDelta, vehiclePriceBandRecoveryScale: 1.0);
            }

            if (state.LastCollisionImpulseNewtonSec > WallCollisionFactThresholdNewtonSec &&
                (state.ElapsedSeconds - _lastWallCollisionFactTime) >= WallCollisionFactCooldownSeconds)
            {
                _lastWallCollisionFactTime = state.ElapsedSeconds;
                Vec3 wallTarget = state.Position + state.Orientation.Forward * 2.5;
                PreImpactKinematicsSummary summary = _preImpactRecorder.BuildSummary(
                    wallTarget,
                    Vec3.Zero,
                    state.SpeedMetersPerSecond);

                VehicleCollisionFact fact = new VehicleCollisionFact(
                    eventId: NextEventId("wall"),
                    tick: state.Tick,
                    elapsedSeconds: state.ElapsedSeconds,
                    sourceActor: new ActorContext(PlayerDriverId, "unity_track", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                    targetActor: new ActorContext("track_barrier", "unity_track", SessionType.OpenWorld, ActorRole.CivilianNpc),
                    sourceVehicleId: ActiveVehicleId,
                    targetVehicleId: "barrier_wall",
                    impactImpulseNewtonSec: state.LastCollisionImpulseNewtonSec,
                    relativeSpeedMps: summary.RelativeImpactSpeedMps,
                    preImpactKinematics: summary);

                _factBus.Publish(fact);
                _insuranceService.ApplyCollisionFact(fact, _accountRisk, _intentEvaluator);
            }

            if (!_inDriveOverheatWarningIssued && state.Powertrain.CoolantTemperatureCelsius > OverheatWarningThresholdCelsius)
            {
                _inDriveOverheatWarningIssued = true;
                MechanicalWarningRecord warn = new MechanicalWarningRecord(
                    warningId: NextEventId("warn"),
                    vehicleId: ActiveVehicleId,
                    subsystem: MechanicalSubsystem.Cooling,
                    failureMode: "CoolantOverheat",
                    issuedInGarageBeforeDeparture: false,
                    elapsedSeconds: state.ElapsedSeconds);
                _activeWarnings.Add(warn);
                AppendFeed($"[WARN] In-drive critical warning: Coolant > {OverheatWarningThresholdCelsius:F0} C!");
            }
        }

        private void HandleVehicleReset()
        {
            _preImpactRecorder.Clear();
            _lastObservedDistanceMeters = 0.0;
            _lastWallCollisionFactTime = -10.0;
            _inDriveOverheatWarningIssued = false;
        }

        private void SubscribeFactBus()
        {
            _factBus.Subscribe<VehicleCollisionFact>(f =>
                AppendFeed($"[FACT] Collision {f.SourceVehicleId} -> {f.TargetVehicleId} ({f.ImpactImpulseNewtonSec:F0} N*s)"));
            _factBus.Subscribe<VehicleDestroyedFact>(f =>
                AppendFeed($"[FACT] Wrecked {f.VehicleId} (CaptureRange={f.WithinPoliceCaptureRange})"));
            _factBus.Subscribe<VehicleRecoveredFact>(f =>
                AppendFeed($"[FACT] Recovered {f.VehicleId}: {f.RecoveryOutcome}"));
            _factBus.Subscribe<PursuitAbandonedFact>(f =>
                AppendFeed($"[FACT] PursuitAbandoned -> Notoriety={_playerNotoriety.StreetNotoriety + PursuitEncounterService.DefaultEscapeNotorietyGain:F1}"));
            _factBus.Subscribe<PlayerArrestedFact>(f =>
                AppendFeed($"[FACT] PlayerArrested ({f.VehicleId})"));
            _factBus.Subscribe<MechanicalFailureFact>(f =>
                AppendFeed($"[FACT] MechanicalFailure {f.Subsystem} ({f.FailureCause})"));
        }

        private void SubscribeBridge()
        {
            if (_subscribedToBridge || bridge == null)
                return;

            bridge.OnSimulationStepped += HandleSimulationStepped;
            bridge.OnVehicleReset += HandleVehicleReset;
            _subscribedToBridge = true;
        }

        private void UnsubscribeBridge()
        {
            if (!_subscribedToBridge || bridge == null)
                return;

            bridge.OnSimulationStepped -= HandleSimulationStepped;
            bridge.OnVehicleReset -= HandleVehicleReset;
            _subscribedToBridge = false;
        }

        private string ResolveActiveVehicleId()
        {
            for (int i = 0; i < _playerGarage.Vehicles.Count; i++)
            {
                if (_playerGarage.Vehicles[i].Status == VehicleOperabilityStatus.Operable)
                    return _playerGarage.Vehicles[i].VehicleId;
            }
            return _playerGarage.Vehicles.Count > 0 ? _playerGarage.Vehicles[0].VehicleId : string.Empty;
        }

        private long GetCurrentTick() =>
            (bridge != null && bridge.Simulation != null) ? bridge.Simulation.CurrentState.Tick : 0;

        private double GetCurrentElapsedSeconds() =>
            (bridge != null && bridge.Simulation != null) ? bridge.Simulation.CurrentState.ElapsedSeconds : 0.0;

        private string NextEventId(string prefix) => $"{prefix}_{++_nextEventSeq:D4}";

        private void AppendFeed(string entry)
        {
            _eventFeed.Insert(0, entry);
            if (_eventFeed.Count > MaxEventFeedEntries)
                _eventFeed.RemoveAt(_eventFeed.Count - 1);
        }
    }
}
