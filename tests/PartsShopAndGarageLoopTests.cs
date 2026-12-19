using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Persistence;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R02 / T3-4: purchase -> install -> causal spec effect -> scrutineering -> scrap recovery -> persistence.</summary>
    public sealed class PartsShopAndGarageLoopTests
    {
        private static (PlayerGarageState Garage, OwnedVehicleRecord Car) NewGarage(int credits)
        {
            OwnedVehicleRecord car = VehicleRosterCatalog.Find("proto_coupe_rwd_30t")!.CreateOwnedRecord("car_1");
            PlayerGarageState garage = new PlayerGarageState("drv", credits, new[] { car });
            return (garage, car);
        }

        [Fact]
        public void Purchase_DebitsCreditsAndAddsToInventory()
        {
            (PlayerGarageState garage, _) = NewGarage(5000);
            PartsShopService shop = new PartsShopService();

            Assert.Equal(PartsShopResult.Ok, shop.TryPurchase(garage, "am_turbo_stage1"));
            Assert.Equal(500, garage.Credits);
            Assert.Single(garage.PartInventory);
            Assert.Equal(PartOwnershipOrigin.PlayerAftermarket, garage.PartInventory[0].Origin);

            Assert.Equal(PartsShopResult.InsufficientCredits, shop.TryPurchase(garage, "am_brakes_bbk"));
            Assert.Equal(500, garage.Credits);
            Assert.Equal(PartsShopResult.UnknownPart, shop.TryPurchase(garage, "nope"));
        }

        [Fact]
        public void InstallSwapUninstall_KeepsOnePartPerSlot()
        {
            (PlayerGarageState garage, OwnedVehicleRecord car) = NewGarage(50000);
            PartsShopService shop = new PartsShopService();
            shop.TryPurchase(garage, "am_turbo_stage1");
            shop.TryPurchase(garage, "am_turbo_stage2");

            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, "car_1", "am_turbo_stage1"));
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, "car_1", "am_turbo_stage2"));

            Assert.Contains(car.InstalledParts, p => p.PartId == "am_turbo_stage2");
            Assert.DoesNotContain(car.InstalledParts, p => p.PartId == "am_turbo_stage1");
            Assert.Single(garage.PartInventory);
            Assert.Equal("am_turbo_stage1", garage.PartInventory[0].PartId);

            Assert.Equal(PartsShopResult.Ok, shop.TryUninstall(garage, "car_1", "am_turbo_stage2"));
            Assert.Equal(2, garage.PartInventory.Count);
            Assert.Equal(PartsShopResult.PartNotInstalled, shop.TryUninstall(garage, "car_1", "am_turbo_stage2"));
            Assert.Equal(PartsShopResult.PartNotInInventory, shop.TryInstall(garage, "car_1", "am_brakes_bbk"));
        }

        [Fact]
        public void ImpoundedVehicle_RejectsInstallAndUninstall()
        {
            (PlayerGarageState garage, OwnedVehicleRecord car) = NewGarage(10000);
            PartsShopService shop = new PartsShopService();
            shop.TryPurchase(garage, "am_tires_semislick");
            car.Status = VehicleOperabilityStatus.Impounded;
            Assert.Equal(PartsShopResult.VehicleImpounded, shop.TryInstall(garage, "car_1", "am_tires_semislick"));
            Assert.Single(garage.PartInventory);
        }

        [Fact]
        public void InstalledParts_CausallyChangeEffectiveSpecWithoutMutatingBase()
        {
            VehicleSpec baseSpec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            List<InstalledPartRecord> parts = new List<InstalledPartRecord>
            {
                AftermarketPartCatalog.Find("am_turbo_stage1")!.CreateOwnedRecord(),
                AftermarketPartCatalog.Find("am_brakes_bbk")!.CreateOwnedRecord(),
                AftermarketPartCatalog.Find("am_tires_semislick")!.CreateOwnedRecord(),
                AftermarketPartCatalog.Find("am_flywheel_light")!.CreateOwnedRecord(),
                new InstalledPartRecord("x_stock_engine", "stock", PartOwnershipOrigin.Stock, 10)
            };

            VehicleSpec eff = PartEffectComposer.ComposeSpec(baseSpec, parts);

            Assert.Equal(baseSpec.TorqueCurveNmValues[3] * 1.12, eff.TorqueCurveNmValues[3], 9);
            Assert.Equal(baseSpec.MaxTotalBrakeTorqueNm * 1.18, eff.MaxTotalBrakeTorqueNm, 9);
            Assert.Equal(baseSpec.BaseTireFrictionMu + 0.10, eff.BaseTireFrictionMu, 9);
            Assert.Equal(baseSpec.EngineInertiaKgM2 * 0.75, eff.EngineInertiaKgM2, 9);
            Assert.Equal(510.0, baseSpec.TorqueCurveNmValues[3]);
            Assert.Equal(baseSpec.Drivetrain, eff.Drivetrain);

            VehicleSetup setup = PartEffectComposer.ComposeSetup(PrototypeVehicleCatalog.CreateBaselineSetup(), parts);
            Assert.Equal(8.0 + 6.0 - 4.0, setup.AdditionalMountedMassKg, 9);
        }

        [Fact]
        public void TurboKit_ProducesHigherSpeedAfterTenSecondsInSimulation()
        {
            VehicleSpec baseSpec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            VehicleSpec tuned = PartEffectComposer.ComposeSpec(baseSpec, new[] { AftermarketPartCatalog.Find("am_turbo_stage2")!.CreateOwnedRecord() });

            double Run(VehicleSpec spec)
            {
                VehicleSimulation sim = new VehicleSimulation(spec, PrototypeVehicleCatalog.CreateBaselineSetup(),
                    PhysicsProfilePresets.CreatePrototypeCompetitive(), SessionCapabilityFlags.OfficialRaceDirection,
                    new AnalyticWorldCollisionQuery(0.0, 1.0), new Vec3(0.0, 0.58, 0.0), Quat.Identity);
                for (int i = 0; i < 120; i++) sim.Step(new VehicleInputFrame(brake: 1.0));
                for (int i = 0; i < 1200; i++) sim.Step(new VehicleInputFrame(throttle: 1.0)); // 10 s: launch is traction-limited, top end is power-limited
                return sim.CurrentState.ForwardSpeedMps;
            }

            Assert.True(Run(tuned) > Run(baseSpec));
        }

        [Fact]
        public void PartTierAndGadgetHardware_FeedOfficialScrutineering()
        {
            PartLoadoutSummary summary = PartEffectComposer.Summarize(new[]
            {
                AftermarketPartCatalog.Find("am_turbo_stage2")!.CreateOwnedRecord(),
                AftermarketPartCatalog.Find("am_gadget_rack")!.CreateOwnedRecord()
            });
            Assert.Equal(3, summary.HighestPartTier);
            Assert.True(summary.HasTacticalGadgetHardware);
            Assert.Equal(2, summary.AftermarketPartCount);

            OfficialRaceClassRules tier2Class = new OfficialRaceClassRules("t2", 500.0, 900.0, 2, 0.9, 0.9);
            VehicleConditionSnapshot cond = new VehicleConditionSnapshot("car_1", 300.0, 1450.0, summary.HighestPartTier, 0.1, 0.0, 90.0);
            ScrutineeringResult r = new RaceScrutineeringAndResultService().EvaluateOfficialScrutineering(cond, null, tier2Class);
            Assert.False(r.Passed);
            Assert.Contains(r.FailureReasons, f => f.Contains("tier"));

            Assert.Equal(1, PartEffectComposer.Summarize(new List<InstalledPartRecord>()).HighestPartTier);
        }

        [Fact]
        public void Scrap_RecoversOnlyAftermarketPartsIntoInventory()
        {
            (PlayerGarageState garage, OwnedVehicleRecord car) = NewGarage(20000);
            PartsShopService shop = new PartsShopService();
            shop.TryPurchase(garage, "am_brakes_bbk");
            shop.TryInstall(garage, "car_1", "am_brakes_bbk");
            int stockCount = car.InstalledParts.Count - 1;
            Assert.True(stockCount > 0);

            var result = shop.ScrapVehicleRecoveringAftermarket(new GarageRecoveryAndReliefService(), garage, "car_1", new FactEventBus(), 1, 1.0);

            Assert.True(result.Allowed);
            Assert.Empty(garage.Vehicles);
            Assert.Single(garage.PartInventory);
            Assert.Equal("am_brakes_bbk", garage.PartInventory[0].PartId);
        }

        [Fact]
        public void ReliefGrant_AcceptsAftermarketButStockStillNotTransferable()
        {
            GarageRecoveryAndReliefService garageService = new GarageRecoveryAndReliefService();
            PlayerGarageState garage = new PlayerGarageState("drv", 10000);
            OwnedVehicleRecord relief = garageService.RecordLowestTierPveClear(garage, "relief_1")!;
            OwnedVehicleRecord other = VehicleRosterCatalog.Find("proto_coupe_rwd_30t")!.CreateOwnedRecord("car_2");
            garage.Vehicles.Add(other);
            PartsShopService shop = new PartsShopService();

            shop.TryPurchase(garage, "am_tires_semislick");
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, "relief_1", "am_tires_semislick"));
            Assert.False(garageService.TryTransferStockPart(relief, other, "relief_stock_engine"));
            Assert.True(garageService.TryTransferAftermarketPart(relief, other, "am_tires_semislick"));

            var scrap = shop.ScrapVehicleRecoveringAftermarket(garageService, garage, "relief_1", new FactEventBus(), 2, 2.0);
            Assert.True(scrap.Allowed);
            Assert.Equal(0, scrap.PayoutCredits);
        }

        [Fact]
        public void PartInventory_RoundTripsAndOldSavesLoadEmpty()
        {
            (PlayerGarageState garage, _) = NewGarage(20000);
            PartsShopService shop = new PartsShopService();
            shop.TryPurchase(garage, "am_flywheel_light");
            shop.TryPurchase(garage, "am_turbo_stage1");
            shop.TryInstall(garage, "car_1", "am_turbo_stage1");

            GaragePersistenceSnapshot snap = new GaragePersistenceSnapshot(
                garage, new StreetNotorietyState("drv"), new InsuranceRiskState("drv"), new RaceCompetitionState("drv"));
            string json = GaragePersistenceSerializer.Serialize(snap);
            GaragePersistenceSnapshot back = GaragePersistenceSerializer.Deserialize(json);

            Assert.Single(back.Garage.PartInventory);
            Assert.Equal("am_flywheel_light", back.Garage.PartInventory[0].PartId);
            Assert.Equal(PartOwnershipOrigin.PlayerAftermarket, back.Garage.PartInventory[0].Origin);
            Assert.Contains(back.Garage.FindVehicle("car_1")!.InstalledParts, p => p.PartId == "am_turbo_stage1");
            Assert.Equal(garage.Credits, back.Garage.Credits);

            // A pre-Phase-3 save has no partInventory key.
            string legacy = json.Replace("\"partInventory\"", "\"legacyIgnored\"");
            GaragePersistenceSnapshot legacyBack = GaragePersistenceSerializer.Deserialize(legacy);
            Assert.Empty(legacyBack.Garage.PartInventory);
        }

        [Fact]
        public void ComposeSpec_CanFoldPartMassIntoBaseMass_ForUnityBridge()
        {
            (PlayerGarageState garage, OwnedVehicleRecord car) = NewGarage(20000);
            PartsShopService shop = new PartsShopService();
            Assert.Equal(PartsShopResult.Ok, shop.TryPurchase(garage, "am_turbo_stage2"));
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, car.VehicleId, "am_turbo_stage2"));
            Assert.Equal(PartsShopResult.Ok, shop.TryPurchase(garage, "am_flywheel_light"));
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, car.VehicleId, "am_flywheel_light"));

            VehicleSpec baseSpec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            VehicleSpec defaultComposed = PartEffectComposer.ComposeSpec(baseSpec, car.InstalledParts);
            VehicleSpec folded = PartEffectComposer.ComposeSpec(baseSpec, car.InstalledParts, includePartMassInBaseMass: true);

            Assert.Equal(baseSpec.BaseMassKg, defaultComposed.BaseMassKg, 9);
            Assert.Equal(baseSpec.BaseMassKg + 14.0 - 4.0, folded.BaseMassKg, 9);
            Assert.Equal(defaultComposed.TorqueCurveNmValues[3], folded.TorqueCurveNmValues[3], 9);
            Assert.Equal(defaultComposed.EngineInertiaKgM2, folded.EngineInertiaKgM2, 9);
        }
    }
}
