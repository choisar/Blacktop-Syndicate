using System;
using System.Globalization;
using System.Text;

namespace Blacktop.Core.Telemetry
{
    /// <summary>
    /// Zero-dependency RFC 8259 JSON exporter for PlayerObservableTelemetryBundle using InvariantCulture (AI-01 / ARCH-01).
    /// </summary>
    public static class TelemetryJsonExporter
    {
        public static string ToJson(PlayerObservableTelemetryBundle bundle)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));

            StringBuilder sb = new StringBuilder(4096 + bundle.Samples.Count * 512);
            sb.AppendLine("{");
            AppendStringProp(sb, "schemaVersion", bundle.SchemaVersion, 1, true);
            AppendStringProp(sb, "schemaNotice", "Prototype non-final observable telemetry bundle (PHYS-MODEL / AI-01 DEFERRED)", 1, true);
            AppendStringProp(sb, "session_id", bundle.SessionId, 1, true);
            AppendStringProp(sb, "run_id", bundle.RunId, 1, true);
            AppendStringProp(sb, "mode", bundle.Mode, 1, true);
            AppendStringProp(sb, "vehicle_preset", bundle.VehiclePreset, 1, true);
            AppendStringProp(sb, "vehicleId", bundle.VehicleId, 1, true);
            AppendStringProp(sb, "vehicleDisplayName", bundle.VehicleDisplayName, 1, true);
            AppendStringProp(sb, "finalPhysicsProfileId", bundle.FinalPhysicsProfileId, 1, true);
            AppendNumberProp(sb, "fixedSimulationRateHz", bundle.FixedSimulationRateHz, "F2", 1, true);
            AppendIntProp(sb, "sampleIntervalTicks", bundle.SampleIntervalTicks, 1, true);
            AppendNumberProp(sb, "totalElapsedSeconds", bundle.TotalElapsedSeconds, "F4", 1, true);
            AppendNumberProp(sb, "totalDistanceMeters", bundle.TotalDistanceMeters, "F3", 1, true);

            // Setup object
            Indent(sb, 1).AppendLine("\"setup\": {");
            ObservableSetupSnapshot st = bundle.Setup;
            AppendNumberProp(sb, "totalCurbMassKg", st.TotalCurbMassKg, "F1", 2, true);
            AppendNumberProp(sb, "frontSpringRateNPerM", st.FrontSpringRateNPerM, "F1", 2, true);
            AppendNumberProp(sb, "rearSpringRateNPerM", st.RearSpringRateNPerM, "F1", 2, true);
            AppendNumberProp(sb, "frontDamperNSecPerM", st.FrontDamperNSecPerM, "F1", 2, true);
            AppendNumberProp(sb, "rearDamperNSecPerM", st.RearDamperNSecPerM, "F1", 2, true);
            AppendNumberProp(sb, "suspensionRestLengthMm", st.SuspensionRestLengthMm, "F1", 2, true);
            AppendNumberProp(sb, "frontAntiRollStiffnessNPerM", st.FrontAntiRollStiffnessNPerM, "F1", 2, true);
            AppendNumberProp(sb, "rearAntiRollStiffnessNPerM", st.RearAntiRollStiffnessNPerM, "F1", 2, true);
            AppendNumberProp(sb, "frontCamberDeg", st.FrontCamberDeg, "F2", 2, true);
            AppendNumberProp(sb, "rearCamberDeg", st.RearCamberDeg, "F2", 2, true);
            AppendNumberProp(sb, "brakeBiasFrontPercent", st.BrakeBiasFrontPercent, "F1", 2, true);
            AppendNumberProp(sb, "finalDriveRatio", st.FinalDriveRatio, "F3", 2, true);
            AppendNumberArrayProp(sb, "forwardGearRatios", st.ForwardGearRatios, "F3", 2, true);
            AppendNumberProp(sb, "lsdLockingPercent", st.LsdLockingPercent, "F1", 2, false);
            Indent(sb, 1).AppendLine("},");

            // Summary object
            Indent(sb, 1).AppendLine("\"summary\": {");
            ObservableSummaryMetrics sum = bundle.Summary;
            AppendNumberProp(sb, "peakSpeedKph", sum.PeakSpeedKph, "F2", 2, true);
            AppendNumberProp(sb, "peakAccelerationG", sum.PeakAccelerationG, "F3", 2, true);
            AppendNumberProp(sb, "peakBrakingDecelerationG", sum.PeakBrakingDecelerationG, "F3", 2, true);
            AppendNumberProp(sb, "peakAbsLateralG", sum.PeakAbsLateralG, "F3", 2, true);
            AppendNumberProp(sb, "peakEngineRpm", sum.PeakEngineRpm, "F0", 2, true);
            AppendNumberProp(sb, "peakCoolantTempCelsius", sum.PeakCoolantTempCelsius, "F2", 2, true);
            AppendNumberProp(sb, "peakTireSurfaceTempCelsius", sum.PeakTireSurfaceTempCelsius, "F2", 2, true);
            AppendNumberProp(sb, "peakBrakeTempCelsius", sum.PeakBrakeTempCelsius, "F2", 2, true);
            AppendNumberProp(sb, "maxTireWearPercent", sum.MaxTireWearPercent, "F4", 2, true);
            AppendIntProp(sb, "rearWheelspinSampleCount", sum.RearWheelspinSampleCount, 2, true);
            AppendIntProp(sb, "frontBrakeLockSampleCount", sum.FrontBrakeLockSampleCount, 2, true);
            AppendIntProp(sb, "gearShiftCount", sum.GearShiftCount, 2, true);
            AppendIntProp(sb, "maxGearReached", sum.MaxGearReached, 2, true);
            AppendNumberProp(sb, "peakAbsYawRateDegPerSec", sum.PeakAbsYawRateDegPerSec, "F2", 2, true);
            AppendNumberProp(sb, "peakTireSlipIntensity", sum.PeakTireSlipIntensity, "F3", 2, true);
            AppendIntProp(sb, "highSlipSampleCount", sum.HighSlipSampleCount, 2, true);
            AppendIntProp(sb, "rearBrakeLockSampleCount", sum.RearBrakeLockSampleCount, 2, true);
            AppendIntProp(sb, "airborneSampleCount", sum.AirborneSampleCount, 2, true);
            AppendIntProp(sb, "wallCollisionEventCount", sum.WallCollisionEventCount, 2, true);
            AppendNumberProp(sb, "peakCollisionImpulseNewtonSec", sum.PeakCollisionImpulseNewtonSec, "F1", 2, true);
            AppendNumberProp(sb, "finalStructuralDamagePercent", sum.FinalStructuralDamagePercent, "F2", 2, false);
            Indent(sb, 1).AppendLine("},");

            // Samples array
            Indent(sb, 1).AppendLine("\"samples\": [");
            for (int i = 0; i < bundle.Samples.Count; i++)
            {
                ObservableTelemetrySample s = bundle.Samples[i];
                bool hasMore = i < bundle.Samples.Count - 1;
                Indent(sb, 2).AppendLine("{");
                AppendLongProp(sb, "tick", s.Tick, 3, true);
                AppendLongProp(sb, "timestamp_ms", s.TimestampMs, 3, true);
                AppendNumberProp(sb, "timeSeconds", s.TimeSeconds, "F4", 3, true);
                AppendStringProp(sb, "activeProfileId", s.ActiveProfileId, 3, true);
                AppendNumberProp(sb, "speedKph", s.SpeedKph, "F2", 3, true);
                AppendNumberProp(sb, "longitudinalG", s.LongitudinalG, "F3", 3, true);
                AppendNumberProp(sb, "lateralG", s.LateralG, "F3", 3, true);
                AppendNumberProp(sb, "yawRateDegPerSec", s.YawRateDegPerSec, "F2", 3, true);
                AppendNumberProp(sb, "slip_angle_deg", s.BodySlipAngleDeg, "F2", 3, true);
                AppendNumberProp(sb, "pitchDeg", s.PitchDeg, "F2", 3, true);
                AppendNumberProp(sb, "rollDeg", s.RollDeg, "F2", 3, true);
                AppendNumberProp(sb, "headingYawDeg", s.HeadingYawDeg, "F2", 3, true);
                Indent(sb, 3).Append("\"positionMeters\": [")
                    .Append(FormatFinite(s.PositionMeters.X, "F3")).Append(", ")
                    .Append(FormatFinite(s.PositionMeters.Y, "F3")).Append(", ")
                    .Append(FormatFinite(s.PositionMeters.Z, "F3")).AppendLine("],");
                Indent(sb, 3).Append("\"forward\": [")
                    .Append(FormatFinite(s.ForwardVector.X, "F4")).Append(", ")
                    .Append(FormatFinite(s.ForwardVector.Y, "F4")).Append(", ")
                    .Append(FormatFinite(s.ForwardVector.Z, "F4")).AppendLine("],");
                Indent(sb, 3).Append("\"velocity\": [")
                    .Append(FormatFinite(s.VelocityMps.X, "F3")).Append(", ")
                    .Append(FormatFinite(s.VelocityMps.Y, "F3")).Append(", ")
                    .Append(FormatFinite(s.VelocityMps.Z, "F3")).AppendLine("],");
                Indent(sb, 3).Append("\"angular_velocity\": [")
                    .Append(FormatFinite(s.AngularVelocityRadPerSec.X, "F4")).Append(", ")
                    .Append(FormatFinite(s.AngularVelocityRadPerSec.Y, "F4")).Append(", ")
                    .Append(FormatFinite(s.AngularVelocityRadPerSec.Z, "F4")).AppendLine("],");
                AppendNumberProp(sb, "engineRpm", s.EngineRpm, "F0", 3, true);
                AppendIntProp(sb, "gear", s.Gear, 3, true);
                AppendNumberProp(sb, "coolantTempCelsius", s.CoolantTempCelsius, "F2", 3, true);
                AppendNumberProp(sb, "nitrousRemainingSeconds", s.NitrousRemainingSeconds, "F2", 3, true);
                AppendBoolProp(sb, "nitrousActive", s.NitrousActive, 3, true);
                AppendNumberProp(sb, "throttleInput", s.ThrottleInput, "F3", 3, true);
                AppendNumberProp(sb, "brakeInput", s.BrakeInput, "F3", 3, true);
                AppendNumberProp(sb, "steerInput", s.SteerInput, "F3", 3, true);
                AppendNumberProp(sb, "handbrakeInput", s.HandbrakeInput, "F3", 3, true);
                AppendBoolProp(sb, "drift_active", s.DriftActive, 3, true);
                AppendNumberProp(sb, "engineLoadNormalized", s.EngineLoadNormalized, "F3", 3, true);
                AppendNumberProp(sb, "maxTireSlipIntensity", s.MaxTireSlipIntensity, "F3", 3, true);
                AppendIntProp(sb, "shiftEventCounter", s.ShiftEventCounter, 3, true);
                AppendBoolProp(sb, "airborne", s.Airborne, 3, true);
                AppendNumberProp(sb, "collisionImpulseNewtonSec", s.CollisionImpulseNewtonSec, "F1", 3, true);
                AppendBoolProp(sb, "collision_flag", s.CollisionFlag, 3, true);
                AppendNumberProp(sb, "structuralDamageNormalized", s.StructuralDamageNormalized, "F4", 3, true);

                Indent(sb, 3).AppendLine("\"wheels\": {");
                AppendWheelObject(sb, "frontLeft", s.FrontLeft, 4, true);
                AppendWheelObject(sb, "frontRight", s.FrontRight, 4, true);
                AppendWheelObject(sb, "rearLeft", s.RearLeft, 4, true);
                AppendWheelObject(sb, "rearRight", s.RearRight, 4, false);
                Indent(sb, 3).AppendLine("}");

                Indent(sb, 2).AppendLine(hasMore ? "}," : "}");
            }
            Indent(sb, 1).AppendLine("]");
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendWheelObject(StringBuilder sb, string key, in ObservableWheelSample w, int indent, bool trailingComma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).AppendLine("\": {");
            AppendBoolProp(sb, "grounded", w.Grounded, indent + 1, true);
            AppendNumberProp(sb, "normalLoadNewton", w.NormalLoadNewton, "F1", indent + 1, true);
            AppendNumberProp(sb, "longitudinalSlipRatio", w.LongitudinalSlipRatio, "F4", indent + 1, true);
            AppendNumberProp(sb, "lateralSlipAngleDeg", w.LateralSlipAngleDeg, "F3", indent + 1, true);
            AppendNumberProp(sb, "surfaceTempCelsius", w.SurfaceTempCelsius, "F2", indent + 1, true);
            AppendNumberProp(sb, "wearPercent", w.WearPercent, "F4", indent + 1, true);
            AppendNumberProp(sb, "suspensionCompressionMm", w.SuspensionCompressionMm, "F2", indent + 1, true);
            AppendNumberProp(sb, "brakeTempCelsius", w.BrakeTempCelsius, "F2", indent + 1, true);
            AppendNumberProp(sb, "tireSlipIntensity", w.TireSlipIntensity, "F3", indent + 1, true);
            AppendBoolProp(sb, "wheelspin", w.IsWheelspin, indent + 1, true);
            AppendBoolProp(sb, "locked", w.IsLocked, indent + 1, false);
            Indent(sb, indent).AppendLine(trailingComma ? "}," : "}");
        }

        private static StringBuilder Indent(StringBuilder sb, int level) => sb.Append(' ', level * 2);

        private static void AppendStringProp(StringBuilder sb, string key, string value, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": \"")
                .Append(EscapeJson(value)).Append('"').AppendLine(comma ? "," : "");
        }

        private static void AppendNumberProp(StringBuilder sb, string key, double value, string format, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": ")
                .Append(FormatFinite(value, format)).AppendLine(comma ? "," : "");
        }

        private static void AppendIntProp(StringBuilder sb, string key, int value, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": ")
                .Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine(comma ? "," : "");
        }

        private static void AppendLongProp(StringBuilder sb, string key, long value, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": ")
                .Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine(comma ? "," : "");
        }

        private static void AppendBoolProp(StringBuilder sb, string key, bool value, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": ")
                .Append(value ? "true" : "false").AppendLine(comma ? "," : "");
        }

        private static void AppendNumberArrayProp(StringBuilder sb, string key, double[] values, string format, int indent, bool comma)
        {
            Indent(sb, indent).Append('"').Append(EscapeJson(key)).Append("\": [");
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(FormatFinite(values[i], format));
            }
            sb.Append(']').AppendLine(comma ? "," : "");
        }

        private static string FormatFinite(double value, string format)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return "0";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string EscapeJson(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            StringBuilder sb = new StringBuilder(raw.Length + 8);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:X4}", (int)c);
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Human- and external-LLM-friendly Markdown telemetry report exporter (AI-01).
    /// </summary>
    public static class TelemetryMarkdownExporter
    {
        public static string ToMarkdown(PlayerObservableTelemetryBundle bundle, int maxTableRows = 60)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));

            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder(4096);

            sb.AppendLine("# Blacktop Syndicate — Observable Driving Telemetry Report");
            sb.AppendLine();
            sb.AppendFormat(inv, "- **Schema Version:** `{0}` *(Prototype / Non-Final — PHYS-MODEL DEFERRED)*\n", bundle.SchemaVersion);
            sb.AppendFormat(inv, "- **Context:** session=`{0}`, run=`{1}`, mode=`{2}`, preset=`{3}`\n", bundle.SessionId, bundle.RunId, bundle.Mode, bundle.VehiclePreset);
            sb.AppendFormat(inv, "- **Vehicle:** {0} (`{1}`)\n", bundle.VehicleDisplayName, bundle.VehicleId);
            sb.AppendFormat(inv, "- **Final PhysicsProfile:** `{0}`\n", bundle.FinalPhysicsProfileId);
            sb.AppendFormat(inv, "- **Simulation Rate:** {0:F0} Hz (Sampled every {1} ticks)\n", bundle.FixedSimulationRateHz, bundle.SampleIntervalTicks);
            sb.AppendFormat(inv, "- **Total Elapsed Time:** {0:F2} s\n", bundle.TotalElapsedSeconds);
            sb.AppendFormat(inv, "- **Total Distance:** {0:F1} m\n", bundle.TotalDistanceMeters);
            sb.AppendLine();

            sb.AppendLine("## 1. Garage Setup Snapshot");
            sb.AppendLine();
            sb.AppendLine("| Parameter | Value |");
            sb.AppendLine("|---|---|");
            ObservableSetupSnapshot st = bundle.Setup;
            sb.AppendFormat(inv, "| Total Curb Mass | {0:F1} kg |\n", st.TotalCurbMassKg);
            sb.AppendFormat(inv, "| Springs (Front / Rear) | {0:F0} / {1:F0} N/m |\n", st.FrontSpringRateNPerM, st.RearSpringRateNPerM);
            sb.AppendFormat(inv, "| Dampers (Front / Rear) | {0:F0} / {1:F0} N·s/m |\n", st.FrontDamperNSecPerM, st.RearDamperNSecPerM);
            sb.AppendFormat(inv, "| Anti-Roll Bars (Front / Rear) | {0:F0} / {1:F0} N/m |\n", st.FrontAntiRollStiffnessNPerM, st.RearAntiRollStiffnessNPerM);
            sb.AppendFormat(inv, "| Camber (Front / Rear) | {0:F2}° / {1:F2}° |\n", st.FrontCamberDeg, st.RearCamberDeg);
            sb.AppendFormat(inv, "| Brake Bias (Front) | {0:F1}% |\n", st.BrakeBiasFrontPercent);
            sb.AppendFormat(inv, "| Final Drive / LSD Lock | {0:F2} / {1:F0}% |\n", st.FinalDriveRatio, st.LsdLockingPercent);
            sb.AppendLine();

            sb.AppendLine("## 2. Stint Summary Metrics");
            sb.AppendLine();
            sb.AppendLine("| Metric | Value |");
            sb.AppendLine("|---|---|");
            ObservableSummaryMetrics sum = bundle.Summary;
            sb.AppendFormat(inv, "| Peak Speed | {0:F1} km/h |\n", sum.PeakSpeedKph);
            sb.AppendFormat(inv, "| Peak Longitudinal Accel / Braking | +{0:F2} G / -{1:F2} G |\n", sum.PeakAccelerationG, sum.PeakBrakingDecelerationG);
            sb.AppendFormat(inv, "| Peak Lateral G | {0:F2} G |\n", sum.PeakAbsLateralG);
            sb.AppendFormat(inv, "| Peak Engine RPM | {0:F0} rpm |\n", sum.PeakEngineRpm);
            sb.AppendFormat(inv, "| Peak Coolant Temp | {0:F1} °C |\n", sum.PeakCoolantTempCelsius);
            sb.AppendFormat(inv, "| Peak Tire Surface Temp | {0:F1} °C |\n", sum.PeakTireSurfaceTempCelsius);
            sb.AppendFormat(inv, "| Peak Brake Disc Temp | {0:F1} °C |\n", sum.PeakBrakeTempCelsius);
            sb.AppendFormat(inv, "| Max Tire Wear | {0:F3}% |\n", sum.MaxTireWearPercent);
            sb.AppendFormat(inv, "| Rear Wheelspin Samples | {0} |\n", sum.RearWheelspinSampleCount);
            sb.AppendFormat(inv, "| Front Brake Lock Samples | {0} |\n", sum.FrontBrakeLockSampleCount);
            sb.AppendFormat(inv, "| Gear Shifts / Max Gear | {0} / {1} |\n", sum.GearShiftCount, sum.MaxGearReached);
            sb.AppendFormat(inv, "| Peak Abs Yaw Rate | {0:F1} °/s |\n", sum.PeakAbsYawRateDegPerSec);
            sb.AppendFormat(inv, "| Peak Tire Slip Intensity | {0:F2} |\n", sum.PeakTireSlipIntensity);
            sb.AppendFormat(inv, "| High Tire Slip Samples | {0} |\n", sum.HighSlipSampleCount);
            sb.AppendFormat(inv, "| Rear Brake Lock Samples | {0} |\n", sum.RearBrakeLockSampleCount);
            sb.AppendFormat(inv, "| Airborne Samples | {0} |\n", sum.AirborneSampleCount);
            sb.AppendFormat(inv, "| Wall Collision Events / Peak Impulse | {0} / {1:F0} N·s |\n", sum.WallCollisionEventCount, sum.PeakCollisionImpulseNewtonSec);
            sb.AppendFormat(inv, "| Final Structural Damage | {0:F2}% |\n", sum.FinalStructuralDamagePercent);
            sb.AppendLine();

            sb.AppendLine("## 3. Time-Series Telemetry Samples");
            sb.AppendLine();
            sb.AppendLine("| Time (s) | Profile | Speed (km/h) | Gear | RPM | Thr/Brk/Str | Long/Lat G | Yaw (°/s) | Tire Temp FL/FR/RL/RR (°C) |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");

            int total = bundle.Samples.Count;
            int stride = (maxTableRows > 0 && total > maxTableRows) ? System.Math.Max(1, total / maxTableRows) : 1;
            for (int i = 0; i < total; i += stride)
            {
                ObservableTelemetrySample s = bundle.Samples[i];
                sb.AppendFormat(
                    inv,
                    "| {0:F2} | `{1}` | {2:F1} | {3} | {4:F0} | {5:F2}/{6:F2}/{7:F2} | {8:F2}/{9:F2} | {10:F1} | {11:F1}/{12:F1}/{13:F1}/{14:F1} |\n",
                    s.TimeSeconds,
                    s.ActiveProfileId,
                    s.SpeedKph,
                    s.Gear,
                    s.EngineRpm,
                    s.ThrottleInput,
                    s.BrakeInput,
                    s.SteerInput,
                    s.LongitudinalG,
                    s.LateralG,
                    s.YawRateDegPerSec,
                    s.FrontLeft.SurfaceTempCelsius,
                    s.FrontRight.SurfaceTempCelsius,
                    s.RearLeft.SurfaceTempCelsius,
                    s.RearRight.SurfaceTempCelsius);
            }

            return sb.ToString();
        }
    }
}
