using System;
using System.Collections.Generic;
using Blacktop.Core.Events;

namespace Blacktop.Core.Domain.Police
{
    /// <summary>
    /// Per-driver street notoriety and pursuit outcome ledger (POLICE-01).
    /// Completely independent from InsuranceRiskState and race rankings (ARCH-01 / INS-01).
    /// </summary>
    public sealed class StreetNotorietyState
    {
        public string DriverId { get; }
        public double StreetNotoriety { get; internal set; }
        public int TotalEscapes { get; internal set; }
        public int TotalArrests { get; internal set; }
        public int TotalLegalFinesCredits { get; internal set; }
        public int TotalImpoundFeesCredits { get; internal set; }

        public StreetNotorietyState(
            string driverId,
            double initialStreetNotoriety = 0.0,
            int totalEscapes = 0,
            int totalArrests = 0,
            int totalLegalFinesCredits = 0,
            int totalImpoundFeesCredits = 0)
        {
            if (string.IsNullOrWhiteSpace(driverId))
                throw new ArgumentException("DriverId cannot be null or whitespace.", nameof(driverId));
            if (initialStreetNotoriety < 0.0)
                throw new ArgumentOutOfRangeException(nameof(initialStreetNotoriety), "StreetNotoriety cannot be negative.");
            if (totalEscapes < 0)
                throw new ArgumentOutOfRangeException(nameof(totalEscapes), "TotalEscapes cannot be negative.");
            if (totalArrests < 0)
                throw new ArgumentOutOfRangeException(nameof(totalArrests), "TotalArrests cannot be negative.");
            if (totalLegalFinesCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(totalLegalFinesCredits), "TotalLegalFinesCredits cannot be negative.");
            if (totalImpoundFeesCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(totalImpoundFeesCredits), "TotalImpoundFeesCredits cannot be negative.");

            DriverId = driverId;
            StreetNotoriety = initialStreetNotoriety;
            TotalEscapes = totalEscapes;
            TotalArrests = totalArrests;
            TotalLegalFinesCredits = totalLegalFinesCredits;
            TotalImpoundFeesCredits = totalImpoundFeesCredits;
        }

        public PursuitTargetSnapshot ToSnapshot() => new PursuitTargetSnapshot(DriverId, StreetNotoriety);
    }

    /// <summary>
    /// Immutable snapshot of an active fugitive in a pursuit encounter used for unit allocation (POLICE-02).
    /// </summary>
    public readonly struct PursuitTargetSnapshot
    {
        public string DriverId { get; }
        public double StreetNotoriety { get; }

        public PursuitTargetSnapshot(string driverId, double streetNotoriety)
        {
            if (string.IsNullOrWhiteSpace(driverId))
                throw new ArgumentException("DriverId cannot be null or whitespace.", nameof(driverId));
            if (streetNotoriety < 0.0)
                throw new ArgumentOutOfRangeException(nameof(streetNotoriety), "StreetNotoriety cannot be negative.");

            DriverId = driverId;
            StreetNotoriety = streetNotoriety;
        }
    }

    /// <summary>
    /// Domain service handling per-encounter police unit allocation (POLICE-02)
    /// and individual driver notoriety/arrest consequences (POLICE-01).
    /// </summary>
    public sealed class PursuitEncounterService
    {
        // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
        public const double DefaultEscapeNotorietyGain = 25.0;

        // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
        public const double DefaultArrestNotorietyLoss = 15.0;

        private const double NotorietyDifferenceEpsilon = 1e-9;

        private readonly double _escapeNotorietyGain;
        private readonly double _arrestNotorietyLoss;

        public PursuitEncounterService(
            double escapeNotorietyGain = DefaultEscapeNotorietyGain,
            double arrestNotorietyLoss = DefaultArrestNotorietyLoss)
        {
            if (escapeNotorietyGain <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(escapeNotorietyGain), "Escape notoriety gain must be positive.");
            if (arrestNotorietyLoss <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(arrestNotorietyLoss), "Arrest notoriety loss must be positive.");

            _escapeNotorietyGain = escapeNotorietyGain;
            _arrestNotorietyLoss = arrestNotorietyLoss;
        }

        /// <summary>
        /// Allocates <paramref name="totalPoliceUnits"/> across <paramref name="activeTargets"/> within a single encounter (POLICE-02):
        /// 1) Base floor(P / N) per active target.
        /// 2) Remainder P mod N distributed 1 each in descending StreetNotoriety order.
        /// 3) Zero-Remainder Exception (Minimum 1 Unit Guaranteed): when N >= 2, P % N == 0, notoriety differs,
        ///    and P >= 2N (floor(P / N) >= 2), transfers 1 unit from the lowest-notoriety target to the highest-notoriety target.
        /// </summary>
        public IReadOnlyDictionary<string, int> AllocatePoliceUnits(
            int totalPoliceUnits,
            IReadOnlyList<PursuitTargetSnapshot> activeTargets)
        {
            if (totalPoliceUnits < 0)
                throw new ArgumentOutOfRangeException(nameof(totalPoliceUnits), "Total police units cannot be negative.");
            if (activeTargets == null)
                throw new ArgumentNullException(nameof(activeTargets));

            int n = activeTargets.Count;
            if (n == 0)
                return new Dictionary<string, int>(StringComparer.Ordinal);

            List<PursuitTargetSnapshot> ordered = new List<PursuitTargetSnapshot>(n);
            HashSet<string> seenDrivers = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                PursuitTargetSnapshot target = activeTargets[i];
                if (string.IsNullOrWhiteSpace(target.DriverId))
                    throw new ArgumentException("Active target DriverId cannot be null or whitespace.", nameof(activeTargets));
                if (!seenDrivers.Add(target.DriverId))
                    throw new ArgumentException($"Duplicate DriverId '{target.DriverId}' in activeTargets.", nameof(activeTargets));

                ordered.Add(target);
            }

