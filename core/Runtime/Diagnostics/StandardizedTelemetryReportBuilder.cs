using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Blacktop.Core.Telemetry;

namespace Blacktop.Core.Diagnostics
{
    /// <summary>
    /// Single deterministic statistical delta between baseline and candidate observable telemetry stints (AI-01).
    /// </summary>
    public sealed class StintComparisonDelta
    {
        public string MetricName { get; }
        public double BaselineValue { get; }
        public double CandidateValue { get; }
        public double DeltaValue { get; }
        public string Unit { get; }
        public string Interpretation { get; }

        public StintComparisonDelta(
            string metricName,
            double baselineValue,
            double candidateValue,
            string unit,
            string interpretation)
        {
            if (string.IsNullOrWhiteSpace(metricName))
                throw new ArgumentException("Metric name cannot be null or whitespace.", nameof(metricName));
            if (string.IsNullOrWhiteSpace(interpretation))
                throw new ArgumentException("Interpretation cannot be null or whitespace.", nameof(interpretation));

            MetricName = metricName;
            BaselineValue = SanitizeFinite(baselineValue);
            CandidateValue = SanitizeFinite(candidateValue);
            DeltaValue = CandidateValue - BaselineValue;
            Unit = unit ?? string.Empty;
            Interpretation = interpretation;
        }

        private static double SanitizeFinite(double value) =>
            (double.IsNaN(value) || double.IsInfinity(value)) ? 0.0 : value;
    }

    /// <summary>
    /// Deterministic standardized comparison report across two PlayerObservableTelemetryBundle runs (AI-01).
    /// </summary>
    public sealed class StandardizedComparisonReport
    {
        public string BaselineLabel { get; }
        public string CandidateLabel { get; }
        public IReadOnlyList<StintComparisonDelta> Deltas { get; }
        public string MarkdownSummary { get; }

        public StandardizedComparisonReport(
            string baselineLabel,
            string candidateLabel,
            IReadOnlyList<StintComparisonDelta> deltas,
            string markdownSummary)
        {
            if (string.IsNullOrWhiteSpace(baselineLabel))
                throw new ArgumentException("Baseline label cannot be null or whitespace.", nameof(baselineLabel));
            if (string.IsNullOrWhiteSpace(candidateLabel))
                throw new ArgumentException("Candidate label cannot be null or whitespace.", nameof(candidateLabel));
            if (deltas == null)
                throw new ArgumentNullException(nameof(deltas));
            if (string.IsNullOrWhiteSpace(markdownSummary))
                throw new ArgumentException("Markdown summary cannot be null or whitespace.", nameof(markdownSummary));

            StintComparisonDelta[] copied = new StintComparisonDelta[deltas.Count];
            for (int i = 0; i < deltas.Count; i++)
                copied[i] = deltas[i] ?? throw new ArgumentException("Deltas cannot contain null entries.", nameof(deltas));

            BaselineLabel = baselineLabel;
            CandidateLabel = candidateLabel;
            Deltas = Array.AsReadOnly(copied);
            MarkdownSummary = markdownSummary;
        }
    }

    /// <summary>
    /// Zero-LLM-cost pure-C# statistical comparison builder consuming ONLY PlayerObservableTelemetryBundle (AI-01).
    /// [Prototype / Non-Final — report formatting and tolerances DEFERRED under AI-01]
    /// </summary>
    public static class StandardizedTelemetryReportBuilder
    {
        public static StandardizedComparisonReport Compare(
            PlayerObservableTelemetryBundle baseline,
            PlayerObservableTelemetryBundle candidate,
            string baselineLabel = "Baseline",
            string candidateLabel = "Candidate")
        {
            if (baseline == null)
                throw new ArgumentNullException(nameof(baseline));
            if (candidate == null)
                throw new ArgumentNullException(nameof(candidate));
            if (baseline.Setup == null || baseline.Summary == null || baseline.Samples == null)
                throw new ArgumentException("Baseline telemetry bundle is missing Setup, Summary, or Samples.", nameof(baseline));
            if (candidate.Setup == null || candidate.Summary == null || candidate.Samples == null)
                throw new ArgumentException("Candidate telemetry bundle is missing Setup, Summary, or Samples.", nameof(candidate));

            string safeBaseLabel = string.IsNullOrWhiteSpace(baselineLabel) ? "Baseline" : baselineLabel.Trim();
            string safeCandLabel = string.IsNullOrWhiteSpace(candidateLabel) ? "Candidate" : candidateLabel.Trim();

            List<StintComparisonDelta> deltas = BuildMetricDeltas(baseline.Summary, candidate.Summary);
            string markdown = FormatMarkdownReport(baseline, candidate, safeBaseLabel, safeCandLabel, deltas);

            return new StandardizedComparisonReport(
                baselineLabel: safeBaseLabel,
                candidateLabel: safeCandLabel,
                deltas: deltas,
                markdownSummary: markdown);
        }

