using System;
using System.Collections.Generic;
using System.Globalization;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Physics;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// End-to-end Phase 2B playable session state machine &amp; IMGUI flow controller:
    /// GarageHub -> Countdown (3-2-1-GO!) -> ActiveRun -> ResultScreen -> Garage/Retry.
    /// Coordinates mode setup, lap/checkpoint tracking, pursuit/heist/wreck win-lose evaluation,
    /// credit/ReliefGrant rewards, and garage persistence without touching core physics.
    /// </summary>
    public sealed class GameSessionFlowController : MonoBehaviour
    {
        [Header("References")]
        public VehicleSimulationBridge bridge;
        public Phase2DomainSessionController domainController;
        public Phase2WorldEntitiesController worldEntities;
        public VehicleGadgetController gadgetController;
        public VehicleDamageVisualController playerDamageVisuals;
        public TelemetryDebugHudAndExporter telemetryHud;
        public Phase2HudOverlay phase2Hud;

        public GameFlowPhase CurrentPhase { get; private set; } = GameFlowPhase.GarageHub;
        public PlayableGameMode ActiveMode { get; private set; } = PlayableGameMode.FreeRoam;
        public GameRunResultSummary LastResult { get; private set; }
        public float CountdownRemainingSeconds { get; private set; }
        public float RunElapsedSeconds { get; private set; }
        public int CurrentLap { get; private set; }
        public int TargetLaps { get; private set; }
        public int CurrentRacePosition { get; private set; } = 1;
        public int TotalRacers { get; private set; } = 1;

        private PrototypeTrackAutopilot _autopilot;
        private CircuitLapTracker _lapTracker;
        private readonly List<string> _racerIdScratch = new List<string>(8);
        private bool _pursuitTrackedThisRun;
        private float _goFlashTimer;
        private string _garageMessage = string.Empty;
        private Vector2 _garageScroll;

        // Cached IMGUI textures & styles (destroyed cleanly in OnDestroy)
        private Texture2D _cardBgTex;
        private Texture2D _panelInnerTex;
        private Texture2D _whiteTex;
        private GUIStyle _cardStyle;
        private GUIStyle _innerBoxStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _bodyStyle;
        private GUIStyle _countdownNumStyle;
        private GUIStyle _resultHeadlineStyle;
        private GUIStyle _modeButtonStyle;

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            ResolveReferences();
            if (phase2Hud != null && phase2Hud.flowController == null)
                phase2Hud.flowController = this;

            if (CurrentPhase == GameFlowPhase.GarageHub && (_autopilot == null || !_autopilot.autopilotEnabled))
                ApplyBrakeHoldOverride();
        }

        private void OnDestroy()
        {
            if (_cardBgTex != null)
                Destroy(_cardBgTex);
            if (_panelInnerTex != null)
                Destroy(_panelInnerTex);
            if (_whiteTex != null)
                Destroy(_whiteTex);
        }

        private void Update()
        {
            ResolveReferences();
            if (bridge == null || bridge.Simulation == null)
                return;

            if (_goFlashTimer > 0f)
                _goFlashTimer = Mathf.Max(0f, _goFlashTimer - Time.deltaTime);

            switch (CurrentPhase)
            {
                case GameFlowPhase.GarageHub:
                case GameFlowPhase.ResultScreen:
                    if (_autopilot == null || !_autopilot.autopilotEnabled)
                        ApplyBrakeHoldOverride();
                    break;

                case GameFlowPhase.Countdown:
                    UpdateCountdown();
                    break;

                case GameFlowPhase.ActiveRun:
                    if (Input.GetKeyDown(KeyCode.Escape) && (phase2Hud == null || phase2Hud.ActiveTab == Phase2HudTab.None))
                    {
                        if (ActiveMode == PlayableGameMode.FreeRoam)
                            ReturnToGarage();
                        else
                            AbortCurrentRun();
                        return;
                    }
                    UpdateActiveRun();
                    break;
            }
        }

        public bool StartGameMode(PlayableGameMode mode)
        {
            ResolveReferences();
            if (bridge == null || bridge.Simulation == null)
                return false;

            if (mode == PlayableGameMode.FreeRoam)
            {
                CleanupAllModeEntities();
                EnterFreeRoam();
                return true;
            }

            if (domainController != null)
            {
                domainController.Initialize();

                if (mode == PlayableGameMode.BankruptcyLoanerPve)
                {
                    if (domainController.PlayerGarage.OperableOwnedVehicleCount > 0)
                    {
                        _garageMessage = "Free Stock Loaner PvE unlocks only when 0 operable owned vehicles remain.";
                        return false;
                    }
                }
                else
                {
                    if (domainController.PlayerGarage.OperableOwnedVehicleCount == 0)
                    {
                        _garageMessage = "No operable owned vehicle! Repair/Release in Garage or enter Free Stock Loaner PvE.";
                        return false;
                    }

                    if (mode == PlayableGameMode.OfficialCircuitRace)
                    {
                        ScrutineeringResult sr = domainController.RunOfficialScrutineeringCheck();
                        if (sr == null || !sr.Passed)
                        {
                            _garageMessage = sr != null && sr.FailureReasons.Count > 0
                                ? "Scrutineering FAILED: " + string.Join(" | ", sr.FailureReasons)
                                : "Official scrutineering check failed.";
                            return false;
                        }
                    }
                }
            }

            // Preserve condition before ResetToSpawn for RACE-01 Official Circuit Race compliance
            double preservedDmg = 0.0;
            double preservedFlWear = 0.0, preservedFrWear = 0.0, preservedRlWear = 0.0, preservedRrWear = 0.0;
            if (mode == PlayableGameMode.OfficialCircuitRace)
            {
                VehiclePhysicalState pre = bridge.Simulation.CurrentState;
                preservedDmg = pre.CumulativeStructuralDamageNormalized;
                preservedFlWear = pre.FrontLeft.WearNormalized;
                preservedFrWear = pre.FrontRight.WearNormalized;
                preservedRlWear = pre.RearLeft.WearNormalized;
                preservedRrWear = pre.RearRight.WearNormalized;
            }

            CleanupAllModeEntities();
            if (_autopilot != null)
                _autopilot.autopilotEnabled = false;

            bridge.ResetToSpawn();

            if (mode == PlayableGameMode.OfficialCircuitRace &&
                (preservedDmg > 0.0 || preservedFlWear > 0.0 || preservedFrWear > 0.0 || preservedRlWear > 0.0 || preservedRrWear > 0.0))
            {
                bridge.Simulation.RestorePersistedCondition(
                    preservedDmg,
                    preservedFlWear,
                    preservedFrWear,
                    preservedRlWear,
                    preservedRrWear);
            }

            playerDamageVisuals?.ResetDamageVisuals();
            worldEntities?.ResetAllAiDamageVisuals();

            if (mode == PlayableGameMode.OfficialCircuitRace)
            {
                if (bridge.IsStreetActionActive)
                    bridge.TogglePhysicsProfile();
                if (domainController != null && !domainController.StartOfficialRace())
                {
                    ScrutineeringResult sr = domainController.LastScrutineeringResult;
                    _garageMessage = sr != null && sr.FailureReasons.Count > 0
                        ? "Scrutineering FAILED: " + string.Join(" | ", sr.FailureReasons)
                        : "Official scrutineering check failed.";
                    CurrentPhase = GameFlowPhase.GarageHub;
                    ApplyBrakeHoldOverride();
                    return false;
                }
            }
            else if (mode == PlayableGameMode.IllegalStreetRace)
            {
                if (!bridge.IsStreetActionActive)
                    bridge.TogglePhysicsProfile();
                domainController?.StartIllegalRace();
            }
            else
            {
                if (!bridge.IsStreetActionActive)
                    bridge.TogglePhysicsProfile();
            }

            if (mode == PlayableGameMode.BankruptcyLoanerPve && domainController != null)
                domainController.EnterFreeLoanerPveRun();

            gadgetController?.RefreshLoadoutComposition();

            if (phase2Hud != null && phase2Hud.ActiveTab != Phase2HudTab.None)
                phase2Hud.OpenTab(Phase2HudTab.None);

            SpawnEntitiesForMode(mode);

            ActiveMode = mode;
            LastResult = null;
            _garageMessage = string.Empty;
            CountdownRemainingSeconds = (float)GameModeSessionEvaluator.DefaultCountdownSeconds;
            RunElapsedSeconds = 0f;
            _goFlashTimer = 0f;
            CurrentPhase = GameFlowPhase.Countdown;
            ApplyBrakeHoldOverride();
            return true;
        }

        public void EnterFreeRoam()
        {
            ResolveReferences();
            worldEntities?.SetCivilianTrafficEnabled(true); // U-05
            _garageMessage = string.Empty;
            _lapTracker = null;
            CurrentLap = 0;
            TargetLaps = 0;
            CurrentRacePosition = 1;
            TotalRacers = 1;
            ActiveMode = PlayableGameMode.FreeRoam;
            CurrentPhase = GameFlowPhase.ActiveRun;
            RunElapsedSeconds = 0f;
            CountdownRemainingSeconds = 0f;
            worldEntities?.SetCountdownHold(false);
            bridge?.ClearExternalDriverOverride();

            if (phase2Hud != null && phase2Hud.ActiveTab != Phase2HudTab.None)
                phase2Hud.OpenTab(Phase2HudTab.None);
        }

        public void ReturnToGarage()
        {
            ResolveReferences();
            CleanupAllModeEntities();
            _lapTracker = null;
            _pursuitTrackedThisRun = false;
            worldEntities?.ResetHeistRuntimeToInactive();

            ActiveMode = PlayableGameMode.FreeRoam;
            CurrentPhase = GameFlowPhase.GarageHub;
            CountdownRemainingSeconds = 0f;
            RunElapsedSeconds = 0f;
            CurrentLap = 0;
            TargetLaps = 0;
            CurrentRacePosition = 1;
            TotalRacers = 1;
            _goFlashTimer = 0f;
            ApplyBrakeHoldOverride();
        }

        public void RetryCurrentMode()
        {
            if (ActiveMode == PlayableGameMode.FreeRoam)
            {
                EnterFreeRoam();
                return;
            }

            if (!StartGameMode(ActiveMode))
                ReturnToGarage();
        }

        private void AbortCurrentRun()
        {
            double damagePct = bridge != null && bridge.Simulation != null
                ? bridge.Simulation.DamageSnapshot.OverallDamageNormalized * 100.0
                : 0.0;

            LastResult = GameModeSessionEvaluator.BuildFailureResult(
                ActiveMode,
                RunOutcomeKind.Aborted,
                "Run aborted by driver.",
                RunElapsedSeconds,
                damagePct);

            CleanupAllModeEntities();
            worldEntities?.ResetHeistRuntimeToInactive();
            EnterResultScreen();
        }

        private void SpawnEntitiesForMode(PlayableGameMode mode)
        {
            _lapTracker = null;
            _pursuitTrackedThisRun = false;
            CurrentLap = 0;
            TargetLaps = 0;
            CurrentRacePosition = 1;
            TotalRacers = 1;

            if (worldEntities == null)
                return;

            worldEntities.SetCountdownHold(true);

            switch (mode)
            {
                case PlayableGameMode.ArmoredConvoyHeist:
                    if (domainController != null)
                        domainController.StartLiveHeistMission();
                    else
                        worldEntities.StartHeistMission(withPoliceEscort: true);
                    _pursuitTrackedThisRun = worldEntities.PursuitRuntime != null && worldEntities.PursuitRuntime.IsActive;
                    break;

                case PlayableGameMode.PursuitEscape:
                    worldEntities.StartLivePursuit(3);
                    domainController?.RefreshPoliceAllocation();
                    _pursuitTrackedThisRun = true;
                    break;

                case PlayableGameMode.OfficialCircuitRace:
                case PlayableGameMode.IllegalStreetRace:
                case PlayableGameMode.BankruptcyLoanerPve:
                    const int gateCount = 8;
                    const int rivalCount = 3;
                    bool competitive = mode == PlayableGameMode.OfficialCircuitRace;

                    TargetLaps = mode == PlayableGameMode.BankruptcyLoanerPve ? 1 : 2;
                    CurrentLap = 1;

                    worldEntities.StartRaceOpponents(rivalCount, competitive);
                    worldEntities.SpawnCheckpointGates(gateCount);

                    _lapTracker = new CircuitLapTracker(gateCount, TargetLaps);
                    _racerIdScratch.Clear();
                    _racerIdScratch.Add("player");

                    IReadOnlyList<VehicleSimulation> rivals = worldEntities.GetActiveRaceRivalSimulations();
                    int actualRivals = rivals != null ? rivals.Count : 0;
                    for (int i = 0; i < actualRivals; i++)
                        _racerIdScratch.Add($"rival_{i}");

                    _lapTracker.Reset(_racerIdScratch);
                    worldEntities.HighlightCheckpointGate(_lapTracker.GetNextCheckpointIndex("player"));
                    TotalRacers = 1 + actualRivals;
                    CurrentRacePosition = 1;
                    break;
            }
        }

        private void UpdateCountdown()
        {
            CountdownRemainingSeconds -= Time.deltaTime;
            ApplyBrakeHoldOverride();

            if (CountdownRemainingSeconds <= 0f)
            {
                CountdownRemainingSeconds = 0f;
                RunElapsedSeconds = 0f;
                CurrentPhase = GameFlowPhase.ActiveRun;
                _goFlashTimer = 0.85f;
                worldEntities?.SetCountdownHold(false);
                bridge?.ClearExternalDriverOverride();
            }
        }

        private void UpdateActiveRun()
        {
            if (ActiveMode == PlayableGameMode.FreeRoam)
                return;

            RunElapsedSeconds += Time.deltaTime;

            VehicleSimulation sim = bridge.Simulation;
            VehicleDamageSnapshot dmg = sim.DamageSnapshot;
            double damagePct = dmg.OverallDamageNormalized * 100.0;

            if (worldEntities != null && worldEntities.PursuitRuntime != null && worldEntities.PursuitRuntime.IsActive)
                _pursuitTrackedThisRun = true;

            // 1. Capture-range arrest priority (POLICE-01)
            if (_pursuitTrackedThisRun &&
                worldEntities != null &&
                worldEntities.PursuitRuntime != null &&
                worldEntities.PursuitRuntime.LastOutcome == PursuitRuntimeOutcome.Arrested)
            {
                _pursuitTrackedThisRun = false;
                if (domainController != null)
                {
                    domainController.PlayerGarage.Credits = System.Math.Max(
                        0,
                        domainController.PlayerGarage.Credits - Phase2DomainSessionController.DefaultLegalFineCredits);
                }

                LastResult = GameModeSessionEvaluator.BuildPursuitOutcomeResult(
                    ActiveMode,
                    PursuitRuntimeOutcome.Arrested,
                    TotalRacers,
                    RunElapsedSeconds,
                    damagePct,
                    Phase2DomainSessionController.DefaultLegalFineCredits,
                    Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits);

                CleanupAllModeEntities();
                EnterResultScreen();
                return;
            }

            // 2. Vehicle wreck check
            if (dmg.IsWrecked)
            {
                bool pursuitWithinCapture = _pursuitTrackedThisRun &&
                    worldEntities != null &&
                    worldEntities.PursuitRuntime != null &&
                    worldEntities.PursuitRuntime.IsActive &&
                    worldEntities.NearestPoliceDistanceMeters <= worldEntities.PursuitRuntime.CaptureRadiusMeters;

                if (pursuitWithinCapture)
                {
                    domainController?.TriggerVehicleWreck(withinPoliceCaptureRange: true);
                    if (domainController != null)
                    {
                        domainController.PlayerGarage.Credits = System.Math.Max(
                            0,
                            domainController.PlayerGarage.Credits - Phase2DomainSessionController.DefaultLegalFineCredits);
                    }

                    LastResult = GameModeSessionEvaluator.BuildPursuitOutcomeResult(
                        ActiveMode,
                        PursuitRuntimeOutcome.Arrested,
                        TotalRacers,
                        RunElapsedSeconds,
                        damagePct,
                        Phase2DomainSessionController.DefaultLegalFineCredits,
                        Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits);
                }
                else
                {
                    domainController?.TriggerVehicleWreck(withinPoliceCaptureRange: false);
                    LastResult = GameModeSessionEvaluator.BuildFailureResult(
                        ActiveMode,
                        RunOutcomeKind.Wrecked,
                        "Your vehicle was totaled and towed to the garage.",
                        RunElapsedSeconds,
                        damagePct);
                }

                _pursuitTrackedThisRun = false;
                CleanupAllModeEntities();
                EnterResultScreen();
                return;
            }

            // 3. Mode-specific win/lose evaluation
            if (ActiveMode == PlayableGameMode.ArmoredConvoyHeist)
            {
                if (worldEntities != null && worldEntities.HeistRuntime != null)
                {
                    if (worldEntities.HeistRuntime.Status == HeistMissionStatus.Completed)
                    {
                        int reward = worldEntities.HeistRuntime.RewardCredits;
                        LastResult = GameModeSessionEvaluator.BuildHeistSuccessResult(RunElapsedSeconds, damagePct, reward);
                        CleanupAllModeEntities();
                        EnterResultScreen();
                        return;
                    }

                    if (RunElapsedSeconds >= (float)GameModeSessionEvaluator.DefaultHeistTimeLimitSeconds)
                    {
                        worldEntities.AbortHeistMission();
                        LastResult = GameModeSessionEvaluator.BuildFailureResult(
                            ActiveMode,
                            RunOutcomeKind.TimeUp,
                            "120s time limit expired before the armored convoy was immobilized.",
                            RunElapsedSeconds,
                            damagePct);
                        CleanupAllModeEntities();
                        EnterResultScreen();
                        return;
                    }
                }
            }
            else if (ActiveMode == PlayableGameMode.PursuitEscape)
            {
                if (_pursuitTrackedThisRun &&
                    worldEntities != null &&
                    worldEntities.PursuitRuntime != null &&
                    worldEntities.PursuitRuntime.LastOutcome == PursuitRuntimeOutcome.Escaped)
                {
                    _pursuitTrackedThisRun = false;
                    if (domainController != null)
                        domainController.PlayerGarage.Credits += GameModeSessionEvaluator.DefaultPursuitEscapeRewardCredits;

                    LastResult = GameModeSessionEvaluator.BuildPursuitOutcomeResult(
                        ActiveMode,
                        PursuitRuntimeOutcome.Escaped,
                        1,
                        RunElapsedSeconds,
                        damagePct);

                    CleanupAllModeEntities();
                    EnterResultScreen();
                    return;
                }
            }
            else if (IsRaceMode(ActiveMode) && _lapTracker != null)
            {
                _lapTracker.UpdateRacer("player", sim.CurrentState.Position);

                IReadOnlyList<VehicleSimulation> rivals = worldEntities != null
                    ? worldEntities.GetActiveRaceRivalSimulations()
                    : null;
                int rivalCount = rivals != null ? rivals.Count : 0;
                for (int i = 0; i < rivalCount; i++)
                    _lapTracker.UpdateRacer($"rival_{i}", rivals[i].CurrentState.Position);

                int completedLaps = _lapTracker.GetCompletedLaps("player");
                CurrentLap = Mathf.Clamp(completedLaps + 1, 1, Mathf.Max(1, TargetLaps));
                CurrentRacePosition = _lapTracker.GetPosition("player");
                TotalRacers = 1 + rivalCount;

                worldEntities?.HighlightCheckpointGate(_lapTracker.GetNextCheckpointIndex("player"));

                if (_lapTracker.HasFinished("player"))
                {
                    bool pursuitContinues = ActiveMode == PlayableGameMode.IllegalStreetRace &&
                        domainController != null &&
                        domainController.PursuitActive;

                    bool awardedRelief = false;
                    if (ActiveMode == PlayableGameMode.BankruptcyLoanerPve)
                    {
                        OwnedVehicleRecord relief = domainController != null
                            ? domainController.CompleteFreeLoanerPveRun()
                            : null;
                        awardedRelief = relief != null;
                    }
                    else
                    {
                        domainController?.FinishActiveRace(CurrentRacePosition);
                        int reward = GameModeSessionEvaluator.ComputeRaceRewardCredits(CurrentRacePosition);
                        if (domainController != null)
                            domainController.PlayerGarage.Credits += reward;
                    }

                    LastResult = GameModeSessionEvaluator.BuildRaceFinishResult(
                        ActiveMode,
                        CurrentRacePosition,
                        TotalRacers,
                        RunElapsedSeconds,
                        damagePct,
                        pursuitContinuesPostFinish: pursuitContinues,
                        awardedReliefGrant: awardedRelief);

                    CleanupAllModeEntities(stopPursuit: !pursuitContinues);
                    EnterResultScreen();
                }
            }
        }

        private void EnterResultScreen()
        {
            CurrentPhase = GameFlowPhase.ResultScreen;
            ApplyBrakeHoldOverride();
            domainController?.SaveGarageSnapshot();
        }

        private void CleanupAllModeEntities(bool stopPursuit = true)
        {
            worldEntities?.SetCountdownHold(false);
            worldEntities?.ClearRaceOpponents();
            worldEntities?.ClearCheckpointGates();
            worldEntities?.SetCivilianTrafficEnabled(false); // U-05: civilian traffic is Free Roam only

            if (worldEntities != null && worldEntities.HeistRuntime != null &&
                worldEntities.HeistRuntime.Status == HeistMissionStatus.InProgress)
            {
                worldEntities.AbortHeistMission();
            }

            if (stopPursuit)
            {
                if (domainController != null && domainController.PursuitActive)
                    domainController.StopLiveAiPursuit();
                else
                    worldEntities?.StopLivePursuit();
            }
        }

        private void ApplyBrakeHoldOverride()
        {
            if (bridge == null)
                return;

            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride
            {
                Active = true,
                Throttle = 0f,
                Brake = 1f,
                Steer = 0f,
                Handbrake = 1f,
                Nitrous = false
            });
        }

        private void ResolveReferences()
        {
            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();
            if (domainController == null)
                domainController = GetComponent<Phase2DomainSessionController>();
            if (worldEntities == null)
                worldEntities = GetComponent<Phase2WorldEntitiesController>();
            if (gadgetController == null)
                gadgetController = GetComponent<VehicleGadgetController>();
            if (playerDamageVisuals == null)
                playerDamageVisuals = GetComponent<VehicleDamageVisualController>();
            if (telemetryHud == null)
                telemetryHud = GetComponent<TelemetryDebugHudAndExporter>();
            if (phase2Hud == null)
                phase2Hud = GetComponent<Phase2HudOverlay>();
            if (_autopilot == null)
                _autopilot = GetComponent<PrototypeTrackAutopilot>();
        }

        private static bool IsRaceMode(PlayableGameMode mode) =>
            mode == PlayableGameMode.OfficialCircuitRace ||
            mode == PlayableGameMode.IllegalStreetRace ||
            mode == PlayableGameMode.BankruptcyLoanerPve;

        private void EnsureStyles()
        {
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }

            if (_cardBgTex == null)
            {
                _cardBgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _cardBgTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.11f, 0.92f));
                _cardBgTex.Apply();
            }

            if (_panelInnerTex == null)
            {
                _panelInnerTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _panelInnerTex.SetPixel(0, 0, new Color(0.09f, 0.12f, 0.18f, 0.92f));
                _panelInnerTex.Apply();
            }

            if (_cardStyle == null)
            {
                _cardStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = _cardBgTex, textColor = Color.white },
                    padding = new RectOffset(14, 14, 12, 12)
                };
            }

            if (_innerBoxStyle == null)
            {
                _innerBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = _panelInnerTex, textColor = Color.white },
                    padding = new RectOffset(10, 10, 8, 8)
                };
            }

            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            if (_sectionStyle == null)
            {
                _sectionStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.85f, 0.92f, 1.0f) }
                };
            }

            if (_badgeStyle == null)
            {
                _badgeStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            if (_bodyStyle == null)
            {
                _bodyStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    wordWrap = true,
                    normal = { textColor = new Color(0.84f, 0.88f, 0.94f) }
                };
            }

            if (_countdownNumStyle == null)
            {
                _countdownNumStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 42,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(1.0f, 0.84f, 0.16f) }
                };
            }

            if (_resultHeadlineStyle == null)
            {
                _resultHeadlineStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 26,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white }
                };
            }

            if (_modeButtonStyle == null)
            {
                _modeButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold
                };
            }
        }

        private void OnGUI()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            EnsureStyles();
            CultureInfo inv = CultureInfo.InvariantCulture;

            switch (CurrentPhase)
            {
                case GameFlowPhase.GarageHub:
                    if (phase2Hud == null || phase2Hud.ActiveTab == Phase2HudTab.None)
                        DrawGarageHubScreen(inv);
                    break;

                case GameFlowPhase.Countdown:
                    DrawCountdownOverlay(inv);
                    break;

                case GameFlowPhase.ActiveRun:
                    if (phase2Hud == null || phase2Hud.ActiveTab == Phase2HudTab.None)
                        DrawActiveRunBanner(inv);
                    if (_goFlashTimer > 0f)
                        DrawGoBanner();
                    break;

                case GameFlowPhase.ResultScreen:
                    if (phase2Hud == null || phase2Hud.ActiveTab == Phase2HudTab.None)
                        DrawResultScreen(inv);
                    break;
            }
        }

        private Rect ComputeCenteredCardRect(float maxWidth, float topY, float height, bool reserveRightCluster)
        {
            float w;
            float x;
            if (Screen.width >= 1200f)
            {
                float leftClear = 276f;
                float rightClear = reserveRightCluster ? Screen.width - 376f : Screen.width - 320f;
                float gap = Mathf.Max(320f, rightClear - leftClear);
                w = Mathf.Min(maxWidth, gap);
                x = leftClear + (gap - w) * 0.5f;
            }
            else
            {
                w = Mathf.Min(maxWidth, Screen.width - 32f);
                x = (Screen.width - w) * 0.5f;
            }

            float clampedH = Mathf.Min(height, Screen.height - topY - 14f);
            return new Rect(x, topY, w, clampedH);
        }

        private void DrawGarageHubScreen(CultureInfo inv)
        {
            Rect area = ComputeCenteredCardRect(maxWidth: 600f, topY: 58f, height: 640f, reserveRightCluster: true);
            GUILayout.BeginArea(area, _cardStyle);

            GUILayout.Label("BLACKTOP SYNDICATE — GARAGE HUB", _titleStyle);

            VehicleSimulation sim = bridge.Simulation;
            VehicleDamageSnapshot dmg = sim.DamageSnapshot;
            double maxWearPct = System.Math.Max(
                System.Math.Max(sim.CurrentState.FrontLeft.WearNormalized, sim.CurrentState.FrontRight.WearNormalized),
                System.Math.Max(sim.CurrentState.RearLeft.WearNormalized, sim.CurrentState.RearRight.WearNormalized)) * 100.0;
            double structuralPct = dmg.OverallDamageNormalized * 100.0;

            if (domainController != null)
            {
                PlayerGarageState garage = domainController.PlayerGarage;
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Credits: {0} Cr  |  Notoriety: {1:F0}  |  Ins Risk: {2:F1} ({3})  |  Operable: {4}/{5}",
                        garage.Credits,
                        domainController.PlayerNotoriety.StreetNotoriety,
                        domainController.AccountRisk.InsuranceRiskScore,
                        domainController.AccountRisk.RiskTier,
                        garage.OperableOwnedVehicleCount,
                        garage.Vehicles.Count),
                    _badgeStyle);
            }

            GUILayout.Label(
                string.Format(
                    inv,
                    "Active Car: {0}  |  Damage: {1:F1}%  |  Max Tire Wear: {2:F1}%  |  Profile: {3}",
                    sim.Spec.DisplayName,
                    structuralPct,
                    maxWearPct,
                    sim.ActiveProfile.ProfileId),
                _bodyStyle);

            // U-01 test-drive vehicle switcher (roster of 4: FWD / RWD / AWD / RWD). Ownership is unchanged (U-02).
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("< Prev Car", GUILayout.Width(96f), GUILayout.Height(24f)))
                bridge.CycleRosterVehicle(-1);
            VehicleRosterEntry rosterEntry = bridge.ActiveRosterEntry;
            GUILayout.Label(
                rosterEntry != null
                    ? string.Format(inv, "Test Drive: {0} [{1}]  {2:N0} Cr", rosterEntry.DisplayName, rosterEntry.Drivetrain, rosterEntry.BaseValueCredits)
                    : "Test Drive: " + sim.Spec.DisplayName,
                _bodyStyle);
            if (GUILayout.Button("Next Car > [C]", GUILayout.Width(110f), GUILayout.Height(24f)))
                bridge.CycleRosterVehicle(1);
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_garageMessage))
            {
                Color prev = GUI.color;
                GUI.color = new Color(1.0f, 0.48f, 0.28f);
                GUILayout.Label(_garageMessage, _badgeStyle);
                GUI.color = prev;
            }

            GUILayout.Space(4f);
            _garageScroll = GUILayout.BeginScrollView(_garageScroll);

            // Garage recovery & maintenance quick bar
            if (domainController != null)
            {
                DrawGarageQuickMaintenance(inv);
                GUILayout.Space(6f);
            }

            GUILayout.Label("SELECT OPERATION / MODE", _sectionStyle);
            GUILayout.Space(2f);

            DrawModeCard(
                "Armored Convoy Heist (HEIST-01)",
                "Stop the Armored Convoy Van (<=12 km/h for 2.5 s or >=85% damage) within 120 s. Police escort active. Reward: +3,500 Cr.",
                "START HEIST",
                new Color(1.0f, 0.78f, 0.22f),
                () => StartGameMode(PlayableGameMode.ArmoredConvoyHeist));

            DrawModeCard(
                "Official Circuit Race — 2 Laps (RACE-01)",
                "2-Lap Ring Circuit vs 3 Rivals on COMPETITIVE profile. Requires Scrutineering PASS (0 gadgets, <=35% dmg, <=70% tire wear). 1st: +2,500 Cr.",
                "START OFFICIAL RACE",
                new Color(0.32f, 0.88f, 1.0f),
                () => StartGameMode(PlayableGameMode.OfficialCircuitRace));

            DrawModeCard(
                "Illegal Street Race — 2 Laps (RACE-02)",
                "2-Lap Ring Circuit vs 3 Rivals on STREET_ACTION profile. Tactical gadgets allowed. 1st: +2,500 Cr.",
                "START STREET RACE",
                new Color(0.98f, 0.50f, 0.24f),
                () => StartGameMode(PlayableGameMode.IllegalStreetRace));

            DrawModeCard(
                "Police Pursuit Escape (POLICE-01/02)",
                "Evade 3 Police Interceptors (>95 m for 8.0 s) to win +1,500 Cr & +25 Notoriety. Wrecking within 28 m results in arrest & impound!",
                "START PURSUIT ESCAPE",
                new Color(0.45f, 0.72f, 1.0f),
                () => StartGameMode(PlayableGameMode.PursuitEscape));

            bool canLoaner = domainController != null && domainController.PlayerGarage.OperableOwnedVehicleCount == 0;
            DrawModeCard(
                "Bankruptcy Free Loaner PvE — 1 Lap (VEHICLE-01)",
                canLoaner
                    ? "0 Operable Cars! Complete 1 lap with Free Stock Loaner to win a ReliefGrant vehicle."
                    : "Unlocks automatically when 0 operable owned vehicles remain.",
                canLoaner ? "START FREE LOANER PVE" : "LOCKED (CAR OK)",
                canLoaner ? new Color(0.35f, 0.96f, 0.55f) : new Color(0.55f, 0.58f, 0.64f),
                () => StartGameMode(PlayableGameMode.BankruptcyLoanerPve));

            DrawModeCard(
                "Proving Ground Free Roam",
                "Open driving, jump ramp testing, tactical gadgets, and live telemetry export.",
                "ENTER FREE ROAM",
                new Color(0.75f, 0.86f, 0.96f),
                EnterFreeRoam);

            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Scrutineering Check", GUILayout.Height(24f)) && domainController != null)
            {
                ScrutineeringResult sr = domainController.RunOfficialScrutineeringCheck();
                _garageMessage = sr != null && sr.Passed
                    ? "Scrutineering PASSED — Eligible for Official Circuit Race."
                    : (sr != null && sr.FailureReasons.Count > 0 ? "Scrutineering FAILED: " + string.Join(" | ", sr.FailureReasons) : "Scrutineering failed.");
            }
            if (phase2Hud != null && GUILayout.Button("Gadgets [F6]", GUILayout.Height(24f)))
                phase2Hud.OpenTab(Phase2HudTab.Gadgets);
            if (phase2Hud != null && GUILayout.Button("Garage / Ins [F5]", GUILayout.Height(24f)))
            {
                phase2Hud.SetDomainSubTab(Phase2DomainSubTab.Garage);
                phase2Hud.OpenTab(Phase2HudTab.Domain);
            }
            if (phase2Hud != null && GUILayout.Button("Parts Shop", GUILayout.Height(24f)))
            {
                phase2Hud.SetDomainSubTab(Phase2DomainSubTab.PartsShop);
                phase2Hud.OpenTab(Phase2HudTab.Domain);
            }
            if (phase2Hud != null && GUILayout.Button("Diagnosis [F4]", GUILayout.Height(24f)))
                phase2Hud.OpenTab(Phase2HudTab.Engineer);
            GUILayout.EndHorizontal();

            // U-02: loadout that scrutineering evaluates (tier cap / gadget rack ban)
            if (domainController != null)
            {
                PartLoadoutSummary loadout = domainController.ActiveLoadoutSummary;
                GUILayout.Label(
                    string.Format(inv, "Inspection loadout: {0} aftermarket | Highest Tier {1} | Gadget Rack {2} | {3:+0.0;-0.0;0} kg{4}",
                        loadout.AftermarketPartCount,
                        loadout.HighestPartTier,
                        loadout.HasTacticalGadgetHardware ? "INSTALLED (banned)" : "none",
                        loadout.TotalAddedMassKg,
                        bridge.IsOwnedLoadoutActive ? string.Empty : "  (test-drive car: owned parts inactive)"),
                    _bodyStyle);
            }

            GUILayout.EndArea();
        }

        private void DrawGarageQuickMaintenance(CultureInfo inv)
        {
            PlayerGarageState garage = domainController.PlayerGarage;
            bool drewAnyAction = false;

            for (int i = 0; i < garage.Vehicles.Count; i++)
            {
                OwnedVehicleRecord v = garage.Vehicles[i];
                if (v.Status == VehicleOperabilityStatus.Operable)
                    continue;

                if (!drewAnyAction)
                {
                    GUILayout.BeginVertical(_innerBoxStyle);
                    GUILayout.Label("GARAGE RECOVERY REQUIRED", _badgeStyle);
                    drewAnyAction = true;
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format(inv, "{0} ({1})", v.VehicleId, v.Status), _bodyStyle);

                if (v.Status == VehicleOperabilityStatus.Impounded)
                {
                    if (GUILayout.Button(string.Format(inv, "Release ({0} Cr)", Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits), GUILayout.Width(145f), GUILayout.Height(22f)))
                    {
                        bool released = domainController.ReleaseImpoundedVehicle(v.VehicleId);
                        _garageMessage = released
                            ? $"Released {v.VehicleId} from impound (now DisabledTowed — repair below)."
                            : "Cannot release impounded vehicle (insufficient credits).";
                        if (released)
                            domainController.SaveGarageSnapshot();
                    }
                }
                else if (v.Status == VehicleOperabilityStatus.DisabledTowed)
                {
                    if (GUILayout.Button(string.Format(inv, "Repair ({0} Cr)", v.RepairCostCredits), GUILayout.Width(145f), GUILayout.Height(22f)))
                    {
                        bool repaired = domainController.RepairVehicle(v.VehicleId);
                        if (repaired)
                        {
                            playerDamageVisuals?.ResetDamageVisuals();
                            domainController.SaveGarageSnapshot();
                            _garageMessage = $"Repaired {v.VehicleId} to 100% operable condition.";
                        }
                        else
                        {
                            _garageMessage = "Repair failed (insufficient credits).";
                        }
                    }
                }

                GUILayout.EndHorizontal();
            }

            if (drewAnyAction)
                GUILayout.EndVertical();
        }

        private void DrawModeCard(string title, string description, string buttonText, Color accent, Action onStart)
        {
            GUILayout.BeginVertical(_innerBoxStyle);
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical();
            Color prev = GUI.color;
            GUI.color = accent;
            GUILayout.Label(title, _badgeStyle);
            GUI.color = prev;
            GUILayout.Label(description, _bodyStyle);
            GUILayout.EndVertical();

            GUI.color = accent;
            if (GUILayout.Button(buttonText, _modeButtonStyle, GUILayout.Width(170f), GUILayout.Height(36f)))
                onStart?.Invoke();
            GUI.color = prev;

            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(4f);
        }

        private void DrawCountdownOverlay(CultureInfo inv)
        {
            const float w = 300f;
            const float h = 112f;
            float x = (Screen.width - w) * 0.5f;
            float y = 84f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            GUILayout.Label(ModeDisplayName(ActiveMode), _badgeStyle);
            int num = Mathf.Clamp(Mathf.CeilToInt(CountdownRemainingSeconds), 1, 3);
            GUILayout.Label(num.ToString(inv), _countdownNumStyle);
            GUILayout.Label("BRAKES HELD — GET READY", _bodyStyle);
            GUILayout.EndArea();
        }

        private void DrawGoBanner()
        {
            const float w = 160f;
            const float h = 54f;
            float x = (Screen.width - w) * 0.5f;
            float y = 148f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, _cardStyle);
            Color prev = GUI.color;
            GUI.color = new Color(0.28f, 0.98f, 0.48f);
            GUI.Label(new Rect(x, y + 6f, w, 42f), "GO!", _resultHeadlineStyle);
            GUI.color = prev;
        }

        private void DrawActiveRunBanner(CultureInfo inv)
        {
            float w;
            float x;
            if (Screen.width >= 1200f)
            {
                float leftClear = 508f;
                float rightClear = Screen.width - 320f;
                float gap = Mathf.Max(280f, rightClear - leftClear);
                w = Mathf.Min(440f, gap);
                x = leftClear + (gap - w) * 0.5f;
            }
            else
            {
                w = Mathf.Min(420f, Screen.width - 32f);
                x = (Screen.width - w) * 0.5f;
            }

            bool isFreeRoam = ActiveMode == PlayableGameMode.FreeRoam;
            float h = isFreeRoam ? 42f : 68f;
            const float y = 84f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            GUILayout.BeginHorizontal();

            if (isFreeRoam)
            {
                GUILayout.Label(string.Format(inv, "FREE ROAM  |  {0:F1} s", RunElapsedSeconds), _badgeStyle);
                if (GUILayout.Button("Garage [Esc]", GUILayout.Width(104f), GUILayout.Height(24f)))
                    ReturnToGarage();
            }
            else
            {
                GUILayout.BeginVertical();
                GUILayout.Label(BuildActiveHeadline(inv), _badgeStyle);
                GUILayout.Label(BuildActiveObjectiveLine(inv), _bodyStyle);
                GUILayout.EndVertical();

                if (GUILayout.Button("Abort [Esc]", GUILayout.Width(84f), GUILayout.Height(26f)))
                    AbortCurrentRun();
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private string BuildActiveHeadline(CultureInfo inv)
        {
            switch (ActiveMode)
            {
                case PlayableGameMode.OfficialCircuitRace:
                case PlayableGameMode.IllegalStreetRace:
                case PlayableGameMode.BankruptcyLoanerPve:
                    return string.Format(
                        inv,
                        "{0}  |  LAP {1}/{2}  |  P{3}/{4}  |  {5:F1} s",
                        ModeShortName(ActiveMode),
                        CurrentLap,
                        TargetLaps,
                        CurrentRacePosition,
                        TotalRacers,
                        RunElapsedSeconds);

                case PlayableGameMode.ArmoredConvoyHeist:
                    float rem = Mathf.Max(0f, (float)GameModeSessionEvaluator.DefaultHeistTimeLimitSeconds - RunElapsedSeconds);
                    double convoyKph = worldEntities != null && worldEntities.HeistRuntime != null
                        ? worldEntities.HeistRuntime.LastTargetSpeedKph
                        : 0.0;
                    return string.Format(
                        inv,
                        "CONVOY HEIST  |  TIME {0:F1} s  |  TARGET {1:F0} km/h",
                        rem,
                        convoyKph);

                case PlayableGameMode.PursuitEscape:
                    double escPct = worldEntities != null ? worldEntities.EscapeProgressNormalized * 100.0 : 0.0;
                    int units = worldEntities != null ? worldEntities.ActivePoliceCount : 0;
                    return string.Format(
                        inv,
                        "PURSUIT ESCAPE  |  {0:F1} s  |  UNITS {1}  |  ESCAPE {2:F0}%",
                        RunElapsedSeconds,
                        units,
                        escPct);

                default:
                    return ModeDisplayName(ActiveMode);
            }
        }

        private string BuildActiveObjectiveLine(CultureInfo inv)
        {
            string objNav = BuildObjectiveNavText(inv);

            if (ActiveMode == PlayableGameMode.ArmoredConvoyHeist && worldEntities != null && worldEntities.HeistRuntime != null)
            {
                HeistMissionRuntime h = worldEntities.HeistRuntime;
                return string.Format(
                    inv,
                    "{0}  |  Hold {1:F1}/{2:F1} s  |  Convoy Dmg {3:F0}%",
                    objNav,
                    h.ImmobilizeHoldProgressSeconds,
                    h.RequiredHoldSeconds,
                    h.LastTargetDamageNormalized * 100.0);
            }

            if (ActiveMode == PlayableGameMode.PursuitEscape && worldEntities != null)
            {
                double nearest = worldEntities.NearestPoliceDistanceMeters;
                string distTxt = double.IsInfinity(nearest) || double.IsNaN(nearest)
                    ? "--"
                    : string.Format(inv, "{0:F0} m", nearest);
                return string.Format(inv, "Nearest Cruiser: {0}  |  Break >95 m for 8.0 s", distTxt);
            }

            return objNav;
        }

        private string BuildObjectiveNavText(CultureInfo inv)
        {
            if (worldEntities == null || string.IsNullOrEmpty(worldEntities.ActiveObjectiveLabel) || bridge == null || bridge.Simulation == null)
                return "Follow the 210 m ring circuit";

            Vector3 playerPos = bridge.Simulation.CurrentState.Position.ToUnity();
            Vector3 playerFwd = bridge.Simulation.CurrentState.Orientation.Forward.ToUnity();
            Vector3 toTarget = worldEntities.ActiveObjectiveWorldPosition - playerPos;
            toTarget.y = 0f;
            playerFwd.y = 0f;

            float dist = toTarget.magnitude;
            string dirArrow = "^";
            if (toTarget.sqrMagnitude > 1e-3f && playerFwd.sqrMagnitude > 1e-3f)
            {
                float signed = Vector3.SignedAngle(playerFwd.normalized, toTarget.normalized, Vector3.up);
                if (signed < -22f)
                    dirArrow = "<-";
                else if (signed > 22f)
                    dirArrow = "->";
            }

            return string.Format(inv, "Target: {0} ({1:F0} m {2})", worldEntities.ActiveObjectiveLabel, dist, dirArrow);
        }

        private void DrawResultScreen(CultureInfo inv)
        {
            if (LastResult == null)
                return;

            Rect area = ComputeCenteredCardRect(maxWidth: 540f, topY: 90f, height: 370f, reserveRightCluster: true);
            GUILayout.BeginArea(area, _cardStyle);

            Color prev = GUI.color;
            GUI.color = LastResult.IsWin
                ? new Color(0.32f, 0.96f, 0.52f)
                : new Color(1.0f, 0.34f, 0.26f);
            GUILayout.Label(LastResult.Headline, _resultHeadlineStyle);
            GUI.color = prev;

            GUILayout.Label(ModeDisplayName(LastResult.Mode), _sectionStyle);
            GUILayout.Space(4f);
            GUILayout.Label(LastResult.Details, _bodyStyle);
            GUILayout.Space(8f);

            GUILayout.BeginVertical(_innerBoxStyle);
            GUILayout.Label(
                string.Format(inv, "Elapsed Time: {0:F1} s   |   Final Damage: {1:F0}%", LastResult.ElapsedSeconds, LastResult.FinalDamagePercent),
                _badgeStyle);

            if (IsRaceMode(LastResult.Mode) && LastResult.FinalPosition > 0)
            {
                GUILayout.Label(
                    string.Format(inv, "Finish Position: P{0} / {1}", LastResult.FinalPosition, LastResult.TotalRacers),
                    _badgeStyle);
            }

            int garageCredits = domainController != null ? domainController.PlayerGarage.Credits : 0;
            GUILayout.Label(
                string.Format(inv, "Credits Delta: {0:+#;-#;0} Cr   |   Garage Balance: {1} Cr", LastResult.CreditsDelta, garageCredits),
                _badgeStyle);

            if (System.Math.Abs(LastResult.NotorietyDelta) > 0.01)
            {
                double totalNoto = domainController != null ? domainController.PlayerNotoriety.StreetNotoriety : 0.0;
                GUILayout.Label(
                    string.Format(inv, "Notoriety Delta: {0:+0.#;-0.#;0}   |   Total Notoriety: {1:F0}", LastResult.NotorietyDelta, totalNoto),
                    _badgeStyle);
            }

            if (LastResult.VehicleImpounded)
            {
                GUI.color = new Color(1.0f, 0.42f, 0.28f);
                GUILayout.Label("STATUS: VEHICLE IMPOUNDED (Release in Garage Hub)", _badgeStyle);
                GUI.color = prev;
            }
            if (LastResult.AwardedReliefGrant)
            {
                GUI.color = new Color(0.35f, 0.96f, 0.55f);
                GUILayout.Label("RELIEF GRANT VEHICLE AWARDED TO GARAGE!", _badgeStyle);
                GUI.color = prev;
            }
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();

            GUILayout.BeginHorizontal();
            GUI.color = new Color(0.32f, 0.88f, 1.0f);
            if (GUILayout.Button("PLAY AGAIN", _modeButtonStyle, GUILayout.Height(36f)))
                RetryCurrentMode();
            GUI.color = new Color(0.86f, 0.90f, 0.96f);
            if (GUILayout.Button("BACK TO GARAGE", _modeButtonStyle, GUILayout.Height(36f)))
                ReturnToGarage();
            GUI.color = prev;
            GUILayout.EndHorizontal();

            // U-03: diagnostics menu from the result screen (free NPC / credit comparison report / paid AI disabled)
            if (phase2Hud != null && GUILayout.Button("ENGINEER DIAGNOSIS [F4]  (Free NPC · Comparison Report · Paid AI off)", GUILayout.Height(26f)))
                phase2Hud.OpenTab(Phase2HudTab.Engineer);

            GUILayout.EndArea();
        }

        private static string ModeDisplayName(PlayableGameMode mode)
        {
            switch (mode)
            {
                case PlayableGameMode.ArmoredConvoyHeist: return "ARMORED CONVOY HEIST";
                case PlayableGameMode.OfficialCircuitRace: return "OFFICIAL CIRCUIT RACE";
                case PlayableGameMode.IllegalStreetRace: return "ILLEGAL STREET RACE";
                case PlayableGameMode.PursuitEscape: return "POLICE PURSUIT ESCAPE";
                case PlayableGameMode.BankruptcyLoanerPve: return "FREE LOANER PVE RACE";
                default: return "FREE ROAM";
            }
        }

        private static string ModeShortName(PlayableGameMode mode)
        {
            switch (mode)
            {
                case PlayableGameMode.OfficialCircuitRace: return "OFFICIAL RACE";
                case PlayableGameMode.IllegalStreetRace: return "STREET RACE";
                case PlayableGameMode.BankruptcyLoanerPve: return "LOANER PVE";
                default: return ModeDisplayName(mode);
            }
        }
    }
}
