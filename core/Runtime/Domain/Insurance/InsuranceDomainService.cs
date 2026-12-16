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

        /// <summary>Share of heist self-damage the insurer refused under the partial heist coverage ratio (paid by the driver).</summary>
        public double HeistUncoveredCredits { get; }

        public CoverageClaimResult(
            double coveredRepairCredits,
            double driverOutOfPocketCredits,
            MechanicalSubsystem? neglectExcludedSubsystem,
            string exclusionReason,
            double heistUncoveredCredits = 0.0)
        {
            CoveredRepairCredits = System.Math.Max(0.0, coveredRepairCredits);
            DriverOutOfPocketCredits = System.Math.Max(0.0, driverOutOfPocketCredits);
            NeglectExcludedSubsystem = neglectExcludedSubsystem;
            ExclusionReason = exclusionReason ?? string.Empty;
            HeistUncoveredCredits = System.Math.Max(0.0, heistUncoveredCredits);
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

        // [Prototype / Non-Final — INS-FORMULA DEFERRED] Raised 1.5 -> 2.0 on 2026-12-16 (decision 8: faster recovery, weights kept).
        public const double DefaultBaseRecoveryPerKm = 2.0;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultCycleRecoveryDamping = 0.35;

        /// <summary>
        /// Recovery-rate multiplier at 0 km of cumulative clean driving. The rate ramps linearly to 1.0 at
        /// <see cref="DefaultRecoveryRampKm"/>, so a reset of <see cref="InsuranceRiskState.CleanDrivingDistanceMeters"/>
        /// (any civilian/PvP crash) really slows the next stretch of recovery (decision 9, 2026-12-16).
        /// [Prototype / Non-Final — INS-FORMULA DEFERRED]
        /// </summary>
        public const double DefaultRecoveryRampFloor = 0.25;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        public const double DefaultRecoveryRampKm = 10.0;

        /// <summary>
        /// Time-based risk decay per in-game day, independent of distance (decision 8, 2026-12-16), so aggressive
        /// players can leave Extreme without changing the +15/+30 weights. Does not count as clean distance.
        /// [Prototype / Non-Final — INS-FORMULA DEFERRED]
        /// </summary>
        public const double DefaultDailyRiskDecayPoints = 10.0;

        /// <summary>
        /// Share of self-vehicle damage taken during a heist that the insurer covers (decision 6, 2026-12-16: partial
        /// coverage; ratio not decided). The covered share then goes through the normal copay/deductible.
        /// [Prototype / Non-Final — INS-POLICY DEFERRED]
        /// </summary>
        public const double DefaultHeistSelfDamageCoverageRatio = 0.5;

        // [Prototype / Non-Final — INS-FORMULA DEFERRED]
        private const double StandardTierThreshold = 15.0;
        private const double ElevatedTierThreshold = 30.0;
        private const double HighTierThreshold = 55.0;
        private const double ExtremeTierThreshold = 85.0;

        private readonly double _pvpHarmRiskDelta;
        private readonly double _aggravatedDisruptionMultiplier;
        private readonly double _baseRecoveryPerKm;
        private readonly double _cycleRecoveryDamping;
        private readonly double _recoveryRampFloor;
        private readonly double _recoveryRampKm;
        private readonly double _dailyRiskDecayPoints;
        private readonly double _heistSelfDamageCoverageRatio;

        public InsuranceDomainService(
            double pvpHarmRiskDelta = DefaultPvpHarmRiskDelta,
            double aggravatedDisruptionMultiplier = DefaultAggravatedDisruptionMultiplier,
            double baseRecoveryPerKm = DefaultBaseRecoveryPerKm,
            double cycleRecoveryDamping = DefaultCycleRecoveryDamping,
            double recoveryRampFloor = DefaultRecoveryRampFloor,
            double recoveryRampKm = DefaultRecoveryRampKm,
            double dailyRiskDecayPoints = DefaultDailyRiskDecayPoints,
            double heistSelfDamageCoverageRatio = DefaultHeistSelfDamageCoverageRatio)
        {
            if (pvpHarmRiskDelta <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(pvpHarmRiskDelta), "PvP harm risk delta must be positive.");
            if (aggravatedDisruptionMultiplier <= 1.0)
                throw new ArgumentOutOfRangeException(nameof(aggravatedDisruptionMultiplier), "Aggravated disruption multiplier must exceed 1.0.");
            if (baseRecoveryPerKm <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(baseRecoveryPerKm), "Base recovery per km must be positive.");
            if (cycleRecoveryDamping < 0.0)
                throw new ArgumentOutOfRangeException(nameof(cycleRecoveryDamping), "Cycle recovery damping cannot be negative.");
            if (recoveryRampFloor <= 0.0 || recoveryRampFloor > 1.0)
                throw new ArgumentOutOfRangeException(nameof(recoveryRampFloor), "Recovery ramp floor must be in (0, 1].");
            if (recoveryRampKm < 0.0)
                throw new ArgumentOutOfRangeException(nameof(recoveryRampKm), "Recovery ramp distance cannot be negative.");
            if (dailyRiskDecayPoints < 0.0)
                throw new ArgumentOutOfRangeException(nameof(dailyRiskDecayPoints), "Daily risk decay cannot be negative.");
            if (heistSelfDamageCoverageRatio < 0.0 || heistSelfDamageCoverageRatio > 1.0)
                throw new ArgumentOutOfRangeException(nameof(heistSelfDamageCoverageRatio), "Heist coverage ratio must be in [0, 1].");

            _recoveryRampFloor = recoveryRampFloor;
            _recoveryRampKm = recoveryRampKm;
            _dailyRiskDecayPoints = dailyRiskDecayPoints;
            _heistSelfDamageCoverageRatio = heistSelfDamageCoverageRatio;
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

            double startKm = accountRisk.CleanDrivingDistanceMeters / 1000.0;
            accountRisk.CleanDrivingDistanceMeters += cleanDistanceMeters;

            if (accountRisk.InsuranceRiskScore <= 0.0 || vehiclePriceBandRecoveryScale == 0.0)
                return 0.0;

            // Decision 9 (2026-12-16): recovery depends on the CUMULATIVE clean distance, so a crash reset
            // (civilian bump or PvP) drops the rate back to the ramp floor.
            double effectiveKm = IntegrateRecoveryRamp(startKm, startKm + cleanDistanceMeters / 1000.0);
            double cycleDampening = 1.0 + (_cycleRecoveryDamping * accountRisk.RiskCycleCount);
            double rawReduction = (effectiveKm * _baseRecoveryPerKm * vehiclePriceBandRecoveryScale) / cycleDampening;

            return ReduceRiskScore(accountRisk, rawReduction);
        }

        /// <summary>
        /// Time-based risk decay for <paramref name="elapsedGameDays"/> in-game days (decision 8). Uses the same
        /// cycle damping as distance recovery and never touches clean distance or street_notoriety.
        /// </summary>
        public double ApplyDailyRiskDecay(InsuranceRiskState accountRisk, double elapsedGameDays = 1.0)
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (elapsedGameDays < 0.0)
                throw new ArgumentOutOfRangeException(nameof(elapsedGameDays), "Elapsed game days cannot be negative.");

            if (elapsedGameDays == 0.0 || _dailyRiskDecayPoints == 0.0 || accountRisk.InsuranceRiskScore <= 0.0)
                return 0.0;

            double cycleDampening = 1.0 + (_cycleRecoveryDamping * accountRisk.RiskCycleCount);
            return ReduceRiskScore(accountRisk, _dailyRiskDecayPoints * elapsedGameDays / cycleDampening);
        }

        /// <summary>Recovery multiplier at a given cumulative clean distance (km).</summary>
        public double RecoveryRateMultiplierAt(double cumulativeCleanKm)
        {
            if (_recoveryRampKm <= 0.0 || cumulativeCleanKm >= _recoveryRampKm)
                return 1.0;
            double x = System.Math.Max(0.0, cumulativeCleanKm);
            return _recoveryRampFloor + (1.0 - _recoveryRampFloor) * (x / _recoveryRampKm);
        }

        private double IntegrateRecoveryRamp(double fromKm, double toKm)
        {
            if (_recoveryRampKm <= 0.0)
                return toKm - fromKm;

            double total = 0.0;
            double rampEnd = System.Math.Min(toKm, _recoveryRampKm);
            if (fromKm < rampEnd)
            {
                // Trapezoid over the linear part of the ramp.
                total += 0.5 * (RecoveryRateMultiplierAt(fromKm) + RecoveryRateMultiplierAt(rampEnd)) * (rampEnd - fromKm);
            }
            double flatStart = System.Math.Max(fromKm, _recoveryRampKm);
            if (toKm > flatStart)
                total += toKm - flatStart;
            return total;
        }

        private static double ReduceRiskScore(InsuranceRiskState accountRisk, double rawReduction)
        {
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
        /// Insurance term length that <see cref="VehicleInsuranceQuote.PremiumCredits"/> refers to. Billing is per in-game
        /// day (decision 11, 2026-12-16), so the daily bill is PremiumCredits / this value.
        /// [Prototype / Non-Final — INS-POLICY DEFERRED]
        /// </summary>
        public const int PremiumTermGameDays = 7;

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
            double mechanicalSubsystemRepairCredits,
            double heistSelfDamageRepairCredits = 0.0)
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
            if (heistSelfDamageRepairCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(heistSelfDamageRepairCredits), "Heist self-damage repair credits cannot be negative.");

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

            // Decision 6 (2026-12-16): heist self-damage is only partially covered. The covered share joins the normal
            // copay/deductible pool; the rest is paid by the driver outright. [Prototype / Non-Final — INS-POLICY DEFERRED]
            double heistCoveredShare = heistSelfDamageRepairCredits * _heistSelfDamageCoverageRatio;
            double heistUncovered = heistSelfDamageRepairCredits - heistCoveredShare;
            eligibleRepairCredits += heistCoveredShare;

            double coveredOutOfPocket = System.Math.Min(eligibleRepairCredits * copayFraction, quote.DeductibleCapCredits);
            coveredOutOfPocket = System.Math.Min(coveredOutOfPocket, eligibleRepairCredits);
            double coveredRepairCredits = eligibleRepairCredits - coveredOutOfPocket;
            double totalDriverOutOfPocket = coveredOutOfPocket + excludedMechanicalCredits + heistUncovered;

            return new CoverageClaimResult(
                coveredRepairCredits: coveredRepairCredits,
                driverOutOfPocketCredits: totalDriverOutOfPocket,
                neglectExcludedSubsystem: excludedSubsystem,
                exclusionReason: exclusionReason,
                heistUncoveredCredits: heistUncovered);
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