        private static List<StintComparisonDelta> BuildMetricDeltas(
            ObservableSummaryMetrics b,
            ObservableSummaryMetrics c)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            List<StintComparisonDelta> deltas = new List<StintComparisonDelta>(11)
            {
                CreateDelta(
                    "PeakSpeedKph", b.PeakSpeedKph, c.PeakSpeedKph, "km/h", 0.5,
                    d => d > 0.0
                        ? string.Format(inv, "Higher top speed (+{0:F1} km/h).", d)
                        : string.Format(inv, "Lower top speed ({0:F1} km/h).", d)),

                CreateDelta(
                    "PeakAccelerationG", b.PeakAccelerationG, c.PeakAccelerationG, "G", 0.02,
                    d => d > 0.0
                        ? string.Format(inv, "Stronger peak forward acceleration (+{0:F3} G).", d)
                        : string.Format(inv, "Lower peak forward acceleration ({0:F3} G).", d)),

                CreateDelta(
                    "PeakBrakingDecelerationG", b.PeakBrakingDecelerationG, c.PeakBrakingDecelerationG, "G", 0.02,
                    d => d > 0.0
                        ? string.Format(inv, "Stronger peak braking deceleration (+{0:F3} G).", d)
                        : string.Format(inv, "Reduced peak braking deceleration ({0:F3} G; check lockup or fade).", d)),

                CreateDelta(
                    "PeakAbsLateralG", b.PeakAbsLateralG, c.PeakAbsLateralG, "G", 0.02,
                    d => d > 0.0
                        ? string.Format(inv, "Higher peak cornering lateral grip (+{0:F3} G).", d)
                        : string.Format(inv, "Lower peak cornering lateral load ({0:F3} G).", d)),

                CreateDelta(
                    "PeakAbsYawRateDegPerSec", b.PeakAbsYawRateDegPerSec, c.PeakAbsYawRateDegPerSec, "deg/s", 1.5,
                    d => d > 0.0
                        ? string.Format(inv, "Higher peak yaw rotation (+{0:F1} deg/s; sharper turn-in or increased oversteer tendency).", d)
                        : string.Format(inv, "Lower peak yaw rotation ({0:F1} deg/s; calmer rear or increased understeer tendency).", d)),

                CreateDelta(
                    "FrontBrakeLockSampleCount", b.FrontBrakeLockSampleCount, c.FrontBrakeLockSampleCount, "samples", 0.5,
                    d => d > 0.0
                        ? string.Format(inv, "More front brake lockup samples (+{0:F0}).", d)
                        : string.Format(inv, "Fewer front brake lockup samples ({0:F0}).", d)),

                CreateDelta(
                    "RearBrakeLockSampleCount", b.RearBrakeLockSampleCount, c.RearBrakeLockSampleCount, "samples", 0.5,
                    d => d > 0.0
                        ? string.Format(inv, "More rear brake lockup samples (+{0:F0}; watch corner-entry stability).", d)
                        : string.Format(inv, "Fewer rear brake lockup samples ({0:F0}).", d)),

                CreateDelta(
                    "RearWheelspinSampleCount", b.RearWheelspinSampleCount, c.RearWheelspinSampleCount, "samples", 0.5,
                    d => d > 0.0
                        ? string.Format(inv, "More rear wheelspin samples (+{0:F0}; higher traction demand).", d)
                        : string.Format(inv, "Fewer rear wheelspin samples ({0:F0}; improved longitudinal traction).", d)),

                CreateDelta(
                    "GearShiftCount", b.GearShiftCount, c.GearShiftCount, "shifts", 0.5,
                    d => d > 0.0
                        ? string.Format(inv, "More gear shifts (+{0:F0}; shorter gearing or higher speed reach).", d)
                        : string.Format(inv, "Fewer gear shifts ({0:F0}).", d)),

                CreateDelta(
                    "PeakTireSurfaceTempCelsius", b.PeakTireSurfaceTempCelsius, c.PeakTireSurfaceTempCelsius, "C", 1.5,
                    d => d > 0.0
                        ? string.Format(inv, "Higher peak tire surface temperature (+{0:F1} C).", d)
                        : string.Format(inv, "Cooler peak tire surface temperature ({0:F1} C).", d)),

                CreateDelta(
                    "PeakBrakeTempCelsius", b.PeakBrakeTempCelsius, c.PeakBrakeTempCelsius, "C", 2.0,
                    d => d > 0.0
                        ? string.Format(inv, "Higher peak brake disc temperature (+{0:F1} C).", d)
                        : string.Format(inv, "Cooler peak brake disc temperature ({0:F1} C).", d))
            };

