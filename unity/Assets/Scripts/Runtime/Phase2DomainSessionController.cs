using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Events;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Persistence;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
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
        public Phase2WorldEntitiesController worldEntities;
        public VehicleGadgetController gadgetController;

        private readonly FactEventBus _factBus = new FactEventBus();
        private readonly PreImpactKinematicsRecorder _preImpactRecorder = new PreImpactKinematicsRecorder();
        private readonly PursuitEncounterService _pursuitService = new PursuitEncounterService();
        private readonly InsuranceDomainService _insuranceService = new InsuranceDomainService();
        private readonly PrototypeCollisionIntentEvaluator _intentEvaluator = new PrototypeCollisionIntentEvaluator();
        private readonly GarageRecoveryAndReliefService _garageService = new GarageRecoveryAndReliefService();
        private readonly PartsShopService _partsShop = new PartsShopService();
        private readonly RaceScrutineeringAndResultService _raceService = new RaceScrutineeringAndResultService();

        private StreetNotorietyState _playerNotoriety = new StreetNotorietyState(PlayerDriverId);
        private InsuranceRiskState _accountRisk = new InsuranceRiskState(PlayerAccountId);
        private PlayerGarageState _playerGarage;
        private RaceCompetitionState _raceState = new RaceCompetitionState(PlayerDriverId);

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
        private bool _wasWorldPursuitActive;
        private HeistMissionStatus _lastObservedHeistStatus = HeistMissionStatus.Inactive;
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
                        vehicleSpecId: VehicleSimulationBridge.DefaultRosterSpecId, // U-02: roster id so installed parts map to the driven spec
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
        public RaceCompetitionState RaceState => _raceState;
        public ScrutineeringResult LastScrutineeringResult { get; private set; }
        public RaceFinishRecord LastRaceFinish { get; private set; }
        public bool IsOfficialRaceActive { get; private set; }
        public bool IsIllegalRaceActive { get; private set; }
        public bool IsFreeLoanerPveActive { get; private set; }
        public string LastPersistenceStatus { get; private set; } = string.Empty;
        public bool HasActiveWarningBeep => _activeWarnings.Count > 0;

        public bool PursuitActive =>
            _pursuitActive ||
            (worldEntities != null && worldEntities.PursuitRuntime != null && worldEntities.PursuitRuntime.IsActive);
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
            if (worldEntities == null)
                worldEntities = GetComponent<Phase2WorldEntitiesController>();
            if (gadgetController == null)
                gadgetController = GetComponent<VehicleGadgetController>();

            SubscribeFactBus();
            _garageService.Subscribe(_factBus, _playerGarage);
            RefreshPoliceAllocation();
            SubscribeBridge();
            _initialized = true;
            SyncPartLoadoutToVehicle();
        }

        // ---------------------------------------------------------------------------------------------
        // U-02: Aftermarket parts shop / install loop (core PartsShopService + PartEffectComposer)
        // ---------------------------------------------------------------------------------------------

        public string LastPartsShopStatus { get; private set; } = string.Empty;

        public OwnedVehicleRecord ActiveOwnedVehicle => _playerGarage.FindVehicle(ActiveVehicleId);

        /// <summary>Loadout summary of the owned active vehicle (shown on the shop and scrutineering screens).</summary>
        public PartLoadoutSummary ActiveLoadoutSummary
        {
            get
            {
                OwnedVehicleRecord v = ActiveOwnedVehicle;
                return v != null
                    ? PartEffectComposer.Summarize(v.InstalledParts)
                    : PartEffectComposer.Summarize(Array.Empty<InstalledPartRecord>());
            }
        }

        public PartsShopResult PurchasePart(string partId)
        {
            PartsShopResult r = _partsShop.TryPurchase(_playerGarage, partId);
            ReportShop("Buy", partId, r);
            return r;
        }

        public PartsShopResult InstallPart(string partId)
        {
            PartsShopResult r = _partsShop.TryInstall(_playerGarage, ActiveVehicleId, partId);
            ReportShop("Install", partId, r);
            if (r == PartsShopResult.Ok)
                SyncPartLoadoutToVehicle();
            return r;
        }

        public PartsShopResult UninstallPart(string partId)
        {
            PartsShopResult r = _partsShop.TryUninstall(_playerGarage, ActiveVehicleId, partId);
            ReportShop("Remove", partId, r);
            if (r == PartsShopResult.Ok)
                SyncPartLoadoutToVehicle();
            return r;
        }

        /// <summary>Pushes the owned active vehicle's installed parts into the bridge / PhysX vehicle.</summary>
        public void SyncPartLoadoutToVehicle()
        {
            if (bridge == null)
                return;
            OwnedVehicleRecord v = ActiveOwnedVehicle;
            if (v == null)
                return;
            bridge.ApplyOwnedPartLoadout(v.VehicleSpecId, v.InstalledParts);
        }

        private void ReportShop(string action, string partId, PartsShopResult result)
        {
            AftermarketPartDefinition def = AftermarketPartCatalog.Find(partId);
            string name = def != null ? def.DisplayName : partId;
            LastPartsShopStatus = result == PartsShopResult.Ok
                ? $"{action} OK: {name}"
                : $"{action} failed ({result}): {name}";
            AppendFeed($"[SHOP] {LastPartsShopStatus}");
        }

        private void Start()
        {
            Initialize();
        }

        private void OnDestroy()
        {
            UnsubscribeBridge();
        }

        private void Update()
        {
            if (worldEntities != null)
            {
                if (worldEntities.PursuitRuntime != null)
                {
                    bool isWorldPursuitActive = worldEntities.PursuitRuntime.IsActive;
                    if (_wasWorldPursuitActive && !isWorldPursuitActive)
                    {
                        _pursuitActive = false;
                        RefreshPoliceAllocation();
                    }
                    _wasWorldPursuitActive = isWorldPursuitActive;
                }

                if (worldEntities.HeistRuntime != null)
                {
                    HeistMissionStatus status = worldEntities.HeistRuntime.Status;
                    if (_lastObservedHeistStatus == HeistMissionStatus.InProgress && status == HeistMissionStatus.Completed)
                    {
                        AppendFeed(string.Format(
                            CultureInfo.InvariantCulture,
                            "[HEIST] Armored convoy immobilized! +{0} Cr awarded.",
                            worldEntities.HeistRuntime.RewardCredits));
                    }
                    _lastObservedHeistStatus = status;
                }
            }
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

        public void StartLiveAiPursuit()
        {
            _pursuitActive = true;
            worldEntities?.StartLivePursuit(_selectedTotalPoliceUnits);
            RefreshPoliceAllocation();
            AppendFeed(string.Format(
                CultureInfo.InvariantCulture,
                "[PURSUIT] Live AI pursuit active ({0} units deployed).",
                _selectedTotalPoliceUnits));
        }

        public void StopLiveAiPursuit()
        {
            _pursuitActive = false;
            _wasWorldPursuitActive = false;
            worldEntities?.StopLivePursuit();
            RefreshPoliceAllocation();
            AppendFeed("[PURSUIT] Live AI pursuit stood down.");
        }

        public void StartLiveHeistMission()
        {
            if (bridge != null && !bridge.IsStreetActionActive)
                bridge.TogglePhysicsProfile();

            worldEntities?.StartHeistMission(withPoliceEscort: true);
            _lastObservedHeistStatus = worldEntities != null && worldEntities.HeistRuntime != null
                ? worldEntities.HeistRuntime.Status
                : HeistMissionStatus.Inactive;
            AppendFeed("[HEIST] Armored convoy heist started (STREET_ACTION, police escort active).");
        }

        public void AbortLiveHeistMission()
        {
            worldEntities?.AbortHeistMission();
            AppendFeed("[HEIST] Convoy heist aborted.");
        }

        public ScrutineeringResult RunOfficialScrutineeringCheck()
        {
            if (bridge == null || bridge.Simulation == null)
            {
                AppendFeed("[RACE] Scrutineering unavailable: VehicleSimulation not initialized.");
                return null;
            }

            // U-02: installed aftermarket parts count toward scrutineering (tier cap + gadget-rack hardware ban).
            PartLoadoutSummary loadout = bridge.IsOwnedLoadoutActive
                ? ActiveLoadoutSummary
                : PartEffectComposer.Summarize(Array.Empty<InstalledPartRecord>());
            VehicleConditionSnapshot condition = VehicleConditionSnapshot.FromSimulation(
                bridge.Simulation, ActiveVehicleId, highestPartTier: loadout.HighestPartTier);
            IReadOnlyList<MountedGadgetSpec> mountedGadgets = gadgetController != null
                ? gadgetController.GetActiveMountedSpecsSnapshot()
                : Array.Empty<MountedGadgetSpec>();
            OfficialRaceClassRules rules = OfficialRaceClassRules.CreatePrototypeStreetClassRules();

            ScrutineeringResult result = _raceService.EvaluateOfficialScrutineering(condition, mountedGadgets, rules);
            if (loadout.HasTacticalGadgetHardware && !rules.AllowTacticalGadgets)
            {
                List<string> reasons = new List<string>(result.FailureReasons)
                {
                    "Tactical gadget rack installed; remove it in the Parts Shop before official scrutineering."
                };
                result = new ScrutineeringResult(false, reasons, result.ObservedConditionUnmodified);
            }
            LastScrutineeringResult = result;

            if (result.Passed)
            {
                AppendFeed(string.Format(
                    CultureInfo.InvariantCulture,
                    "[RACE] Scrutineering PASSED ({0}: Wear {1:F1}%, Dmg {2:F1}%).",
                    condition.VehicleId,
                    condition.MaxTireWearNormalized * 100.0,
                    condition.StructuralDamageNormalized * 100.0));
            }
            else
            {
                AppendFeed($"[RACE] Scrutineering FAILED: {string.Join(" | ", result.FailureReasons)}");
            }

            return result;
        }

        public bool StartOfficialRace()
        {
            ScrutineeringResult result = RunOfficialScrutineeringCheck();
            if (result == null || !result.Passed)
            {
                IsOfficialRaceActive = false;
                return false;
            }

            if (bridge != null && bridge.IsStreetActionActive)
                bridge.TogglePhysicsProfile();

            IsIllegalRaceActive = false;
            IsOfficialRaceActive = true;
            AppendFeed("[RACE] Official race started (COMPETITIVE profile, grid condition preserved).");
            return true;
        }

        public void StartIllegalRace()
        {
            if (bridge != null && !bridge.IsStreetActionActive)
                bridge.TogglePhysicsProfile();

            IsOfficialRaceActive = false;
            IsIllegalRaceActive = true;
            AppendFeed("[RACE] Illegal street race started (STREET_ACTION profile).");
        }

        public RaceFinishRecord FinishActiveRace(int position = 1)
        {
            if (!IsOfficialRaceActive && !IsIllegalRaceActive)
            {
                AppendFeed("[RACE] No active race to finish.");
                return null;
            }

            int safePosition = System.Math.Max(1, position);
            double elapsed = GetCurrentElapsedSeconds();
            string vehicleId = ActiveVehicleId;
            RaceFinishRecord record;

            if (IsOfficialRaceActive)
            {
                record = _raceService.RecordOfficialRaceFinish(
                    state: _raceState,
                    raceId: NextEventId("race_off"),
                    vehicleId: vehicleId,
                    position: safePosition,
                    elapsedSeconds: elapsed,
                    cleanLapsDelta: 1,
                    conductIncidents: 0);

                AppendFeed(string.Format(
                    CultureInfo.InvariantCulture,
                    "[RACE] Official finish P{0} ({1}) | PlacementLocked={2} | Safety={3:F2}",
                    record.Position,
                    record.RaceId,
                    record.PlacementLocked,
                    _raceState.PrototypeSafetyRating));
            }
            else
            {
                bool activePolicePursuit = PursuitActive ||
                    (worldEntities != null && worldEntities.PursuitRuntime != null && worldEntities.PursuitRuntime.IsActive);

                record = _raceService.RecordIllegalRaceFinish(
                    state: _raceState,
                    raceId: NextEventId("race_ill"),
                    vehicleId: vehicleId,
                    position: safePosition,
                    elapsedSeconds: elapsed,
                    activePolicePursuit: activePolicePursuit);

                AppendFeed(string.Format(
                    CultureInfo.InvariantCulture,
                    "[RACE] Illegal finish P{0} ({1}) | PlacementLocked={2} | PursuitContinues={3}",
                    record.Position,
                    record.RaceId,
                    record.PlacementLocked,
                    record.PursuitContinuesPostFinish));
            }

            LastRaceFinish = record;
            IsOfficialRaceActive = false;
            IsIllegalRaceActive = false;
            return record;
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
            _wasWorldPursuitActive = false;
            worldEntities?.StopLivePursuit();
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
                _wasWorldPursuitActive = false;
                worldEntities?.StopLivePursuit();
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
            {
                AppendFeed($"[GARAGE] Repair failed for {vehicleId} (credits or status).");
            }
            else if (bridge != null && bridge.Simulation != null && string.Equals(vehicleId, ActiveVehicleId, StringComparison.Ordinal))
            {
                bridge.Simulation.RestorePersistedCondition(0.0, 0.0, 0.0, 0.0, 0.0);
            }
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

        public bool EnterFreeLoanerPveRun()
        {
            if (_playerGarage.OperableOwnedVehicleCount != 0)
            {
                AppendFeed("[GARAGE] Free Stock Loaner unavailable: operable owned vehicle already exists.");
                return false;
            }

            IsFreeLoanerPveActive = true;
            if (bridge != null)
                bridge.ResetToSpawn();
            AppendFeed("[GARAGE] Entered lowest-tier PvE with Free Stock Loaner.");
            return true;
        }

        public OwnedVehicleRecord CompleteFreeLoanerPveRun()
        {
            IsFreeLoanerPveActive = false;
            return ClearLowestTierPveWithFreeLoaner();
        }

        public OwnedVehicleRecord ClearLowestTierPveWithFreeLoaner()
        {
            string reliefId;
            do
            {
                reliefId = $"veh_relief_{++_reliefGrantCounter:D2}";
            }
            while (_playerGarage.FindVehicle(reliefId) != null);

            OwnedVehicleRecord granted = _garageService.RecordLowestTierPveClear(_playerGarage, reliefId);
            AppendFeed(granted != null
                ? $"[GARAGE] ReliefGrant awarded: {granted.VehicleId} (0 resale/scrap, non-transferable stock)."
                : "[GARAGE] PvE cleared (no ReliefGrant: operable owned vehicle already exists).");
            return granted;
        }

        public bool SaveGarageSnapshot()
        {
            try
            {
                List<PersistedVehicleCondition> conditions = new List<PersistedVehicleCondition>(1);
                if (bridge != null && bridge.Simulation != null)
                {
                    VehiclePhysicalState simState = bridge.Simulation.CurrentState;
                    string condVehicleId = !string.IsNullOrEmpty(ActiveVehicleId)
                        ? ActiveVehicleId
                        : bridge.Simulation.Spec.VehicleId;
                    conditions.Add(new PersistedVehicleCondition(
                        vehicleId: condVehicleId,
                        cumulativeStructuralDamageNormalized: simState.CumulativeStructuralDamageNormalized,
                        flWear: simState.FrontLeft.WearNormalized,
                        frWear: simState.FrontRight.WearNormalized,
                        rlWear: simState.RearLeft.WearNormalized,
                        rrWear: simState.RearRight.WearNormalized));
                }

                GaragePersistenceSnapshot snapshot = new GaragePersistenceSnapshot(
                    garage: _playerGarage,
                    notoriety: _playerNotoriety,
                    accountRisk: _accountRisk,
                    raceState: _raceState,
                    activeWarnings: _activeWarnings,
                    vehicleConditions: conditions);

                string fullPath = GetGarageSaveFilePath();
                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(fullPath, GaragePersistenceSerializer.Serialize(snapshot));
                LastPersistenceStatus = string.Format(
                    CultureInfo.InvariantCulture,
                    "Saved garage_save.json ({0} Cr, {1} vehicles).",
                    _playerGarage.Credits,
                    _playerGarage.Vehicles.Count);
                AppendFeed($"[SAVE] {LastPersistenceStatus}");
                return true;
            }
            catch (Exception ex)
            {
                LastPersistenceStatus = $"Save failed: {ex.Message}";
                AppendFeed($"[SAVE] {LastPersistenceStatus}");
                return false;
            }
        }

        public bool LoadGarageSnapshot()
        {
            try
            {
                string fullPath = GetGarageSaveFilePath();
                if (!File.Exists(fullPath))
                {
                    LastPersistenceStatus = "No garage_save.json found to load.";
                    AppendFeed($"[SAVE] {LastPersistenceStatus}");
                    return false;
                }

                string json = File.ReadAllText(fullPath);
                GaragePersistenceSnapshot snapshot = GaragePersistenceSerializer.Deserialize(json);

                _playerGarage = snapshot.Garage;
                _playerNotoriety = snapshot.Notoriety;
                _accountRisk = snapshot.AccountRisk;
                _raceState = snapshot.RaceState;

                _activeWarnings.Clear();
                for (int i = 0; i < snapshot.ActiveWarnings.Count; i++)
                    _activeWarnings.Add(snapshot.ActiveWarnings[i]);

                _inDriveOverheatWarningIssued = false;
                for (int i = 0; i < _activeWarnings.Count; i++)
                {
                    if (!_activeWarnings[i].IssuedInGarageBeforeDeparture &&
                        _activeWarnings[i].Subsystem == MechanicalSubsystem.Cooling)
                    {
                        _inDriveOverheatWarningIssued = true;
                        break;
                    }
                }

                _garageService.RegisterGarage(_playerGarage);
                RefreshPoliceAllocation();
                SyncPartLoadoutToVehicle(); // U-02: before condition restore so restored damage/wear stick

                if (bridge != null && bridge.Simulation != null && snapshot.VehicleConditions.Count > 0)
                {
                    PersistedVehicleCondition cond = null;
                    string activeId = ActiveVehicleId;
                    for (int i = 0; i < snapshot.VehicleConditions.Count; i++)
                    {
                        if (string.Equals(snapshot.VehicleConditions[i].VehicleId, activeId, StringComparison.Ordinal))
                        {
                            cond = snapshot.VehicleConditions[i];
                            break;
                        }
                    }

                    if (cond == null)
                        cond = snapshot.VehicleConditions[0];

                    bridge.Simulation.RestorePersistedCondition(
                        cond.CumulativeStructuralDamageNormalized,
                        cond.FlWear,
                        cond.FrWear,
                        cond.RlWear,
                        cond.RrWear);
                }

                LastPersistenceStatus = string.Format(
                    CultureInfo.InvariantCulture,
                    "Loaded garage_save.json ({0} Cr, {1} vehicles, Noto {2:F0}, Risk {3:F1}).",
                    _playerGarage.Credits,
                    _playerGarage.Vehicles.Count,
                    _playerNotoriety.StreetNotoriety,
                    _accountRisk.InsuranceRiskScore);
                AppendFeed($"[SAVE] {LastPersistenceStatus}");
                return true;
            }
            catch (Exception ex)
            {
                LastPersistenceStatus = $"Load failed: {ex.Message}";
                AppendFeed($"[SAVE] {LastPersistenceStatus}");
                return false;
            }
        }

        private static string GetGarageSaveFilePath()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.persistentDataPath;
            return Path.Combine(projectRoot, "TelemetryExports", "garage_save.json");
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

        /// <summary>Live PhysX player-vs-civilian collisions seen this session (U-05 check / HUD).</summary>
        public int LiveCivilianCollisionCount { get; private set; }

        /// <summary>
        /// U-05: live PhysX V2V facts between the player and a <see cref="ActorRole.CivilianNpc"/> car go through the
        /// insurance service (INS-01: risk score unchanged, clean-driving distance reset). Scenario buttons and wall hits
        /// already call the service themselves, so only live V2V facts (event id prefix "v2v_col_") are handled here.
        /// Live hits on police / race / heist AI are intentionally not wired yet (separate decision).
        /// </summary>
        private void ApplyLiveCivilianCollisionToInsurance(VehicleCollisionFact f)
        {
            if (f == null || f.EventId == null || !f.EventId.StartsWith("v2v_col_", StringComparison.Ordinal))
                return;
            bool playerInvolved = f.SourceActor.ActorId == PlayerDriverId || f.TargetActor.ActorId == PlayerDriverId;
            bool civilianInvolved = f.SourceActor.Role == ActorRole.CivilianNpc || f.TargetActor.Role == ActorRole.CivilianNpc;
            if (!playerInvolved || !civilianInvolved)
                return;

            LiveCivilianCollisionCount++;
            CollisionIntentClassification cls = _insuranceService.ApplyCollisionFact(f, _accountRisk, _intentEvaluator);
            AppendFeed($"[INS] Civilian hit: Intent={cls} -> Risk={_accountRisk.InsuranceRiskScore:F1}, clean distance reset");
        }

        private void SubscribeFactBus()
        {
            _factBus.Subscribe<VehicleCollisionFact>(f =>
                AppendFeed($"[FACT] Collision {f.SourceVehicleId} -> {f.TargetVehicleId} ({f.ImpactImpulseNewtonSec:F0} N*s)"));
            _factBus.Subscribe<VehicleCollisionFact>(ApplyLiveCivilianCollisionToInsurance);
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
