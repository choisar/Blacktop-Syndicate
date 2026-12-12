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
    /// Live observable telemetry HUD, PhysicsProfile switcher, and one-key JSON + Markdown exporter (AI-01).
    /// </summary>
    public sealed class TelemetryDebugHudAndExporter : MonoBehaviour
    {
        public VehicleSimulationBridge bridge;
        private string _lastExportStatus = "Press F9 (or click Export) to write JSON + Markdown telemetry.";

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
                ExportCurrentTelemetry();
        }

        public void ExportCurrentTelemetry()
        {
            if (bridge == null || bridge.Simulation == null || bridge.TelemetryRecorder == null)
                return;

            try
            {
                PlayerObservableTelemetryBundle bundle = bridge.TelemetryRecorder.BuildBundle(bridge.Simulation);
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

        private void OnGUI()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            VehicleSimulation sim = bridge.Simulation;
            VehiclePhysicalState s = sim.CurrentState;
            PhysicsProfile p = sim.ActiveProfile;
            CultureInfo inv = CultureInfo.InvariantCulture;

            GUILayout.BeginArea(new Rect(16f, 16f, 470f, 540f), GUI.skin.box);

            GUILayout.Label($"<b>BLACKTOP SYNDICATE — MVP Phase 1 Telemetry HUD</b>");
            GUILayout.Label($"Vehicle: {sim.Spec.DisplayName}  |  Tick: {s.Tick} ({s.ElapsedSeconds.ToString("F1", inv)} s)");

            Color prevColor = GUI.color;
            GUI.color = p.ProfileId == PhysicsProfilePresets.CompetitiveId
                ? new Color(1.0f, 0.55f, 0.25f)
                : new Color(0.35f, 0.95f, 0.55f);
            GUILayout.Label($"Active PhysicsProfile: [{p.ProfileId}]  (Nitrous Allowed: {sim.SessionCapabilities.AllowNitrous})");
            GUI.color = prevColor;

            string gearLabel = s.Powertrain.CurrentGear == -1
                ? "R"
                : (s.Powertrain.CurrentGear == 0 ? "N" : s.Powertrain.CurrentGear.ToString(inv));

            GUILayout.Space(4f);
            GUILayout.Label(string.Format(
                inv,
                "Speed: {0,6:F1} km/h   |   Gear: {1} ({2})   |   RPM: {3,5:F0} / {4:F0}",
                s.SpeedKph,
                gearLabel,
                bridge.autoShiftAssist ? "Auto" : "Manual",
                s.Powertrain.EngineRpm,
                sim.Spec.RedlineRpm));

            GUILayout.Label(string.Format(
                inv,
                "Coolant: {0:F1} °C   |   NOS: {1:F1}s {2}   |   Assists(Z): {3}",
                s.Powertrain.CoolantTemperatureCelsius,
                s.Powertrain.NitrousRemainingSeconds,
                s.Powertrain.IsNitrousActive ? "[FIRING]" : "",
                (p.AllowElectronicAssists && bridge.requestElectronicAssists) ? "ABS/TCS ON" : "OFF"));

            GUILayout.Label(string.Format(
                inv,
                "G-Force (Long / Lat): {0,+0.00;-0.00} G / {1,+0.00;-0.00} G   |   Yaw: {2,+0.0;-0.0} °/s",
                s.LongitudinalG,
                s.LateralG,
                s.YawRateDegPerSec));

            GUILayout.Label(string.Format(
                inv,
                "Chassis Pitch: {0,+0.00;-0.00}°   |   Roll: {1,+0.00;-0.00}°   |   Dist: {2:F0} m",
                s.Orientation.PitchDegrees,
                s.Orientation.RollDegrees,
                s.CumulativeDistanceMeters));

            GUILayout.Space(6f);
            GUILayout.Label("Wheel | Load(N) | SlipR | SlipA(°) | Temp(°C) | Wear(%) | Susp(mm)");
            DrawWheelRow("FL", s.FrontLeft, inv);
            DrawWheelRow("FR", s.FrontRight, inv);
            DrawWheelRow("RL", s.RearLeft, inv);
            DrawWheelRow("RR", s.RearRight, inv);

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Switch Profile [Tab]", GUILayout.Height(26f)))
                bridge.TogglePhysicsProfile();
            if (GUILayout.Button("Export JSON+MD [F9]", GUILayout.Height(26f)))
                ExportCurrentTelemetry();
            if (GUILayout.Button("Reset [R]", GUILayout.Height(26f)))
                bridge.ResetToSpawn();
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("Controls: WASD/Arrows Drive | Space Handbrake | LShift NOS | Q/E Shift | M Auto/Man");
            GUILayout.Label(_lastExportStatus);

            GUILayout.EndArea();
        }

        private static void DrawWheelRow(string label, in WheelDynamicState w, CultureInfo inv)
        {
            double slipDeg = w.LateralSlipAngleRadians * MathUtil.Rad2Deg;
            GUILayout.Label(string.Format(
                inv,
                "{0,-5} | {1,7:F0} | {2,+0.00;-0.00} | {3,8:F2} | {4,8:F1} | {5,7:F3} | {6,7:F1}",
                label,
                w.NormalLoadNewton,
                w.LongitudinalSlipRatio,
                slipDeg,
                w.SurfaceTemperatureCelsius,
                w.WearNormalized * 100.0,
                w.CompressionMeters * 1000.0));
        }
    }
}
