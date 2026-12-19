using System;
using System.Globalization;
using System.IO;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Live observable telemetry HUD, driving instrument cluster (speed/gear/RPM/slip/audio),
    /// live garage setup drawer, PhysicsProfile switcher, and one-key JSON + Markdown exporter (AI-01).
    /// </summary>
    public sealed class TelemetryDebugHudAndExporter : MonoBehaviour
    {
        public VehicleSimulationBridge bridge;
        public VehicleProceduralAudioController audioController;
        public PrototypeTrackAutopilot autopilot;

        private string _lastExportStatus = "Press F9 (or click Export) to write JSON + Markdown telemetry.";
        private bool _showTelemetryPanel = false;
        private bool _showSetupDrawer = false;

        public void SetTelemetryVisible(bool visible) => _showTelemetryPanel = visible;

        private int _lastObservedShiftCounter = -1;
        private float _shiftFlashRemaining;
        private string _sessionId;
        private int _exportRunIndex;

        private Texture2D _whiteTex;
        private GUIStyle _cardStyle;
        private GUIStyle _speedStyle;
        private GUIStyle _gearStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _smallLabelStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _compactButtonStyle;

        private void Awake()
        {
            _sessionId = "unity_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            if (audioController == null)
                audioController = GetComponent<VehicleProceduralAudioController>();
            if (autopilot == null)
                autopilot = GetComponent<PrototypeTrackAutopilot>();
        }

        private void OnDestroy()
        {
            if (_whiteTex != null)
                Destroy(_whiteTex);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
                ExportCurrentTelemetry();

            if (Input.GetKeyDown(KeyCode.F1))
                _showTelemetryPanel = !_showTelemetryPanel;

            if (Input.GetKeyDown(KeyCode.F2))
                _showSetupDrawer = !_showSetupDrawer;

            if (_shiftFlashRemaining > 0f)
                _shiftFlashRemaining = Mathf.Max(0f, _shiftFlashRemaining - Time.deltaTime);

            if (bridge != null && bridge.Simulation != null)
            {
                int counter = bridge.Simulation.CurrentState.Powertrain.ShiftEventCounter;
                if (_lastObservedShiftCounter >= 0 && counter != _lastObservedShiftCounter)
                    _shiftFlashRemaining = 0.25f;
                _lastObservedShiftCounter = counter;
            }
        }

        public void ExportCurrentTelemetry()
        {
            if (bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return;

            try
            {
                _exportRunIndex++;
                string mode = (autopilot != null && autopilot.autopilotEnabled)
                    ? "bot_test"
                    : (bridge.IsStreetActionActive ? "street_action_track" : "competitive_track");
                TelemetrySessionContext ctx = new TelemetrySessionContext(
                    sessionId: _sessionId,
                    runId: $"run_{_exportRunIndex:D3}",
                    mode: mode,
                    vehiclePreset: bridge.Simulation.Spec.VehicleId);

                PlayerObservableTelemetryBundle bundle = bridge.TelemetryRecorder.BuildBundle(bridge.Simulation, ctx);
                string json = TelemetryJsonExporter.ToJson(bundle);
                string markdown = TelemetryMarkdownExporter.ToMarkdown(bundle);

                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.persistentDataPath;
                string exportDir = Path.Combine(projectRoot, "TelemetryExports");
                Directory.CreateDirectory(exportDir);

                string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string baseName = $"telemetry_{bundle.FinalPhysicsProfileId.ToLowerInvariant()}_{stamp}";
                string jsonPath = Path.Combine(exportDir, baseName + ".json");
                string mdPath = Path.Combine(exportDir, baseName + ".md");

                File.WriteAllText(jsonPath, json);
                File.WriteAllText(mdPath, markdown);

                _lastExportStatus = $"Exported ({bundle.Samples.Count} samples) -> {exportDir}/{baseName}.[json|md]";
                Debug.Log($"[Blacktop Telemetry] {_lastExportStatus}");
            }
            catch (Exception ex)
            {
                _lastExportStatus = $"Export failed: {ex.Message}";
                Debug.LogError($"[Blacktop Telemetry] {_lastExportStatus}");
            }
        }

        private void EnsureStyles()
        {
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }

            if (_cardStyle == null)
            {
                Texture2D cardBg = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                cardBg.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.11f, 0.84f));
                cardBg.Apply();

                _cardStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = cardBg, textColor = Color.white },
                    padding = new RectOffset(10, 10, 8, 8)
                };
            }

            if (_speedStyle == null)
            {
                _speedStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 40,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.LowerLeft,
                    normal = { textColor = Color.white }
                };
            }

            if (_gearStyle == null)
            {
                _gearStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 46,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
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

            if (_smallLabelStyle == null)
            {
                _smallLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    normal = { textColor = new Color(0.84f, 0.88f, 0.94f) }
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

            if (_compactButtonStyle == null)
            {
                _compactButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 11,
                    padding = new RectOffset(4, 4, 2, 2)
                };
            }
        }

        private void OnGUI()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            if (audioController == null)
                audioController = GetComponent<VehicleProceduralAudioController>();
            if (autopilot == null)
                autopilot = GetComponent<PrototypeTrackAutopilot>();

            EnsureStyles();

            VehicleSimulation sim = bridge.Simulation;
            VehiclePhysicalState s = sim.CurrentState;
            PhysicsProfile p = sim.ActiveProfile;
            CultureInfo inv = CultureInfo.InvariantCulture;

            if (_showTelemetryPanel)
                DrawTopLeftTelemetryPanel(sim, in s, p, inv);
            else
                DrawCollapsedTelemetryBar();

            if (_showSetupDrawer)
                DrawLiveSetupDrawer(sim, inv);

            DrawTopRightMissionPanel(in s, inv);
            DrawInstrumentCluster(sim, in s, p, inv);
        }

        private void DrawTopRightMissionPanel(in VehiclePhysicalState s, CultureInfo inv)
        {
            if (autopilot == null)
                return;

            const float w = 296f;
            const float h = 130f;
            float x = Screen.width - w - 16f;
            float y = 14f;

            GUILayout.BeginArea(new Rect(x, y, w, h), _cardStyle);
            Color prev = GUI.color;
            GUI.color = autopilot.MissionComplete
                ? new Color(0.35f, 0.96f, 0.55f)
                : (autopilot.autopilotEnabled ? new Color(0.45f, 0.85f, 1.0f) : Color.white);
            GUILayout.Label(
                string.Format(inv, "CIRCULAR MISSION [F3 Autopilot: {0}]", autopilot.autopilotEnabled ? "ON" : "OFF"),
                _badgeStyle);
            GUI.color = prev;

            DrawMissionLine(autopilot.LapCompleted, string.Format(inv, "Lap Complete: {0:F0}% ({1:F0} m)", autopilot.LapProgressPercent, s.CumulativeDistanceMeters));
            DrawMissionLine(autopilot.Condition1TopSpeedMet, string.Format(inv, "Cond 1 >=160 km/h (Peak: {0:F1})", autopilot.PeakSpeedKph));
            DrawMissionLine(autopilot.Condition2WallHitMet, string.Format(inv, "Cond 2 Wall Hit (Hits: {0})", autopilot.WallImpactCount));
            DrawMissionLine(autopilot.JumpAchieved, string.Format(inv, "Jump Ramp Air ({0:F2} s)", autopilot.TotalAirborneSeconds));
            GUILayout.EndArea();
        }

        private void DrawMissionLine(bool met, string text)
        {
            Color prev = GUI.color;
            GUI.color = met ? new Color(0.35f, 0.96f, 0.55f) : new Color(0.88f, 0.90f, 0.94f);
            GUILayout.Label((met ? "[OK] " : "[..] ") + text, _smallLabelStyle);
            GUI.color = prev;
        }

        private void DrawCollapsedTelemetryBar()
        {
            GUILayout.BeginArea(new Rect(14f, 14f, 250f, 36f), _cardStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("[F1] Telemetry", GUILayout.Height(22f)))
                _showTelemetryPanel = true;
            if (GUILayout.Button("[F2] Setup", GUILayout.Height(22f)))
                _showSetupDrawer = !_showSetupDrawer;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private static float ComputeTopLeftPanelWidth() => Mathf.Min(488f, Screen.width * 0.45f);

        private void DrawTopLeftTelemetryPanel(VehicleSimulation sim, in VehiclePhysicalState s, PhysicsProfile p, CultureInfo inv)
        {
            float panelW = ComputeTopLeftPanelWidth();
            float panelH = Mathf.Min(360f, Screen.height - 24f);
            GUILayout.BeginArea(new Rect(14f, 14f, panelW, panelH), _cardStyle);

            GUILayout.Label("BLACKTOP SYNDICATE — Phase 2 Integrated Telemetry", _headerStyle);
            GUILayout.Label($"Vehicle: {sim.Spec.DisplayName} [{sim.Spec.Drivetrain}]  |  Tick: {s.Tick} ({s.ElapsedSeconds.ToString("F1", inv)} s)", _smallLabelStyle);

            Color prevColor = GUI.color;
            GUI.color = p.ProfileId == PhysicsProfilePresets.CompetitiveId
                ? new Color(1.0f, 0.55f, 0.25f)
                : new Color(0.35f, 0.95f, 0.55f);
            GUILayout.Label($"Active Profile: [{p.ProfileId}]  |  NOS Allowed: {sim.SessionCapabilities.AllowNitrous}", _badgeStyle);
            GUI.color = prevColor;

            GUILayout.Label(string.Format(
                inv,
                "Coolant: {0:F1} °C  |  G (Long/Lat): {1:+0.00;-0.00} / {2:+0.00;-0.00} G  |  Yaw: {3:+0.0;-0.0} °/s",
                s.Powertrain.CoolantTemperatureCelsius,
                s.LongitudinalG,
                s.LateralG,
                s.YawRateDegPerSec), _smallLabelStyle);

            GUILayout.Label(string.Format(
                inv,
                "Pitch: {0:+0.00;-0.00;0.00}°  |  Roll: {1:+0.00;-0.00;0.00}°  |  Dist: {2:F0} m  |  Assists(Z): {3}",
                s.Orientation.PitchDegrees,
                s.Orientation.RollDegrees,
                s.CumulativeDistanceMeters,
                (p.AllowElectronicAssists && bridge.requestElectronicAssists) ? "ABS/TCS ON" : "OFF"), _smallLabelStyle);

            GUILayout.Space(4f);
            GUILayout.Label("Wheel | Load(N) | SlipR | SlipA(°) | SlipInt | Temp(°C) | Wear(%)", _smallLabelStyle);
            DrawWheelRow("FL", s.FrontLeft, inv);
            DrawWheelRow("FR", s.FrontRight, inv);
            DrawWheelRow("RL", s.RearLeft, inv);
            DrawWheelRow("RR", s.RearRight, inv);

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Profile [Tab]", _compactButtonStyle, GUILayout.MinWidth(84f), GUILayout.Height(24f)))
                bridge.TogglePhysicsProfile();
            if (GUILayout.Button("Export [F9]", _compactButtonStyle, GUILayout.MinWidth(76f), GUILayout.Height(24f)))
                ExportCurrentTelemetry();
            if (GUILayout.Button("Reset [R]", _compactButtonStyle, GUILayout.MinWidth(66f), GUILayout.Height(24f)))
                bridge.ResetToSpawn();
            if (GUILayout.Button("Car [C]", _compactButtonStyle, GUILayout.MinWidth(60f), GUILayout.Height(24f)))
                bridge.CycleRosterVehicle(1);
            if (GUILayout.Button("Hide [F1]", _compactButtonStyle, GUILayout.MinWidth(64f), GUILayout.Height(24f)))
                _showTelemetryPanel = false;
            if (GUILayout.Button(_showSetupDrawer ? "Setup [F2]*" : "Setup [F2]", _compactButtonStyle, GUILayout.MinWidth(74f), GUILayout.Height(24f)))
                _showSetupDrawer = !_showSetupDrawer;
            GUILayout.EndHorizontal();

            GUILayout.Label("Keys: WASD Drive | Space E-Brake | C Car | G/H/V/B Gadgets | F4-F6 Phase 2 | U Mute", _smallLabelStyle);
            GUILayout.Label(_lastExportStatus, _smallLabelStyle);

            GUILayout.EndArea();
        }

        private void DrawLiveSetupDrawer(VehicleSimulation sim, CultureInfo inv)
        {
            VehicleSetup current = sim.Setup;
            float leftX = _showTelemetryPanel ? ComputeTopLeftPanelWidth() + 24f : 14f;
            float drawerW = 290f;
            float topY = 14f;
            if (leftX + drawerW > Screen.width - 14f)
            {
                leftX = 14f;
                topY = _showTelemetryPanel ? 382f : 56f;
            }

            GUILayout.BeginArea(new Rect(leftX, topY, drawerW, 290f), _cardStyle);
            GUILayout.Label("Live Garage Setup [F2]", _headerStyle);

            float frontArb = (float)current.FrontAntiRollStiffnessNPerM;
            float rearArb = (float)current.RearAntiRollStiffnessNPerM;
            float brakeBiasPct = (float)(current.BrakeBiasFront * 100.0);
            float finalDrive = (float)current.FinalDriveRatio;
            float lsdPct = (float)(current.LsdLockingCoefficient * 100.0);

            GUILayout.Label(string.Format(inv, "Front ARB: {0:F0} N/m", frontArb), _smallLabelStyle);
            float nextFrontArb = GUILayout.HorizontalSlider(frontArb, 2000f, 60000f);

            GUILayout.Label(string.Format(inv, "Rear ARB: {0:F0} N/m", rearArb), _smallLabelStyle);
            float nextRearArb = GUILayout.HorizontalSlider(rearArb, 2000f, 60000f);

            GUILayout.Label(string.Format(inv, "Brake Bias Front: {0:F1}%", brakeBiasPct), _smallLabelStyle);
            float nextBrakeBiasPct = GUILayout.HorizontalSlider(brakeBiasPct, 35f, 80f);

            GUILayout.Label(string.Format(inv, "Final Drive Ratio: {0:F2}", finalDrive), _smallLabelStyle);
            float nextFinalDrive = GUILayout.HorizontalSlider(finalDrive, 2.80f, 4.60f);

            GUILayout.Label(string.Format(inv, "LSD Lock: {0:F0}%", lsdPct), _smallLabelStyle);
            float nextLsdPct = GUILayout.HorizontalSlider(lsdPct, 0f, 100f);

            bool changed =
                Mathf.Abs(nextFrontArb - frontArb) > 1f ||
                Mathf.Abs(nextRearArb - rearArb) > 1f ||
                Mathf.Abs(nextBrakeBiasPct - brakeBiasPct) > 0.05f ||
                Mathf.Abs(nextFinalDrive - finalDrive) > 0.005f ||
                Mathf.Abs(nextLsdPct - lsdPct) > 0.2f;

            if (changed)
            {
                VehicleSetup updated = current.Clone();
                updated.FrontAntiRollStiffnessNPerM = Math.Round(nextFrontArb / 100.0) * 100.0;
                updated.RearAntiRollStiffnessNPerM = Math.Round(nextRearArb / 100.0) * 100.0;
                updated.BrakeBiasFront = Math.Round(nextBrakeBiasPct * 2.0) / 200.0;
                updated.FinalDriveRatio = Math.Round(nextFinalDrive, 2);
                updated.LsdLockingCoefficient = Math.Round(nextLsdPct) / 100.0;
                bridge.ApplyLiveSetup(updated);
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset Setup", GUILayout.Height(24f)))
                bridge.ResetSetupToBaseline();
            if (GUILayout.Button("Close [F2]", GUILayout.Height(24f)))
                _showSetupDrawer = false;
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private void DrawInstrumentCluster(VehicleSimulation sim, in VehiclePhysicalState s, PhysicsProfile p, CultureInfo inv)
        {
            const float clusterW = 348f;
            const float clusterH = 224f;
            float x = Screen.width - clusterW - 16f;
            float y = Screen.height - clusterH - 16f;

            Rect cardRect = new Rect(x, y, clusterW, clusterH);
            GUI.Box(cardRect, GUIContent.none, _cardStyle);

            // Top badge row: Profile, Shift mode, Audio state
            bool isCompetitive = p.ProfileId == PhysicsProfilePresets.CompetitiveId;
            Color profileColor = isCompetitive ? new Color(1.0f, 0.55f, 0.20f) : new Color(0.28f, 0.92f, 0.56f);
            Color prevColor = GUI.color;
            GUI.color = profileColor;
            GUI.Label(new Rect(x + 12f, y + 8f, 165f, 20f), p.ProfileId + " [Tab]", _badgeStyle);
            GUI.color = prevColor;

            string shiftMode = bridge.autoShiftAssist ? "AUTO [M]" : "MAN [M]";
            GUI.Label(new Rect(x + 178f, y + 8f, 70f, 20f), shiftMode, _smallLabelStyle);

            bool muted = audioController != null && audioController.IsMuted;
            GUI.color = muted ? new Color(1f, 0.45f, 0.45f) : new Color(0.75f, 0.92f, 1f);
            GUI.Label(new Rect(x + 250f, y + 8f, 88f, 20f), muted ? "MUTE [U]" : "AUDIO [U]", _smallLabelStyle);
            GUI.color = prevColor;

            // Speed readout (km/h)
            string speedText = Mathf.RoundToInt((float)s.SpeedKph).ToString(inv);
            GUI.Label(new Rect(x + 14f, y + 32f, 155f, 52f), speedText, _speedStyle);
            GUI.Label(new Rect(x + 16f, y + 82f, 80f, 18f), "KM/H", _smallLabelStyle);

            // Gear box (R / N / 1..6)
            string gearLabel = s.Powertrain.CurrentGear == -1
                ? "R"
                : (s.Powertrain.CurrentGear == 0 ? "N" : s.Powertrain.CurrentGear.ToString(inv));

            float rpmRatio = Mathf.Clamp01((float)(s.Powertrain.EngineRpm / sim.Spec.RedlineRpm));
            Color gearColor = Color.white;
            if (s.Powertrain.IsRevLimiterActive || rpmRatio > 0.92f)
                gearColor = new Color(1f, 0.25f, 0.22f);
            else if (_shiftFlashRemaining > 0f)
                gearColor = new Color(1f, 0.75f, 0.22f);

            GUI.color = gearColor;
            GUI.Box(new Rect(x + 250f, y + 32f, 84f, 68f), gearLabel, _gearStyle);
            GUI.color = prevColor;

            // RPM Bar
            float barX = x + 14f;
            float barW = clusterW - 28f;
            Color rpmColor = rpmRatio >= 0.90f
                ? new Color(0.95f, 0.22f, 0.20f)
                : (rpmRatio >= 0.72f ? new Color(0.98f, 0.68f, 0.16f) : new Color(0.28f, 0.88f, 0.48f));
            DrawMeterBar(new Rect(barX, y + 106f, barW, 14f), rpmRatio, rpmColor);
            GUI.Label(
                new Rect(barX, y + 122f, barW, 18f),
                string.Format(inv, "RPM: {0:F0} / {1:F0}   Load: {2:F0}%",
                    s.Powertrain.EngineRpm,
                    sim.Spec.RedlineRpm,
                    s.Powertrain.EngineLoadNormalized * 100.0),
                _smallLabelStyle);

            // Compact pedal / slip / NOS / audio meters
            float halfW = (barW - 10f) * 0.5f;
            float thr = (float)sim.LastInput.Throttle;
            float brk = (float)System.Math.Max(sim.LastInput.Brake, sim.LastInput.Handbrake);
            float slip = (float)s.MaxTireSlipIntensity;
            float nosRatio = sim.Spec.NitrousCapacitySeconds > 0.0
                ? Mathf.Clamp01((float)(s.Powertrain.NitrousRemainingSeconds / sim.Spec.NitrousCapacitySeconds))
                : 0f;

            DrawLabeledMiniMeter(new Rect(barX, y + 146f, halfW, 16f), "THR", thr, new Color(0.25f, 0.90f, 0.45f));
            DrawLabeledMiniMeter(new Rect(barX + halfW + 10f, y + 146f, halfW, 16f), "BRK", brk, new Color(0.95f, 0.28f, 0.24f));

            Color slipCol = slip > 0.65f
                ? new Color(1.0f, 0.30f, 0.20f)
                : (slip > 0.30f ? new Color(1.0f, 0.74f, 0.18f) : new Color(0.45f, 0.82f, 0.98f));
            DrawLabeledMiniMeter(new Rect(barX, y + 168f, halfW, 16f), "SLIP", slip, slipCol);
            DrawLabeledMiniMeter(new Rect(barX + halfW + 10f, y + 168f, halfW, 16f), "NOS", nosRatio,
                s.Powertrain.IsNitrousActive ? new Color(0.20f, 0.95f, 1.0f) : new Color(0.18f, 0.58f, 0.86f));

            float engLvl = audioController != null ? audioController.EngineLevel : 0f;
            float skidLvl = audioController != null ? audioController.SkidLevel : 0f;
            DrawLabeledMiniMeter(new Rect(barX, y + 190f, halfW, 16f), "ENG", engLvl, new Color(0.68f, 0.82f, 1.0f));
            DrawLabeledMiniMeter(new Rect(barX + halfW + 10f, y + 190f, halfW, 16f), "SKID", skidLvl, new Color(0.98f, 0.58f, 0.24f));
        }

        private void DrawLabeledMiniMeter(Rect rect, string label, float value01, Color fillColor)
        {
            GUI.Label(new Rect(rect.x, rect.y - 1f, 38f, rect.height + 2f), label, _smallLabelStyle);
            DrawMeterBar(new Rect(rect.x + 38f, rect.y + 3f, rect.width - 38f, rect.height - 6f), value01, fillColor);
        }

        private void DrawMeterBar(Rect rect, float value01, Color fillColor)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0.14f, 0.17f, 0.22f, 0.95f);
            GUI.DrawTexture(rect, _whiteTex);

            float clamped = Mathf.Clamp01(value01);
            if (clamped > 0.001f)
            {
                GUI.color = fillColor;
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * clamped, rect.height), _whiteTex);
            }
            GUI.color = prev;
        }

        private void DrawWheelRow(string label, in WheelDynamicState w, CultureInfo inv)
        {
            double slipDeg = w.LateralSlipAngleRadians * MathUtil.Rad2Deg;
            GUILayout.Label(string.Format(
                inv,
                "{0,-3} | {1,6:F0} | {2,6:+0.00;-0.00;0.00} | {3,7:F1} | {4,6:F2} | {5,7:F1} | {6,6:F3}",
                label,
                w.NormalLoadNewton,
                w.LongitudinalSlipRatio,
                slipDeg,
                w.TireSlipIntensityNormalized,
                w.SurfaceTemperatureCelsius,
                w.WearNormalized * 100.0), _smallLabelStyle);
        }
    }
}