            return deltas;
        }

        private static StintComparisonDelta CreateDelta(
            string metricName,
            double baselineValue,
            double candidateValue,
            string unit,
            double tolerance,
            Func<double, string> describeChange)
        {
            double delta = candidateValue - baselineValue;
            string interpretation = System.Math.Abs(delta) <= tolerance
                ? "Unchanged within comparison tolerance."
                : describeChange(delta);

            return new StintComparisonDelta(
                metricName: metricName,
                baselineValue: baselineValue,
                candidateValue: candidateValue,
                unit: unit,
                interpretation: interpretation);
        }

        private static string FormatMarkdownReport(
            PlayerObservableTelemetryBundle baseline,
            PlayerObservableTelemetryBundle candidate,
            string baselineLabel,
            string candidateLabel,
            IReadOnlyList<StintComparisonDelta> deltas)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder(3072);

            string safeBase = SanitizeMarkdownCell(baselineLabel);
            string safeCand = SanitizeMarkdownCell(candidateLabel);

            sb.AppendLine("# Blacktop Syndicate — Standardized Telemetry Stint Comparison Report");
            sb.AppendLine();
            sb.AppendLine("- **Report Type:** Deterministic Pure-C# Observable Comparison *(Zero LLM Cost — AI-01)*");
            sb.AppendFormat(inv, "- **{0}:** vehicle=`{1}`, profile=`{2}`, samples={3}, duration={4:F2} s, distance={5:F1} m\n",
                safeBase, baseline.VehicleId, baseline.FinalPhysicsProfileId, baseline.Samples.Count, baseline.TotalElapsedSeconds, baseline.TotalDistanceMeters);
            sb.AppendFormat(inv, "- **{0}:** vehicle=`{1}`, profile=`{2}`, samples={3}, duration={4:F2} s, distance={5:F1} m\n",
                safeCand, candidate.VehicleId, candidate.FinalPhysicsProfileId, candidate.Samples.Count, candidate.TotalElapsedSeconds, candidate.TotalDistanceMeters);
            sb.AppendLine();

            sb.AppendLine("## 1. Setup Snapshot Comparison");
            sb.AppendLine();
            sb.AppendFormat(inv, "| Setup Parameter | {0} | {1} | Delta ({1} - {0}) |\n", safeBase, safeCand);
            sb.AppendLine("|---|---:|---:|---:|");
            ObservableSetupSnapshot bs = baseline.Setup;
            ObservableSetupSnapshot cs = candidate.Setup;
            AppendSetupRow(sb, inv, "Front Anti-Roll Bar (N/m)", bs.FrontAntiRollStiffnessNPerM, cs.FrontAntiRollStiffnessNPerM, "F0");
            AppendSetupRow(sb, inv, "Rear Anti-Roll Bar (N/m)", bs.RearAntiRollStiffnessNPerM, cs.RearAntiRollStiffnessNPerM, "F0");
            AppendSetupRow(sb, inv, "Front Spring Rate (N/m)", bs.FrontSpringRateNPerM, cs.FrontSpringRateNPerM, "F0");
            AppendSetupRow(sb, inv, "Rear Spring Rate (N/m)", bs.RearSpringRateNPerM, cs.RearSpringRateNPerM, "F0");
            AppendSetupRow(sb, inv, "Brake Bias Front (%)", bs.BrakeBiasFrontPercent, cs.BrakeBiasFrontPercent, "F1");
            AppendSetupRow(sb, inv, "Final Drive Ratio", bs.FinalDriveRatio, cs.FinalDriveRatio, "F2");
            AppendSetupRow(sb, inv, "LSD Locking (%)", bs.LsdLockingPercent, cs.LsdLockingPercent, "F1");
            AppendSetupRow(sb, inv, "Total Curb Mass (kg)", bs.TotalCurbMassKg, cs.TotalCurbMassKg, "F1");
            sb.AppendLine();

            sb.AppendLine("## 2. Standardized Statistical Metric Deltas");
            sb.AppendLine();
            sb.AppendFormat(inv, "| Metric | {0} | {1} | Delta | Unit | Interpretation |\n", safeBase, safeCand);
            sb.AppendLine("|---|---:|---:|---:|---|---|");
            for (int i = 0; i < deltas.Count; i++)
            {
                StintComparisonDelta d = deltas[i];
                string format = string.Equals(d.Unit, "samples", StringComparison.Ordinal) ||
                                string.Equals(d.Unit, "shifts", StringComparison.Ordinal)
                    ? "F0"
                    : (string.Equals(d.Unit, "G", StringComparison.Ordinal) ? "F3" : "F2");

                string signedDelta = FormatSigned(d.DeltaValue, format, inv);
                sb.AppendFormat(
                    inv,
                    "| `{0}` | {1} | {2} | {3} | {4} | {5} |\n",
                    d.MetricName,
                    d.BaselineValue.ToString(format, inv),
                    d.CandidateValue.ToString(format, inv),
                    signedDelta,
                    d.Unit,
                    SanitizeMarkdownCell(d.Interpretation));
            }
            sb.AppendLine();

