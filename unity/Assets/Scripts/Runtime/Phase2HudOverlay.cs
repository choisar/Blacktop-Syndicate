using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Blacktop.Core.Diagnostics;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Race;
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
        HeistRace = 1,
        Insurance = 2,
        Garage = 3,
        FactLog = 4,
        PartsShop = 5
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
        public GameSessionFlowController flowController;

        private Phase2HudTab _activeTab = Phase2HudTab.None;
        private Phase2DomainSubTab _domainSubTab = Phase2DomainSubTab.Police;
        private Vector2 _drawerScroll;

        private PlayerObservableTelemetryBundle _baselineBundle;
        private string _baselineLabel;
        private NpcEngineerDiagnosisReport _latestDiagnosis;
        private StandardizedComparisonReport _latestComparison;
        // U-03 (T3-10): three diagnostic tiers — free NPC, credit comparison report, paid AI (disabled stub).
        private readonly DiagnosticsTierService _diagTiers = new DiagnosticsTierService();
        private string _diagTierStatus = string.Empty;
        private PaidAiAdvisorResponse _lastPaidAdvice;
        private string _exportNote = string.Empty;
        private int _diagRunIndex;

        private Texture2D _cardBgTex;
        private Texture2D _whiteTex;
        private GUIStyle _cardStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _smallStyle;
        private GUIStyle _subTabStyle;
        private GUIStyle _miniDiagramLabelStyle;
        private GUIStyle _miniWheelXStyle;
        private Phase2WorldEntitiesController _cachedWorldEntities;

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

            // Tier 1: free NPC engineer (never touches credits). The stint comparison is a paid tier (U-03), so it is
            // no longer computed for free here.
            PlayerObservableTelemetryBundle bundle = CaptureCurrentBundle();
            _latestDiagnosis = _diagTiers.RunFreeNpcDiagnosis(bundle);
            _diagTierStatus = "Free NPC diagnosis complete (0 Cr).";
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

            if (domainController == null)
            {
                _diagTierStatus = "Comparison report unavailable: no garage session.";
                return null;
            }

            // Tier 2: comparison report bought with in-game credits (no charge if the build fails or credits are short).
            PlayerObservableTelemetryBundle candidate = CaptureCurrentBundle();
            var (result, report) = _diagTiers.PurchaseComparisonReport(
                domainController.PlayerGarage,
                _baselineBundle,
                candidate,
                _baselineLabel,
                $"{bridge.Simulation.ActiveProfile.ProfileId} #{_diagRunIndex}");
            if (result != DiagnosticPurchaseResult.Ok || report == null)
            {
                _diagTierStatus = string.Format(CultureInfo.InvariantCulture,
                    "Comparison report needs {0} Cr (you have {1} Cr).",
                    _diagTiers.ComparisonReportCostCredits, domainController.PlayerGarage.Credits);
                return null;
            }

            _latestComparison = report;
            _diagTierStatus = string.Format(CultureInfo.InvariantCulture,
                "Comparison report purchased (-{0} Cr).", _diagTiers.ComparisonReportCostCredits);
            return _latestComparison;
        }

        public int ComparisonReportCostCredits => _diagTiers.ComparisonReportCostCredits;
        public string DiagnosticTierStatus => _diagTierStatus;
        public bool HasBaselineStint => _baselineBundle != null;

        /// <summary>Tier 3: paid AI engineer. Billing is DEFERRED, so the offline stub answers "disabled" and bills 0.</summary>
        public PaidAiAdvisorResponse RequestPaidAiAdvice(string question)
        {
            if (bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return null;
            var (_, response) = _diagTiers.RequestPaidAdvice(CaptureCurrentBundle(), question);
            _lastPaidAdvice = response;
            _diagTierStatus = "Paid AI engineer is disabled in this build (AI-BILLING DEFERRED). No credits or money charged.";
            return response;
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
            if (flowController == null)
                flowController = GetComponent<GameSessionFlowController>();
            _cachedWorldEntities = GetComponent<Phase2WorldEntitiesController>();
        }

        private void Start()
        {
            if (flowController == null)
                flowController = GetComponent<GameSessionFlowController>();
        }

        private Phase2WorldEntitiesController ResolveWorldEntities()
        {
            if (domainController != null && domainController.worldEntities != null)
                return domainController.worldEntities;
            if (_cachedWorldEntities == null)
                _cachedWorldEntities = GetComponent<Phase2WorldEntitiesController>();
            return _cachedWorldEntities;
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

            if (_subTabStyle == null)
            {
                _subTabStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 11,
                    padding = new RectOffset(4, 4, 2, 2)
                };
            }

            if (_miniDiagramLabelStyle == null)
            {
                _miniDiagramLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 10,
                    wordWrap = false,
                    normal = { textColor = new Color(0.88f, 0.92f, 0.97f) }
                };
            }

            if (_miniWheelXStyle == null)
            {
                _miniWheelXStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(1.0f, 0.22f, 0.20f) }
                };
            }
        }

        private void OnGUI()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            EnsureStyles();
            CultureInfo inv = CultureInfo.InvariantCulture;

            bool hideDock = flowController != null &&
                (flowController.CurrentPhase == GameFlowPhase.GarageHub ||
                 flowController.CurrentPhase == GameFlowPhase.ResultScreen);

            if (!hideDock)
                DrawBottomLeftDock(inv);

            if (flowController == null ||
                flowController.CurrentPhase == GameFlowPhase.ActiveRun ||
                flowController.CurrentPhase == GameFlowPhase.Countdown)
            {
                DrawMiniDamageDiagram(inv);
            }

            DrawTopCenterDynamicStrip(inv);

            if (_activeTab != Phase2HudTab.None)
                DrawCenteredDrawer(inv);
        }

        private void DrawMiniDamageDiagram(CultureInfo inv)
        {
            const float w = 210f;
            const float h = 92f;
            const float x = 14f;
            float y = Screen.height - 220f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, _cardStyle);

            VehicleDamageSnapshot dmg = bridge.Simulation.DamageSnapshot;
            float carCx = x + 38f;
            float carCy = y + 48f;

            // Body zones (top-down schematic: top = front, bottom = rear)
            DrawZoneRect(new Rect(carCx - 14f, carCy - 30f, 28f, 9f), dmg.Front);
            DrawZoneRect(new Rect(carCx - 14f, carCy + 21f, 28f, 9f), dmg.Rear);
            DrawZoneRect(new Rect(carCx - 18f, carCy - 19f, 8f, 38f), dmg.Left);
            DrawZoneRect(new Rect(carCx + 10f, carCy - 19f, 8f, 38f), dmg.Right);
            DrawZoneRect(new Rect(carCx - 8f, carCy - 16f, 16f, 16f), dmg.EngineDamage);
            DrawZoneRect(new Rect(carCx - 8f, carCy + 2f, 16f, 16f), System.Math.Max(dmg.Roof, dmg.OverallDamageNormalized * 0.6));

            // 4 wheels (FL, FR, RL, RR)
            DrawMiniWheel(new Rect(carCx - 27f, carCy - 24f, 7f, 14f), dmg.WheelFLDamage, dmg.IsWheelDetached(WheelIndex.FrontLeft));
            DrawMiniWheel(new Rect(carCx + 20f, carCy - 24f, 7f, 14f), dmg.WheelFRDamage, dmg.IsWheelDetached(WheelIndex.FrontRight));
            DrawMiniWheel(new Rect(carCx - 27f, carCy + 10f, 7f, 14f), dmg.WheelRLDamage, dmg.IsWheelDetached(WheelIndex.RearLeft));
            DrawMiniWheel(new Rect(carCx + 20f, carCy + 10f, 7f, 14f), dmg.WheelRRDamage, dmg.IsWheelDetached(WheelIndex.RearRight));

            int hpPct = dmg.IsWrecked
                ? 0
                : Mathf.Clamp(Mathf.RoundToInt((1f - Mathf.Clamp01((float)dmg.OverallDamageNormalized)) * 100f), 0, 100);

            Color prev = GUI.color;
            GUI.color = dmg.IsWrecked ? new Color(1.0f, 0.22f, 0.20f) : DamageRampColor(dmg.OverallDamageNormalized);
            string hpText = dmg.IsWrecked
                ? "HP 0% WRECKED"
                : string.Format(inv, "HP {0}%", hpPct);
            GUI.Label(new Rect(x + 74f, y + 6f, 130f, 18f), hpText, _badgeStyle);
            GUI.color = prev;

            int frontPct = Mathf.RoundToInt((float)dmg.Front * 100f);
            int rearPct = Mathf.RoundToInt((float)dmg.Rear * 100f);
            int leftPct = Mathf.RoundToInt((float)dmg.Left * 100f);
            int rightPct = Mathf.RoundToInt((float)dmg.Right * 100f);
            int engPct = Mathf.RoundToInt((float)dmg.EngineDamage * 100f);

            int detachedWheels = 0;
            if (dmg.IsWheelDetached(WheelIndex.FrontLeft)) detachedWheels++;
            if (dmg.IsWheelDetached(WheelIndex.FrontRight)) detachedWheels++;
            if (dmg.IsWheelDetached(WheelIndex.RearLeft)) detachedWheels++;
            if (dmg.IsWheelDetached(WheelIndex.RearRight)) detachedWheels++;

            int detachedBodyParts = 0;
            if (dmg.IsPartDetached(DetachablePartKind.FrontBumper)) detachedBodyParts++;
            if (dmg.IsPartDetached(DetachablePartKind.Hood)) detachedBodyParts++;
            if (dmg.IsPartDetached(DetachablePartKind.RearSpoiler)) detachedBodyParts++;
            if (dmg.IsPartDetached(DetachablePartKind.LeftDoor)) detachedBodyParts++;
            if (dmg.IsPartDetached(DetachablePartKind.RightDoor)) detachedBodyParts++;

            float col1 = x + 74f;
            float col2 = x + 139f;
            GUI.Label(new Rect(col1, y + 26f, 64f, 15f), string.Format(inv, "FRONT {0}%", frontPct), _miniDiagramLabelStyle);
            GUI.Label(new Rect(col2, y + 26f, 64f, 15f), string.Format(inv, "REAR {0}%", rearPct), _miniDiagramLabelStyle);
            GUI.Label(new Rect(col1, y + 41f, 64f, 15f), string.Format(inv, "LEFT  {0}%", leftPct), _miniDiagramLabelStyle);
            GUI.Label(new Rect(col2, y + 41f, 64f, 15f), string.Format(inv, "RIGHT {0}%", rightPct), _miniDiagramLabelStyle);
            GUI.Label(new Rect(col1, y + 56f, 64f, 15f), string.Format(inv, "ENG   {0}%", engPct), _miniDiagramLabelStyle);
            GUI.Label(new Rect(col2, y + 56f, 64f, 15f), string.Format(inv, "WHL {0}/4", 4 - detachedWheels), _miniDiagramLabelStyle);

            string partsText = detachedBodyParts == 0 && detachedWheels == 0
                ? "CHASSIS INTACT"
                : string.Format(inv, "LOST: {0} PART(S)", detachedBodyParts + detachedWheels);
            GUI.color = detachedBodyParts + detachedWheels > 0 ? new Color(1.0f, 0.62f, 0.24f) : new Color(0.65f, 0.90f, 0.72f);
            GUI.Label(new Rect(col1, y + 71f, 130f, 15f), partsText, _miniDiagramLabelStyle);
            GUI.color = prev;
        }

        private void DrawZoneRect(Rect rect, double damage01)
        {
            Color prev = GUI.color;
            GUI.color = DamageRampColor(damage01);
            GUI.DrawTexture(rect, _whiteTex);
            GUI.color = prev;
        }

        private void DrawMiniWheel(Rect rect, double damage01, bool detached)
        {
            Color prev = GUI.color;
            if (detached)
            {
                GUI.color = new Color(0.14f, 0.14f, 0.16f, 0.95f);
                GUI.DrawTexture(rect, _whiteTex);
                GUI.color = prev;
                GUI.Label(new Rect(rect.x - 3f, rect.y - 1f, rect.width + 6f, rect.height + 2f), "X", _miniWheelXStyle);
            }
            else
            {
                GUI.color = DamageRampColor(damage01);
                GUI.DrawTexture(rect, _whiteTex);
                GUI.color = prev;
            }
        }

        private static Color DamageRampColor(double damage01)
        {
            if (damage01 < 0.25)
                return new Color(0.24f, 0.90f, 0.42f);
            if (damage01 < 0.50)
                return new Color(0.96f, 0.86f, 0.20f);
            if (damage01 < 0.78)
                return new Color(1.00f, 0.54f, 0.16f);
            return new Color(0.96f, 0.22f, 0.20f);
        }

        private void DrawBottomLeftDock(CultureInfo inv)
        {
            const float w = 424f;
            const float h = 104f;
            float x = 14f;
            float y = Screen.height - h - 14f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);

            VehicleSetup setup = bridge.Simulation.Setup;
            bool tacticalOk = gadgetController != null && gadgetController.IsTacticalAllowed;
            string harpoonTxt = !tacticalOk
                ? "LOCKED"
                : (gadgetController.IsHarpoonBroken
                    ? "SNAPPED"
                    : (gadgetController.IsV2VTetherAttached
                        ? "V2V"
                        : (gadgetController.IsHarpoonActive ? "LATCHED" : "RDY")));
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
            if (GUILayout.Button(_activeTab == Phase2HudTab.Domain ? "[F5] Domain*" : "[F5] Domain", GUILayout.Height(24f)))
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
            bool v2vAttached = gadgetController != null && gadgetController.IsV2VTetherAttached;
            bool cableActive = gadgetController != null && (gadgetController.IsHarpoonActive || gadgetController.IsWinchActive || v2vAttached);
            bool snapNotice = gadgetController != null && gadgetController.HarpoonSnapNoticeTimer > 0f;

            if (!pursuit && !cableActive && !snapNotice)
                return;

            float w;
            float x;
            if (Screen.width >= 1200f)
            {
                float leftClear = 476f;
                float rightClear = Screen.width - 368f;
                float gap = Mathf.Max(260f, rightClear - leftClear);
                w = Mathf.Min(436f, gap);
                x = leftClear + (gap - w) * 0.5f;
            }
            else
            {
                w = Mathf.Min(420f, Screen.width - 40f);
                x = (Screen.width - w) * 0.5f;
            }

            const float h = 52f;
            const float y = 14f;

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
                        "POLICE PURSUIT ACTIVE | Player Units: {0} / {1}  (Notoriety {2:F0})",
                        playerUnits,
                        domainController.SelectedTotalPoliceUnits,
                        domainController.PlayerNotoriety.StreetNotoriety),
                    _badgeStyle);

                Phase2WorldEntitiesController worldEntities = ResolveWorldEntities();
                if (worldEntities != null && worldEntities.PursuitRuntime != null && worldEntities.PursuitRuntime.IsActive)
                {
                    double nearest = (double)worldEntities.NearestPoliceDistanceMeters;
                    string distStr = double.IsInfinity(nearest) || double.IsNaN(nearest)
                        ? "--"
                        : string.Format(inv, "{0:F1} m", nearest);
                    double escPct = System.Math.Max(0.0, System.Math.Min(1.0, (double)worldEntities.EscapeProgressNormalized)) * 100.0;
                    GUILayout.Label(
                        string.Format(inv, "Live AI: {0} units  |  Nearest: {1}  |  Escape: {2:F0}%", worldEntities.ActivePoliceCount, distStr, escPct),
                        _smallStyle);
                }
            }
            else if (v2vAttached && gadgetController != null)
            {
                GUI.color = new Color(0.30f, 0.94f, 1.0f);
                string targetLabel = string.IsNullOrEmpty(gadgetController.ActiveV2VTargetLabel)
                    ? "Target"
                    : gadgetController.ActiveV2VTargetLabel;
                GUILayout.Label(
                    string.Format(
                        inv,
                        "V2V TETHER: {0}  |  Tension: {1:F0}%",
                        targetLabel,
                        (double)gadgetController.HarpoonTensionNormalized * 100.0),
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
            float w;
            float x;
            if (Screen.width >= 1200f)
            {
                float leftClear = 476f;
                float rightClear = Screen.width - 368f;
                float gap = Mathf.Max(320f, rightClear - leftClear);
                w = Mathf.Min(560f, gap);
                x = leftClear + (gap - w) * 0.5f;
            }
            else
            {
                w = Mathf.Min(520f, Screen.width - 40f);
                x = (Screen.width - w) * 0.5f;
            }

            float y = 74f;
            float h = Mathf.Clamp(Screen.height - 196f, 280f, 520f);

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_activeTab == Phase2HudTab.Engineer ? "[F4] Engineer*" : "[F4] Engineer", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Engineer);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Domain ? "[F5] Domain Ops*" : "[F5] Domain Ops", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Domain);
            if (GUILayout.Button(_activeTab == Phase2HudTab.Gadgets ? "[F6] Gadgets*" : "[F6] Gadgets", GUILayout.Height(24f)))
                OpenTab(Phase2HudTab.Gadgets);
            if (GUILayout.Button("Close", GUILayout.Width(54f), GUILayout.Height(24f)))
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
            if (GUILayout.Button("1. Free NPC Diagnosis", GUILayout.Height(24f)))
                RunLiveDiagnosis();
            if (GUILayout.Button("Save Baseline", GUILayout.Height(24f)))
                SaveBaselineStint();
            GUI.enabled = _baselineBundle != null && domainController != null
                && domainController.PlayerGarage.Credits >= _diagTiers.ComparisonReportCostCredits;
            if (GUILayout.Button(string.Format(inv, "2. Comparison Report ({0} Cr)", _diagTiers.ComparisonReportCostCredits), GUILayout.Height(24f)))
                CompareWithBaseline();
            GUI.enabled = true;
            if (_latestComparison != null && GUILayout.Button("Export .md", GUILayout.Height(24f)))
                ExportComparisonMarkdown();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            Color prevPaid = GUI.color;
            GUI.color = new Color(0.62f, 0.62f, 0.66f);
            if (GUILayout.Button("3. Paid AI Engineer — DISABLED (AI-BILLING DEFERRED)", GUILayout.Height(22f)))
                RequestPaidAiAdvice("Explain my last stint.");
            GUI.color = prevPaid;
            GUILayout.EndHorizontal();
            GUILayout.Label(
                _baselineBundle == null
                    ? "Comparison report: save a baseline stint first."
                    : string.Format(inv, "Comparison report costs {0} Cr of in-game credits. The paid AI tier never uses credits.", _diagTiers.ComparisonReportCostCredits),
                _smallStyle);
            if (!string.IsNullOrEmpty(_diagTierStatus))
                GUILayout.Label(_diagTierStatus, _badgeStyle);
            if (_lastPaidAdvice != null)
                GUILayout.Label(_lastPaidAdvice.AdviceMarkdown, _smallStyle);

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
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Police ? "Police*" : "Police", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Police);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.HeistRace ? "Heist/Race*" : "Heist/Race", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.HeistRace);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Insurance ? "Insurance*" : "Insurance", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Insurance);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.Garage ? "Garage/Save*" : "Garage/Save", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.Garage);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.PartsShop ? "Parts Shop*" : "Parts Shop", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.PartsShop);
            if (GUILayout.Button(_domainSubTab == Phase2DomainSubTab.FactLog ? "Fact Log*" : "Fact Log", _subTabStyle, GUILayout.Height(22f)))
                SetDomainSubTab(Phase2DomainSubTab.FactLog);
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            switch (_domainSubTab)
            {
                case Phase2DomainSubTab.Police:
                    DrawPoliceSubTab(inv);
                    break;
                case Phase2DomainSubTab.HeistRace:
                    DrawHeistRaceSubTab(inv);
                    break;
                case Phase2DomainSubTab.Insurance:
                    DrawInsuranceSubTab(inv);
                    break;
                case Phase2DomainSubTab.Garage:
                    DrawGarageSubTab(inv);
                    break;
                case Phase2DomainSubTab.PartsShop:
                    DrawPartsShopSubTab(inv);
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
            if (GUILayout.Button("Start Live AI Pursuit", GUILayout.Height(24f)))
                domainController.StartLiveAiPursuit();
            if (GUILayout.Button("Stop Live Pursuit", GUILayout.Height(24f)))
                domainController.StopLiveAiPursuit();
            GUILayout.EndHorizontal();

            Phase2WorldEntitiesController worldEntities = ResolveWorldEntities();
            if (worldEntities != null)
            {
                double nearest = (double)worldEntities.NearestPoliceDistanceMeters;
                double escapeNorm = System.Math.Max(0.0, System.Math.Min(1.0, (double)worldEntities.EscapeProgressNormalized));
                string distText = double.IsInfinity(nearest) || double.IsNaN(nearest)
                    ? "--"
                    : string.Format(inv, "{0:F1} m", nearest);

                GUILayout.Label(
                    string.Format(
                        inv,
                        "Live AI Units: {0}  |  Nearest: {1}  |  Escape Progress: {2:F0}%",
                        worldEntities.ActivePoliceCount,
                        distText,
                        escapeNorm * 100.0),
                    _badgeStyle);
                DrawInlineProgressBar((float)escapeNorm, new Color(0.32f, 0.78f, 1.0f));
            }

            GUILayout.Space(4f);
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

        private void DrawHeistRaceSubTab(CultureInfo inv)
        {
            GUILayout.Label("Armored Convoy Heist (HEIST-01)", _headerStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Armored Convoy Heist", GUILayout.Height(24f)))
                domainController.StartLiveHeistMission();
            if (GUILayout.Button("Abort Heist", GUILayout.Height(24f)))
                domainController.AbortLiveHeistMission();
            GUILayout.EndHorizontal();

            Phase2WorldEntitiesController worldEntities = ResolveWorldEntities();
            if (worldEntities != null && worldEntities.HeistRuntime != null)
            {
                HeistMissionRuntime heist = worldEntities.HeistRuntime;
                double holdSeconds = heist.ImmobilizeHoldProgressSeconds;
                double requiredSeconds = heist.RequiredHoldSeconds > 0.0
                    ? heist.RequiredHoldSeconds
                    : HeistMissionRuntime.DefaultRequiredHoldSeconds;
                float progress01 = Mathf.Clamp01((float)(holdSeconds / requiredSeconds));

                GUILayout.Label(
                    string.Format(
                        inv,
                        "Status: {0}  |  Convoy Active: {1}  |  Reward: {2} Cr",
                        heist.Status,
                        worldEntities.HasActiveHeistConvoy ? "YES" : "NO",
                        heist.RewardCredits),
                    _badgeStyle);
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Target Speed: {0:F1} km/h (<= {1:F0} km/h)  |  Dmg: {2:F0}%  |  Hold: {3:F2} / {4:F1} s",
                        heist.LastTargetSpeedKph,
                        heist.TargetImmobilizeSpeedKph,
                        heist.LastTargetDamageNormalized * 100.0,
                        holdSeconds,
                        requiredSeconds),
                    _smallStyle);
                DrawInlineProgressBar(
                    progress01,
                    heist.Status == HeistMissionStatus.Completed
                        ? new Color(0.32f, 0.96f, 0.52f)
                        : new Color(1.0f, 0.74f, 0.22f));
            }
            else
            {
                GUILayout.Label("Status: Inactive (Reward: 3500 Cr when convoy immobilized for 2.5 s).", _smallStyle);
            }

            GUILayout.Space(8f);
            GUILayout.Label("Official Scrutineering & Race Entry (RACE-01 / RACE-02)", _headerStyle);
            RaceCompetitionState raceState = domainController.RaceState;
            string raceActiveLabel = domainController.IsOfficialRaceActive
                ? "OFFICIAL ACTIVE"
                : (domainController.IsIllegalRaceActive ? "ILLEGAL ACTIVE" : "IDLE");
            GUILayout.Label(
                string.Format(
                    inv,
                    "Race Mode: {0}  |  Official: {1} ({2} Pod)  |  Illegal: {3} ({4} Win)  |  Safety: {5:F2}",
                    raceActiveLabel,
                    raceState.OfficialRacesCompleted,
                    raceState.OfficialPodiums,
                    raceState.IllegalRacesCompleted,
                    raceState.IllegalWins,
                    raceState.PrototypeSafetyRating),
                _smallStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Check Official Scrutineering", GUILayout.Height(24f)))
                domainController.RunOfficialScrutineeringCheck();
            if (GUILayout.Button("Start Official Race", GUILayout.Height(24f)))
                domainController.StartOfficialRace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Illegal Race", GUILayout.Height(24f)))
                domainController.StartIllegalRace();
            if (GUILayout.Button("Finish Active Race", GUILayout.Height(24f)))
                domainController.FinishActiveRace(1);
            GUILayout.EndHorizontal();

            if (domainController.LastScrutineeringResult != null)
            {
                ScrutineeringResult sr = domainController.LastScrutineeringResult;
                Color prev = GUI.color;
                GUI.color = sr.Passed ? new Color(0.35f, 0.96f, 0.55f) : new Color(1.0f, 0.35f, 0.25f);
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Scrutineering: {0}  (Power {1:F1} kW, Mass {2:F0} kg, Wear {3:F1}%, Dmg {4:F1}%)",
                        sr.Passed ? "PASSED" : "FAILED",
                        sr.ObservedConditionUnmodified.PeakPowerKw,
                        sr.ObservedConditionUnmodified.CurbMassKg,
                        sr.ObservedConditionUnmodified.MaxTireWearNormalized * 100.0,
                        sr.ObservedConditionUnmodified.StructuralDamageNormalized * 100.0),
                    _badgeStyle);
                GUI.color = prev;

                for (int i = 0; i < sr.FailureReasons.Count; i++)
                    GUILayout.Label($"  • {sr.FailureReasons[i]}", _smallStyle);
            }

            if (domainController.LastRaceFinish != null)
            {
                RaceFinishRecord rf = domainController.LastRaceFinish;
                GUILayout.Label(
                    string.Format(
                        inv,
                        "Last Finish: {0} P{1} ({2}) | PlacementLocked={3} | PursuitContinuesPostFinish={4}",
                        rf.IsOfficial ? "OFFICIAL" : "ILLEGAL",
                        rf.Position,
                        rf.RaceId,
                        rf.PlacementLocked,
                        rf.PursuitContinuesPostFinish),
                    _badgeStyle);
            }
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
            GUILayout.Label("Garage Recovery, Salvage, Save & ReliefGrant (VEHICLE-01)", _headerStyle);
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

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save Garage JSON", GUILayout.Height(24f)))
                domainController.SaveGarageSnapshot();
            if (GUILayout.Button("Load Garage JSON", GUILayout.Height(24f)))
                domainController.LoadGarageSnapshot();
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(domainController.LastPersistenceStatus))
                GUILayout.Label($"Persistence: {domainController.LastPersistenceStatus}", _smallStyle);

            if (garage.OperableOwnedVehicleCount == 0)
            {
                GUILayout.Label(
                    domainController.IsFreeLoanerPveActive
                        ? "Free Stock Loaner PvE: ACTIVE (Complete run to claim ReliefGrant)"
                        : "Zero operable owned vehicles! Free Stock Loaner PvE eligible.",
                    _badgeStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Enter Free Loaner PvE", GUILayout.Height(26f)))
                    domainController.EnterFreeLoanerPveRun();
                if (GUILayout.Button("Complete Loaner PvE (-> ReliefGrant)", GUILayout.Height(26f)))
                    domainController.CompleteFreeLoanerPveRun();
                GUILayout.EndHorizontal();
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

        /// <summary>
        /// U-02 garage parts shop: buy into inventory, install / remove on the owned active vehicle, and show the
        /// <see cref="PartLoadoutSummary"/> that scrutineering uses. Install / remove rebuilds the vehicle in place,
        /// so it is only offered in the Garage Hub (buying is always allowed).
        /// </summary>
        private void DrawPartsShopSubTab(CultureInfo inv)
        {
            PlayerGarageState garage = domainController.PlayerGarage;
            OwnedVehicleRecord car = domainController.ActiveOwnedVehicle;
            bool inGarage = flowController == null || flowController.CurrentPhase == GameFlowPhase.GarageHub;
            // Lists are mutated only after the whole tab is laid out, so IMGUI control counts stay stable.
            string pendingBuy = null, pendingInstall = null, pendingRemove = null;

            GUILayout.Label("Aftermarket Parts Shop (T3-4)  [Prototype / Non-Final prices & effects]", _headerStyle);
            GUILayout.Label(
                string.Format(inv, "Credits: {0} Cr  |  Vehicle: {1} ({2})",
                    garage.Credits,
                    car != null ? car.VehicleId : "none",
                    car != null ? car.VehicleSpecId : "-"),
                _smallStyle);

            PartLoadoutSummary sum = domainController.ActiveLoadoutSummary;
            GUILayout.Label(
                string.Format(inv, "Loadout: {0} aftermarket part(s) | Highest Tier {1} | Gadget Rack: {2} | Added Mass {3:+0.0;-0.0;0} kg",
                    sum.AftermarketPartCount, sum.HighestPartTier, sum.HasTacticalGadgetHardware ? "YES (official grid banned)" : "no", sum.TotalAddedMassKg),
                _badgeStyle);
            if (bridge != null && !bridge.IsOwnedLoadoutActive)
                GUILayout.Label("Test-driving another roster car: parts apply when you switch back to the owned car.", _smallStyle);
            if (!inGarage)
                GUILayout.Label("Install / remove is only available in the Garage Hub.", _smallStyle);
            if (!string.IsNullOrEmpty(domainController.LastPartsShopStatus))
                GUILayout.Label(domainController.LastPartsShopStatus, _smallStyle);

            GUILayout.Space(4f);
            GUILayout.Label("CATALOG", _headerStyle);
            IReadOnlyList<AftermarketPartDefinition> catalog = AftermarketPartCatalog.All;
            for (int i = 0; i < catalog.Count; i++)
            {
                AftermarketPartDefinition def = catalog[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(
                    string.Format(inv, "{0} [{1}] T{2} — {3} Cr — {4}", def.DisplayName, def.Slot, def.Tier, def.PriceCredits, DescribePartEffect(def, inv)),
                    _smallStyle);
                GUI.enabled = garage.Credits >= def.PriceCredits;
                if (GUILayout.Button("Buy", GUILayout.Width(56f), GUILayout.Height(20f)))
                    pendingBuy = def.PartId;
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4f);
            GUILayout.Label($"INVENTORY ({garage.PartInventory.Count})", _headerStyle);
            for (int i = 0; i < garage.PartInventory.Count; i++)
            {
                InstalledPartRecord part = garage.PartInventory[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(part.DisplayName, _smallStyle);
                GUI.enabled = inGarage && car != null;
                if (GUILayout.Button("Install", GUILayout.Width(64f), GUILayout.Height(20f)))
                    pendingInstall = part.PartId;
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4f);
            GUILayout.Label("INSTALLED", _headerStyle);
            if (car != null)
            {
                for (int i = 0; i < car.InstalledParts.Count; i++)
                {
                    InstalledPartRecord part = car.InstalledParts[i];
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{part.DisplayName} ({part.Origin})", _smallStyle);
                    if (part.Origin == PartOwnershipOrigin.PlayerAftermarket)
                    {
                        GUI.enabled = inGarage;
                        if (GUILayout.Button("Remove", GUILayout.Width(64f), GUILayout.Height(20f)))
                            pendingRemove = part.PartId;
                        GUI.enabled = true;
                    }
                    GUILayout.EndHorizontal();
                }
            }

            if (pendingBuy != null)
                domainController.PurchasePart(pendingBuy);
            if (pendingInstall != null)
                domainController.InstallPart(pendingInstall);
            if (pendingRemove != null)
                domainController.UninstallPart(pendingRemove);
        }

        private static string DescribePartEffect(AftermarketPartDefinition def, CultureInfo inv)
        {
            List<string> parts = new List<string>();
            if (System.Math.Abs(def.TorqueScale - 1.0) > 1e-9) parts.Add(string.Format(inv, "torque x{0:F2}", def.TorqueScale));
            if (System.Math.Abs(def.BrakeTorqueScale - 1.0) > 1e-9) parts.Add(string.Format(inv, "brake x{0:F2}", def.BrakeTorqueScale));
            if (System.Math.Abs(def.TireFrictionMuDelta) > 1e-9) parts.Add(string.Format(inv, "grip {0:+0.00;-0.00}", def.TireFrictionMuDelta));
            if (System.Math.Abs(def.EngineInertiaScale - 1.0) > 1e-9) parts.Add(string.Format(inv, "engine inertia x{0:F2}", def.EngineInertiaScale));
            if (System.Math.Abs(def.AddedMassKg) > 1e-9) parts.Add(string.Format(inv, "{0:+0;-0} kg", def.AddedMassKg));
            if (def.IsTacticalGadgetHardware) parts.Add("gadget hardware");
            return parts.Count > 0 ? string.Join(", ", parts) : "-";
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

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(gadgetController.equipEmpEmitter ? "EMP Emitter (+28 kg) [ON]" : "EMP Emitter (+28 kg) [OFF]", GUILayout.Height(24f)))
                gadgetController.ToggleEquipEmpEmitter();
            if (GUILayout.Button(gadgetController.equipSmokeDispenser ? "Smoke Disp (+18 kg) [ON]" : "Smoke Disp (+18 kg) [OFF]", GUILayout.Height(24f)))
                gadgetController.ToggleEquipSmokeDispenser();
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
                    "Harpoon: {0} | Tension: {1:F0} N / Break {2:F0} N ({3:F0}%)",
                    gadgetController.IsHarpoonBroken ? "BROKEN" : (gadgetController.IsHarpoonActive ? "ACTIVE" : "IDLE"),
                    gadgetController.LastHarpoonTensionNewton,
                    gadgetController.HarpoonBreakForceNewton,
                    (double)gadgetController.HarpoonTensionNormalized * 100.0),
                _smallStyle);

            string v2vTarget = string.IsNullOrEmpty(gadgetController.ActiveV2VTargetLabel)
                ? "None"
                : gadgetController.ActiveV2VTargetLabel;
            GUILayout.Label(
                string.Format(
                    inv,
                    "V2V Tether: {0}  |  Target: {1}",
                    gadgetController.IsV2VTetherAttached ? "ATTACHED" : "DETACHED",
                    v2vTarget),
                _badgeStyle);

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

            double empCd = (double)gadgetController.EmpCooldownRemainingSeconds;
            double smokeCd = (double)gadgetController.SmokeCooldownRemainingSeconds;
            string empBtn = empCd > 0.05
                ? string.Format(inv, "[V] EMP Pulse ({0:F1} s)", empCd)
                : "[V] EMP Pulse (RDY)";
            string smokeBtn = gadgetController.IsSmokeActive
                ? "[B] Smoke Screen (ACTIVE)"
                : (smokeCd > 0.05
                    ? string.Format(inv, "[B] Smoke Screen ({0:F1} s)", smokeCd)
                    : "[B] Smoke Screen (RDY)");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(empBtn, GUILayout.Height(24f)))
                gadgetController.TriggerEmpPulse();
            if (GUILayout.Button(smokeBtn, GUILayout.Height(24f)))
                gadgetController.TriggerSmokeScreen();
            GUILayout.EndHorizontal();

            GUILayout.Label(
                string.Format(
                    inv,
                    "EMP Cooldown: {0:F1} s  |  Smoke: {1} (Cooldown {2:F1} s)",
                    empCd,
                    gadgetController.IsSmokeActive ? "ACTIVE" : "IDLE",
                    smokeCd),
                _smallStyle);

            GUILayout.Label($"Status: {gadgetController.LastStatusMessage}", _smallStyle);
        }

        private void DrawInlineProgressBar(float normalized01, Color fillColor)
        {
            Rect rect = GUILayoutUtility.GetRect(10f, 12f, GUILayout.ExpandWidth(true));
            Color prev = GUI.color;
            GUI.color = new Color(0.14f, 0.17f, 0.22f, 0.95f);
            GUI.DrawTexture(rect, _whiteTex);

            float clamped = Mathf.Clamp01(normalized01);
            if (clamped > 0.001f)
            {
                GUI.color = fillColor;
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * clamped, rect.height), _whiteTex);
            }

            GUI.color = prev;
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