            // Descending StreetNotoriety; stable ordinal tie-break.
            // [Prototype / Non-Final — POLICE-EDGE DEFERRED: equal-notoriety tie-breaking and P < N edge rules remain deferred]
            ordered.Sort(CompareTargetsDescending);

            int baseUnits = totalPoliceUnits / n;
            int remainder = totalPoliceUnits % n;
            int[] counts = new int[n];

            for (int i = 0; i < n; i++)
                counts[i] = baseUnits;

            for (int i = 0; i < remainder; i++)
                counts[i] += 1;

            bool hasDistinctNotoriety = (ordered[0].StreetNotoriety - ordered[n - 1].StreetNotoriety) > NotorietyDifferenceEpsilon;
            if (n >= 2 && remainder == 0 && hasDistinctNotoriety && totalPoliceUnits >= 2 * n)
            {
                counts[0] += 1;
                counts[n - 1] -= 1;
            }

            Dictionary<string, int> allocation = new Dictionary<string, int>(n, StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
                allocation[ordered[i].DriverId] = counts[i];

            return allocation;
        }

        /// <summary>
        /// Increases individual driver street notoriety ONLY when police officially abandon pursuit (POLICE-01).
        /// </summary>
        public void HandlePursuitAbandoned(PursuitAbandonedFact fact, StreetNotorietyState driverState)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));
            if (driverState == null)
                throw new ArgumentNullException(nameof(driverState));
            if (!string.Equals(fact.DriverId, driverState.DriverId, StringComparison.Ordinal))
                throw new ArgumentException("Fact DriverId does not match target StreetNotorietyState.", nameof(driverState));

            driverState.StreetNotoriety += _escapeNotorietyGain;
            driverState.TotalEscapes += 1;
        }

        /// <summary>
        /// Decreases individual driver street notoriety on arrest and records legal fines and impound release fees
        /// separate from vehicle repair costs (POLICE-01 / INS-02).
        /// </summary>
        public void HandlePlayerArrested(
            PlayerArrestedFact fact,
            StreetNotorietyState driverState,
            int legalFineCredits,
            int impoundReleaseFeeCredits)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));
            if (driverState == null)
                throw new ArgumentNullException(nameof(driverState));
            if (!string.Equals(fact.DriverId, driverState.DriverId, StringComparison.Ordinal))
                throw new ArgumentException("Fact DriverId does not match target StreetNotorietyState.", nameof(driverState));
            if (legalFineCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(legalFineCredits), "Legal fine credits cannot be negative.");
            if (impoundReleaseFeeCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(impoundReleaseFeeCredits), "Impound release fee credits cannot be negative.");

            driverState.StreetNotoriety = System.Math.Max(0.0, driverState.StreetNotoriety - _arrestNotorietyLoss);
            driverState.TotalArrests += 1;
            driverState.TotalLegalFinesCredits = checked(driverState.TotalLegalFinesCredits + legalFineCredits);
            driverState.TotalImpoundFeesCredits = checked(driverState.TotalImpoundFeesCredits + impoundReleaseFeeCredits);
        }

        /// <summary>
        /// Enforces POLICE-01 pursuit termination priority: wrecking or disabling an actively pursued vehicle
        /// within police capture range emits <see cref="PlayerArrestedFact"/> (triggeredByCaptureRangeWreck: true)
        /// and applies arrest consequences rather than hospital escape.
        /// </summary>
        public PlayerArrestedFact? HandleVehicleDestroyedDuringPursuit(
            VehicleDestroyedFact fact,
            string encounterId,
            StreetNotorietyState driverState,
            IFactEventBus bus,
            int legalFineCredits,
            int impoundReleaseFeeCredits)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));
            if (string.IsNullOrWhiteSpace(encounterId))
                throw new ArgumentException("EncounterId cannot be null or whitespace.", nameof(encounterId));
            if (driverState == null)
                throw new ArgumentNullException(nameof(driverState));
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));
            if (!string.Equals(fact.DriverId, driverState.DriverId, StringComparison.Ordinal))
                throw new ArgumentException("Fact DriverId does not match target StreetNotorietyState.", nameof(driverState));
            if (legalFineCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(legalFineCredits), "Legal fine credits cannot be negative.");
            if (impoundReleaseFeeCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(impoundReleaseFeeCredits), "Impound release fee credits cannot be negative.");

            if (!fact.WithinPoliceCaptureRange)
                return null;

            PlayerArrestedFact arrestFact = new PlayerArrestedFact(
                eventId: $"{fact.EventId}:arrest",
                elapsedSeconds: fact.ElapsedSeconds,
                encounterId: encounterId,
                driverId: fact.DriverId,
                vehicleId: fact.VehicleId,
                triggeredByCaptureRangeWreck: true);

            HandlePlayerArrested(arrestFact, driverState, legalFineCredits, impoundReleaseFeeCredits);
            bus.Publish(arrestFact);
            return arrestFact;
        }

        private static int CompareTargetsDescending(PursuitTargetSnapshot left, PursuitTargetSnapshot right)
        {
            int notorietyCompare = right.StreetNotoriety.CompareTo(left.StreetNotoriety);
            if (notorietyCompare != 0)
                return notorietyCompare;

            // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
            return string.CompareOrdinal(left.DriverId, right.DriverId);
        }
    }
}