            NpcEngineerDiagnosticEngine.ObservableObservationStats baseDigest =
                NpcEngineerDiagnosticEngine.ComputeObservationStats(baseline.Samples);
            NpcEngineerDiagnosticEngine.ObservableObservationStats candDigest =
                NpcEngineerDiagnosticEngine.ComputeObservationStats(candidate.Samples);

            sb.AppendLine("## 3. Balance & Driver Input Consistency Check");
            sb.AppendLine();
            sb.AppendFormat(inv, "| Observable Indicator | {0} | {1} | Delta |\n", safeBase, safeCand);
            sb.AppendLine("|---|---:|---:|---:|");
            AppendSetupRow(sb, inv, "Peak |Body Slip Angle| (deg)", baseDigest.PeakAbsBodySlipDeg, candDigest.PeakAbsBodySlipDeg, "F2");
            AppendSetupRow(sb, inv, "Cornering Mean Front |Lat Slip| (deg)", baseDigest.MeanFrontLatSlipDeg, candDigest.MeanFrontLatSlipDeg, "F2");
            AppendSetupRow(sb, inv, "Cornering Mean Rear |Lat Slip| (deg)", baseDigest.MeanRearLatSlipDeg, candDigest.MeanRearLatSlipDeg, "F2");
            AppendSetupRow(sb, inv, "Mean Throttle Input (0..1)", baseDigest.MeanThrottleInput, candDigest.MeanThrottleInput, "F3");
            AppendSetupRow(sb, inv, "Mean Brake Input (0..1)", baseDigest.MeanBrakeInput, candDigest.MeanBrakeInput, "F3");
            AppendSetupRow(sb, inv, "Mean |Steer Input| (0..1)", baseDigest.MeanAbsSteerInput, candDigest.MeanAbsSteerInput, "F3");
            sb.AppendLine();

            sb.AppendLine("## 4. Attribution & Uncertainty Caveats");
            sb.AppendLine();
            if (!string.Equals(baseline.FinalPhysicsProfileId, candidate.FinalPhysicsProfileId, StringComparison.Ordinal))
            {
                sb.AppendFormat(
                    inv,
                    "- **Profile Difference Caveat:** `{0}` ran under `{1}` while `{2}` ran under `{3}`; deltas reflect both profile behavior and setup/driver differences.\n",
                    safeBase, baseline.FinalPhysicsProfileId, safeCand, candidate.FinalPhysicsProfileId);
            }
            if (!string.Equals(baseline.VehicleId, candidate.VehicleId, StringComparison.Ordinal))
            {
                sb.AppendFormat(
                    inv,
                    "- **Vehicle Difference Caveat:** Vehicles differ (`{0}` vs `{1}`), so raw deltas are not isolated setup effects.\n",
                    baseline.VehicleId, candidate.VehicleId);
            }
            sb.AppendFormat(
                inv,
                "- **Input Consistency:** Mean driver inputs delta (throttle={0}, brake={1}, |steer|={2}); confirm similar driving lines before attributing all metric shifts solely to setup.\n",
                FormatSigned(candDigest.MeanThrottleInput - baseDigest.MeanThrottleInput, "F3", inv),
                FormatSigned(candDigest.MeanBrakeInput - baseDigest.MeanBrakeInput, "F3", inv),
                FormatSigned(candDigest.MeanAbsSteerInput - baseDigest.MeanAbsSteerInput, "F3", inv));

            return sb.ToString();
        }

        private static void AppendSetupRow(
            StringBuilder sb,
            CultureInfo inv,
            string label,
            double baselineVal,
            double candidateVal,
            string format)
        {
            double delta = candidateVal - baselineVal;
            sb.AppendFormat(
                inv,
                "| {0} | {1} | {2} | {3} |\n",
                label,
                FormatFinite(baselineVal, format, inv),
                FormatFinite(candidateVal, format, inv),
                FormatSigned(delta, format, inv));
        }

        private static string FormatFinite(double value, string format, CultureInfo inv)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return "0";
            return value.ToString(format, inv);
        }

        private static string FormatSigned(double value, string format, CultureInfo inv)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return "0";
            return value >= 0.0
                ? "+" + value.ToString(format, inv)
                : value.ToString(format, inv);
        }

        private static string SanitizeMarkdownCell(string raw) =>
            string.IsNullOrEmpty(raw) ? string.Empty : raw.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }
}
