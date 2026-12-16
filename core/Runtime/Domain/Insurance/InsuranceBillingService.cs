using System;
using System.Collections.Generic;

namespace Blacktop.Core.Domain.Insurance
{
    public enum InsurancePolicyStatus
    {
        /// <summary>Paid up; claims are covered.</summary>
        Active,

        /// <summary>Missed at least one daily bill but still inside the grace period; claims are still covered.</summary>
        Overdue,

        /// <summary>Grace period exceeded; claims are not covered and no new premium accrues until arrears are paid.</summary>
        Lapsed
    }

    /// <summary>
    /// Per-vehicle insurance policy billed once per in-game day (decision 11, 2026-12-16).
    /// [Prototype / Non-Final — INS-POLICY DEFERRED]
    /// </summary>
    public sealed class VehicleInsurancePolicy
    {
        public string VehicleId { get; }
        public double VehicleBaseValueCredits { get; }

        /// <summary>Stored (not driven) vehicles pay the reduced storage-insurance rate.</summary>
        public bool InStorage { get; set; }

        public InsurancePolicyStatus Status { get; internal set; }
        public int ArrearsCredits { get; internal set; }
        public int OverdueGameDays { get; internal set; }
        public int LastBilledGameDay { get; internal set; }

        public bool IsCoverageActive => Status != InsurancePolicyStatus.Lapsed;

        public VehicleInsurancePolicy(
            string vehicleId,
            double vehicleBaseValueCredits,
            bool inStorage = false,
            InsurancePolicyStatus status = InsurancePolicyStatus.Active,
            int arrearsCredits = 0,
            int overdueGameDays = 0,
            int lastBilledGameDay = -1)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                throw new ArgumentException("VehicleId cannot be null or whitespace.", nameof(vehicleId));
            if (vehicleBaseValueCredits < 0.0)
                throw new ArgumentOutOfRangeException(nameof(vehicleBaseValueCredits));
            if (arrearsCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(arrearsCredits));
            if (overdueGameDays < 0)
                throw new ArgumentOutOfRangeException(nameof(overdueGameDays));

