using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Telemetry;

namespace Blacktop.Core.Diagnostics
{
    /// <summary>
    /// Three AI-01 diagnostic tiers. Every tier receives exactly the same <see cref="PlayerObservableTelemetryBundle"/>
    /// input surface; tiers differ only in convenience/presentation, never in hidden physics authority.
    /// </summary>
    public enum DiagnosticTier
    {
        FreeNpcEngineer = 0,
        GameCreditComparisonReport = 1,
        OptionalPaidAiAdvisor = 2
    }

    public enum PaidAdvisorAvailability
    {
        /// <summary>Paid AI tier is disabled until AI-BILLING is decided by the user.</summary>
        DisabledBillingDeferred,
        Available
    }

    /// <summary>Response from the optional paid LLM advisor boundary (T3-10).</summary>
    public sealed class PaidAiAdvisorResponse
    {
        public PaidAdvisorAvailability Availability { get; }
        public string AdviceMarkdown { get; }

        /// <summary>Real-money billing units consumed. Always 0 while AI-BILLING is DEFERRED.</summary>
        public int BilledUnits { get; }

        public PaidAiAdvisorResponse(PaidAdvisorAvailability availability, string adviceMarkdown, int billedUnits)
        {
            if (billedUnits < 0)
                throw new ArgumentOutOfRangeException(nameof(billedUnits));
            Availability = availability;
            AdviceMarkdown = adviceMarkdown ?? string.Empty;
            BilledUnits = billedUnits;
        }
    }

    /// <summary>
    /// Optional paid LLM engineer advisor boundary (AI-01 / T3-10).
    /// The ONLY telemetry input is <see cref="PlayerObservableTelemetryBundle"/> — the same bundle players can export —
    /// so the advisor cannot gain hidden solver constants or exclusive stat bonuses.
    /// Pricing, token packs and provider are [AI-BILLING DEFERRED].
    /// </summary>
    public interface IPaidAiEngineerAdvisor
    {
        PaidAiAdvisorResponse RequestAdvice(PlayerObservableTelemetryBundle bundle, string playerQuestion);
    }

    /// <summary>
    /// Offline stub used until AI-BILLING is decided: performs no network call, bills nothing,
    /// and only echoes observable bundle facts. [Prototype / Non-Final — AI-BILLING DEFERRED]
    /// </summary>
    public sealed class OfflinePaidAiEngineerAdvisorStub : IPaidAiEngineerAdvisor
    {
        public PaidAiAdvisorResponse RequestAdvice(PlayerObservableTelemetryBundle bundle, string playerQuestion)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));

            string text =
                "Paid AI engineer is not enabled in this build (AI-BILLING DEFERRED).\n" +
                $"- Observable bundle received: vehicle `{bundle.VehicleId}`, profile `{bundle.FinalPhysicsProfileId}`, " +
                $"{bundle.Samples?.Count ?? 0} samples, {bundle.TotalDistanceMeters:F0} m.\n" +
                "- Use the free NPC engineer or a credit comparison report instead.";
            return new PaidAiAdvisorResponse(PaidAdvisorAvailability.DisabledBillingDeferred, text, 0);
        }
    }

    public enum DiagnosticPurchaseResult
    {
        Ok,
        InsufficientCredits,
        PaidTierDisabled
    }

    /// <summary>
    /// Routes the three diagnostic tiers against the player's garage credits (T3-10, AI-01).
    /// Free NPC engineer costs 0; comparison reports cost in-game credits; paid AI never touches in-game credits.
    /// </summary>
    public sealed class DiagnosticsTierService
    {
        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const int DefaultComparisonReportCostCredits = 750;

        private readonly IPaidAiEngineerAdvisor _paidAdvisor;

        public int ComparisonReportCostCredits { get; }

        public DiagnosticsTierService(
            IPaidAiEngineerAdvisor? paidAdvisor = null,
            int comparisonReportCostCredits = DefaultComparisonReportCostCredits)
        {
            if (comparisonReportCostCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(comparisonReportCostCredits));
            _paidAdvisor = paidAdvisor ?? new OfflinePaidAiEngineerAdvisorStub();
            ComparisonReportCostCredits = comparisonReportCostCredits;
        }

        public NpcEngineerDiagnosisReport RunFreeNpcDiagnosis(PlayerObservableTelemetryBundle bundle) =>
            NpcEngineerDiagnosticEngine.Analyze(bundle ?? throw new ArgumentNullException(nameof(bundle)));

        public (DiagnosticPurchaseResult Result, StandardizedComparisonReport? Report) PurchaseComparisonReport(
            PlayerGarageState garage,
            PlayerObservableTelemetryBundle baseline,
            PlayerObservableTelemetryBundle candidate,
            string baselineLabel = "Baseline",
            string candidateLabel = "Candidate")
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (garage.Credits < ComparisonReportCostCredits)
                return (DiagnosticPurchaseResult.InsufficientCredits, null);

            // Build first so a malformed bundle never charges the player.
            StandardizedComparisonReport report = StandardizedTelemetryReportBuilder.Compare(baseline, candidate, baselineLabel, candidateLabel);
            garage.Credits -= ComparisonReportCostCredits;
            return (DiagnosticPurchaseResult.Ok, report);
        }

        public (DiagnosticPurchaseResult Result, PaidAiAdvisorResponse Response) RequestPaidAdvice(
            PlayerObservableTelemetryBundle bundle,
            string playerQuestion)
        {
            PaidAiAdvisorResponse response = _paidAdvisor.RequestAdvice(bundle, playerQuestion ?? string.Empty);
            DiagnosticPurchaseResult result = response.Availability == PaidAdvisorAvailability.Available
                ? DiagnosticPurchaseResult.Ok
                : DiagnosticPurchaseResult.PaidTierDisabled;
            return (result, response);
        }

        public static IReadOnlyList<DiagnosticTier> AllTiers { get; } =
            new[] { DiagnosticTier.FreeNpcEngineer, DiagnosticTier.GameCreditComparisonReport, DiagnosticTier.OptionalPaidAiAdvisor };
    }
}
