using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Blacktop.Core.Telemetry;

namespace Blacktop.Core.Diagnostics
{
    /// <summary>
    /// Diagnostic severity levels emitted by the free deterministic NPC Engineer (AI-01).
    /// </summary>
    public enum DiagnosticSeverity
    {
        Info = 0,
        Advisory = 1,
        Warning = 2,
        Critical = 3
    }

    /// <summary>
    /// Single causal heuristic diagnostic finding grounded strictly in PlayerObservableTelemetryBundle (AI-01).
    /// Always pairs observed symptoms with probable causes, setup/driving directions, and explicit uncertainty bounds.
    /// </summary>
    public sealed class DiagnosticFinding
    {
        public string Code { get; }
        public string Subsystem { get; }
        public DiagnosticSeverity Severity { get; }
        public string ObservedSymptom { get; }
        public IReadOnlyList<string> ProbableCauses { get; }
        public IReadOnlyList<string> SuggestedDirections { get; }
        public string UncertaintyNote { get; }

        public DiagnosticFinding(
            string code,
            string subsystem,
            DiagnosticSeverity severity,
            string observedSymptom,
            IReadOnlyList<string> probableCauses,
            IReadOnlyList<string> suggestedDirections,
            string uncertaintyNote)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Diagnostic finding code cannot be null or whitespace.", nameof(code));
            if (string.IsNullOrWhiteSpace(subsystem))
                throw new ArgumentException("Diagnostic finding subsystem cannot be null or whitespace.", nameof(subsystem));
            if (string.IsNullOrWhiteSpace(observedSymptom))
                throw new ArgumentException("Observed symptom cannot be null or whitespace.", nameof(observedSymptom));
            if (string.IsNullOrWhiteSpace(uncertaintyNote))
                throw new ArgumentException("Uncertainty note cannot be null or whitespace (AI-01).", nameof(uncertaintyNote));
            if (probableCauses == null)
                throw new ArgumentNullException(nameof(probableCauses));
            if (suggestedDirections == null)
                throw new ArgumentNullException(nameof(suggestedDirections));

            string[] cleanedCauses = CleanNonEmptyEntries(probableCauses, nameof(probableCauses));
            string[] cleanedDirections = CleanNonEmptyEntries(suggestedDirections, nameof(suggestedDirections));

            Code = code;
            Subsystem = subsystem;
            Severity = severity;
            ObservedSymptom = observedSymptom;
            ProbableCauses = Array.AsReadOnly(cleanedCauses);
            SuggestedDirections = Array.AsReadOnly(cleanedDirections);
            UncertaintyNote = uncertaintyNote;
        }

        private static string[] CleanNonEmptyEntries(IReadOnlyList<string> source, string paramName)
        {
            List<string> list = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                string item = source[i];
                if (!string.IsNullOrWhiteSpace(item))
                    list.Add(item.Trim());
            }

            if (list.Count == 0)
                throw new ArgumentException("Diagnostic finding list must contain at least one non-empty item.", paramName);

