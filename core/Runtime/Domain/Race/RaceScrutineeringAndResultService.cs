#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Race
{
    /// <summary>
    /// Read-only vehicle condition &amp; spec snapshot evaluated by pre-race technical scrutineering (RACE-01).
    /// Official races NEVER auto-heal or reset tire wear, temperatures, or structural damage.
    /// </summary>
    public sealed class VehicleConditionSnapshot
    {
        public string VehicleId { get; }
        public double PeakPowerKw { get; }
        public double CurbMassKg { get; }
        public int HighestPartTier { get; }
        public double MaxTireWearNormalized { get; }
        public double StructuralDamageNormalized { get; }
        public double CoolantTemperatureCelsius { get; }

        public VehicleConditionSnapshot(
            string vehicleId,
            double peakPowerKw,
            double curbMassKg,
            int highestPartTier,
            double maxTireWearNormalized,
            double structuralDamageNormalized,
            double coolantTemperatureCelsius)
        {
            VehicleId = string.IsNullOrWhiteSpace(vehicleId) ? "unknown_vehicle" : vehicleId;
            PeakPowerKw = System.Math.Max(0.0, peakPowerKw);
            CurbMassKg = System.Math.Max(1.0, curbMassKg);
            HighestPartTier = System.Math.Max(1, highestPartTier);
            MaxTireWearNormalized = MathUtil.Clamp01(maxTireWearNormalized);
            StructuralDamageNormalized = MathUtil.Clamp01(structuralDamageNormalized);
            CoolantTemperatureCelsius = coolantTemperatureCelsius;
        }

        public static VehicleConditionSnapshot FromSimulation(
            VehicleSimulation simulation,
            string? overrideVehicleId = null,
            int highestPartTier = 1)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));

            VehicleSpec spec = simulation.Spec;
            VehiclePhysicalState state = simulation.CurrentState;

            double maxPowerWatts = 0.0;
            for (int i = 0; i < spec.TorqueCurveRpmPoints.Length; i++)
            {
                double rpm = spec.TorqueCurveRpmPoints[i];
                double torqueNm = spec.TorqueCurveNmValues[i];
                double omega = rpm * (2.0 * System.Math.PI / 60.0);
                double watts = torqueNm * omega;
                if (watts > maxPowerWatts)
                    maxPowerWatts = watts;
            }

            double maxWear = System.Math.Max(
                System.Math.Max(state.FrontLeft.WearNormalized, state.FrontRight.WearNormalized),
                System.Math.Max(state.RearLeft.WearNormalized, state.RearRight.WearNormalized));

            return new VehicleConditionSnapshot(
                vehicleId: !string.IsNullOrWhiteSpace(overrideVehicleId) ? overrideVehicleId! : spec.VehicleId,
                peakPowerKw: maxPowerWatts / 1000.0,
                curbMassKg: simulation.TotalMassKg,
                highestPartTier: highestPartTier,
                maxTireWearNormalized: maxWear,
                structuralDamageNormalized: state.CumulativeStructuralDamageNormalized,
                coolantTemperatureCelsius: state.Powertrain.CoolantTemperatureCelsius);
        }
    }

    /// <summary>
    /// Technical class limits enforced prior to official race grid entry (RACE-01).
    /// [Prototype / Non-Final — RACE-RANK / WORLD-CONTENT DEFERRED]
    /// </summary>
    public sealed class OfficialRaceClassRules
    {
        public string ClassId { get; }
        public double MaxPeakPowerKw { get; }
        public double MinMassKg { get; }
        public int MaxPartTier { get; }
        public double MaxAllowedTireWearNormalized { get; }
        public double MaxAllowedStructuralDamageNormalized { get; }
        public bool AllowTacticalGadgets { get; }

        public OfficialRaceClassRules(
            string classId,
            double maxPeakPowerKw,
            double minMassKg,
            int maxPartTier,
            double maxAllowedTireWearNormalized,
            double maxAllowedStructuralDamageNormalized,
            bool allowTacticalGadgets = false)
        {
            if (string.IsNullOrWhiteSpace(classId))
                throw new ArgumentException("ClassId cannot be null or whitespace.", nameof(classId));

            ClassId = classId;
            MaxPeakPowerKw = maxPeakPowerKw;
            MinMassKg = minMassKg;
            MaxPartTier = maxPartTier;
            MaxAllowedTireWearNormalized = maxAllowedTireWearNormalized;
            MaxAllowedStructuralDamageNormalized = maxAllowedStructuralDamageNormalized;
            AllowTacticalGadgets = allowTacticalGadgets;
        }

        // [Prototype / Non-Final — RACE-RANK / WORLD-CONTENT DEFERRED]
        public static OfficialRaceClassRules CreatePrototypeStreetClassRules() =>
            new OfficialRaceClassRules(
                classId: "proto_street_gt",
                maxPeakPowerKw: 340.0,
                minMassKg: 1180.0,
                maxPartTier: 3,
                maxAllowedTireWearNormalized: 0.70,
                maxAllowedStructuralDamageNormalized: 0.35,
                allowTacticalGadgets: false);
    }

    public sealed class ScrutineeringResult
    {
        public bool Passed { get; }
        public IReadOnlyList<string> FailureReasons { get; }
        public VehicleConditionSnapshot ObservedConditionUnmodified { get; }

        public ScrutineeringResult(
            bool passed,
            IReadOnlyList<string> failureReasons,
            VehicleConditionSnapshot observedConditionUnmodified)
        {
            Passed = passed;
            FailureReasons = failureReasons ?? Array.Empty<string>();
            ObservedConditionUnmodified = observedConditionUnmodified ?? throw new ArgumentNullException(nameof(observedConditionUnmodified));
        }
    }

    public sealed class RaceFinishRecord
    {
        public string RaceId { get; }
        public string DriverId { get; }
        public string VehicleId { get; }
        public int Position { get; }
        public double ElapsedSeconds { get; }
        public bool IsOfficial { get; }
        public bool PlacementLocked { get; }
        public bool PursuitContinuesPostFinish { get; }

        public RaceFinishRecord(
            string raceId,
            string driverId,
            string vehicleId,
            int position,
            double elapsedSeconds,
            bool isOfficial,
            bool placementLocked,
            bool pursuitContinuesPostFinish)
        {
            RaceId = raceId;
            DriverId = driverId;
            VehicleId = vehicleId;
            Position = position;
            ElapsedSeconds = elapsedSeconds;
            IsOfficial = isOfficial;
            PlacementLocked = placementLocked;
            PursuitContinuesPostFinish = pursuitContinuesPostFinish;
        }
    }

    /// <summary>
    /// Competition ledger completely isolated from InsuranceRiskState and StreetNotorietyState (ARCH-01 / RACE-01 / RACE-02).
    /// [Prototype / Non-Final — RACE-RANK DEFERRED: no MMR/Elo assumed]
    /// </summary>
    public sealed class RaceCompetitionState
    {
        public string DriverId { get; }
        public int OfficialRacesCompleted { get; internal set; }
        public int OfficialPodiums { get; internal set; }
        public int IllegalRacesCompleted { get; internal set; }
        public int IllegalWins { get; internal set; }

        // [Prototype / Non-Final — RACE-RANK DEFERRED]
        public double PrototypeSafetyRating { get; internal set; }

        private readonly List<RaceFinishRecord> _history = new List<RaceFinishRecord>();
        public IReadOnlyList<RaceFinishRecord> History => _history;

        public RaceCompetitionState(
            string driverId,
            int officialRacesCompleted = 0,
            int officialPodiums = 0,
            int illegalRacesCompleted = 0,
            int illegalWins = 0,
            double prototypeSafetyRating = 1.0,
            IEnumerable<RaceFinishRecord>? initialHistory = null)
        {
            if (string.IsNullOrWhiteSpace(driverId))
                throw new ArgumentException("DriverId cannot be null or whitespace.", nameof(driverId));

            DriverId = driverId;
            OfficialRacesCompleted = System.Math.Max(0, officialRacesCompleted);
            OfficialPodiums = System.Math.Max(0, officialPodiums);
            IllegalRacesCompleted = System.Math.Max(0, illegalRacesCompleted);
            IllegalWins = System.Math.Max(0, illegalWins);
            PrototypeSafetyRating = MathUtil.Clamp(prototypeSafetyRating, 0.0, 5.0);

            if (initialHistory != null)
            {
                foreach (RaceFinishRecord rec in initialHistory)
                {
                    if (rec != null)
                        _history.Add(rec);
                }
            }
        }

        internal void AddHistory(RaceFinishRecord record) => _history.Add(record);
    }

    /// <summary>
    /// Official race technical scrutineering (RACE-01) and official/illegal finish recording (RACE-02).
    /// Never auto-heals vehicle condition and never alters insurance_risk_score or street_notoriety.
    /// </summary>
    public sealed class RaceScrutineeringAndResultService
    {
        // [Prototype / Non-Final — RACE-RANK DEFERRED]
        private const double PrototypeSafetyGainPerCleanLap = 0.05;
        private const double PrototypeSafetyPenaltyPerIncident = 0.15;

        public ScrutineeringResult EvaluateOfficialScrutineering(
            VehicleConditionSnapshot condition,
            IReadOnlyList<MountedGadgetSpec>? mountedGadgets,
            OfficialRaceClassRules rules)
        {
            if (condition == null)
                throw new ArgumentNullException(nameof(condition));
            if (rules == null)
                throw new ArgumentNullException(nameof(rules));

            List<string> failures = new List<string>();

            if (!rules.AllowTacticalGadgets && mountedGadgets != null && mountedGadgets.Count > 0)
            {
                failures.Add($"Banned tactical gadgets mounted ({mountedGadgets.Count}); remove all gadgets before official scrutineering.");
            }

            if (condition.PeakPowerKw > rules.MaxPeakPowerKw)
            {
                failures.Add($"Engine peak power {condition.PeakPowerKw:F1} kW exceeds class limit {rules.MaxPeakPowerKw:F1} kW.");
            }

            if (condition.CurbMassKg < rules.MinMassKg)
            {
                failures.Add($"Vehicle mass {condition.CurbMassKg:F1} kg is below class minimum {rules.MinMassKg:F1} kg.");
            }

            if (condition.HighestPartTier > rules.MaxPartTier)
            {
                failures.Add($"Installed part tier {condition.HighestPartTier} exceeds class limit Tier {rules.MaxPartTier}.");
            }

            if (condition.MaxTireWearNormalized > rules.MaxAllowedTireWearNormalized)
            {
                failures.Add($"Tire wear {condition.MaxTireWearNormalized * 100.0:F1}% exceeds roadworthiness cap {rules.MaxAllowedTireWearNormalized * 100.0:F1}% (repair in garage; no grid auto-reset).");
            }

            if (condition.StructuralDamageNormalized > rules.MaxAllowedStructuralDamageNormalized)
            {
                failures.Add($"Structural damage {condition.StructuralDamageNormalized * 100.0:F1}% exceeds safety cap {rules.MaxAllowedStructuralDamageNormalized * 100.0:F1}% (repair in garage; no grid auto-heal).");
            }

            return new ScrutineeringResult(
                passed: failures.Count == 0,
                failureReasons: failures.AsReadOnly(),
                observedConditionUnmodified: condition);
        }

        public RaceFinishRecord RecordOfficialRaceFinish(
            RaceCompetitionState state,
            string raceId,
            string vehicleId,
            int position,
            double elapsedSeconds,
            int cleanLapsDelta,
            int conductIncidents = 0)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (string.IsNullOrWhiteSpace(raceId))
                throw new ArgumentException("RaceId cannot be null or whitespace.", nameof(raceId));
            if (position < 1)
                throw new ArgumentOutOfRangeException(nameof(position), "Finish position must be >= 1.");

            state.OfficialRacesCompleted += 1;
            if (position <= 3)
                state.OfficialPodiums += 1;

            double nextSafety = state.PrototypeSafetyRating
                + System.Math.Max(0, cleanLapsDelta) * PrototypeSafetyGainPerCleanLap
                - System.Math.Max(0, conductIncidents) * PrototypeSafetyPenaltyPerIncident;
            state.PrototypeSafetyRating = MathUtil.Clamp(nextSafety, 0.0, 5.0);

            RaceFinishRecord record = new RaceFinishRecord(
                raceId: raceId,
                driverId: state.DriverId,
                vehicleId: vehicleId ?? string.Empty,
                position: position,
                elapsedSeconds: System.Math.Max(0.0, elapsedSeconds),
                isOfficial: true,
                placementLocked: true,
                pursuitContinuesPostFinish: false);

            state.AddHistory(record);
            return record;
        }

        public RaceFinishRecord RecordIllegalRaceFinish(
            RaceCompetitionState state,
            string raceId,
            string vehicleId,
            int position,
            double elapsedSeconds,
            bool activePolicePursuit)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (string.IsNullOrWhiteSpace(raceId))
                throw new ArgumentException("RaceId cannot be null or whitespace.", nameof(raceId));
            if (position < 1)
                throw new ArgumentOutOfRangeException(nameof(position), "Finish position must be >= 1.");

            state.IllegalRacesCompleted += 1;
            if (position == 1)
                state.IllegalWins += 1;

            // RACE-02: Finish locks placement; open-world police pursuit continues seamlessly without altering placement.
            RaceFinishRecord record = new RaceFinishRecord(
                raceId: raceId,
                driverId: state.DriverId,
                vehicleId: vehicleId ?? string.Empty,
                position: position,
                elapsedSeconds: System.Math.Max(0.0, elapsedSeconds),
                isOfficial: false,
                placementLocked: true,
                pursuitContinuesPostFinish: activePolicePursuit);

            state.AddHistory(record);
            return record;
        }
    }
}
