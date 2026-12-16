using System;
using System.Collections.Generic;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Garage
{
    /// <summary>
    /// Coarse price band used to scale clean-driving insurance recovery (INS-01) and economy values.
    /// </summary>
    public enum VehiclePriceBand
    {
        Budget = 0,
        Mid = 1,
        Premium = 2,
        Exotic = 3
    }

    public enum VehicleRoleTag
    {
        EntryRelief,
        BalancedDriftRace,
        HeistHeavy,
        TrackCompetitive
    }

    /// <summary>
    /// Economy and classification entry for one purchasable vehicle model (T3-3).
    /// All numbers are [Prototype / Non-Final — WORLD-CONTENT / INS-FORMULA DEFERRED].
    /// </summary>
    public sealed class VehicleRosterEntry
    {
        private readonly Func<VehicleSpec> _specFactory;

        public string SpecId { get; }
        public string DisplayName { get; }
        public DrivetrainLayout Drivetrain { get; }
        public VehiclePriceBand PriceBand { get; }
        public VehicleRoleTag Role { get; }
        public int BaseValueCredits { get; }
        public int ScrapValueCredits { get; }
        public int BaseRepairCostCredits { get; }

        /// <summary>Multiplier passed to <c>InsuranceDomainService.ApplyCleanDrivingRecovery</c>.</summary>
        public double PriceBandRecoveryScale { get; }

        /// <summary>Gadget payload headroom (kg) before mounted gadgets start shifting handling noticeably.</summary>
        public double GadgetPayloadKg { get; }

        public VehicleRosterEntry(
            string specId,
            string displayName,
            DrivetrainLayout drivetrain,
            VehiclePriceBand priceBand,
            VehicleRoleTag role,
            int baseValueCredits,
            int scrapValueCredits,
            int baseRepairCostCredits,
            double priceBandRecoveryScale,
            double gadgetPayloadKg,
            Func<VehicleSpec> specFactory)
        {
            if (string.IsNullOrWhiteSpace(specId))
                throw new ArgumentException("SpecId must be non-empty.", nameof(specId));
            if (baseValueCredits < 0 || scrapValueCredits < 0 || baseRepairCostCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(baseValueCredits), "Economy values cannot be negative.");
            if (priceBandRecoveryScale < 0.0)
                throw new ArgumentOutOfRangeException(nameof(priceBandRecoveryScale));

            SpecId = specId;
            DisplayName = displayName ?? string.Empty;
            Drivetrain = drivetrain;
            PriceBand = priceBand;
            Role = role;
            BaseValueCredits = baseValueCredits;
            ScrapValueCredits = scrapValueCredits;
            BaseRepairCostCredits = baseRepairCostCredits;
            PriceBandRecoveryScale = priceBandRecoveryScale;
            GadgetPayloadKg = gadgetPayloadKg;
            _specFactory = specFactory ?? throw new ArgumentNullException(nameof(specFactory));
        }

        public VehicleSpec CreateSpec() => _specFactory();

        /// <summary>
        /// Creates a new owned (non-relief) vehicle record for a purchase. Stock parts are tagged with this model's spec id.
        /// </summary>
        public OwnedVehicleRecord CreateOwnedRecord(string vehicleInstanceId) =>
            new OwnedVehicleRecord(
                vehicleId: vehicleInstanceId,
                vehicleSpecId: SpecId,
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: false,
                resaleValueCredits: BaseValueCredits / 2,
                scrapValueCredits: ScrapValueCredits,
                repairCostCredits: BaseRepairCostCredits,
                installedParts: new[]
                {
                    new InstalledPartRecord(SpecId + "_stock_engine", DisplayName + " Stock Engine", PartOwnershipOrigin.Stock, ScrapValueCredits / 4),
                    new InstalledPartRecord(SpecId + "_stock_tires", DisplayName + " Stock Tires", PartOwnershipOrigin.Stock, ScrapValueCredits / 10),
                    new InstalledPartRecord(SpecId + "_stock_brakes", DisplayName + " Stock Brakes", PartOwnershipOrigin.Stock, ScrapValueCredits / 10)
                });
    }

    /// <summary>
    /// Phase 3 four-vehicle roster (T3-3): FWD entry, RWD RS-30T, AWD heist heavy, RWD track GT.
    /// Price-band recovery scales narrowed 2026-12-16 (decision 10): 1.6/1.0/0.75/0.5 -> 1.3/1.0/0.85/0.7.
    /// [Prototype / Non-Final — WORLD-CONTENT / INS-FORMULA / PHYS-MODEL DEFERRED]
    /// </summary>
    public static class VehicleRosterCatalog
    {
        private static readonly VehicleRosterEntry[] Entries =
        {
            new VehicleRosterEntry(
                "proto_compact_fwd_16", "Blacktop C-16 Compact FWD Coupe",
                DrivetrainLayout.FrontWheelDrive, VehiclePriceBand.Budget, VehicleRoleTag.EntryRelief,
                baseValueCredits: 6000, scrapValueCredits: 900, baseRepairCostCredits: 250,
                priceBandRecoveryScale: 1.3, gadgetPayloadKg: 60.0,
                specFactory: PrototypeVehicleCatalog.CreateCompactFwdEntryCoupeSpec),
            new VehicleRosterEntry(
                "proto_coupe_rwd_30t", "Blacktop RS-30T Prototype Coupe",
                DrivetrainLayout.RearWheelDrive, VehiclePriceBand.Mid, VehicleRoleTag.BalancedDriftRace,
                baseValueCredits: 18000, scrapValueCredits: 2400, baseRepairCostCredits: 600,
                priceBandRecoveryScale: 1.0, gadgetPayloadKg: 90.0,
                specFactory: PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec),
            new VehicleRosterEntry(
                "proto_heavy_awd_45", "Blacktop H-45 Heist AWD",
                DrivetrainLayout.AllWheelDrive, VehiclePriceBand.Premium, VehicleRoleTag.HeistHeavy,
                baseValueCredits: 32000, scrapValueCredits: 4200, baseRepairCostCredits: 1100,
                priceBandRecoveryScale: 0.85, gadgetPayloadKg: 220.0,
                specFactory: PrototypeVehicleCatalog.CreateHeavyAwdHeistSuvSpec),
            new VehicleRosterEntry(
                "proto_track_gt_rwd_50", "Blacktop GT-50 Track RWD",
                DrivetrainLayout.RearWheelDrive, VehiclePriceBand.Exotic, VehicleRoleTag.TrackCompetitive,
                baseValueCredits: 55000, scrapValueCredits: 7000, baseRepairCostCredits: 2000,
                priceBandRecoveryScale: 0.7, gadgetPayloadKg: 40.0,
                specFactory: PrototypeVehicleCatalog.CreateTrackGtRwdSpec)
        };

        public static IReadOnlyList<VehicleRosterEntry> All => Entries;

        public static VehicleRosterEntry? Find(string specId)
        {
            for (int i = 0; i < Entries.Length; i++)
            {
                if (string.Equals(Entries[i].SpecId, specId, StringComparison.Ordinal))
                    return Entries[i];
            }
            return null;
        }

        /// <summary>
        /// Recovery scale for an owned vehicle. ReliefGrant vehicles use the Budget band scale (VEHICLE-01 low-cost recovery path).
        /// Unknown specs fall back to 1.0.
        /// </summary>
        public static double ResolveRecoveryScale(OwnedVehicleRecord vehicle)
        {
            if (vehicle == null)
                throw new ArgumentNullException(nameof(vehicle));

            VehicleRosterEntry? entry = Find(vehicle.VehicleSpecId);
            if (entry != null)
                return entry.PriceBandRecoveryScale;
            if (vehicle.IsReliefGrant)
                return Entries[0].PriceBandRecoveryScale;
            return 1.0;
        }
    }
    public enum VehiclePurchaseResult
    {
        Ok,
        UnknownModel,
        InsufficientCredits,
        DuplicateVehicleId
    }

    /// <summary>Buys a roster vehicle at its base value into the player's garage (T3-3/T3-4 economy loop).</summary>
    public sealed class VehicleDealerService
    {
        public VehiclePurchaseResult TryPurchase(PlayerGarageState garage, string specId, string newVehicleId)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            VehicleRosterEntry? entry = VehicleRosterCatalog.Find(specId);
            if (entry == null)
                return VehiclePurchaseResult.UnknownModel;
            if (string.IsNullOrWhiteSpace(newVehicleId) || garage.FindVehicle(newVehicleId) != null)
                return VehiclePurchaseResult.DuplicateVehicleId;
            if (garage.Credits < entry.BaseValueCredits)
                return VehiclePurchaseResult.InsufficientCredits;

            garage.Credits -= entry.BaseValueCredits;
            garage.Vehicles.Add(entry.CreateOwnedRecord(newVehicleId));
            return VehiclePurchaseResult.Ok;
        }
    }
}