            VehicleId = vehicleId;
            VehicleBaseValueCredits = vehicleBaseValueCredits;
            InStorage = inStorage;
            Status = status;
            ArrearsCredits = arrearsCredits;
            OverdueGameDays = overdueGameDays;
            LastBilledGameDay = lastBilledGameDay;
        }
    }

    public sealed class DailyBillingLine
    {
        public string VehicleId { get; }
        public int PremiumDueCredits { get; }
        public int LateFeeCredits { get; }
        public int PaidCredits { get; }
        public InsurancePolicyStatus StatusAfter { get; }

        public DailyBillingLine(string vehicleId, int premiumDueCredits, int lateFeeCredits, int paidCredits, InsurancePolicyStatus statusAfter)
        {
            VehicleId = vehicleId;
            PremiumDueCredits = premiumDueCredits;
            LateFeeCredits = lateFeeCredits;
            PaidCredits = paidCredits;
            StatusAfter = statusAfter;
        }
    }

    public sealed class DailyBillingResult
    {
        public int GameDay { get; }
        public IReadOnlyList<DailyBillingLine> Lines { get; }
        public int TotalPaidCredits { get; }

        public DailyBillingResult(int gameDay, IReadOnlyList<DailyBillingLine> lines, int totalPaidCredits)
        {
            GameDay = gameDay;
            Lines = lines;
            TotalPaidCredits = totalPaidCredits;
        }
    }

    /// <summary>
    /// In-game-day insurance billing (decision 11, 2026-12-16): billing cycle, non-payment handling and storage insurance.
    /// The daily bill is <see cref="VehicleInsuranceQuote.PremiumCredits"/> / <see cref="InsuranceDomainService.PremiumTermGameDays"/>,
    /// re-quoted every day from the current account RiskTier. The service never owns a wallet: it is told how many
    /// credits are available and reports what was paid, so the caller debits (keeps Insurance independent of Garage).
    /// [Prototype / Non-Final — INS-POLICY DEFERRED]
    /// </summary>
    public sealed class InsuranceBillingService
    {
        // [Prototype / Non-Final — INS-POLICY DEFERRED]
        public const double DefaultStorageRateFraction = 0.25;

        // [Prototype / Non-Final — INS-POLICY DEFERRED]
        public const int DefaultGracePeriodGameDays = 3;

        /// <summary>Late fee charged per overdue day on the existing arrears. [Prototype / Non-Final — INS-POLICY DEFERRED]</summary>
        public const double DefaultLateFeeFraction = 0.10;

        private readonly InsuranceDomainService _insurance;
        private readonly double _storageRateFraction;
        private readonly int _gracePeriodGameDays;
        private readonly double _lateFeeFraction;

        public InsuranceBillingService(
            InsuranceDomainService insurance,
            double storageRateFraction = DefaultStorageRateFraction,
            int gracePeriodGameDays = DefaultGracePeriodGameDays,
            double lateFeeFraction = DefaultLateFeeFraction)
        {
            if (storageRateFraction < 0.0 || storageRateFraction > 1.0)
                throw new ArgumentOutOfRangeException(nameof(storageRateFraction), "Storage rate fraction must be in [0, 1].");
            if (gracePeriodGameDays < 0)
                throw new ArgumentOutOfRangeException(nameof(gracePeriodGameDays));
            if (lateFeeFraction < 0.0)
                throw new ArgumentOutOfRangeException(nameof(lateFeeFraction));

            _insurance = insurance ?? throw new ArgumentNullException(nameof(insurance));
            _storageRateFraction = storageRateFraction;
            _gracePeriodGameDays = gracePeriodGameDays;
            _lateFeeFraction = lateFeeFraction;
        }

        public int ComputeDailyPremiumCredits(InsuranceRiskState accountRisk, VehicleInsurancePolicy policy)
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));

            VehicleInsuranceQuote quote = _insurance.ComputeVehicleQuote(accountRisk, policy.VehicleBaseValueCredits, policy.VehicleId);
            double daily = quote.PremiumCredits / InsuranceDomainService.PremiumTermGameDays;
            if (policy.InStorage)
                daily *= _storageRateFraction;
            return (int)System.Math.Round(daily, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Bills every policy for <paramref name="gameDay"/>. Idempotent per day: a policy already billed for this day
        /// (or a later one) is skipped. Policies are paid in list order while credits last; a policy whose full amount due
        /// (today's premium + arrears + late fee) cannot be paid pays nothing and moves to Overdue, then Lapsed after the grace period.
        /// </summary>
        public DailyBillingResult BillGameDay(
            int gameDay,
            InsuranceRiskState accountRisk,
            IReadOnlyList<VehicleInsurancePolicy> policies,
            int availableCredits)
        {
            if (accountRisk == null)
                throw new ArgumentNullException(nameof(accountRisk));
            if (policies == null)
                throw new ArgumentNullException(nameof(policies));
            if (gameDay < 0)
                throw new ArgumentOutOfRangeException(nameof(gameDay));

            int remaining = System.Math.Max(0, availableCredits);
            int totalPaid = 0;
            List<DailyBillingLine> lines = new List<DailyBillingLine>(policies.Count);

            for (int i = 0; i < policies.Count; i++)
            {
                VehicleInsurancePolicy policy = policies[i];
                if (policy == null || policy.LastBilledGameDay >= gameDay)
                    continue;

                policy.LastBilledGameDay = gameDay;

                if (policy.Status == InsurancePolicyStatus.Lapsed)
                {
                    // No new premium or late fees while lapsed; arrears wait for TryReinstate.
                    lines.Add(new DailyBillingLine(policy.VehicleId, 0, 0, 0, policy.Status));
                    continue;
                }

                int premium = ComputeDailyPremiumCredits(accountRisk, policy);
                int lateFee = policy.ArrearsCredits > 0
                    ? (int)System.Math.Round(policy.ArrearsCredits * _lateFeeFraction, MidpointRounding.AwayFromZero)
                    : 0;
                int due = checked(premium + policy.ArrearsCredits + lateFee);

                if (due <= remaining)
                {
                    remaining -= due;
                    totalPaid += due;
                    policy.ArrearsCredits = 0;
                    policy.OverdueGameDays = 0;
                    policy.Status = InsurancePolicyStatus.Active;
                    lines.Add(new DailyBillingLine(policy.VehicleId, premium, lateFee, due, policy.Status));
                }
                else
                {
                    policy.ArrearsCredits = due;
                    policy.OverdueGameDays += 1;
                    policy.Status = policy.OverdueGameDays > _gracePeriodGameDays
                        ? InsurancePolicyStatus.Lapsed
                        : InsurancePolicyStatus.Overdue;
                    lines.Add(new DailyBillingLine(policy.VehicleId, premium, lateFee, 0, policy.Status));
                }
            }

            return new DailyBillingResult(gameDay, lines, totalPaid);
        }

        /// <summary>Pays all arrears and reactivates the policy. Returns credits paid (0 if not enough credits).</summary>
        public int TryReinstate(VehicleInsurancePolicy policy, int availableCredits)
        {
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));
            if (policy.Status == InsurancePolicyStatus.Active)
                return 0;
            if (policy.ArrearsCredits > availableCredits)
                return 0;

            int paid = policy.ArrearsCredits;
            policy.ArrearsCredits = 0;
            policy.OverdueGameDays = 0;
            policy.Status = InsurancePolicyStatus.Active;
            return paid;
        }

        /// <summary>
        /// Applies policy status to a claim result: a lapsed policy covers nothing, so the whole repair becomes out of pocket.
        /// </summary>
        public static CoverageClaimResult ApplyPolicyStatus(VehicleInsurancePolicy policy, CoverageClaimResult claim)
        {
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));
            if (claim == null)
                throw new ArgumentNullException(nameof(claim));
            if (policy.IsCoverageActive)
                return claim;

            return new CoverageClaimResult(
                coveredRepairCredits: 0.0,
                driverOutOfPocketCredits: claim.CoveredRepairCredits + claim.DriverOutOfPocketCredits,
                neglectExcludedSubsystem: claim.NeglectExcludedSubsystem,
                exclusionReason: string.IsNullOrEmpty(claim.ExclusionReason)
                    ? "Policy lapsed for non-payment."
                    : claim.ExclusionReason + " Policy lapsed for non-payment.",
                heistUncoveredCredits: claim.HeistUncoveredCredits);
        }
    }
}
