using System;
using System.Collections.Generic;
using Blacktop.Core.Events;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Garage
{
    public enum PartSlot
    {
        Turbo,
        Brakes,
        Tires,
        Flywheel,
        GadgetMount
    }

    /// <summary>
    /// Purchasable aftermarket part and its causal effect on <see cref="VehicleSpec"/>/<see cref="VehicleSetup"/> (T3-4).
    /// All prices and effect sizes are [Prototype / Non-Final — WORLD-CONTENT / PHYS-MODEL DEFERRED].
    /// </summary>
    public sealed class AftermarketPartDefinition
    {
        public string PartId { get; }
        public string DisplayName { get; }
        public PartSlot Slot { get; }
        public int PriceCredits { get; }

        /// <summary>Scrutineering part tier (stock = 1). Compared with <c>OfficialRaceClassRules.MaxPartTier</c>.</summary>
        public int Tier { get; }

        public double TorqueScale { get; }
        public double BrakeTorqueScale { get; }
        public double TireFrictionMuDelta { get; }
        public double EngineInertiaScale { get; }
        public double AddedMassKg { get; }

        /// <summary>True for tactical gadget hardware that official scrutineering bans (RACE-01).</summary>
        public bool IsTacticalGadgetHardware { get; }

        public AftermarketPartDefinition(
            string partId,
            string displayName,
            PartSlot slot,
            int priceCredits,
            int tier,
            double torqueScale = 1.0,
            double brakeTorqueScale = 1.0,
            double tireFrictionMuDelta = 0.0,
            double engineInertiaScale = 1.0,
            double addedMassKg = 0.0,
            bool isTacticalGadgetHardware = false)
        {
            if (string.IsNullOrWhiteSpace(partId))
                throw new ArgumentException("PartId must be non-empty.", nameof(partId));
            if (priceCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(priceCredits));
            if (tier < 1)
                throw new ArgumentOutOfRangeException(nameof(tier));
            if (torqueScale <= 0.0 || brakeTorqueScale <= 0.0 || engineInertiaScale <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(torqueScale), "Scales must be positive.");

            PartId = partId;
            DisplayName = displayName ?? string.Empty;
            Slot = slot;
            PriceCredits = priceCredits;
            Tier = tier;
            TorqueScale = torqueScale;
            BrakeTorqueScale = brakeTorqueScale;
            TireFrictionMuDelta = tireFrictionMuDelta;
            EngineInertiaScale = engineInertiaScale;
            AddedMassKg = addedMassKg;
            IsTacticalGadgetHardware = isTacticalGadgetHardware;
        }

        /// <summary>Salvage value carried on the owned part record (aftermarket parts are recovered, not paid out).</summary>
        public int SalvageValueCredits => PriceCredits * 2 / 5;

        public InstalledPartRecord CreateOwnedRecord() =>
            new InstalledPartRecord(PartId, DisplayName, PartOwnershipOrigin.PlayerAftermarket, SalvageValueCredits);
    }

    /// <summary>Prototype aftermarket catalog (T3-4). [Prototype / Non-Final — WORLD-CONTENT DEFERRED]</summary>
    public static class AftermarketPartCatalog
    {
        private static readonly AftermarketPartDefinition[] Parts =
        {
            new AftermarketPartDefinition("am_turbo_stage1", "Stage 1 Turbo Kit", PartSlot.Turbo, 4500, tier: 2, torqueScale: 1.12, addedMassKg: 8.0),
            new AftermarketPartDefinition("am_turbo_stage2", "Stage 2 Turbo Kit", PartSlot.Turbo, 9500, tier: 3, torqueScale: 1.25, addedMassKg: 14.0),
            new AftermarketPartDefinition("am_brakes_bbk", "Big Brake Kit", PartSlot.Brakes, 3800, tier: 2, brakeTorqueScale: 1.18, addedMassKg: 6.0),
            new AftermarketPartDefinition("am_tires_semislick", "Semi-Slick Tires", PartSlot.Tires, 2600, tier: 2, tireFrictionMuDelta: 0.10),
            new AftermarketPartDefinition("am_flywheel_light", "Lightweight Flywheel", PartSlot.Flywheel, 1800, tier: 2, engineInertiaScale: 0.75, addedMassKg: -4.0),
            new AftermarketPartDefinition("am_gadget_rack", "Tactical Gadget Rack", PartSlot.GadgetMount, 3000, tier: 1, addedMassKg: 35.0, isTacticalGadgetHardware: true)
        };

        public static IReadOnlyList<AftermarketPartDefinition> All => Parts;

        public static AftermarketPartDefinition? Find(string partId)
        {
            for (int i = 0; i < Parts.Length; i++)
            {
                if (string.Equals(Parts[i].PartId, partId, StringComparison.Ordinal))
                    return Parts[i];
            }
            return null;
        }
    }

    /// <summary>Aggregate of a vehicle's installed aftermarket parts for scrutineering and UI.</summary>
    public readonly struct PartLoadoutSummary
    {
        public readonly int HighestPartTier;
        public readonly bool HasTacticalGadgetHardware;
        public readonly double TotalAddedMassKg;
        public readonly int AftermarketPartCount;

        public PartLoadoutSummary(int highestPartTier, bool hasTacticalGadgetHardware, double totalAddedMassKg, int aftermarketPartCount)
        {
            HighestPartTier = highestPartTier;
            HasTacticalGadgetHardware = hasTacticalGadgetHardware;
            TotalAddedMassKg = totalAddedMassKg;
            AftermarketPartCount = aftermarketPartCount;
        }
    }

    /// <summary>
    /// Derives the effective spec/setup from installed parts without mutating the base objects (T3-4).
    /// Unknown part ids (e.g. stock parts) have no effect and count as tier 1.
    /// </summary>
    public static class PartEffectComposer
    {
        public static PartLoadoutSummary Summarize(IReadOnlyList<InstalledPartRecord> installedParts)
        {
            if (installedParts == null)
                throw new ArgumentNullException(nameof(installedParts));

            int tier = 1;
            bool gadget = false;
            double mass = 0.0;
            int count = 0;
            for (int i = 0; i < installedParts.Count; i++)
            {
                AftermarketPartDefinition? def = installedParts[i].Origin == PartOwnershipOrigin.PlayerAftermarket
                    ? AftermarketPartCatalog.Find(installedParts[i].PartId)
                    : null;
                if (def == null)
                    continue;
                count++;
                tier = System.Math.Max(tier, def.Tier);
                gadget |= def.IsTacticalGadgetHardware;
                mass += def.AddedMassKg;
            }
            return new PartLoadoutSummary(tier, gadget, mass, count);
        }

        public static VehicleSetup ComposeSetup(VehicleSetup baseSetup, IReadOnlyList<InstalledPartRecord> installedParts)
        {
            if (baseSetup == null)
                throw new ArgumentNullException(nameof(baseSetup));

            VehicleSetup setup = baseSetup.Clone();
            PartLoadoutSummary summary = Summarize(installedParts);
            setup.AdditionalMountedMassKg = System.Math.Max(0.0, setup.AdditionalMountedMassKg + summary.TotalAddedMassKg);
            return setup;
        }

        /// <param name="includePartMassInBaseMass">
        /// When true, the aftermarket parts' added mass is folded into <see cref="VehicleSpec.BaseMassKg"/>
        /// (minimum 1 kg) instead of being left for <see cref="ComposeSetup"/>. Used by the Unity bridge (U-02)
        /// because the setup's mounted-mass slot is owned by the gadget loadout composer and is overwritten on
        /// every gadget refresh. Default false keeps the original R02 behaviour.
        /// </param>
        public static VehicleSpec ComposeSpec(
            VehicleSpec baseSpec,
            IReadOnlyList<InstalledPartRecord> installedParts,
            bool includePartMassInBaseMass = false)
        {
            if (baseSpec == null)
                throw new ArgumentNullException(nameof(baseSpec));
            if (installedParts == null)
                throw new ArgumentNullException(nameof(installedParts));

            double torqueScale = 1.0;
            double brakeScale = 1.0;
            double muDelta = 0.0;
            double inertiaScale = 1.0;

            for (int i = 0; i < installedParts.Count; i++)
            {
                if (installedParts[i].Origin != PartOwnershipOrigin.PlayerAftermarket)
                    continue;
                AftermarketPartDefinition? def = AftermarketPartCatalog.Find(installedParts[i].PartId);
                if (def == null)
                    continue;
                torqueScale *= def.TorqueScale;
                brakeScale *= def.BrakeTorqueScale;
                muDelta += def.TireFrictionMuDelta;
                inertiaScale *= def.EngineInertiaScale;
            }

            double[] torque = (double[])baseSpec.TorqueCurveNmValues.Clone();
            for (int i = 0; i < torque.Length; i++)
                torque[i] *= torqueScale;

            return new VehicleSpec(
                vehicleId: baseSpec.VehicleId,
                displayName: baseSpec.DisplayName,
                baseMassKg: includePartMassInBaseMass
                    ? System.Math.Max(1.0, baseSpec.BaseMassKg + Summarize(installedParts).TotalAddedMassKg)
                    : baseSpec.BaseMassKg,
                chassisHalfExtents: baseSpec.ChassisHalfExtents,
                localCenterOfMassOffset: baseSpec.LocalCenterOfMassOffset,
                principalInertiaKgM2: baseSpec.PrincipalInertiaKgM2,
                wheelbaseMeters: baseSpec.WheelbaseMeters,
                frontTrackWidthMeters: baseSpec.FrontTrackWidthMeters,
                rearTrackWidthMeters: baseSpec.RearTrackWidthMeters,
                wheelMountHeightLocalY: baseSpec.WheelMountHeightLocalY,
                wheelRadiusMeters: baseSpec.WheelRadiusMeters,
                wheelRotationalInertiaKgM2: baseSpec.WheelRotationalInertiaKgM2,
                maxSteerAngleDegrees: baseSpec.MaxSteerAngleDegrees,
                frontalAreaTimesCd: baseSpec.FrontalAreaTimesCd,
                frontDownforceAreaTimesCl: baseSpec.FrontDownforceAreaTimesCl,
                rearDownforceAreaTimesCl: baseSpec.RearDownforceAreaTimesCl,
                idleRpm: baseSpec.IdleRpm,
                redlineRpm: baseSpec.RedlineRpm,
                engineInertiaKgM2: baseSpec.EngineInertiaKgM2 * inertiaScale,
                engineFrictionTorqueNmPerKRpm: baseSpec.EngineFrictionTorqueNmPerKRpm,
                torqueCurveRpmPoints: baseSpec.TorqueCurveRpmPoints,
                torqueCurveNmValues: torque,
                nitrousBonusTorqueNm: baseSpec.NitrousBonusTorqueNm,
                nitrousCapacitySeconds: baseSpec.NitrousCapacitySeconds,
                nitrousThermalPowerScale: baseSpec.NitrousThermalPowerScale,
                maxTotalBrakeTorqueNm: baseSpec.MaxTotalBrakeTorqueNm * brakeScale,
                handbrakeRearTorqueNm: baseSpec.HandbrakeRearTorqueNm,
                baseTireFrictionMu: baseSpec.BaseTireFrictionMu + muDelta,
                tireLoadSensitivity: baseSpec.TireLoadSensitivity,
                nominalCornerLoadNewton: baseSpec.NominalCornerLoadNewton,
                drivetrain: baseSpec.Drivetrain,
                awdFrontTorqueShare: baseSpec.Drivetrain == DrivetrainLayout.AllWheelDrive ? baseSpec.FrontTorqueShare : 0.40);
        }
    }

    public enum PartsShopResult
    {
        Ok,
        UnknownPart,
        InsufficientCredits,
        VehicleNotFound,
        VehicleImpounded,
        PartNotInInventory,
        PartNotInstalled
    }

    /// <summary>
    /// Buy / install / uninstall aftermarket parts against <see cref="PlayerGarageState"/> (T3-4, VEHICLE-01).
    /// Installing into an occupied slot swaps the previous aftermarket part back to inventory.
    /// Stock parts are never touched here; stock transfer rules stay in <see cref="GarageRecoveryAndReliefService"/>.
    /// </summary>
    public sealed class PartsShopService
    {
        public PartsShopResult TryPurchase(PlayerGarageState garage, string partId)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            AftermarketPartDefinition? def = AftermarketPartCatalog.Find(partId);
            if (def == null)
                return PartsShopResult.UnknownPart;
            if (garage.Credits < def.PriceCredits)
                return PartsShopResult.InsufficientCredits;

            garage.Credits -= def.PriceCredits;
            garage.PartInventory.Add(def.CreateOwnedRecord());
            return PartsShopResult.Ok;
        }

        public PartsShopResult TryInstall(PlayerGarageState garage, string vehicleId, string partId)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            OwnedVehicleRecord? vehicle = garage.FindVehicle(vehicleId);
            if (vehicle == null)
                return PartsShopResult.VehicleNotFound;
            if (vehicle.Status == VehicleOperabilityStatus.Impounded)
                return PartsShopResult.VehicleImpounded;

            AftermarketPartDefinition? def = AftermarketPartCatalog.Find(partId);
            if (def == null)
                return PartsShopResult.UnknownPart;

            int invIndex = IndexOfPart(garage.PartInventory, partId);
            if (invIndex < 0)
                return PartsShopResult.PartNotInInventory;

            InstalledPartRecord record = garage.PartInventory[invIndex];
            garage.PartInventory.RemoveAt(invIndex);

            // One aftermarket part per slot: swap the occupant back to inventory.
            for (int i = vehicle.InstalledParts.Count - 1; i >= 0; i--)
            {
                InstalledPartRecord existing = vehicle.InstalledParts[i];
                if (existing.Origin != PartOwnershipOrigin.PlayerAftermarket)
                    continue;
                AftermarketPartDefinition? existingDef = AftermarketPartCatalog.Find(existing.PartId);
                if (existingDef != null && existingDef.Slot == def.Slot)
                {
                    vehicle.InstalledParts.RemoveAt(i);
                    garage.PartInventory.Add(existing);
                }
            }

            vehicle.InstalledParts.Add(record);
            return PartsShopResult.Ok;
        }

        public PartsShopResult TryUninstall(PlayerGarageState garage, string vehicleId, string partId)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            OwnedVehicleRecord? vehicle = garage.FindVehicle(vehicleId);
            if (vehicle == null)
                return PartsShopResult.VehicleNotFound;
            if (vehicle.Status == VehicleOperabilityStatus.Impounded)
                return PartsShopResult.VehicleImpounded;

            for (int i = 0; i < vehicle.InstalledParts.Count; i++)
            {
                InstalledPartRecord part = vehicle.InstalledParts[i];
                if (part.Origin == PartOwnershipOrigin.PlayerAftermarket &&
                    string.Equals(part.PartId, partId, StringComparison.Ordinal))
                {
                    vehicle.InstalledParts.RemoveAt(i);
                    garage.PartInventory.Add(part);
                    return PartsShopResult.Ok;
                }
            }
            return PartsShopResult.PartNotInstalled;
        }

        /// <summary>
        /// Scraps a vehicle through <see cref="GarageRecoveryAndReliefService"/> and returns its aftermarket parts to inventory.
        /// Stock parts are never recovered (VEHICLE-01).
        /// </summary>
        public (bool Allowed, int PayoutCredits, string Reason) ScrapVehicleRecoveringAftermarket(
            GarageRecoveryAndReliefService garageService,
            PlayerGarageState garage,
            string vehicleId,
            IFactEventBus bus,
            long tick,
            double elapsedSeconds)
        {
            if (garageService == null)
                throw new ArgumentNullException(nameof(garageService));
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            var result = garageService.SalvageAndScrapVehicle(garage, vehicleId, bus, tick, elapsedSeconds);
            if (result.Allowed)
            {
                for (int i = 0; i < result.RecoveredAftermarketParts.Count; i++)
                    garage.PartInventory.Add(result.RecoveredAftermarketParts[i]);
            }
            return (result.Allowed, result.PayoutCredits, result.Reason);
        }

        private static int IndexOfPart(List<InstalledPartRecord> parts, string partId)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                if (string.Equals(parts[i].PartId, partId, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }
    }
}
