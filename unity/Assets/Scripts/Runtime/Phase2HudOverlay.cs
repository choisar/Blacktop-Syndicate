using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Blacktop.Core.Diagnostics;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Telemetry;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    public enum Phase2HudTab
    {
        None = 0,
        Engineer = 1,
        Domain = 2,
        Gadgets = 3
    }

    public enum Phase2DomainSubTab
    {
        Police = 0,
        Insurance = 1,
        Garage = 2,
        FactLog = 3
    }

    /// <summary>
    /// Unified Phase 2 HUD overlay:
    /// - Bottom-left Phase 2 Dock (Gadgets, Notoriety, Insurance Risk, Credits, F4/F5/F6 buttons)
    /// - Top-center dynamic Pursuit / Active Tether Status Strip
    /// - Centered scrollable drawer:
    ///   [F4] Free Deterministic NPC Engineer Diagnostics &amp; Stint Comparison (AI-01)
    ///   [F5] Police Pursuit Allocation, Insurance Risk/Claims &amp; Garage/ReliefGrant (POLICE/INS/VEHICLE)
    ///   [F6] Tactical Gadgets Loadout &amp; Tether Telemetry (PHYS-01)
    /// </summary>
    public sealed class Phase2HudOverlay : MonoBehaviour
    {
        public VehicleSimulationBridge bridge;
        public VehicleGadgetController gadgetController;
        public Phase2DomainSessionController domainController;

        private Phase2HudTab _activeTab = Phase2HudTab.None;
        private Phase2DomainSubTab _domainSubTab = Phase2DomainSubTab.Police;
        private Vector2 _drawerScroll;

        private PlayerObservableTelemetryBundle _baselineBundle;
        private string _baselineLabel;
        private NpcEngineerDiagnosisReport _latestDiagnosis;
        private StandardizedComparisonReport _latestComparison;
        private string _exportNote = string.Empty;
        private int _diagRunIndex;

        private Texture2D _cardBgTex;
        private Texture2D _whiteTex;
        private GUIStyle _cardStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _smallStyle;

        public Phase2HudTab ActiveTab => _activeTab;
        public NpcEngineerDiagnosisReport LatestDiagnosis => _latestDiagnosis;
        public StandardizedComparisonReport LatestComparison => _latestComparison;

        public void SetActiveTab(Phase2HudTab tab)
        {
            _activeTab = _activeTab == tab ? Phase2HudTab.None : tab;
            _drawerScroll = Vector2.zero;
        }

        public void OpenTab(Phase2HudTab tab)
        {
            _activeTab = tab;
            _drawerScroll = Vector2.zero;
        }

        public void SetDomainSubTab(Phase2DomainSubTab subTab)
        {
            _domainSubTab = subTab;
            _drawerScroll = Vector2.zero;
        }

        public NpcEngineerDiagnosisReport RunLiveDiagnosis()
        {
            if (bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return null;

            PlayerObservableTelemetryBundle bundle = CaptureCurrentBundle();
            _latestDiagnosis = NpcEngineerDiagnosticEngine.Analyze(bundle);
            if (_baselineBundle != null)
                _latestComparison = StandardizedTelemetryReportBuilder.Compare(_baselineBundle, bundle, _baselineLabel, $"Current #{_diagRunIndex}");
            return _latestDiagnosis;
        }

        public void SaveBaselineStint()
        {
            if (bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return;

            _baselineBundle = CaptureCurrentBundle();
            _baselineLabel = $"{bridge.Simulation.ActiveProfile.ProfileId} #{_diagRunIndex}";
            _latestComparison = null;
        }

        public StandardizedComparisonReport CompareWithBaseline()
        {
            if (_baselineBundle == null || bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return null;

            PlayerObservableTelemetryBundle candidate = CaptureCurrentBundle();
            _latestComparison = StandardizedTelemetryReportBuilder.Compare(
                _baselineBundle,
                candidate,
                _baselineLabel,
                $"{bridge.Simulation.ActiveProfile.ProfileId} #{_diagRunIndex}");
            return _latestComparison;
        }

        private PlayerObservableTelemetryBundle CaptureCurrentBundle()
        {
            _diagRunIndex++;
            TelemetrySessionContext ctx = new TelemetrySessionContext(
                sessionId: "unity_phase2_live",
                runId: $"diag_{_diagRunIndex:D3}",
                mode: bridge.IsStreetActionActive ? "street_action_track" : "competitive_track",
                vehiclePreset: bridge.Simulation.Spec.VehicleId);
            return bridge.TelemetryRecorder.BuildBundle(bridge.Simulation, ctx);
        }

        private void Awake()
        {
            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();
            if (gadgetController == null)
                gadgetController = GetComponent<VehicleGadgetController>();
            if (domainController == null)
                domainController = GetComponent<Phase2DomainSessionController>();
        }

        private void OnDestroy()
        {
            if (_cardBgTex != null)
                Destroy(_cardBgTex);
            if (_whiteTex != null)
                Destroy(_whiteTex);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F4))
                SetActiveTab(Phase2HudTab.Engineer);
            if (Input.GetKeyDown(KeyCode.F5))
                SetActiveTab(Phase2HudTab.Domain);
            if (Input.GetKeyDown(KeyCode.F6))
                SetActiveTab(Phase2HudTab.Gadgets);
        }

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
                _cardBgTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.11f, 0.88f));
                _cardBgTex.Apply();
            }

            if (_cardStyle == null)
            {
                _cardStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = _cardBgTex, textColor = Color.white },
                    padding = new RectOffset(10, 10, 8, 8)
                };
            }

            if (_headerStyle == null)
            {
                _headerStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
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

            if (_smallStyle == null)
            {
                _smallStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    wordWrap = true,
                    normal = { textColor = new Color(0.86f, 0.90f, 0.96f) }
                };
            }
        }

        private void OnGUI()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            EnsureStyles();
            CultureInfo inv = CultureInfo.InvariantCulture;

            DrawBottomLeftDock(inv);
            DrawTopCenterDynamicStrip(inv);

            if (_activeTab != Phase2HudTab.None)
                DrawCenteredDrawer(inv);
        }

        private void DrawBottomLeftDock(CultureInfo inv)
        {
            const float w = 418f;
            const float h = 104f;
            float x = 14f;
            float y = Screen.height - h - 14f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);

            VehicleSetup setup = bridge.Simulation.Setup;
            bool tacticalOk = gadgetController != null && gadgetController.IsTacticalAllowed;
            string harpoonTxt = !tacticalOk
                ? "LOCKED"
                : (gadgetController.IsHarpoonBroken ? "SNAPPED" : (gadgetController.IsHarpoonActive ? "LATCHED" : "RDY"));
            string winchTxt = !tacticalOk
                ? "LOCKED"
                : (gadgetController.IsWinchActive ? "REELING" : "RDY");

            GUILayout.Label(
                string.Format(
                    inv,
                    "PHASE 2 DOCK | [G] Harpoon: {0}  [H] Winch: {1}  |  +{2:F0} kg",
                    harpoonTxt,
                    winchTxt,
                    setup.AdditionalMountedMassKg),
                _badgeStyle);

            if (domainController != null)
            {
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Notoriety: {0:F0}  |  Ins Risk: {1:F1} ({2})  |  {3} Cr  |  Garage: {4}/{5} Op",
                        domainController.PlayerNotoriety.StreetNotoriety,
                        domainController.AccountRisk.InsuranceRiskScore,
                        domainController.AccountRisk.RiskTier,
                        domainController.PlayerGarage.Credits,
                        domainController.PlayerGarage.OperableOwnedVehicleCount,
                        domainController.PlayerGarage.Vehicles.Count),
                    _smallStyle);
            }

            GUILayout.Space(2f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_activeTab == Phase2HudTab.Engineer ? "[F4] Engineer*" : "[F4] Engineer", GUILayout.Height(24f)))
                SetActiveTab(Phase2HudTab.Engineer);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Domain ? "[F5] Police/Ins*" : "[F5] Police/Ins", GUILayout.Height(24f)))
                SetActiveTab(Phase2HudTab.Domain);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Gadgets ? "[F6] Gadgets*" : "[F6] Gadgets", GUILayout.Height(24f)))
                SetActiveTab(Phase2HudTab.Gadgets);
            if (GUILayout.Button("Quick Diag", GUILayout.Height(24f)))
            {
                RunLiveDiagnosis();
                OpenTab(Phase2HudTab.Engineer);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private void DrawTopCenterDynamicStrip(CultureInfo inv)
        {
            bool pursuit = domainController != null && domainController.PursuitActive;
            bool cableActive = gadgetController != null && (gadgetController.IsHarpoonActive || gadgetController.IsWinchActive);
            bool snapNotice = gadgetController != null && gadgetController.HarpoonSnapNoticeTimer > 0f;

            if (!pursuit && !cableActive && !snapNotice)
                return;

            float w = 380f;
            float h = 42f;
            float x = (Screen.width - w) * 0.5f;
            float y = 14f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            Color prev = GUI.color;

            if (snapNotice)
            {
                GUI.color = new Color(1.0f, 0.35f, 0.22f);
                GUILayout.Label("ALERT: HARPOON CABLE SNAPPED! (> 38,000 N)", _badgeStyle);
            }
            else if (pursuit && domainController != null)
            {
                bool flashBlue = Mathf.FloorToInt(Time.time * 4f) % 2 == 0;
                GUI.color = flashBlue ? new Color(0.35f, 0.68f, 1.0f) : new Color(1.0f, 0.30f, 0.25f);
                int playerUnits = 0;
                if (domainController.LastPoliceAllocation != null)
                    domainController.LastPoliceAllocation.TryGetValue(Phase2DomainSessionController.PlayerDriverId, out playerUnits);

                GUILayout.Label(
                    string.Format(
                        inv,
                        "POLICE PURSUIT ACTIVE | Units on Player: {0} / {1}  (Notoriety {2:F0})",
                        playerUnits,
                        domainController.SelectedTotalPoliceUnits,
                        domainController.PlayerNotoriety.StreetNotoriety),
                    _badgeStyle);
            }
            else if (cableActive && gadgetController != null)
            {
                GUI.color = new Color(0.30f, 0.94f, 1.0f);
                string msg = gadgetController.IsHarpoonActive
                    ? string.Format(inv, "HARPOON TETHER: {0:F0} N / {1:F0} N  (Rest {2:F1} m)", gadgetController.LastHarpoonTensionNewton, gadgetController.HarpoonBreakForceNewton, gadgetController.HarpoonRestLengthMeters)
                    : string.Format(inv, "WINCH REELING: {0:F0} N  (Len {1:F1} m -> {2:F1} m)", gadgetController.LastWinchPullForceNewton, gadgetController.WinchCurrentRestLengthMeters, gadgetController.WinchTargetRestLengthMeters);
                GUILayout.Label(msg, _badgeStyle);
            }

            GUI.color = prev;
            GUILayout.EndArea();
        }

        private void DrawCenteredDrawer(CultureInfo inv)
        {
            float w = Mathf.Min(560f, Screen.width - 40f);
            float h = Mathf.Clamp(Screen.height - 280f, 300f, 460f);
            float x = (Screen.width - w) * 0.5f;
            float y = 142f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_activeTab == Phase2HudTab.Engineer ? "[F4] NPC Engineer*" : "[F4] NPC Engineer", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Engineer);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Domain ? "[F5] Police/Ins/Garage*" : "[F5] Police/Ins/Garage", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Domain);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Gadgets ? "[F6] Gadgets*" : "[F6] Gadgets", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Gadgets);
            if (GUILayout.Button("Close", GUILayout.Width(60f), GUILayout.Height(24f)))
                _activeTab = Phase2HudTab.None;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            _drawerScroll = GUILayout.BeginScrollView(_drawerScroll);

            switch (_activeTab)
            {
                case Phase2HudTab.Engineer:
                    DrawEngineerTab(inv);
                    break;
                case Phase2HudTab.Domain:
                    DrawDomainTab(inv);
                    break;
                case Phase2HudTab.Gadgets:
                    DrawGadgetsTab(inv);
                    break;
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawEngineerTab(CultureInfo inv)
        {
            GUILayout.Label("NPC Race Engineer — Free Deterministic Diagnostics (AI-01)", _headerStyle);
            GUILayout.Label("Grounded strictly in PlayerObservableTelemetryBundle (zero LLM cost, zero internal solver constants).", _smallStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Analyze Live Stint", GUILayout.Height(24f)))
                RunLiveDiagnosis();
            if (GUILayout.Button("Save Baseline", GUILayout.Height(24f)))
                SaveBaselineStint();
            if (GUILayout.Button("Compare vs Baseline", GUILayout.Height(24f)))
                CompareWithBaseline();
            if (_latestComparison != null && GUILayout.Button("Export .md", GUILayout.Height(24f)))
                ExportComparisonMarkdown();
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_exportNote))
                GUILayout.Label(_exportNote, _smallStyle);

            if (!string.IsNullOrEmpty(_baselineLabel))
                GUILayout.Label($"Saved Baseline: {_baselineLabel}", _smallStyle);

            if (_latestDiagnosis == null)
            {
                GUILayout.Space(6f);
                GUILayout.Label("Click 'Analyze Live Stint' (or 'Quick Diag' on the dock) after driving a few seconds.", _smallStyle);
            }
            else
            {
                GUILayout.Space(6f);
                GUILayout.Label($"Vehicle: {_latestDiagnosis.VehicleId} | Profile: {_latestDiagnosis.ProfileId} | Samples: {_latestDiagnosis.AnalyzedSampleCount}", _badgeStyle);
                GUILayout.Label(_latestDiagnosis.OverallSummary, _smallStyle);
                GUILayout.Label($"Driver vs Machine: {_latestDiagnosis.DriverVsMachineNote}", _smallStyle);

                GUILayout.Space(6f);
                for (int i = 0; i < _latestDiagnosis.Findings.Count; i++)
                {
                    DiagnosticFinding f = _latestDiagnosis.Findings[i];
                    Color prev = GUI.color;
                    GUI.color = SeverityColor(f.Severity);
                    GUILayout.Label($"[{f.Severity}] {f.Code} ({f.Subsystem})", _badgeStyle);
                    GUI.color = prev;

                    GUILayout.Label($"  Symptom: {f.ObservedSymptom}", _smallStyle);
                    if (f.ProbableCauses.Count > 0)
                        GUILayout.Label($"  Causes: {string.Join("; ", f.ProbableCauses)}", _smallStyle);
                    if (f.SuggestedDirections.Count > 0)
                        GUILayout.Label($"  Setup/Driving: {string.Join("; ", f.SuggestedDirections)}", _smallStyle);
                    GUILayout.Label($"  Uncertainty: {f.UncertaintyNote}", _smallStyle);
                    GUILayout.Space(4f);
                }
            }

            if (_latestComparison != null)
            {
                GUILayout.Space(6f);
                GUILayout.Label($"Stint Comparison: {_latestComparison.BaselineLabel} -> {_latestComparison.CandidateLabel}", _headerStyle);
                for (int i = 0; i < _latestComparison.Deltas.Count; i++)
                {
                    StintComparisonDelta d = _latestComparison.Deltas[i];
                    GUILayout.Label(
                        string.Format(
                            inv,
                            "• {0}: {1:F2} -> {2:F2} {3} (Delta {4:+0.00;-0.00;0.00}) | {5}",
                            d.MetricName,
                            d.BaselineValue,
                            d.CandidateValue,
                            d.Unit,
                            d.DeltaValue,
                            d.Interpretation),
                        _smallStyle);
                }
            }
        }

        private void DrawDomainTab(CultureInfo inv)
        {
            if (domainController == null)
                return;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Police ? "Police*" : "Police", GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Police);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Insurance ? "Insurance*" : "Insurance", GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Insurance);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Garage ? "Garage*" : "Garage", GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Garage);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.FactLog ? "Fact Log*" : "Fact Log", GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.FactLog);
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            switch (_domainSubTab)
            {
                case Phase2DomainSubTab.Police:
                    DrawPoliceSubTab(inv);
                    break;
                case Phase2DomainSubTab.Insurance:
                    DrawInsuranceSubTab(inv);
                    break;
                case Phase2DomainSubTab.Garage:
                    DrawGarageSubTab(inv);
                    break;
                case Phase2DomainSubTab.FactLog:
                    DrawFactLogSubTab();
                    break;
            }
        }

        private void DrawPoliceSubTab(CultureInfo inv)
        {
            GUILayout.Label("Police Pursuit Allocation (POLICE-01 / POLICE-02)", _headerStyle);
            GUILayout.Label(
                string.Format(
                    inv,
                    "Player Notoriety: {0:F1}  |  Escapes: {1}  |  Arrests: {2}  |  Fines: {3} Cr  |  Ins Risk (Isolated): {4:F1}",
                    domainController.PlayerNotoriety.StreetNotoriety,
                    domainController.PlayerNotoriety.TotalEscapes,
                    domainController.PlayerNotoriety.TotalArrests,
                    domainController.PlayerNotoriety.TotalLegalFinesCredits,
                    domainController.AccountRisk.InsuranceRiskScore),
                _smallStyle);

            GUILayout.Space(4f);
            GUILayout.Label($"Encounter Police Units (P = {domainController.SelectedTotalPoliceUnits}, N = 3 targets):", _smallStyle);
            int nextUnits = Mathf.RoundToInt(GUILayout.HorizontalSlider(domainController.SelectedTotalPoliceUnits, 1f, 12f));
            if (nextUnits != domainController.SelectedTotalPoliceUnits)
                domainController.SelectedTotalPoliceUnits = nextUnits;

            bool zeroRemShift = domainController.SelectedTotalPoliceUnits % 3 == 0 && domainController.SelectedTotalPoliceUnits >= 6;
            GUILayout.Label(
                zeroRemShift
                    ? "Zero-Remainder Shift Active (P >= 2N): +1 transferred from lowest-notoriety target to highest."
                    : "Base floor(P / N) + remainder in descending StreetNotoriety order.",
                _smallStyle);

            if (domainController.LastPoliceAllocation != null)
            {
                foreach (KeyValuePair<string, int> kvp in domainController.LastPoliceAllocation)
                {
                    double noto = kvp.Key == Phase2DomainSessionController.PlayerDriverId
                        ? domainController.PlayerNotoriety.StreetNotoriety
                        : FindRivalNotoriety(kvp.Key);
                    GUILayout.Label(string.Format(inv, "  • {0} (Notoriety {1:F0}) -> {2} police units", kvp.Key, noto, kvp.Value), _smallStyle);
                }
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(domainController.PursuitActive ? "Stand Down Pursuit" : "Start Pursuit", GUILayout.Height(24f)))
                domainController.TogglePursuitActive();
            if (GUILayout.Button("Escape (+25 Notoriety)", GUILayout.Height(24f)))
                domainController.TriggerPursuitEscape();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wreck (Capture Range -> Arrest/Impound)", GUILayout.Height(24f)))
                domainController.TriggerVehicleWreck(withinPoliceCaptureRange: true);
            if (GUILayout.Button("Wreck (No Police -> Tow/Hospital)", GUILayout.Height(24f)))
                domainController.TriggerVehicleWreck(withinPoliceCaptureRange: false);
            GUILayout.EndHorizontal();
        }

        private void DrawInsuranceSubTab(CultureInfo inv)
        {
            InsuranceRiskState risk = domainController.AccountRisk;
            VehicleInsuranceQuote quote = domainController.ComputeActiveVehicleQuote();

            GUILayout.Label("Insurance Risk & Structured Neglect Claims (INS-01 / INS-02)", _headerStyle);
            GUILayout.Label(
                string.Format(
                    inv,
                    "Risk Score: {0:F1} ({1})  |  Clean Dist: {2:F0} m  |  Cycles: {3}",
                    risk.InsuranceRiskScore,
                    risk.RiskTier,
                    risk.CleanDrivingDistanceMeters,
                    risk.RiskCycleCount),
                _smallStyle);
            GUILayout.Label(
                string.Format(
                    inv,
                    "Quote ({0}): Premium {1:F0} Cr  |  Deductible Cap {2:F0} Cr",
                    quote.VehicleId,
                    quote.PremiumCredits,
                    quote.DeductibleCapCredits),
                _smallStyle);

            GUILayout.Space(4f);
            GUILayout.Label("Simulate Collision Fact (ARCH-01 -> Insurance):", _badgeStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("PvP Harm (+15)", GUILayout.Height(24f)))
                domainController.SimulateCollisionScenario(CollisionScenarioKind.DeliberatePvpHarm);
            if (GUILayout.Button("Illegal Race (+30)", GUILayout.Height(24f)))
                domainController.SimulateCollisionScenario(CollisionScenarioKind.AggravatedIllegalRaceDisruption);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Heist NPC (+0)", GUILayout.Height(24f)))
                domainController.SimulateCollisionScenario(CollisionScenarioKind.HeistNpcAction);
            if (GUILayout.Button("Civilian Traffic (+0, Reset Clean)", GUILayout.Height(24f)))
                domainController.SimulateCollisionScenario(CollisionScenarioKind.CivilianNpcTraffic);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("Structured Neglect Claim Check (INS-02):", _badgeStyle);
            GUILayout.BeginHorizontal();
            bool coolWarn = domainController.HasPreDepartureWarning(MechanicalSubsystem.Cooling);
            bool brkWarn = domainController.HasPreDepartureWarning(MechanicalSubsystem.Brakes);
            if (GUILayout.Button(coolWarn ? "Garage Warn: Cooling [ON]" : "Garage Warn: Cooling [OFF]", GUILayout.Height(24f)))
                domainController.TogglePreDepartureWarning(MechanicalSubsystem.Cooling);
            if (GUILayout.Button(brkWarn ? "Garage Warn: Brakes [ON]" : "Garage Warn: Brakes [OFF]", GUILayout.Height(24f)))
                domainController.TogglePreDepartureWarning(MechanicalSubsystem.Brakes);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Claim: 3000 Coll + 1500 Mech (With Failure)", GUILayout.Height(24f)))
                domainController.EvaluateSampleMixedClaim(includeMatchedFailure: true);
            if (GUILayout.Button("Claim: Clean (No Failure)", GUILayout.Height(24f)))
                domainController.EvaluateSampleMixedClaim(includeMatchedFailure: false);
            GUILayout.EndHorizontal();

            if (domainController.LastClaimResult != null)
            {
                CoverageClaimResult c = domainController.LastClaimResult;
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Last Claim -> Covered: {0:F0} Cr | Out-of-Pocket: {1:F0} Cr | Excluded: {2}",
                        c.CoveredRepairCredits,
                        c.DriverOutOfPocketCredits,
                        c.NeglectExcludedSubsystem.HasValue ? c.NeglectExcludedSubsystem.Value.ToString() : "None"),
                    _badgeStyle);
                if (!string.IsNullOrEmpty(c.ExclusionReason))
                    GUILayout.Label($"Reason: {c.ExclusionReason}", _smallStyle);
            }
        }

        private void DrawGarageSubTab(CultureInfo inv)
        {
            PlayerGarageState garage = domainController.PlayerGarage;
            GUILayout.Label("Garage Recovery, Salvage & ReliefGrant (VEHICLE-01)", _headerStyle);
            GUILayout.Label(
                string.Format(
                    inv,
                    "Credits: {0} Cr  |  Operable: {1}  |  Hospital Respawns: {2}  |  Impounds: {3}  |  PvE Clears: {4}",
                    garage.Credits,
                    garage.OperableOwnedVehicleCount,
                    garage.HospitalRespawnCount,
                    garage.ImpoundCount,
                    garage.LowestTierPveClearCount),
                _smallStyle);

            if (garage.OperableOwnedVehicleCount == 0)
            {
                if (GUILayout.Button("Clear Lowest-Tier PvE (Free Loaner -> Award ReliefGrant)", GUILayout.Height(26f)))
                    domainController.ClearLowestTierPveWithFreeLoaner();
            }

            GUILayout.Space(4f);
            for (int i = 0; i < garage.Vehicles.Count; i++)
            {
                OwnedVehicleRecord v = garage.Vehicles[i];
                GUILayout.Label(
                    string.Format(
                        inv,
                        "[{0}] {1} | Status: {2} | Resale: {3} | Scrap: {4} | Repair: {5} Cr{6}",
                        v.VehicleId,
                        v.VehicleSpecId,
                        v.Status,
                        v.ResaleValueCredits,
                        v.ScrapValueCredits,
                        v.RepairCostCredits,
                        v.IsReliefGrant ? " [RELIEF GRANT]" : string.Empty),
                    _badgeStyle);

                GUILayout.Label($"  Parts ({v.InstalledParts.Count}): {FormatPartsSummary(v.InstalledParts)}", _smallStyle);

                GUILayout.BeginHorizontal();
                if (v.Status == VehicleOperabilityStatus.Impounded &&
                    GUILayout.Button($"Release ({Phase2DomainSessionController.DefaultImpoundReleaseFeeCredits} Cr)", GUILayout.Height(22f)))
                {
                    domainController.ReleaseImpoundedVehicle(v.VehicleId);
                }
                if (v.Status == VehicleOperabilityStatus.DisabledTowed &&
                    GUILayout.Button($"Repair ({v.RepairCostCredits} Cr)", GUILayout.Height(22f)))
                {
                    domainController.RepairVehicle(v.VehicleId);
                }
                if (v.Status != VehicleOperabilityStatus.Impounded &&
                    GUILayout.Button("Salvage & Scrap", GUILayout.Height(22f)))
                {
                    domainController.SalvageVehicle(v.VehicleId);
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(4f);
            }
        }

        private void DrawFactLogSubTab()
        {
            GUILayout.Label("Unidirectional FactEventBus Stream (ARCH-01)", _headerStyle);
            if (domainController.EventFeed.Count == 0)
            {
                GUILayout.Label("No Fact Events emitted yet. Drive into a wall, trigger pursuit, or simulate a collision.", _smallStyle);
                return;
            }

            for (int i = 0; i < domainController.EventFeed.Count; i++)
                GUILayout.Label(domainController.EventFeed[i], _smallStyle);
        }

        private void DrawGadgetsTab(CultureInfo inv)
        {
            if (gadgetController == null)
                return;

            VehicleSetup setup = bridge.Simulation.Setup;
            GUILayout.Label("Tactical Gadgets & Tether Loadout (PHYS-01)", _headerStyle);
            GUILayout.Label(
                gadgetController.IsTacticalAllowed
                    ? "SessionCapabilities.AllowTacticalGadgets = TRUE (STREET_ACTION / Heist)"
                    : "SessionCapabilities.AllowTacticalGadgets = FALSE (COMPETITIVE locks gadgets & zeros mounted mass)",
                _badgeStyle);

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(gadgetController.equipHarpoon ? "Harpoon (+38 kg) [ON]" : "Harpoon (+38 kg) [OFF]", GUILayout.Height(24f)))
                gadgetController.ToggleEquipHarpoon();
            if (GUILayout.Button(gadgetController.equipWinch ? "Front Winch (+42 kg) [ON]" : "Front Winch (+42 kg) [OFF]", GUILayout.Height(24f)))
                gadgetController.ToggleEquipWinch();
            if (GUILayout.Button(gadgetController.equipRammingBumper ? "Ram Bumper (+75 kg) [ON]" : "Ram Bumper (+75 kg) [OFF]", GUILayout.Height(24f)))
                gadgetController.ToggleEquipRammingBumper();
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label(
                string.Format(
                    inv,
                    "Composed Mounted Mass: +{0:F1} kg | CG Offset: ({1:F2}, {2:F2}, {3:F2}) m",
                    setup.AdditionalMountedMassKg,
                    setup.AdditionalMassLocalOffset.X,
                    setup.AdditionalMassLocalOffset.Y,
                    setup.AdditionalMassLocalOffset.Z),
                _smallStyle);

            GUILayout.Label(
                gadgetController.HasTargetInRange
                    ? string.Format(inv, "Target Anchor in Range: {0} ({1:F1} m)", gadgetController.NearestInRangeAnchor.name, gadgetController.NearestAnchorDistanceMeters)
                    : "Target Anchor in Range: None (drive within 75 m of cyan anchor pylons)",
                _smallStyle);

            GUILayout.Label(
                string.Format(
                    inv,
                    "Harpoon: {0} | Tension: {1:F0} N / Break {2:F0} N",
                    gadgetController.IsHarpoonBroken ? "BROKEN" : (gadgetController.IsHarpoonActive ? "ACTIVE" : "IDLE"),
                    gadgetController.LastHarpoonTensionNewton,
                    gadgetController.HarpoonBreakForceNewton),
                _smallStyle);

            GUILayout.Label(
                string.Format(
                    inv,
                    "Winch: {0} | Pull: {1:F0} N | Rest: {2:F1} m -> {3:F1} m",
                    gadgetController.IsWinchActive ? "REELING" : "IDLE",
                    gadgetController.LastWinchPullForceNewton,
                    gadgetController.WinchCurrentRestLengthMeters,
                    gadgetController.WinchTargetRestLengthMeters),
                _smallStyle);

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Harpoon [G]", GUILayout.Height(24f)))
                gadgetController.FireOrReleaseHarpoon();
            if (GUILayout.Button("Winch [H]", GUILayout.Height(24f)))
                gadgetController.FireOrReleaseWinch();
            if (GUILayout.Button("Release All [X]", GUILayout.Height(24f)))
                gadgetController.ReleaseAllCables();
            if (gadgetController.IsHarpoonBroken && GUILayout.Button("Reload Harpoon", GUILayout.Height(24f)))
                gadgetController.RepairHarpoon();
            GUILayout.EndHorizontal();

            GUILayout.Label($"Status: {gadgetController.LastStatusMessage}", _smallStyle);
        }

        private void ExportComparisonMarkdown()
        {
            if (_latestComparison == null)
                return;

            try
            {
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.persistentDataPath;
                string exportDir = Path.Combine(projectRoot, "TelemetryExports");
                Directory.CreateDirectory(exportDir);
                string fileName = $"comparison_{DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.md";
                string fullPath = Path.Combine(exportDir, fileName);
                File.WriteAllText(fullPath, _latestComparison.MarkdownSummary);
                _exportNote = $"Exported comparison -> TelemetryExports/{fileName}";
            }
            catch (Exception ex)
            {
                _exportNote = $"Comparison export failed: {ex.Message}";
            }
        }

        private double FindRivalNotoriety(string driverId)
        {
            for (int i = 0; i < domainController.RivalSnapshots.Count; i++)
            {
                if (domainController.RivalSnapshots[i].DriverId == driverId)
                    return domainController.RivalSnapshots[i].StreetNotoriety;
            }
            return 0.0;
        }

        private static string FormatPartsSummary(IReadOnlyList<InstalledPartRecord> parts)
        {
            if (parts == null || parts.Count == 0)
                return "None";
            string[] names = new string[parts.Count];
            for (int i = 0; i < parts.Count; i++)
                names[i] = $"{parts[i].DisplayName} ({parts[i].Origin})";
            return string.Join(", ", names);
        }

        private static Color SeverityColor(DiagnosticSeverity severity)
        {
            switch (severity)
            {
                case DiagnosticSeverity.Critical: return new Color(1.0f, 0.30f, 0.24f);
                case DiagnosticSeverity.Warning: return new Color(1.0f, 0.76f, 0.22f);
                case DiagnosticSeverity.Advisory: return new Color(0.45f, 0.88f, 1.0f);
                default: return new Color(0.45f, 0.96f, 0.58f);
            }
        }
    }
}
