using System;
using System.Text.Json;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class TelemetryExportTests
    {
        [Fact]
        public void JsonAndMarkdownExporters_ProduceValidObservableTelemetryWithoutLeakingPrivateSolverConstants()
        {
            VehicleSimulation sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.IllegalRaceDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

            TelemetryRecorder recorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 10);

            for (int tick = 0; tick < 420; tick++)
            {
                double throttle = tick < 60 ? 0.0 : 0.90;
                double steer = tick > 340 ? 0.22 : 0.0;
                bool nos = tick > 260;
                sim.Step(new VehicleInputFrame(throttle: throttle, steer: steer, nitrousPressed: nos));
                recorder.ObserveStep(sim);
            }

            PlayerObservableTelemetryBundle bundle = recorder.BuildBundle(sim);
            Assert.Equal(42, bundle.Samples.Count);

            string json = TelemetryJsonExporter.ToJson(bundle);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            Assert.Equal(PlayerObservableTelemetryBundle.PrototypeSchemaVersion, root.GetProperty("schemaVersion").GetString());
            Assert.Equal("proto_coupe_rwd_30t", root.GetProperty("vehicleId").GetString());
            Assert.Equal(PhysicsProfilePresets.CompetitiveId, root.GetProperty("finalPhysicsProfileId").GetString());
            Assert.True(root.GetProperty("summary").GetProperty("peakSpeedKph").GetDouble() > 45.0);
            Assert.Equal(42, root.GetProperty("samples").GetArrayLength());

            JsonElement firstWheel = root.GetProperty("samples")[0].GetProperty("wheels").GetProperty("rearLeft");
            Assert.True(firstWheel.TryGetProperty("normalLoadNewton", out _));
            Assert.True(firstWheel.TryGetProperty("surfaceTempCelsius", out _));
            Assert.True(firstWheel.TryGetProperty("wearPercent", out _));

            // AI-01 Fairness Guardrail: internal physics-solver constants and profile assist gains must never be dumped
            Assert.DoesNotContain("baseTireFrictionMu", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tireLoadSensitivity", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("yawStabilityAssistGain", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("postPeakGripRetention", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("wheelspinLateralRetention", json, StringComparison.OrdinalIgnoreCase);

            string markdown = TelemetryMarkdownExporter.ToMarkdown(bundle);
            Assert.Contains("# Blacktop Syndicate — Observable Driving Telemetry Report", markdown, StringComparison.Ordinal);
            Assert.Contains("## 1. Garage Setup Snapshot", markdown, StringComparison.Ordinal);
            Assert.Contains("## 2. Stint Summary Metrics", markdown, StringComparison.Ordinal);
            Assert.Contains("## 3. Time-Series Telemetry Samples", markdown, StringComparison.Ordinal);
            Assert.Contains("Blacktop RS-30T Prototype Coupe", markdown, StringComparison.Ordinal);
        }
    }
}
