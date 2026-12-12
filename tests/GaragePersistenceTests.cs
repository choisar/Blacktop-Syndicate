#nullable enable
using System;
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
    public sealed class GaragePersistenceTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        [Fact]
        public void GaragePersistenceSerializer_JsonRoundTrip_PreservesAllStateAndReliefGrantInvariants()
        {
            OwnedVehicleRecord mainCoupe = new OwnedVehicleRecord(
                vehicleId: "veh_main_coupe",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: false,
                resaleValueCredits: 22000,
                scrapValueCredits: 5500,
                repairCostCredits: 1200,
                installedParts: new[]
                {
                    new InstalledPartRecord("oem_turbo", "OEM Twin-Scroll Turbo", PartOwnershipOrigin.Stock, 600),
                    new InstalledPartRecord("coilovers_pro", "Track Coilovers \"Pro\" \\ Stage 2", PartOwnershipOrigin.PlayerAftermarket, 2400)
                });

            OwnedVehicleRecord impoundedCar = new OwnedVehicleRecord(
                vehicleId: "veh_impounded",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.Impounded,
                isReliefGrant: false,
                resaleValueCredits: 14000,
                scrapValueCredits: 3200,
                repairCostCredits: 2400);

            OwnedVehicleRecord reliefGrantCar = new OwnedVehicleRecord(
                vehicleId: "veh_relief_01",
                vehicleSpecId: GarageRecoveryAndReliefService.PrototypeReliefGrantSpecId,
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: true,
                resaleValueCredits: 9999,
                scrapValueCredits: 4444,
                repairCostCredits: GarageRecoveryAndReliefService.PrototypeReliefGrantRepairCostCredits,
                installedParts: new[]
                {
                    new InstalledPartRecord("relief_stock_engine", "Relief Stock 1.6L I4", PartOwnershipOrigin.Stock, 0),
                    new InstalledPartRecord("aftermarket_intake", "Carbon Cold-Air Intake", PartOwnershipOrigin.PlayerAftermarket, 450)
                });

            PlayerGarageState garage = new PlayerGarageState(
                driverId: "driver_persist_01",
                initialCredits: 18450,
                initialVehicles: new[] { mainCoupe, impoundedCar, reliefGrantCar });
            garage.HospitalRespawnCount = 2;
            garage.ImpoundCount = 1;
            garage.LowestTierPveClearCount = 3;

            StreetNotorietyState notoriety = new StreetNotorietyState(
                driverId: "driver_persist_01",
                initialStreetNotoriety: 67.25,
                totalEscapes: 4,
                totalArrests: 2,
                totalLegalFinesCredits: 1800,
                totalImpoundFeesCredits: 900);

            InsuranceRiskState risk = new InsuranceRiskState(
                accountId: "acc_persist_01",
                initialRiskScore: 37.5,
                cleanDrivingDistanceMeters: 2450.75,
                riskCycleCount: 2);

            RaceCompetitionState raceState = new RaceCompetitionState(
                driverId: "driver_persist_01",
                officialRacesCompleted: 6,
                officialPodiums: 4,
                illegalRacesCompleted: 5,
                illegalWins: 2,
                prototypeSafetyRating: 2.35);

            MechanicalWarningRecord[] warnings = new[]
            {
                new MechanicalWarningRecord(
                    warningId: "warn_cool_01",
                    vehicleId: "veh_main_coupe",
                    subsystem: MechanicalSubsystem.Cooling,
                    failureMode: "CoolantOverheat",
                    issuedInGarageBeforeDeparture: true,
                    elapsedSeconds: 0.0),
                new MechanicalWarningRecord(
                    warningId: "warn_brakes_02",
                    vehicleId: "veh_impounded",
                    subsystem: MechanicalSubsystem.Brakes,
                    failureMode: "PadFade",
                    issuedInGarageBeforeDeparture: false,
                    elapsedSeconds: 42.5)
            };

            PersistedVehicleCondition[] conditions = new[]
            {
                new PersistedVehicleCondition(
                    vehicleId: "veh_main_coupe",
                    cumulativeStructuralDamageNormalized: 0.42,
                    flWear: 0.15,
                    frWear: 0.28,
                    rlWear: 0.61,
                    rrWear: 0.73),
                new PersistedVehicleCondition(
                    vehicleId: "veh_relief_01",
                    cumulativeStructuralDamageNormalized: 0.11,
                    flWear: 0.05,
                    frWear: 0.06,
                    rlWear: 0.09,
                    rrWear: 0.10)
            };

            GaragePersistenceSnapshot original = new GaragePersistenceSnapshot(
                garage: garage,
                notoriety: notoriety,
                accountRisk: risk,
                raceState: raceState,
                activeWarnings: warnings,
                vehicleConditions: conditions);

            string json = GaragePersistenceSerializer.Serialize(original);
            Assert.False(string.IsNullOrWhiteSpace(json));

            GaragePersistenceSnapshot restored = GaragePersistenceSerializer.Deserialize(json);

            // Garage state
            Assert.Equal("driver_persist_01", restored.Garage.DriverId);
            Assert.Equal(18450, restored.Garage.Credits);
            Assert.Equal(2, restored.Garage.HospitalRespawnCount);
            Assert.Equal(1, restored.Garage.ImpoundCount);
            Assert.Equal(3, restored.Garage.LowestTierPveClearCount);
            Assert.Equal(3, restored.Garage.Vehicles.Count);

            OwnedVehicleRecord rMain = restored.Garage.FindVehicle("veh_main_coupe")!;
            Assert.NotNull(rMain);
            Assert.Equal("proto_coupe_rwd_30t", rMain.VehicleSpecId);
            Assert.Equal(VehicleOperabilityStatus.Operable, rMain.Status);
            Assert.False(rMain.IsReliefGrant);
            Assert.Equal(22000, rMain.ResaleValueCredits);
            Assert.Equal(5500, rMain.ScrapValueCredits);
            Assert.Equal(1200, rMain.RepairCostCredits);
            Assert.Equal(2, rMain.InstalledParts.Count);
            Assert.Equal("oem_turbo", rMain.InstalledParts[0].PartId);
            Assert.Equal(PartOwnershipOrigin.Stock, rMain.InstalledParts[0].Origin);
            Assert.Equal(600, rMain.InstalledParts[0].SalvageValueCredits);
            Assert.Equal("coilovers_pro", rMain.InstalledParts[1].PartId);
            Assert.Equal("Track Coilovers \"Pro\" \\ Stage 2", rMain.InstalledParts[1].DisplayName);
            Assert.Equal(PartOwnershipOrigin.PlayerAftermarket, rMain.InstalledParts[1].Origin);
            Assert.Equal(2400, rMain.InstalledParts[1].SalvageValueCredits);

            OwnedVehicleRecord rImpounded = restored.Garage.FindVehicle("veh_impounded")!;
            Assert.NotNull(rImpounded);
            Assert.Equal(VehicleOperabilityStatus.Impounded, rImpounded.Status);

            OwnedVehicleRecord rRelief = restored.Garage.FindVehicle("veh_relief_01")!;
            Assert.NotNull(rRelief);
            Assert.True(rRelief.IsReliefGrant);
            Assert.Equal(0, rRelief.ResaleValueCredits);
            Assert.Equal(0, rRelief.ScrapValueCredits);
            Assert.Equal(100, rRelief.RepairCostCredits);
            Assert.Equal(2, rRelief.InstalledParts.Count);
            Assert.Equal("aftermarket_intake", rRelief.InstalledParts[1].PartId);
            Assert.Equal(PartOwnershipOrigin.PlayerAftermarket, rRelief.InstalledParts[1].Origin);

            // Notoriety state
            Assert.Equal("driver_persist_01", restored.Notoriety.DriverId);
            Assert.Equal(67.25, restored.Notoriety.StreetNotoriety, 8);
            Assert.Equal(4, restored.Notoriety.TotalEscapes);
            Assert.Equal(2, restored.Notoriety.TotalArrests);
            Assert.Equal(1800, restored.Notoriety.TotalLegalFinesCredits);
            Assert.Equal(900, restored.Notoriety.TotalImpoundFeesCredits);

            // Insurance risk state
            Assert.Equal("acc_persist_01", restored.AccountRisk.AccountId);
            Assert.Equal(37.5, restored.AccountRisk.InsuranceRiskScore, 8);
            Assert.Equal(InsuranceRiskTier.Elevated, restored.AccountRisk.RiskTier);
            Assert.Equal(2450.75, restored.AccountRisk.CleanDrivingDistanceMeters, 8);
            Assert.Equal(2, restored.AccountRisk.RiskCycleCount);

            // Race competition state
            Assert.Equal("driver_persist_01", restored.RaceState.DriverId);
            Assert.Equal(6, restored.RaceState.OfficialRacesCompleted);
            Assert.Equal(4, restored.RaceState.OfficialPodiums);
            Assert.Equal(5, restored.RaceState.IllegalRacesCompleted);
            Assert.Equal(2, restored.RaceState.IllegalWins);
            Assert.Equal(2.35, restored.RaceState.PrototypeSafetyRating, 8);

            // Mechanical warning records
            Assert.Equal(2, restored.ActiveWarnings.Count);
            Assert.Equal("warn_cool_01", restored.ActiveWarnings[0].WarningId);
            Assert.Equal("veh_main_coupe", restored.ActiveWarnings[0].VehicleId);
            Assert.Equal(MechanicalSubsystem.Cooling, restored.ActiveWarnings[0].Subsystem);
            Assert.Equal("CoolantOverheat", restored.ActiveWarnings[0].FailureMode);
            Assert.True(restored.ActiveWarnings[0].IssuedInGarageBeforeDeparture);
            Assert.Equal(0.0, restored.ActiveWarnings[0].ElapsedSeconds, 8);

            Assert.Equal("warn_brakes_02", restored.ActiveWarnings[1].WarningId);
            Assert.Equal(MechanicalSubsystem.Brakes, restored.ActiveWarnings[1].Subsystem);
            Assert.False(restored.ActiveWarnings[1].IssuedInGarageBeforeDeparture);
            Assert.Equal(42.5, restored.ActiveWarnings[1].ElapsedSeconds, 8);

            // Persisted vehicle conditions
            Assert.Equal(2, restored.VehicleConditions.Count);
            Assert.Equal("veh_main_coupe", restored.VehicleConditions[0].VehicleId);
            Assert.Equal(0.42, restored.VehicleConditions[0].CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.15, restored.VehicleConditions[0].FlWear, 8);
            Assert.Equal(0.28, restored.VehicleConditions[0].FrWear, 8);
            Assert.Equal(0.61, restored.VehicleConditions[0].RlWear, 8);
            Assert.Equal(0.73, restored.VehicleConditions[0].RrWear, 8);

            Assert.Equal("veh_relief_01", restored.VehicleConditions[1].VehicleId);
            Assert.Equal(0.11, restored.VehicleConditions[1].CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.05, restored.VehicleConditions[1].FlWear, 8);
            Assert.Equal(0.06, restored.VehicleConditions[1].FrWear, 8);
            Assert.Equal(0.09, restored.VehicleConditions[1].RlWear, 8);
            Assert.Equal(0.10, restored.VehicleConditions[1].RrWear, 8);
        }

        [Fact]
        public void RestorePersistedCondition_RestoresWearAndDamageOntoSimulation_WithoutAutoHealing()
        {
            PersistedVehicleCondition persisted = new PersistedVehicleCondition(
                vehicleId: "veh_main_coupe",
                cumulativeStructuralDamageNormalized: 0.44,
                flWear: 0.18,
                frWear: 0.31,
                rlWear: 0.66,
                rrWear: 0.79);

            GaragePersistenceSnapshot snapshot = new GaragePersistenceSnapshot(
                new PlayerGarageState("driver_restore", 1000),
                new StreetNotorietyState("driver_restore"),
                new InsuranceRiskState("acc_restore"),
                new RaceCompetitionState("driver_restore"),
                vehicleConditions: new[] { persisted });

            GaragePersistenceSnapshot reloaded = GaragePersistenceSerializer.Deserialize(
                GaragePersistenceSerializer.Serialize(snapshot));

            PersistedVehicleCondition c = Assert.Single(reloaded.VehicleConditions);

            VehicleSimulation sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

            Assert.Equal(0.0, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.0, sim.CurrentState.FrontLeft.WearNormalized, 8);

            sim.RestorePersistedCondition(
                c.CumulativeStructuralDamageNormalized,
                c.FlWear,
                c.FrWear,
                c.RlWear,
                c.RrWear);

            Assert.Equal(0.44, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.18, sim.CurrentState.FrontLeft.WearNormalized, 8);
            Assert.Equal(0.31, sim.CurrentState.FrontRight.WearNormalized, 8);
            Assert.Equal(0.66, sim.CurrentState.RearLeft.WearNormalized, 8);
            Assert.Equal(0.79, sim.CurrentState.RearRight.WearNormalized, 8);

            // Stepping physics (stationary / parked) under Competitive or StreetAction never auto-heals
            VehicleInputFrame parked = new VehicleInputFrame(throttle: 0.0, brake: 0.8, requestElectronicAssists: false);
            for (int i = 0; i < 120; i++)
                sim.Step(parked, Dt);

            Assert.Equal(0.44, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.True(sim.CurrentState.FrontLeft.WearNormalized >= 0.18);
            Assert.True(sim.CurrentState.FrontRight.WearNormalized >= 0.31);
            Assert.True(sim.CurrentState.RearLeft.WearNormalized >= 0.66);
            Assert.True(sim.CurrentState.RearRight.WearNormalized >= 0.79);

            sim.SwitchPhysicsProfile(PhysicsProfilePresets.CreatePrototypeStreetAction(), SessionCapabilityFlags.OpenWorldAndHeistDirection);
            for (int i = 0; i < 120; i++)
                sim.Step(parked, Dt);

            Assert.Equal(0.44, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.True(sim.CurrentState.RearRight.WearNormalized >= 0.79);

            // Official scrutineering reads persisted condition and rejects without auto-healing
            RaceScrutineeringAndResultService scrutineering = new RaceScrutineeringAndResultService();
            ScrutineeringResult result = scrutineering.EvaluateOfficialScrutineering(
                VehicleConditionSnapshot.FromSimulation(sim),
                Array.Empty<Gadgets.MountedGadgetSpec>(),
                OfficialRaceClassRules.CreatePrototypeStreetClassRules());

            Assert.False(result.Passed);
            Assert.Equal(0.44, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.True(sim.CurrentState.RearRight.WearNormalized >= 0.79);
        }

        [Fact]
        public void GaragePersistenceSerializer_ValidatesNullAndMalformedInputs_AndClampsConditions()
        {
            Assert.Throws<ArgumentNullException>(() => GaragePersistenceSerializer.Serialize(null!));
            Assert.Throws<ArgumentException>(() => GaragePersistenceSerializer.Deserialize(string.Empty));
            Assert.Throws<ArgumentException>(() => GaragePersistenceSerializer.Deserialize("   "));
            Assert.Throws<FormatException>(() => GaragePersistenceSerializer.Deserialize("{ invalid json"));
            Assert.Throws<InvalidCastException>(() => GaragePersistenceSerializer.Deserialize("[]"));

            PersistedVehicleCondition clamped = new PersistedVehicleCondition(
                vehicleId: "clamp_car",
                cumulativeStructuralDamageNormalized: 1.8,
                flWear: -0.25,
                frWear: 0.5,
                rlWear: 1.4,
                rrWear: -1.0);

            Assert.Equal(1.0, clamped.CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.0, clamped.FlWear, 8);
            Assert.Equal(0.5, clamped.FrWear, 8);
            Assert.Equal(1.0, clamped.RlWear, 8);
            Assert.Equal(0.0, clamped.RrWear, 8);
        }
    }
}
