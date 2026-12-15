using System;
using System.Collections.Generic;
using Blacktop.Core.Events;

namespace Blacktop.Core.Domain.Insurance
{
    public enum CollisionIntentClassification
    {
        AccidentalOrMutualRacing,
        HeistNpcAction,
        CivilianNpcTraffic,
        DeliberatePvpHarm,
        AggravatedIllegalRaceDisruption
    }

    /// <summary>
    /// Interprets pure physics <see cref="VehicleCollisionFact"/> payloads at the domain boundary (ARCH-01).
    /// </summary>
    public interface ICollisionIntentEvaluator
    {
        CollisionIntentClassification Evaluate(VehicleCollisionFact fact);
    }

    /// <summary>
    /// Prototype collision-intent classifier using pre-impact kinematics and paired ActorContext roles.
    /// [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
    /// </summary>
    public sealed class PrototypeCollisionIntentEvaluator : ICollisionIntentEvaluator
    {
        // [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
        public const double DefaultMinDeliberateApproachSpeedMps = 5.0;

        private readonly double _minDeliberateApproachSpeedMps;

        public PrototypeCollisionIntentEvaluator(
            double minDeliberateApproachSpeedMps = DefaultMinDeliberateApproachSpeedMps)
        {
            if (minDeliberateApproachSpeedMps < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(minDeliberateApproachSpeedMps),
                    "Minimum deliberate approach speed cannot be negative.");

            _minDeliberateApproachSpeedMps = minDeliberateApproachSpeedMps;
        }