            return list.ToArray();
        }
    }

    /// <summary>
    /// Deterministic pure-C# NPC Engineer diagnostic report produced from PlayerObservableTelemetryBundle (AI-01).
    /// </summary>
    public sealed class NpcEngineerDiagnosisReport
    {
        public string VehicleId { get; }
        public string ProfileId { get; }
        public int AnalyzedSampleCount { get; }
        public string OverallSummary { get; }
        public IReadOnlyList<DiagnosticFinding> Findings { get; }
        public string DriverVsMachineNote { get; }

        public NpcEngineerDiagnosisReport(
            string vehicleId,
            string profileId,
            int analyzedSampleCount,
            string overallSummary,
            IReadOnlyList<DiagnosticFinding> findings,
            string driverVsMachineNote)
        {
            if (string.IsNullOrWhiteSpace(overallSummary))
                throw new ArgumentException("Overall summary cannot be null or whitespace.", nameof(overallSummary));
            if (string.IsNullOrWhiteSpace(driverVsMachineNote))
                throw new ArgumentException("Driver vs machine note cannot be null or whitespace.", nameof(driverVsMachineNote));
            if (findings == null)
                throw new ArgumentNullException(nameof(findings));

            DiagnosticFinding[] copiedFindings = new DiagnosticFinding[findings.Count];
            for (int i = 0; i < findings.Count; i++)
            {
                copiedFindings[i] = findings[i] ?? throw new ArgumentException("Findings cannot contain null entries.", nameof(findings));
            }

            VehicleId = vehicleId ?? string.Empty;
            ProfileId = profileId ?? string.Empty;
            AnalyzedSampleCount = analyzedSampleCount;
            OverallSummary = overallSummary;
            Findings = Array.AsReadOnly(copiedFindings);
            DriverVsMachineNote = driverVsMachineNote;
        }
    }

    /// <summary>
    /// Free, zero-LLM-cost deterministic rule/heuristic NPC Engineer analyzer consuming ONLY PlayerObservableTelemetryBundle (AI-01).
    /// Never accesses or emits internal physics-solver constants.
    /// [Prototype / Non-Final — heuristic thresholds DEFERRED under AI-01 / PHYS-MODEL]
    /// </summary>
    public static class NpcEngineerDiagnosticEngine
    {
        // [Prototype / Non-Final — heuristic thresholds DEFERRED under AI-01 / PHYS-MODEL]
        private const int MinimumSampleCountForRates = 5;
        private const int MinimumCorneringSamples = 3;
        private const double CorneringMinSpeedKph = 25.0;
        private const double CorneringMinSteerInput = 0.12;
        private const double CorneringMinLateralG = 0.25;
        private const double BrakingSampleMinInput = 0.20;
        private const double BrakingSampleMinSpeedKph = 12.0;
        private const double DeepBrakeLockSlipThreshold = -0.50;
        private const double WotMinThrottleInput = 0.70;

        public static NpcEngineerDiagnosisReport Analyze(PlayerObservableTelemetryBundle bundle)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));
            if (bundle.Setup == null)
                throw new ArgumentException("Telemetry bundle Setup cannot be null.", nameof(bundle));
            if (bundle.Summary == null)
                throw new ArgumentException("Telemetry bundle Summary cannot be null.", nameof(bundle));
            if (bundle.Samples == null)
                throw new ArgumentException("Telemetry bundle Samples cannot be null.", nameof(bundle));

            ObservableObservationStats stats = ObservableObservationStats.Compute(bundle.Samples);
            List<DiagnosticFinding> findings = new List<DiagnosticFinding>(8);

            bool hasEnoughSamples = bundle.Samples.Count >= MinimumSampleCountForRates && bundle.TotalElapsedSeconds >= 0.25;
            if (!hasEnoughSamples)
            {
                findings.Add(BuildInsufficientDataFinding(bundle));
            }

            if (hasEnoughSamples)
            {
                EvaluateChassisBalance(bundle, in stats, findings);
            }

            EvaluateBrakes(bundle, in stats, findings);
            EvaluateDrivetrainAndGearing(bundle, in stats, findings);
            EvaluateThermalAndWear(bundle, in stats, findings);
            EvaluateCollisionIntegrity(bundle, findings);

            if (findings.Count == 0)
            {
                findings.Add(BuildNominalBaselineFinding(bundle, in stats));
            }

            // Deterministic ordering: highest severity first, preserving rule emission order on ties.
            findings.Sort((a, b) => b.Severity.CompareTo(a.Severity));

            string driverVsMachineNote = BuildDriverVsMachineNote(bundle, in stats);
            string overallSummary = BuildOverallSummary(bundle, findings);

            return new NpcEngineerDiagnosisReport(
                vehicleId: bundle.VehicleId,
                profileId: bundle.FinalPhysicsProfileId,
                analyzedSampleCount: bundle.Samples.Count,
                overallSummary: overallSummary,
                findings: findings,
                driverVsMachineNote: driverVsMachineNote);
        }

        private static DiagnosticFinding BuildInsufficientDataFinding(PlayerObservableTelemetryBundle bundle)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            return new DiagnosticFinding(
                code: "TEL-INSUFFICIENT-DATA",
                subsystem: "Telemetry",
                severity: DiagnosticSeverity.Advisory,
                observedSymptom: string.Format(
                    inv,
                    "Only {0} sample(s) over {1:F2} s ({2:F1} m) recorded; dynamic cornering and gearing balance trends cannot be reliably isolated.",
                    bundle.Samples.Count,
                    bundle.TotalElapsedSeconds,
                    bundle.TotalDistanceMeters),
                probableCauses: new[]
                {
                    "Stint ended too early or telemetry sample interval skipped transient driving maneuvers.",
                    "Vehicle remained stationary or near-stationary during the recorded window."
                },
                suggestedDirections: new[]
                {
                    "Record at least 3-5 seconds of active acceleration, braking, and steady-state cornering before tuning setup values.",
                    "Keep sample interval tight enough to capture transient lockup and slip spikes."
                },
                uncertaintyNote: "Confidence is very low due to insufficient sample count and short stint duration; summary peaks may miss transient events.");
        }

        private static void EvaluateChassisBalance(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats,
            List<DiagnosticFinding> findings)
        {
            if (stats.CorneringSampleCount < MinimumCorneringSamples)
                return;

            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSetupSnapshot setup = bundle.Setup;
            ObservableSummaryMetrics sum = bundle.Summary;

            double slipDiffFrontMinusRear = stats.MeanFrontLatSlipDeg - stats.MeanRearLatSlipDeg;
            double handbrakeShare = (double)stats.CorneringHandbrakeSampleCount / stats.CorneringSampleCount;
            double arbTotal = setup.FrontAntiRollStiffnessNPerM + setup.RearAntiRollStiffnessNPerM;
            double frontArbSharePct = arbTotal > 1e-3 ? (setup.FrontAntiRollStiffnessNPerM / arbTotal) * 100.0 : 50.0;

            bool rearArbBiased = setup.RearAntiRollStiffnessNPerM > setup.FrontAntiRollStiffnessNPerM * 1.25;
            bool frontArbBiased = setup.FrontAntiRollStiffnessNPerM > setup.RearAntiRollStiffnessNPerM * 1.50;

            // [Prototype / Non-Final — heuristic thresholds DEFERRED under AI-01]
            bool oversteerTriggered =
                (sum.PeakAbsYawRateDegPerSec >= 75.0 && stats.PeakCornerBodySlipDeg >= 10.0) ||
                (stats.PeakCornerBodySlipDeg >= 15.0 && handbrakeShare < 0.40) ||
                (slipDiffFrontMinusRear <= -1.5 && (sum.PeakAbsYawRateDegPerSec >= 55.0 || rearArbBiased)) ||
                (setup.RearAntiRollStiffnessNPerM > setup.FrontAntiRollStiffnessNPerM * 1.80 && sum.PeakAbsYawRateDegPerSec >= 60.0);

            if (oversteerTriggered)
            {
                DiagnosticSeverity severity;
                if (sum.PeakAbsYawRateDegPerSec >= 120.0 || stats.PeakCornerBodySlipDeg >= 35.0)
                    severity = DiagnosticSeverity.Critical;
                else if (sum.PeakAbsYawRateDegPerSec >= 75.0 || stats.PeakCornerBodySlipDeg >= 15.0)
                    severity = DiagnosticSeverity.Warning;
                else
                    severity = DiagnosticSeverity.Advisory;

                List<string> causes = new List<string>(4);
                if (rearArbBiased)
                {
                    causes.Add(string.Format(
                        inv,
                        "Rear anti-roll bar ({0:F0} N/m) is stiffer than front ({1:F0} N/m, {2:F1}% front ARB share), overloading the outside rear tire in corners.",
                        setup.RearAntiRollStiffnessNPerM,
                        setup.FrontAntiRollStiffnessNPerM,
                        frontArbSharePct));
                }
                if (stats.CorneringWheelspinSampleCount >= 3)
                {
                    causes.Add(string.Format(
                        inv,
                        "Throttle-on rear wheelspin occurred in {0} cornering sample(s), saturating rear lateral traction.",
                        stats.CorneringWheelspinSampleCount));
                }
                if (stats.CorneringRearLockSampleCount >= 2 || sum.RearBrakeLockSampleCount > sum.FrontBrakeLockSampleCount + 5)
                {
                    causes.Add("Rear brake lockup under trail-braking reduced rear lateral stability at turn-in.");
                }
                if (stats.CorneringHandbrakeSampleCount > 0)
                {
                    causes.Add(string.Format(
                        inv,
                        "Handbrake input was active in {0} of {1} cornering sample(s), intentionally initiating rear slip.",
                        stats.CorneringHandbrakeSampleCount,
                        stats.CorneringSampleCount));
                }
                if (causes.Count == 0)
                {
                    causes.Add("Rear lateral slip exceeded front lateral grip under cornering load transfer or rapid steering snap.");
                }

                List<string> directions = new List<string>(4);
                if (rearArbBiased)
                {
                    directions.Add("Soften RearAntiRollStiffnessNPerM and/or stiffen FrontAntiRollStiffnessNPerM toward a balanced front/rear split to calm mid-corner yaw.");
                }
                else
                {
                    directions.Add("Slightly stiffen FrontAntiRollStiffnessNPerM or soften rear spring/damper support to shift lateral load transfer forward.");
                }
                if (stats.CorneringWheelspinSampleCount >= 3)
                {
                    directions.Add("Smooth corner-exit throttle application or consider tuning LsdLockingPercent / longer FinalDriveRatio.");
                }
                if (stats.CorneringRearLockSampleCount >= 2)
                {
                    directions.Add("Shift BrakeBiasFrontPercent forward by 2-4% if instability begins on corner-entry braking.");
                }
                directions.Add("Validate balance with a steady-radius, constant-throttle corner sweep without handbrake input.");

                findings.Add(new DiagnosticFinding(
                    code: "BAL-OVERSTEER",
                    subsystem: "ChassisBalance",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Oversteer / high yaw rotation observed: peak yaw rate {0:F1} deg/s, peak lateral {1:F2} G, peak corner body slip {2:F1} deg, mean slip angle front {3:F2} deg vs rear {4:F2} deg (ARB {5:F0}/{6:F0} N/m).",
                        sum.PeakAbsYawRateDegPerSec,
                        sum.PeakAbsLateralG,
                        stats.PeakCornerBodySlipDeg,
                        stats.MeanFrontLatSlipDeg,
                        stats.MeanRearLatSlipDeg,
                        setup.FrontAntiRollStiffnessNPerM,
                        setup.RearAntiRollStiffnessNPerM),
                    probableCauses: causes,
                    suggestedDirections: directions,
                    uncertaintyNote: "Observable telemetry alone cannot fully separate intentional driver drift/aggressive steering snap from pure steady-state mechanical oversteer without controlled constant-radius runs; road surface friction variations or stability assists may also alter peak yaw rate."));
            }

            bool isSevereSpin = stats.PeakCornerBodySlipDeg >= 30.0;
            bool understeerTriggered = !isSevereSpin && (
                slipDiffFrontMinusRear >= 3.5 ||
                (frontArbBiased && sum.PeakAbsYawRateDegPerSec < 55.0 && slipDiffFrontMinusRear >= -0.5) ||
                stats.CorneringFrontLockSampleCount >= 3);

            if (understeerTriggered)
            {
                DiagnosticSeverity severity = (slipDiffFrontMinusRear >= 5.0 ||
                    stats.CorneringFrontLockSampleCount >= 5 ||
                    (setup.FrontAntiRollStiffnessNPerM > setup.RearAntiRollStiffnessNPerM * 2.0 && sum.PeakAbsLateralG >= 0.5))
                    ? DiagnosticSeverity.Warning
                    : DiagnosticSeverity.Advisory;

                List<string> causes = new List<string>(4);
                if (frontArbBiased)
                {
                    causes.Add(string.Format(
                        inv,
                        "Front anti-roll bar ({0:F0} N/m) is significantly stiffer than rear ({1:F0} N/m, {2:F1}% front ARB share), overloading the outside front tire.",
                        setup.FrontAntiRollStiffnessNPerM,
                        setup.RearAntiRollStiffnessNPerM,
                        frontArbSharePct));
                }
                if (stats.CorneringFrontLockSampleCount >= 3 || sum.FrontBrakeLockSampleCount > sum.RearBrakeLockSampleCount + 5)
                {
                    causes.Add(string.Format(
                        inv,
                        "Front brake lockup during turn-in ({0} cornering front-lock samples, {1} total) consumed front tire grip capacity.",
                        stats.CorneringFrontLockSampleCount,
                        sum.FrontBrakeLockSampleCount));
                }
                if (stats.FullSteerLockSampleCount > stats.CorneringSampleCount / 2)
                {
                    causes.Add("Prolonged full-lock steering input pushed front slip angle past peak cornering grip.");
                }
                if (causes.Count == 0)
                {
                    causes.Add("Front axle lateral slip angle exceeded rear slip angle, limiting front turn-in bite.");
                }

                List<string> directions = new List<string>(4);
                if (frontArbBiased)
                {
                    directions.Add("Soften FrontAntiRollStiffnessNPerM and/or stiffen RearAntiRollStiffnessNPerM to relieve front outside tire load.");
                }
                else
                {
                    directions.Add("Reduce front spring/ARB stiffness slightly or add negative FrontCamberDeg within tire temperature limits.");
                }
                if (stats.CorneringFrontLockSampleCount >= 3 || sum.FrontBrakeLockSampleCount >= 4)
                {
                    directions.Add("Trail off brake pressure smoothly before turn-in or shift BrakeBiasFrontPercent rearward by 2-3%.");
                }
                directions.Add("Unwind excessive steering angle on entry so front tires stay near optimal slip rather than plowing.");

                findings.Add(new DiagnosticFinding(
                    code: "BAL-UNDERSTEER",
                    subsystem: "ChassisBalance",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Understeer / front-limited turn-in observed: mean front slip {0:F2} deg vs rear {1:F2} deg, peak yaw rate {2:F1} deg/s at {3:F2} G lateral, front lock samples {4} (ARB {5:F0}/{6:F0} N/m).",
                        stats.MeanFrontLatSlipDeg,
                        stats.MeanRearLatSlipDeg,
                        sum.PeakAbsYawRateDegPerSec,
                        sum.PeakAbsLateralG,
                        sum.FrontBrakeLockSampleCount,
                        setup.FrontAntiRollStiffnessNPerM,
                        setup.RearAntiRollStiffnessNPerM),
                    probableCauses: causes,
                    suggestedDirections: directions,
                    uncertaintyNote: "High front slip angle can result from either front-stiff mechanical balance or driver over-entry speed / excessive steering lock; track camber and local asphalt friction changes cannot be ruled out from summary metrics alone."));
            }

            if (!oversteerTriggered && !understeerTriggered)
            {
                findings.Add(new DiagnosticFinding(
                    code: "BAL-NEUTRAL",
                    subsystem: "ChassisBalance",
                    severity: DiagnosticSeverity.Info,
                    observedSymptom: string.Format(
                        inv,
                        "Balanced cornering response: peak lateral {0:F2} G, peak yaw rate {1:F1} deg/s, mean slip front {2:F2} deg vs rear {3:F2} deg (ARB {4:F0}/{5:F0} N/m).",
                        sum.PeakAbsLateralG,
                        sum.PeakAbsYawRateDegPerSec,
                        stats.MeanFrontLatSlipDeg,
                        stats.MeanRearLatSlipDeg,
                        setup.FrontAntiRollStiffnessNPerM,
                        setup.RearAntiRollStiffnessNPerM),
                    probableCauses: new[]
                    {
                        "Front and rear lateral slip angles remained well matched under the sampled cornering speeds and inputs."
                    },
                    suggestedDirections: new[]
                    {
                        "Keep current anti-roll bar split as a baseline and verify stability under combined trail-braking and higher-speed sweepers."
                    },
                    uncertaintyNote: "Neutral behavior in sampled corners does not guarantee balance across higher speeds, bumps, or worn/overheated tires."));
            }
        }

        private static void EvaluateBrakes(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats,
            List<DiagnosticFinding> findings)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSetupSnapshot setup = bundle.Setup;
            ObservableSummaryMetrics sum = bundle.Summary;

            // Distinguish true deep wheel lockup (kappa <= -0.50 at >= 12 km/h) from mild ABS threshold slip or end-of-stop creep.
            bool hasSamples = bundle.Samples.Count > 0;
            int frontDeepLocks = hasSamples ? stats.DeepFrontBrakeLockCount : sum.FrontBrakeLockSampleCount;
            int rearDeepLocks = hasSamples ? stats.DeepRearBrakeLockCount : sum.RearBrakeLockSampleCount;
            int frontMovingLocks = hasSamples ? stats.MovingFrontBrakeLockCount : sum.FrontBrakeLockSampleCount;
            int rearMovingLocks = hasSamples ? stats.MovingRearBrakeLockCount : sum.RearBrakeLockSampleCount;

            bool frontBiasAsymmetry =
                (frontDeepLocks >= 5 && frontDeepLocks >= rearDeepLocks * 2) ||
                (setup.BrakeBiasFrontPercent >= 68.0 && frontMovingLocks >= 8 && frontMovingLocks > rearMovingLocks);

            bool rearBiasAsymmetry =
                (rearDeepLocks >= 5 && rearDeepLocks >= frontDeepLocks * 2) ||
                (setup.BrakeBiasFrontPercent <= 54.0 && rearMovingLocks >= 8 && rearMovingLocks > frontMovingLocks);

            int frontLocks = sum.FrontBrakeLockSampleCount;
            int rearLocks = sum.RearBrakeLockSampleCount;
            int totalMovingLocks = frontMovingLocks + rearMovingLocks;
            int totalDeepLocks = frontDeepLocks + rearDeepLocks;

            if (frontBiasAsymmetry)
            {
                DiagnosticSeverity severity;
                if (frontDeepLocks >= 35 && sum.PeakBrakingDecelerationG < 1.00)
                    severity = DiagnosticSeverity.Critical;
                else if (frontDeepLocks >= 12 || setup.BrakeBiasFrontPercent >= 70.0)
                    severity = DiagnosticSeverity.Warning;
                else
                    severity = DiagnosticSeverity.Advisory;

                List<string> causes = new List<string>(3)
                {
                    string.Format(
                        inv,
                        "BrakeBiasFrontPercent ({0:F1}%) concentrates braking torque onto the front axle faster than front tire grip can absorb.",
                        setup.BrakeBiasFrontPercent)
                };
                if (stats.HeavyBrakingInputCount > 0)
                {
                    causes.Add(string.Format(
                        inv,
                        "Sustained heavy brake pedal demand (>=80% in {0} sample(s)) exceeded front lockup threshold without ABS modulation.",
                        stats.HeavyBrakingInputCount));
                }
                causes.Add("Front tire lockup degrades longitudinal stopping force and sacrifices turn-in steering authority.");

                findings.Add(new DiagnosticFinding(
                    code: "BRK-FRONT-LOCK-BIAS",
                    subsystem: "Brakes",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Front brake lockup bias detected: FrontLock={0} vs RearLock={1} samples at {2:F1}% front bias; peak decel {3:F2} G, peak brake temp {4:F1} C (Front {5:F1} C / Rear {6:F1} C).",
                        frontLocks,
                        rearLocks,
                        setup.BrakeBiasFrontPercent,
                        sum.PeakBrakingDecelerationG,
                        sum.PeakBrakeTempCelsius,
                        stats.FrontPeakBrakeTempCelsius,
                        stats.RearPeakBrakeTempCelsius),
                    probableCauses: causes,
                    suggestedDirections: new[]
                    {
                        "Shift BrakeBiasFrontPercent rearward in 2-3% steps and re-test straight-line threshold braking.",
                        "Modulate brake release as speed and aerodynamic downforce fall, or enable ABS if profile permits."
                    },
                    uncertaintyNote: "Lockup counts depend strongly on driver pedal modulation, whether ABS was requested/enabled, and road grip; additionally, a fully locked wheel stops rotating and ceases generating disc friction heat, which can make locked-axle brake temperatures appear deceptively cool."));
            }
            else if (rearBiasAsymmetry)
            {
                DiagnosticSeverity severity;
                if (rearDeepLocks >= 35 && setup.BrakeBiasFrontPercent <= 50.0)
                    severity = DiagnosticSeverity.Critical;
                else if (rearDeepLocks >= 12 || setup.BrakeBiasFrontPercent <= 54.0)
                    severity = DiagnosticSeverity.Warning;
                else
                    severity = DiagnosticSeverity.Advisory;

                List<string> causes = new List<string>(3);
                if (setup.BrakeBiasFrontPercent < 56.0)
                {
                    causes.Add(string.Format(
                        inv,
                        "Rear-heavy BrakeBiasFrontPercent ({0:F1}%) over-brakes the rear axle as forward weight transfer unloads the rear tires.",
                        setup.BrakeBiasFrontPercent));
                }
                else
                {
                    causes.Add(string.Format(
                        inv,
                        "Forward load transfer under heavy braking unloaded the rear tires past lockup even at {0:F1}% front bias.",
                        setup.BrakeBiasFrontPercent));
                }
                if (stats.HandbrakeSampleCount > 0)
                {
                    causes.Add(string.Format(
                        inv,
                        "Handbrake input was active in {0} sample(s), locking rear wheels independently of foot-brake bias.",
                        stats.HandbrakeSampleCount));
                }
                causes.Add("Sustained full brake pedal pressure without ABS modulation overwhelmed rear longitudinal grip.");

                findings.Add(new DiagnosticFinding(
                    code: "BRK-REAR-LOCK-BIAS",
                    subsystem: "Brakes",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Rear brake lockup bias detected: RearLock={0} vs FrontLock={1} samples at {2:F1}% front bias; peak decel {3:F2} G, peak brake temp {4:F1} C (Front {5:F1} C / Rear {6:F1} C).",
                        rearLocks,
                        frontLocks,
                        setup.BrakeBiasFrontPercent,
                        sum.PeakBrakingDecelerationG,
                        sum.PeakBrakeTempCelsius,
                        stats.FrontPeakBrakeTempCelsius,
                        stats.RearPeakBrakeTempCelsius),
                    probableCauses: causes,
                    suggestedDirections: new[]
                    {
                        "Shift BrakeBiasFrontPercent forward by 2-4% so front tires reach threshold just ahead of the rear axle.",
                        "Reduce peak brake pressure slightly near low speed or enable ABS where allowed to prevent entry spin."
                    },
                    uncertaintyNote: "Rear lockup flags may include handbrake initiation or low-speed end-of-stop lockups after forward pitch transfer; locked wheels also cool rather than heat, masking rotor thermal load."));
            }
            else if (totalDeepLocks >= 10 || totalMovingLocks >= 20)
            {
                findings.Add(new DiagnosticFinding(
                    code: "BRK-THRESHOLD-LOCKUP",
                    subsystem: "Brakes",
                    severity: DiagnosticSeverity.Advisory,
                    observedSymptom: string.Format(
                        inv,
                        "Balanced but frequent dual-axle brake lockup: FrontLock={0}, RearLock={1} at {2:F1}% front bias; peak decel {3:F2} G, peak brake temp {4:F1} C.",
                        frontLocks,
                        rearLocks,
                        setup.BrakeBiasFrontPercent,
                        sum.PeakBrakingDecelerationG,
                        sum.PeakBrakeTempCelsius),
                    probableCauses: new[]
                    {
                        "Brake pedal demand exceeded peak tire traction without active ABS modulation.",
                        "Front/rear brake balance is close to symmetric for the tested deceleration profile."
                    },
                    suggestedDirections: new[]
                    {
                        "Modulate brake pedal slightly below lockup threshold to shorten stopping distance and preserve steering control.",
                        "Enable ABS if permitted by the session profile."
                    },
                    uncertaintyNote: "When both axles lock symmetrically, driver pedal force or low surface grip is usually the primary factor rather than static brake bias skew."));
            }

            if (sum.PeakBrakeTempCelsius >= 400.0)
            {
                DiagnosticSeverity severity = sum.PeakBrakeTempCelsius >= 650.0
                    ? DiagnosticSeverity.Critical
                    : (sum.PeakBrakeTempCelsius >= 520.0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Advisory);

                findings.Add(new DiagnosticFinding(
                    code: "BRK-THERMAL-LOAD",
                    subsystem: "Brakes",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Elevated brake disc temperature reached {0:F1} C (Front peak {1:F1} C / Rear peak {2:F1} C) at {3:F2} G peak braking.",
                        sum.PeakBrakeTempCelsius,
                        stats.FrontPeakBrakeTempCelsius,
                        stats.RearPeakBrakeTempCelsius,
                        sum.PeakBrakingDecelerationG),
                    probableCauses: new[]
                    {
                        "Repeated heavy braking stops generated thermal buildup faster than airflow cooling could dissipate.",
                        "High-speed braking energy concentrated disproportionately on the hotter axle."
                    },
                    suggestedDirections: new[]
                    {
                        "Bias brake balance slightly away from the hottest axle if front/rear temperatures diverge sharply.",
                        "Allow cooling straights or avoid dragging brakes unnecessarily between corners."
                    },
                    uncertaintyNote: "Observed brake disc temperature reflects the active profile thermal scale and stint length; short stints may underestimate multi-lap brake fade."));
            }
        }

        private static void EvaluateDrivetrainAndGearing(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats,
            List<DiagnosticFinding> findings)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSetupSnapshot setup = bundle.Setup;
            ObservableSummaryMetrics sum = bundle.Summary;

            int denom = System.Math.Max(1, stats.WotSampleCount > 0 ? stats.WotSampleCount : bundle.Samples.Count);
            double wheelspinShare = (double)sum.RearWheelspinSampleCount / denom;

            // [Prototype / Non-Final — heuristic thresholds DEFERRED under AI-01]
            bool excessiveWheelspin = sum.RearWheelspinSampleCount >= 12 && (
                wheelspinShare >= 0.28 ||
                sum.RearWheelspinSampleCount >= 55 ||
                (setup.FinalDriveRatio >= 4.10 && sum.RearWheelspinSampleCount >= 15 && wheelspinShare >= 0.15));

            if (excessiveWheelspin)
            {
                DiagnosticSeverity severity;
                if (wheelspinShare >= 0.65 && sum.RearWheelspinSampleCount >= 50)
                    severity = DiagnosticSeverity.Critical;
                else if (wheelspinShare >= 0.35 || sum.RearWheelspinSampleCount >= 60)
                    severity = DiagnosticSeverity.Warning;
                else
                    severity = DiagnosticSeverity.Advisory;

                List<string> causes = new List<string>(3);
                if (setup.FinalDriveRatio >= 4.10)
                {
                    causes.Add(string.Format(
                        inv,
                        "Short FinalDriveRatio ({0:F2}) multiplies rear axle torque past available tire grip during launch and early upshifts.",
                        setup.FinalDriveRatio));
                }
                if (stats.PeakThrottleInput >= 0.90)
                {
                    causes.Add("Abrupt wide-open throttle application in lower gears overwhelmed rear traction without traction control intervention.");
                }
                if (setup.LsdLockingPercent < 35.0 && stats.CorneringWheelspinSampleCount > 0)
                {
                    causes.Add(string.Format(
                        inv,
                        "Moderate/low LSD locking ({0:F0}%) allowed inside-rear spin under corner-exit acceleration.",
                        setup.LsdLockingPercent));
                }
                if (causes.Count == 0)
                {
                    causes.Add("Rear drive torque exceeded longitudinal tire traction across acceleration phases.");
                }

                List<string> directions = new List<string>(3);
                if (setup.FinalDriveRatio >= 4.10)
                {
                    directions.Add("Lengthen (numerically lower) FinalDriveRatio toward ~3.5-3.8 to reduce low-gear torque spikes and wheelspin.");
                }
                directions.Add("Roll into throttle smoothly during launch and corner exits, or enable TCS when permitted.");
                directions.Add("Verify rear tire temperature and wear, as cold or overheated rear tires lower traction ceiling.");

                findings.Add(new DiagnosticFinding(
                    code: "DRV-REAR-WHEELSPIN",
                    subsystem: "Drivetrain",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Sustained rear wheelspin detected: {0} wheelspin sample(s) ({1:F0}% of throttle-heavy samples), FinalDriveRatio={2:F2}, GearShifts={3}, MaxGear={4}, PeakRPM={5:F0}.",
                        sum.RearWheelspinSampleCount,
                        wheelspinShare * 100.0,
                        setup.FinalDriveRatio,
                        sum.GearShiftCount,
                        sum.MaxGearReached,
                        sum.PeakEngineRpm),
                    probableCauses: causes,
                    suggestedDirections: directions,
                    uncertaintyNote: "Wheelspin counts cannot distinguish between unintended traction loss due to short gearing, aggressive driver throttle launches, intentional drift throttle, or low-friction road patches without a controlled straight-line launch test."));
            }

            bool shortGearingDetected = setup.FinalDriveRatio >= 4.10 && (
                sum.RearWheelspinSampleCount >= 25 ||
                sum.GearShiftCount >= 3 ||
                (stats.WotSampleCount >= 20 && stats.MeanWotRpm >= 5600.0) ||
                (sum.MaxGearReached >= setup.ForwardGearRatios.Length && sum.PeakSpeedKph < 195.0));

            if (shortGearingDetected)
            {
                DiagnosticSeverity severity = (sum.RearWheelspinSampleCount >= 55 ||
                    (sum.MaxGearReached >= setup.ForwardGearRatios.Length && stats.MeanWotRpm >= 6200.0))
                    ? DiagnosticSeverity.Warning
                    : DiagnosticSeverity.Advisory;

                findings.Add(new DiagnosticFinding(
                    code: "DRV-SHORT-GEARING",
                    subsystem: "Drivetrain",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Short gearing profile observed: FinalDriveRatio={0:F2} produced {1} gear shift(s) (MaxGear {2}/{3}), PeakRPM={4:F0}, WOT mean RPM={5:F0}, PeakSpeed={6:F1} km/h, RearWheelspin={7}.",
                        setup.FinalDriveRatio,
                        sum.GearShiftCount,
                        sum.MaxGearReached,
                        setup.ForwardGearRatios.Length,
                        sum.PeakEngineRpm,
                        stats.MeanWotRpm,
                        sum.PeakSpeedKph,
                        sum.RearWheelspinSampleCount),
                    probableCauses: new[]
                    {
                        string.Format(inv, "Numerically short FinalDriveRatio ({0:F2}) pushes engine RPM high early, forcing frequent upshifts and multiplying wheelspin torque.", setup.FinalDriveRatio),
                        "Lower gears exhaust speed range quickly, potentially hurting 0-100 traction or top-speed headroom."
                    },
                    suggestedDirections: new[]
                    {
                        "Test a numerically taller FinalDriveRatio (e.g., 3.55-3.80) to keep tires hooked up in 1st/2nd gear and widen usable gear speed.",
                        "Compare acceleration splits (0-100 km/h and trap speed) against a baseline ratio using StandardizedTelemetryReportBuilder."
                    },
                    uncertaintyNote: "Optimal gearing depends on track top-speed demand and corner-exit RPM alignment; short gearing may still be intentional on tight technical courses if traction is managed."));
            }
            else if (setup.FinalDriveRatio <= 3.20 &&
                     stats.WotSampleCount >= 40 &&
                     sum.PeakSpeedKph >= 90.0 &&
                     sum.GearShiftCount <= 1 &&
                     stats.MeanWotRpm < 4900.0)
            {
                findings.Add(new DiagnosticFinding(
                    code: "DRV-TALL-GEARING",
                    subsystem: "Drivetrain",
                    severity: DiagnosticSeverity.Advisory,
                    observedSymptom: string.Format(
                        inv,
                        "Tall gearing tendency observed: FinalDriveRatio={0:F2} yielded only {1} shift(s) (MaxGear={2}), WOT mean RPM={3:F0}, PeakRPM={4:F0} up to {5:F1} km/h.",
                        setup.FinalDriveRatio,
                        sum.GearShiftCount,
                        sum.MaxGearReached,
                        stats.MeanWotRpm,
                        sum.PeakEngineRpm,
                        sum.PeakSpeedKph),
                    probableCauses: new[]
                    {
                        string.Format(inv, "Numerically tall FinalDriveRatio ({0:F2}) stretches each gear, keeping average RPM below the upper powerband during mid-speed acceleration.", setup.FinalDriveRatio)
                    },
                    suggestedDirections: new[]
                    {
                        "Try a numerically shorter FinalDriveRatio (e.g., 3.50-3.80) if corner-exit acceleration feels sluggish.",
                        "Verify whether top gear is needed on the target circuit's longest straight before shortening gearing."
                    },
                    uncertaintyNote: "Short stint duration or partial-throttle driving can limit gear progression and depress mean RPM independently of final-drive ratio."));
            }
        }

        private static void EvaluateThermalAndWear(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats,
            List<DiagnosticFinding> findings)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSummaryMetrics sum = bundle.Summary;

            if (sum.PeakTireSurfaceTempCelsius >= 98.0)
            {
                DiagnosticSeverity severity = sum.PeakTireSurfaceTempCelsius >= 130.0
                    ? DiagnosticSeverity.Critical
                    : (sum.PeakTireSurfaceTempCelsius >= 110.0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Advisory);

                string hotterAxleNote = System.Math.Abs(stats.MaxFrontTireTempCelsius - stats.MaxRearTireTempCelsius) >= 12.0
                    ? (stats.MaxRearTireTempCelsius > stats.MaxFrontTireTempCelsius
                        ? string.Format(inv, "Rear tires ran significantly hotter ({0:F1} C vs {1:F1} C front), pointing to wheelspin, drift, or rear oversteer slip.", stats.MaxRearTireTempCelsius, stats.MaxFrontTireTempCelsius)
                        : string.Format(inv, "Front tires ran significantly hotter ({0:F1} C vs {1:F1} C rear), pointing to turn-in understeer scrub or front brake lockup.", stats.MaxFrontTireTempCelsius, stats.MaxRearTireTempCelsius))
                    : "Front and rear tire surface temperatures climbed together under sustained slip.";

                findings.Add(new DiagnosticFinding(
                    code: "THM-TIRE-OVERHEAT",
                    subsystem: "ThermalAndWear",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Tire surface overheating: peak {0:F1} C (Front peak {1:F1} C / Rear peak {2:F1} C), high-slip samples={3}.",
                        sum.PeakTireSurfaceTempCelsius,
                        stats.MaxFrontTireTempCelsius,
                        stats.MaxRearTireTempCelsius,
                        sum.HighSlipSampleCount),
                    probableCauses: new[]
                    {
                        hotterAxleNote,
                        "Sustained high slip angles or longitudinal wheelspin accelerated carcass/surface heating."
                    },
                    suggestedDirections: new[]
                    {
                        "Reduce sliding/wheelspin on the hotter axle via smoother inputs or setup balance adjustments.",
                        "Allow a brief cool-down sector at lower slip if surface temperatures exceed ~110 C."
                    },
                    uncertaintyNote: "Thermal accumulation rates depend on the active physics profile thermal scale and ambient/surface assumptions; short drift bursts can spike surface temperature faster than core tire temperature."));
            }
            else if (bundle.TotalElapsedSeconds >= 15.0 && sum.PeakSpeedKph >= 60.0 && sum.PeakTireSurfaceTempCelsius > 0.0 && sum.PeakTireSurfaceTempCelsius < 42.0)
            {
                findings.Add(new DiagnosticFinding(
                    code: "THM-TIRE-COLD",
                    subsystem: "ThermalAndWear",
                    severity: DiagnosticSeverity.Info,
                    observedSymptom: string.Format(
                        inv,
                        "Tires remained cool ({0:F1} C peak over {1:F1} s, peak speed {2:F1} km/h).",
                        sum.PeakTireSurfaceTempCelsius,
                        bundle.TotalElapsedSeconds,
                        sum.PeakSpeedKph),
                    probableCauses: new[]
                    {
                        "Low lateral/longitudinal slip energy or relaxed thermal accumulation in the active session profile."
                    },
                    suggestedDirections: new[]
                    {
                        "Warm tires progressively with moderate braking and cornering before pushing for peak grip in cold-tire sessions."
                    },
                    uncertaintyNote: "Certain session profiles attenuate thermal accumulation, so low tire temperatures may reflect profile settings rather than insufficient driving load."));
            }

            if (sum.PeakCoolantTempCelsius >= 105.0)
            {
                DiagnosticSeverity severity = sum.PeakCoolantTempCelsius >= 122.0
                    ? DiagnosticSeverity.Critical
                    : (sum.PeakCoolantTempCelsius >= 115.0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Advisory);

                findings.Add(new DiagnosticFinding(
                    code: "THM-COOLANT-HIGH",
                    subsystem: "ThermalAndWear",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "High engine coolant temperature: peak {0:F1} C (PeakRPM={1:F0}).",
                        sum.PeakCoolantTempCelsius,
                        sum.PeakEngineRpm),
                    probableCauses: new[]
                    {
                        "Sustained high-RPM full-throttle load or extended Nitrous activation generated more heat than airflow could reject.",
                        "Low forward road speed during prolonged sliding/burnouts reduced radiator cooling."
                    },
                    suggestedDirections: new[]
                    {
                        "Short-shift slightly or lift briefly on straights to drop coolant temperature below ~115 C before power derate begins.",
                        "Limit prolonged low-speed revving or continuous Nitrous firing."
                    },
                    uncertaintyNote: "Coolant heating scales with session thermal settings and forward airspeed; stationary or low-speed burnouts heat coolant much faster than high-speed laps."));
            }

            if (sum.MaxTireWearPercent >= 15.0)
            {
                DiagnosticSeverity severity = sum.MaxTireWearPercent >= 70.0
                    ? DiagnosticSeverity.Critical
                    : (sum.MaxTireWearPercent >= 40.0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Advisory);

                findings.Add(new DiagnosticFinding(
                    code: "WRN-TIRE-WEAR",
                    subsystem: "ThermalAndWear",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Noticeable tire wear accumulated: max {0:F2}% (Front max {1:F2}% / Rear max {2:F2}%).",
                        sum.MaxTireWearPercent,
                        stats.MaxFrontTireWearPercent,
                        stats.MaxRearTireWearPercent),
                    probableCauses: new[]
                    {
                        "High cumulative slip power, overheating above ~105 C, or extended stint mileage degraded tire tread."
                    },
                    suggestedDirections: new[]
                    {
                        "Protect the higher-wearing axle by reducing excessive wheelspin, lockups, or sustained scrub.",
                        "Plan tire replacement/service before competitive races (RACE-01 does not auto-heal wear on the grid)."
                    },
                    uncertaintyNote: "Tire wear rate depends on the active session wear configuration; zero or minimal wear in forgiving profiles does not guarantee durability under strict competitive wear."));
            }
        }

        private static void EvaluateCollisionIntegrity(
            PlayerObservableTelemetryBundle bundle,
            List<DiagnosticFinding> findings)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSummaryMetrics sum = bundle.Summary;

            if (sum.WallCollisionEventCount > 0 || sum.FinalStructuralDamagePercent > 5.0)
            {
                DiagnosticSeverity severity = (sum.FinalStructuralDamagePercent >= 25.0 || sum.PeakCollisionImpulseNewtonSec >= 15000.0)
                    ? DiagnosticSeverity.Critical
                    : DiagnosticSeverity.Warning;

                findings.Add(new DiagnosticFinding(
                    code: "IMP-COLLISION-DETECTED",
                    subsystem: "ChassisIntegrity",
                    severity: severity,
                    observedSymptom: string.Format(
                        inv,
                        "Collision activity recorded: {0} wall/obstacle event(s), peak impulse {1:F0} N*s, structural damage {2:F2}%.",
                        sum.WallCollisionEventCount,
                        sum.PeakCollisionImpulseNewtonSec,
                        sum.FinalStructuralDamagePercent),
                    probableCauses: new[]
                    {
                        "Driver entry speed, late braking, or post-oversteer recovery led to boundary/obstacle impact."
                    },
                    suggestedDirections: new[]
                    {
                        "Use a clean, collision-free baseline run when evaluating suspension, brake bias, or gearing adjustments.",
                        "Brake earlier or widen corner entry margin before pushing lateral limits."
                    },
                    uncertaintyNote: "Impacts introduce abrupt velocity, yaw, and slip spikes that contaminate statistical handling averages; collision impulse thresholds do not distinguish intentional stunt contact from driver error."));
            }
        }

        private static DiagnosticFinding BuildNominalBaselineFinding(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSummaryMetrics sum = bundle.Summary;
            return new DiagnosticFinding(
                code: "GEN-BASELINE-NOMINAL",
                subsystem: "Overview",
                severity: DiagnosticSeverity.Info,
                observedSymptom: string.Format(
                    inv,
                    "No threshold anomalies flagged over {0} samples ({1:F2} s): peak {2:F1} km/h, accel +{3:F2} G / brake -{4:F2} G, lateral {5:F2} G, mean throttle {6:F2}.",
                    bundle.Samples.Count,
                    bundle.TotalElapsedSeconds,
                    sum.PeakSpeedKph,
                    sum.PeakAccelerationG,
                    sum.PeakBrakingDecelerationG,
                    sum.PeakAbsLateralG,
                    stats.MeanThrottleInput),
                probableCauses: new[]
                {
                    "Vehicle inputs, tire slip, braking, gearing, and temperatures stayed within nominal diagnostic bounds for this run."
                },
                suggestedDirections: new[]
                {
                    "Establish a reference lap/stint and use StandardizedTelemetryReportBuilder.Compare to measure incremental setup changes."
                },
                uncertaintyNote: "Absence of rule triggers reflects only the maneuvers present in this stint; pushing harder into corners, braking from higher speed, or running longer stints can surface limits not exercised here.");
        }

        private static string BuildDriverVsMachineNote(
            PlayerObservableTelemetryBundle bundle,
            in ObservableObservationStats stats)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            ObservableSetupSnapshot setup = bundle.Setup;
            ObservableSummaryMetrics sum = bundle.Summary;

            StringBuilder sb = new StringBuilder(384);
            sb.AppendFormat(
                inv,
                "Driver vs. Machine Separation (Profile `{0}`): ",
                bundle.FinalPhysicsProfileId);

            sb.AppendFormat(
                inv,
                "Observed driver inputs averaged throttle={0:F2} (peak {1:F2}), brake={2:F2} (peak {3:F2}, >=80% brake in {4} samples), |steer|={5:F2} (full-lock >=85% in {6} samples), handbrake samples={7}, collisions={8}. ",
                stats.MeanThrottleInput,
                stats.PeakThrottleInput,
                stats.MeanBrakeInput,
                stats.PeakBrakeInput,
                stats.HeavyBrakingInputCount,
                stats.MeanAbsSteerInput,
                stats.FullSteerLockSampleCount,
                stats.HandbrakeSampleCount,
                sum.WallCollisionEventCount);

            sb.AppendFormat(
                inv,
                "Mechanical setup baselines were ARB F/R={0:F0}/{1:F0} N/m, BrakeBiasFront={2:F1}%, FinalDrive={3:F2}, Springs F/R={4:F0}/{5:F0} N/m, LSD={6:F0}%. ",
                setup.FrontAntiRollStiffnessNPerM,
                setup.RearAntiRollStiffnessNPerM,
                setup.BrakeBiasFrontPercent,
                setup.FinalDriveRatio,
                setup.FrontSpringRateNPerM,
                setup.RearSpringRateNPerM,
                setup.LsdLockingPercent);

            sb.Append("Where lockup, wheelspin, or high yaw coincides with full-pedal/full-lock/handbrake inputs, adjust driving technique or electronic assists before over-correcting mechanical setup; where asymmetry persists under smooth inputs, prioritize mechanical setup adjustments. This free deterministic engine reads only observable telemetry channels and cannot infer driver intent.");
            return sb.ToString();
        }

        private static string BuildOverallSummary(
            PlayerObservableTelemetryBundle bundle,
            IReadOnlyList<DiagnosticFinding> findings)
        {
            int critical = 0;
            int warning = 0;
            int advisory = 0;
            int info = 0;

            for (int i = 0; i < findings.Count; i++)
            {
                switch (findings[i].Severity)
                {
                    case DiagnosticSeverity.Critical: critical++; break;
                    case DiagnosticSeverity.Warning: warning++; break;
                    case DiagnosticSeverity.Advisory: advisory++; break;
                    default: info++; break;
                }
            }

            CultureInfo inv = CultureInfo.InvariantCulture;
            string topFindingCode = findings.Count > 0 ? findings[0].Code : "NONE";
            return string.Format(
                inv,
                "Vehicle `{0}` ({1}) analyzed over {2} samples ({3:F2} s, {4:F1} m, peak {5:F1} km/h): {6} finding(s) [Critical={7}, Warning={8}, Advisory={9}, Info={10}]. Primary attention: {11}.",
                bundle.VehicleId,
                bundle.FinalPhysicsProfileId,
                bundle.Samples.Count,
                bundle.TotalElapsedSeconds,
                bundle.TotalDistanceMeters,
                bundle.Summary.PeakSpeedKph,
                findings.Count,
                critical,
                warning,
                advisory,
                info,
                topFindingCode);
        }

        internal static ObservableObservationStats ComputeObservationStats(IReadOnlyList<ObservableTelemetrySample> samples) =>
            ObservableObservationStats.Compute(samples);

        internal readonly struct ObservableObservationStats
        {
            public readonly int CorneringSampleCount;
            public readonly double MeanFrontLatSlipDeg;
            public readonly double MeanRearLatSlipDeg;
            public readonly double PeakCornerBodySlipDeg;
            public readonly double PeakAbsBodySlipDeg;
            public readonly int CorneringHandbrakeSampleCount;
            public readonly int CorneringWheelspinSampleCount;
            public readonly int CorneringFrontLockSampleCount;
            public readonly int CorneringRearLockSampleCount;
            public readonly int MovingFrontBrakeLockCount;
            public readonly int MovingRearBrakeLockCount;
            public readonly int DeepFrontBrakeLockCount;
            public readonly int DeepRearBrakeLockCount;
            public readonly int HeavyBrakingInputCount;
            public readonly double FrontPeakBrakeTempCelsius;
            public readonly double RearPeakBrakeTempCelsius;
            public readonly int WotSampleCount;
            public readonly double MeanWotRpm;
            public readonly double MaxFrontTireTempCelsius;
            public readonly double MaxRearTireTempCelsius;
            public readonly double MaxFrontTireWearPercent;
            public readonly double MaxRearTireWearPercent;
            public readonly double MeanThrottleInput;
            public readonly double PeakThrottleInput;
            public readonly double MeanBrakeInput;
            public readonly double PeakBrakeInput;
            public readonly double MeanAbsSteerInput;
            public readonly int FullSteerLockSampleCount;
            public readonly int HandbrakeSampleCount;

            private ObservableObservationStats(
                int corneringSampleCount,
                double meanFrontLatSlipDeg,
                double meanRearLatSlipDeg,
                double peakCornerBodySlipDeg,
                double peakAbsBodySlipDeg,
                int corneringHandbrakeSampleCount,
                int corneringWheelspinSampleCount,
                int corneringFrontLockSampleCount,
                int corneringRearLockSampleCount,
                int movingFrontBrakeLockCount,
                int movingRearBrakeLockCount,
                int deepFrontBrakeLockCount,
                int deepRearBrakeLockCount,
                int heavyBrakingInputCount,
                double frontPeakBrakeTempCelsius,
                double rearPeakBrakeTempCelsius,
                int wotSampleCount,
                double meanWotRpm,
                double maxFrontTireTempCelsius,
                double maxRearTireTempCelsius,
                double maxFrontTireWearPercent,
                double maxRearTireWearPercent,
                double meanThrottleInput,
                double peakThrottleInput,
                double meanBrakeInput,
                double peakBrakeInput,
                double meanAbsSteerInput,
                int fullSteerLockSampleCount,
                int handbrakeSampleCount)
            {
                CorneringSampleCount = corneringSampleCount;
                MeanFrontLatSlipDeg = meanFrontLatSlipDeg;
                MeanRearLatSlipDeg = meanRearLatSlipDeg;
                PeakCornerBodySlipDeg = peakCornerBodySlipDeg;
                PeakAbsBodySlipDeg = peakAbsBodySlipDeg;
                CorneringHandbrakeSampleCount = corneringHandbrakeSampleCount;
                CorneringWheelspinSampleCount = corneringWheelspinSampleCount;
                CorneringFrontLockSampleCount = corneringFrontLockSampleCount;
                CorneringRearLockSampleCount = corneringRearLockSampleCount;
                MovingFrontBrakeLockCount = movingFrontBrakeLockCount;
                MovingRearBrakeLockCount = movingRearBrakeLockCount;
                DeepFrontBrakeLockCount = deepFrontBrakeLockCount;
                DeepRearBrakeLockCount = deepRearBrakeLockCount;
                HeavyBrakingInputCount = heavyBrakingInputCount;
                FrontPeakBrakeTempCelsius = frontPeakBrakeTempCelsius;
                RearPeakBrakeTempCelsius = rearPeakBrakeTempCelsius;
                WotSampleCount = wotSampleCount;
                MeanWotRpm = meanWotRpm;
                MaxFrontTireTempCelsius = maxFrontTireTempCelsius;
                MaxRearTireTempCelsius = maxRearTireTempCelsius;
                MaxFrontTireWearPercent = maxFrontTireWearPercent;
                MaxRearTireWearPercent = maxRearTireWearPercent;
                MeanThrottleInput = meanThrottleInput;
                PeakThrottleInput = peakThrottleInput;
                MeanBrakeInput = meanBrakeInput;
                PeakBrakeInput = peakBrakeInput;
                MeanAbsSteerInput = meanAbsSteerInput;
                FullSteerLockSampleCount = fullSteerLockSampleCount;
                HandbrakeSampleCount = handbrakeSampleCount;
            }

            public static ObservableObservationStats Compute(IReadOnlyList<ObservableTelemetrySample> samples)
            {
                int n = samples.Count;
                if (n == 0)
                    return default;

                int corneringCount = 0;
                double frontSlipSum = 0.0;
                int frontSlipWheels = 0;
                double rearSlipSum = 0.0;
                int rearSlipWheels = 0;
                double peakCornerBodySlip = 0.0;
                double peakAbsBodySlip = 0.0;
                int cornerHandbrake = 0;
                int cornerWheelspin = 0;
                int cornerFrontLock = 0;
                int cornerRearLock = 0;
                int movingFrontLock = 0;
                int movingRearLock = 0;
                int deepFrontLock = 0;
                int deepRearLock = 0;

                int heavyBrakingCount = 0;
                double frontBrakePeakTemp = 0.0;
                double rearBrakePeakTemp = 0.0;

                int wotCount = 0;
                double wotRpmSum = 0.0;

                double maxFrontTireTemp = 0.0;
                double maxRearTireTemp = 0.0;
                double maxFrontTireWear = 0.0;
                double maxRearTireWear = 0.0;

                double throttleSum = 0.0;
                double peakThrottle = 0.0;
                double brakeSum = 0.0;
                double peakBrake = 0.0;
                double steerAbsSum = 0.0;
                int fullSteerLock = 0;
                int handbrakeCount = 0;

                for (int i = 0; i < n; i++)
                {
                    ObservableTelemetrySample s = samples[i];

                    throttleSum += s.ThrottleInput;
                    if (s.ThrottleInput > peakThrottle) peakThrottle = s.ThrottleInput;
                    brakeSum += s.BrakeInput;
                    if (s.BrakeInput > peakBrake) peakBrake = s.BrakeInput;
                    double absSteer = System.Math.Abs(s.SteerInput);
                    steerAbsSum += absSteer;
                    if (absSteer >= 0.85) fullSteerLock++;
                    if (s.HandbrakeInput > 0.10) handbrakeCount++;

                    if (!s.Airborne && s.SpeedKph >= BrakingSampleMinSpeedKph && s.BrakeInput > BrakingSampleMinInput)
                    {
                        if (s.BrakeInput >= 0.80)
                            heavyBrakingCount++;
                        if (s.FrontLeft.IsLocked || s.FrontRight.IsLocked)
                            movingFrontLock++;
                        if (s.RearLeft.IsLocked || s.RearRight.IsLocked)
                            movingRearLock++;
                        if ((s.FrontLeft.Grounded && s.FrontLeft.LongitudinalSlipRatio <= DeepBrakeLockSlipThreshold) ||
                            (s.FrontRight.Grounded && s.FrontRight.LongitudinalSlipRatio <= DeepBrakeLockSlipThreshold))
                            deepFrontLock++;
                        if ((s.RearLeft.Grounded && s.RearLeft.LongitudinalSlipRatio <= DeepBrakeLockSlipThreshold) ||
                            (s.RearRight.Grounded && s.RearRight.LongitudinalSlipRatio <= DeepBrakeLockSlipThreshold))
                            deepRearLock++;
                    }

                    if (!s.Airborne && s.ThrottleInput >= WotMinThrottleInput)
                    {
                        wotCount++;
                        wotRpmSum += s.EngineRpm;
                    }

                    double fBrakeMax = System.Math.Max(s.FrontLeft.BrakeTempCelsius, s.FrontRight.BrakeTempCelsius);
                    double rBrakeMax = System.Math.Max(s.RearLeft.BrakeTempCelsius, s.RearRight.BrakeTempCelsius);
                    if (fBrakeMax > frontBrakePeakTemp) frontBrakePeakTemp = fBrakeMax;
                    if (rBrakeMax > rearBrakePeakTemp) rearBrakePeakTemp = rBrakeMax;

                    double fTireTempMax = System.Math.Max(s.FrontLeft.SurfaceTempCelsius, s.FrontRight.SurfaceTempCelsius);
                    double rTireTempMax = System.Math.Max(s.RearLeft.SurfaceTempCelsius, s.RearRight.SurfaceTempCelsius);
                    if (fTireTempMax > maxFrontTireTemp) maxFrontTireTemp = fTireTempMax;
                    if (rTireTempMax > maxRearTireTemp) maxRearTireTemp = rTireTempMax;

                    double fWearMax = System.Math.Max(s.FrontLeft.WearPercent, s.FrontRight.WearPercent);
                    double rWearMax = System.Math.Max(s.RearLeft.WearPercent, s.RearRight.WearPercent);
                    if (fWearMax > maxFrontTireWear) maxFrontTireWear = fWearMax;
                    if (rWearMax > maxRearTireWear) maxRearTireWear = rWearMax;

                    if (!s.Airborne)
                    {
                        double absBody = System.Math.Abs(s.BodySlipAngleDeg);
                        if (absBody > peakAbsBodySlip) peakAbsBodySlip = absBody;
                    }

                    bool isCornering = !s.Airborne &&
                        s.SpeedKph >= CorneringMinSpeedKph &&
                        (absSteer >= CorneringMinSteerInput || System.Math.Abs(s.LateralG) >= CorneringMinLateralG);

                    if (isCornering)
                    {
                        corneringCount++;
                        AccumulateWheelSlip(s.FrontLeft, ref frontSlipSum, ref frontSlipWheels);
                        AccumulateWheelSlip(s.FrontRight, ref frontSlipSum, ref frontSlipWheels);
                        AccumulateWheelSlip(s.RearLeft, ref rearSlipSum, ref rearSlipWheels);
                        AccumulateWheelSlip(s.RearRight, ref rearSlipSum, ref rearSlipWheels);

                        double absBodySlip = System.Math.Abs(s.BodySlipAngleDeg);
                        if (absBodySlip > peakCornerBodySlip) peakCornerBodySlip = absBodySlip;

                        if (s.HandbrakeInput > 0.10) cornerHandbrake++;
                        if (s.RearLeft.IsWheelspin || s.RearRight.IsWheelspin) cornerWheelspin++;
                        if (s.BrakeInput >= BrakingSampleMinInput && s.SpeedKph >= BrakingSampleMinSpeedKph && (s.FrontLeft.IsLocked || s.FrontRight.IsLocked)) cornerFrontLock++;
                        if (s.BrakeInput >= BrakingSampleMinInput && s.SpeedKph >= BrakingSampleMinSpeedKph && (s.RearLeft.IsLocked || s.RearRight.IsLocked)) cornerRearLock++;
                    }
                }

                return new ObservableObservationStats(
                    corneringSampleCount: corneringCount,
                    meanFrontLatSlipDeg: frontSlipWheels > 0 ? frontSlipSum / frontSlipWheels : 0.0,
                    meanRearLatSlipDeg: rearSlipWheels > 0 ? rearSlipSum / rearSlipWheels : 0.0,
                    peakCornerBodySlipDeg: peakCornerBodySlip,
                    peakAbsBodySlipDeg: peakAbsBodySlip,
                    corneringHandbrakeSampleCount: cornerHandbrake,
                    corneringWheelspinSampleCount: cornerWheelspin,
                    corneringFrontLockSampleCount: cornerFrontLock,
                    corneringRearLockSampleCount: cornerRearLock,
                    movingFrontBrakeLockCount: movingFrontLock,
                    movingRearBrakeLockCount: movingRearLock,
                    deepFrontBrakeLockCount: deepFrontLock,
                    deepRearBrakeLockCount: deepRearLock,
                    heavyBrakingInputCount: heavyBrakingCount,
                    frontPeakBrakeTempCelsius: frontBrakePeakTemp,
                    rearPeakBrakeTempCelsius: rearBrakePeakTemp,
                    wotSampleCount: wotCount,
                    meanWotRpm: wotCount > 0 ? wotRpmSum / wotCount : 0.0,
                    maxFrontTireTempCelsius: maxFrontTireTemp,
                    maxRearTireTempCelsius: maxRearTireTemp,
                    maxFrontTireWearPercent: maxFrontTireWear,
                    maxRearTireWearPercent: maxRearTireWear,
                    meanThrottleInput: throttleSum / n,
                    peakThrottleInput: peakThrottle,
                    meanBrakeInput: brakeSum / n,
                    peakBrakeInput: peakBrake,
                    meanAbsSteerInput: steerAbsSum / n,
                    fullSteerLockSampleCount: fullSteerLock,
                    handbrakeSampleCount: handbrakeCount);
            }

            private static void AccumulateWheelSlip(in ObservableWheelSample wheel, ref double sum, ref int count)
            {
                if (!wheel.Grounded)
                    return;
                sum += System.Math.Abs(wheel.LateralSlipAngleDeg);
                count++;
            }
        }
    }
}