        public CollisionIntentClassification Evaluate(VehicleCollisionFact fact)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));

            ActorRole sourceRole = fact.SourceActor.Role;
            ActorRole targetRole = fact.TargetActor.Role;

            if (targetRole == ActorRole.HeistTargetNpc || targetRole == ActorRole.HeistEscortNpc)
                return CollisionIntentClassification.HeistNpcAction;

            // T3-2 (INS-01): an AI-driven source (civilian traffic, police, heist NPC) has no player intent,
            // so an NPC ramming a player is never scored as deliberate PvP harm.
            if (sourceRole == ActorRole.HeistTargetNpc || sourceRole == ActorRole.HeistEscortNpc)
                return CollisionIntentClassification.HeistNpcAction;

            if (sourceRole == ActorRole.CivilianNpc || sourceRole == ActorRole.PoliceUnit)
                return CollisionIntentClassification.CivilianNpcTraffic;

            if (targetRole == ActorRole.CivilianNpc || targetRole == ActorRole.PoliceUnit)
                return CollisionIntentClassification.CivilianNpcTraffic;

            if (!string.IsNullOrEmpty(fact.SourceActor.ActorId) &&
                string.Equals(fact.SourceActor.ActorId, fact.TargetActor.ActorId, StringComparison.Ordinal))
            {
                return CollisionIntentClassification.AccidentalOrMutualRacing;
            }

            bool deliberateKinematics =
                fact.PreImpactKinematics.SteeredTowardTarget &&
                fact.PreImpactKinematics.ApproachSpeedMps > _minDeliberateApproachSpeedMps;

            bool isIllegalRaceContext =
                fact.SourceActor.SessionType == SessionType.IllegalRace ||
                fact.TargetActor.SessionType == SessionType.IllegalRace;

            if (sourceRole == ActorRole.RaceNonParticipant &&
                targetRole == ActorRole.RaceParticipant &&
                isIllegalRaceContext &&
                deliberateKinematics)
            {
                return CollisionIntentClassification.AggravatedIllegalRaceDisruption;
            }

            // Mutual participant racing contact is explicitly distinguished from PvP aggression (RACE-02).
            if (sourceRole == ActorRole.RaceParticipant && targetRole == ActorRole.RaceParticipant)
                return CollisionIntentClassification.AccidentalOrMutualRacing;

            if (targetRole == ActorRole.UninvolvedPlayer && deliberateKinematics)
                return CollisionIntentClassification.DeliberatePvpHarm;

            return CollisionIntentClassification.AccidentalOrMutualRacing;
        }
    }

    public enum InsuranceRiskTier
    {
        Low,
        Standard,
        Elevated,
        High,
        Extreme
    }

    /// <summary>
    /// Account-wide insurance risk profile (INS-01 / INS-02).
    /// Completely isolated from street notoriety and race rankings.
    /// </summary>
    public sealed class InsuranceRiskState
    {
        public string AccountId { get; }
        public double InsuranceRiskScore { get; internal set; }
        public InsuranceRiskTier RiskTier { get; internal set; }
        public double CleanDrivingDistanceMeters { get; internal set; }
        public int RiskCycleCount { get; internal set; }
        internal bool HasElevatedInCurrentCycle { get; set; }

        public InsuranceRiskState(
            string accountId,
            double initialRiskScore = 0.0,
            double cleanDrivingDistanceMeters = 0.0,
            int riskCycleCount = 0)
        {
            if (string.IsNullOrWhiteSpace(accountId))
                throw new ArgumentException("AccountId cannot be null or whitespace.", nameof(accountId));
            if (initialRiskScore < 0.0)
                throw new ArgumentOutOfRangeException(nameof(initialRiskScore), "InsuranceRiskScore cannot be negative.");
            if (cleanDrivingDistanceMeters < 0.0)
                throw new ArgumentOutOfRangeException(nameof(cleanDrivingDistanceMeters), "CleanDrivingDistanceMeters cannot be negative.");
            if (riskCycleCount < 0)
                throw new ArgumentOutOfRangeException(nameof(riskCycleCount), "RiskCycleCount cannot be negative.");

            AccountId = accountId;
            InsuranceRiskScore = initialRiskScore;
            CleanDrivingDistanceMeters = cleanDrivingDistanceMeters;
            RiskCycleCount = riskCycleCount;
            HasElevatedInCurrentCycle = initialRiskScore > 0.0;
            RiskTier = InsuranceDomainService.ResolveRiskTier(initialRiskScore);
        }
    }

    public readonly struct VehicleInsuranceQuote
    {
        public string VehicleId { get; }
        public double PremiumCredits { get; }
        public double DeductibleCapCredits { get; }

        public VehicleInsuranceQuote(string vehicleId, double premiumCredits, double deductibleCapCredits)
        {
            VehicleId = vehicleId ?? string.Empty;
            PremiumCredits = System.Math.Max(0.0, premiumCredits);
            DeductibleCapCredits = System.Math.Max(0.0, deductibleCapCredits);
        }
    }

    public sealed class CoverageClaimResult
    {
        public double CoveredRepairCredits { get; }
        public double DriverOutOfPocketCredits { get; }
        public MechanicalSubsystem? NeglectExcludedSubsystem { get; }
        public string ExclusionReason { get; }

        public CoverageClaimResult(
            double coveredRepairCredits,
            double driverOutOfPocketCredits,
            MechanicalSubsystem? neglectExcludedSubsystem,
            string exclusionReason)
        {
            CoveredRepairCredits = System.Math.Max(0.0, coveredRepairCredits);
            DriverOutOfPocketCredits = System.Math.Max(0.0, driverOutOfPocketCredits);
            NeglectExcludedSubsystem = neglectExcludedSubsystem;
            ExclusionReason = exclusionReason ?? string.Empty;
        }
    }

    /// <summary>
    /// Pure C# insurance domain service (INS-01 / INS-02).
    /// Never reads street_notoriety and never alters race rankings.
    /// </summary>
    public sealed class InsuranceDomainService
    {
        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultPvpHarmRiskDelta = 15.0;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultAggravatedDisruptionMultiplier = 2.0;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultBaseRecoveryPerKm = 1.5;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultCycleRecoveryDamping = 0.35;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        private const double StandardTierThreshold = 15.0;
        private const double ElevatedTierThreshold = 30.0;
        private const double HighTierThreshold = 55.0;
        private const double ExtremeTierThreshold = 85.0;

        private readonly double _pvpHarmRiskDelta;
        private readonly double _aggravatedDisruptionMultiplier;
        private readonly double _baseRecoveryPerKm;
        private readonly double _cycleRecoveryDamping;

        public InsuranceDomainService(
            double pvpHarmRiskDelta = DefaultPvpHarmRiskDelta,
            double aggravatedDisruptionMultiplier = DefaultAggravatedDisruptionMultiplier,
            double baseRecoveryPerKm = DefaultBaseRecoveryPerKm,
            double cycleRecoveryDamping = DefaultCycleRecoveryDamping)
        {
            if (pvpHarmRiskDelta <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(pvpHarmRiskDelta), "PvP harm risk delta must be positive.");
            if (aggravatedDisruptionMultiplier <= 1.0)
                throw new ArgumentOutOfRangeException(nameof(aggravatedDisruptionMultiplier), "Aggravated disruption multiplier must exceed 1.0.");
            if (baseRecoveryPerKm <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(baseRecoveryPerKm), "Base recovery per km must be positive.");
            if (cycleRecoveryDamping < 0.0)
                throw new ArgumentOutOfRangeException(nameof(cycleRecoveryDamping), "Cycle recovery damping cannot be negative.");

            _pvpHarmRiskDelta = pvpHarmRiskDelta;
            _aggravatedDisruptionMultiplier = aggravatedDisruptionMultiplier;
            _baseRecoveryPerKm = baseRecoveryPerKm;
            _cycleRecoveryDamping = cycleRecoveryDamping;
        }

        public static InsuranceRiskTier ResolveRiskTier(double riskScore)
        {
            if (riskScore >= ExtremeTierThreshold)
                return InsuranceRiskTier.Extreme;
            if (riskScore >= HighTierThreshold)
                return InsuranceRiskTier.High;
            if (riskScore >= ElevatedTierThreshold)
                return InsuranceRiskTier.Elevated;
            if (riskScore >= StandardTierThreshold)
                return InsuranceRiskTier.Standard;
            return InsuranceRiskTier.Low;
        }

        /// <summary>
        /// Evaluates a collision fact via <paramref name="evaluator"/> and updates account-wide risk (INS-01).
        /// Civilian traffic and heist NPC actions never directly increase <see cref="InsuranceRiskState.InsuranceRiskScore"/>.
        /// </summary>
        public CollisionIntentClassification ApplyCollisionFact(
            VehicleCollisionFact fact,
            InsuranceRiskState accountRisk,
            ICollisionIntentEvaluator evaluator)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (evaluator == null)
                throw new ArgumentNullException(nameof(evaluator));

            CollisionIntentClassification classification = evaluator.Evaluate(fact);

            switch (classification)
            {
                case CollisionIntentClassification.DeliberatePvpHarm:
                    AddRiskScore(accountRisk, _pvpHarmRiskDelta);
                    accountRisk.CleanDrivingDistanceMeters = 0.0;
                    break;

                case CollisionIntentClassification.AggravatedIllegalRaceDisruption:
                    AddRiskScore(accountRisk, _pvpHarmRiskDelta * _aggravatedDisruptionMultiplier);
                    accountRisk.CleanDrivingDistanceMeters = 0.0;
                    break;

                case CollisionIntentClassification.CivilianNpcTraffic:
                    // Civilian/police collisions never directly increase insurance_risk_score,
                    // though crashes interrupt clean-driving recovery mileage (INS-01).
                    accountRisk.CleanDrivingDistanceMeters = 0.0;
                    break;

                case CollisionIntentClassification.HeistNpcAction:
                case CollisionIntentClassification.AccidentalOrMutualRacing:
                default:
                    break;
            }

            return classification;
        }

        /// <summary>
        /// Reduces <see cref="InsuranceRiskState.InsuranceRiskScore"/> from clean driving distance scaled by
        /// vehicle price band and prior rise/fall cycle count (INS-02). Never accepts street_notoriety.
        /// </summary>
        public double ApplyCleanDrivingRecovery(
            InsuranceRiskState accountRisk,
            double cleanDistanceMeters,
            double vehiclePriceBandRecoveryScale)
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (cleanDistanceMeters < 0.0)
                throw new ArgumentOutOfRangeException(nameof(cleanDistanceMeters), "Clean distance cannot be negative.");
            if (vehiclePriceBandRecoveryScale < 0.0)
                throw new ArgumentOutOfRangeException(nameof(vehiclePriceBandRecoveryScale), "Vehicle price-band recovery scale cannot be negative.");

            if (cleanDistanceMeters == 0.0)
                return 0.0;

            accountRisk.CleanDrivingDistanceMeters += cleanDistanceMeters;

            if (accountRisk.InsuranceRiskScore <= 0.0 || vehiclePriceBandRecoveryScale == 0.0)
                return 0.0;

            double distanceKm = cleanDistanceMeters / 1000.0;
            double cycleDampening = 1.0 + (_cycleRecoveryDamping * accountRisk.RiskCycleCount);
            double rawReduction = (distanceKm * _baseRecoveryPerKm * vehiclePriceBandRecoveryScale) / cycleDampening;

            double previousScore = accountRisk.InsuranceRiskScore;
            double nextScore = System.Math.Max(0.0, previousScore - rawReduction);
            double appliedReduction = previousScore - nextScore;

            accountRisk.InsuranceRiskScore = nextScore;
            accountRisk.RiskTier = ResolveRiskTier(nextScore);

            if (accountRisk.HasElevatedInCurrentCycle && nextScore <= 0.0)
            {
                accountRisk.RiskCycleCount += 1;
                accountRisk.HasElevatedInCurrentCycle = false;
            }

            return appliedReduction;
        }

        /// <summary>
        /// Derives per-vehicle absolute premium and deductible cap from vehicle economics and account RiskTier (INS-01).
        /// [Prototype / Non-Final — INS-FORMULA / INS-POLICY DEFERRED]
        /// </summary>
        public VehicleInsuranceQuote ComputeVehicleQuote(
            InsuranceRiskState accountRisk,
            double vehicleBaseValueCredits,
            string vehicleId = "")
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (vehicleBaseValueCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(vehicleBaseValueCredits), "Vehicle base value cannot be negative.");

            (double premiumRate, double deductibleCapRate, _) = GetTierRates(accountRisk.RiskTier);
            double premiumCredits = vehicleBaseValueCredits * premiumRate;
            double deductibleCapCredits = vehicleBaseValueCredits * deductibleCapRate;

            return new VehicleInsuranceQuote(vehicleId, premiumCredits, deductibleCapCredits);
        }

        /// <summary>
        /// Evaluates a repair claim applying structured causal warning exclusion (INS-02):
        /// neglect exclusion applies ONLY to <paramref name="mechanicalSubsystemRepairCredits"/> when a
        /// <see cref="MechanicalWarningRecord"/>(Subsystem, FailureMode) causally matches a
        /// <see cref="MechanicalFailureFact"/>(Subsystem, FailureCause) via pre-departure neglect or
        /// sustained high load after an in-drive warning.
        /// <paramref name="externalCollisionRepairCredits"/> is ALWAYS evaluated independently under normal coverage/deductible.
        /// </summary>
        public CoverageClaimResult EvaluateRepairClaim(
            InsuranceRiskState accountRisk,
            double vehicleBaseValueCredits,
            IReadOnlyList<MechanicalWarningRecord> activeWarnings,
            IReadOnlyList<MechanicalFailureFact> failureFacts,
            double externalCollisionRepairCredits,
            double mechanicalSubsystemRepairCredits)
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (vehicleBaseValueCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(vehicleBaseValueCredits), "Vehicle base value cannot be negative.");
            if (activeWarnings == null)
                throw new ArgumentNullException(nameof(activeWarnings));
            if (failureFacts == null)
                throw new ArgumentNullException(nameof(failureFacts));
            if (externalCollisionRepairCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(externalCollisionRepairCredits), "External collision repair credits cannot be negative.");
            if (mechanicalSubsystemRepairCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(mechanicalSubsystemRepairCredits), "Mechanical subsystem repair credits cannot be negative.");

            VehicleInsuranceQuote quote = ComputeVehicleQuote(accountRisk, vehicleBaseValueCredits);
            (_, _, double copayFraction) = GetTierRates(accountRisk.RiskTier);

            MechanicalFailureFact? matchedFailure = null;
            MechanicalWarningRecord? matchedWarning = null;

            for (int fIdx = 0; fIdx < failureFacts.Count && matchedFailure == null; fIdx++)
            {
                MechanicalFailureFact failure = failureFacts[fIdx];
                if (failure == null)
                    continue;

                for (int wIdx = 0; wIdx < activeWarnings.Count; wIdx++)
                {
                    MechanicalWarningRecord warning = activeWarnings[wIdx];
                    if (warning == null)
                        continue;

                    if (IsCausalNeglectMatch(warning, failure))
                    {
                        matchedFailure = failure;
                        matchedWarning = warning;
                        break;
                    }
                }
            }

            double eligibleRepairCredits = externalCollisionRepairCredits;
            double excludedMechanicalCredits = 0.0;
            MechanicalSubsystem? excludedSubsystem = null;
            string exclusionReason = string.Empty;

            if (matchedFailure != null && matchedWarning != null)
            {
                excludedMechanicalCredits = mechanicalSubsystemRepairCredits;
                excludedSubsystem = matchedFailure.Subsystem;
                string neglectBasis = matchedWarning.IssuedInGarageBeforeDeparture
                    ? "ignored pre-departure garage warning"
                    : "sustained high load after critical in-drive warning";
                exclusionReason =
                    $"Structured neglect exclusion on {matchedFailure.Subsystem} ({matchedFailure.FailureCause}): {neglectBasis} [{matchedWarning.WarningId}].";
            }
            else
            {
                eligibleRepairCredits += mechanicalSubsystemRepairCredits;
            }

            double coveredOutOfPocket = System.Math.Min(eligibleRepairCredits * copayFraction, quote.DeductibleCapCredits);
            coveredOutOfPocket = System.Math.Min(coveredOutOfPocket, eligibleRepairCredits);
            double coveredRepairCredits = eligibleRepairCredits - coveredOutOfPocket;
            double totalDriverOutOfPocket = coveredOutOfPocket + excludedMechanicalCredits;

            return new CoverageClaimResult(
                coveredRepairCredits: coveredRepairCredits,
                driverOutOfPocketCredits: totalDriverOutOfPocket,
                neglectExcludedSubsystem: excludedSubsystem,
                exclusionReason: exclusionReason);
        }

        private static void AddRiskScore(InsuranceRiskState accountRisk, double delta)
        {
            if (delta <= 0.0)
                return;

            accountRisk.InsuranceRiskScore += delta;
            accountRisk.RiskTier = ResolveRiskTier(accountRisk.InsuranceRiskScore);
            accountRisk.HasElevatedInCurrentCycle = true;
        }

        private static bool IsCausalNeglectMatch(MechanicalWarningRecord warning, MechanicalFailureFact failure)
        {
            if (!string.IsNullOrEmpty(warning.VehicleId) &&
                !string.IsNullOrEmpty(failure.VehicleId) &&
                !string.Equals(warning.VehicleId, failure.VehicleId, StringComparison.Ordinal))
            {
                return false;
            }

            if (warning.Subsystem != failure.Subsystem)
                return false;

            if (string.IsNullOrWhiteSpace(warning.FailureMode) ||
                !string.Equals(warning.FailureMode, failure.FailureCause, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (warning.IssuedInGarageBeforeDeparture)
                return true;

            if (failure.SustainedHighLoadAfterWarning && warning.ElapsedSeconds <= failure.ElapsedSeconds)
                return true;

            return false;
        }

        // [Prototype / Non-Final — INS-FORMULA / INS-POLICY DEFERRED]
        private static (double PremiumRate, double DeductibleCapRate, double CopayFraction) GetTierRates(InsuranceRiskTier tier)
        {
            switch (tier)
            {
                case InsuranceRiskTier.Low:
                    return (0.015, 0.04, 0.10);
                case InsuranceRiskTier.Standard:
                    return (0.025, 0.06, 0.15);
                case InsuranceRiskTier.Elevated:
                    return (0.045, 0.10, 0.25);
                case InsuranceRiskTier.High:
                    return (0.080, 0.15, 0.35);
                case InsuranceRiskTier.Extreme:
                    return (0.140, 0.22, 0.50);
                default:
                    return (0.025, 0.06, 0.15);
            }
        }
    }
}
