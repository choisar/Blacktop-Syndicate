using System;
using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class FactEventsAndGarageDomainTests
    {
        private static VehiclePhysicalState CreateSyntheticState(
            long tick,
            double elapsedSeconds,
            in Vec3 position,
            in Vec3 velocity,
            in Quat orientation)
        {
            PowertrainState powertrain = default;
            WheelDynamicState wheel = WheelDynamicState.CreateInitial();
            return new VehiclePhysicalState(
                tick: tick,
                elapsedSeconds: elapsedSeconds,
                cumulativeDistanceMeters: 0.0,
                position: position,
                orientation: orientation,
                linearVelocity: velocity,
                angularVelocity: Vec3.Zero,
                speedMps: velocity.Length,
                forwardSpeedMps: Vec3.Dot(velocity, orientation.Forward),
                lateralSpeedMps: Vec3.Dot(velocity, orientation.Right),
                longitudinalG: 0.0,
                lateralG: 0.0,
                yawRateDegPerSec: 0.0,
                powertrain: powertrain,
                fl: wheel,
                fr: wheel,
                rl: wheel,
                rr: wheel,
                cumulativeStructuralDamageNormalized: 0.0,
                frontTireSlipIntensity: 0.0,
                rearTireSlipIntensity: 0.0);
        }

        [Fact]
        public void PreImpactKinematicsRecorder_ComputesAccurateWindowAveragesAndSteeredTowardTarget_WithoutMutatingDomainState()
        {
            // 1. Verify exact averages and ring-buffer window eviction using synthetic states
            PreImpactKinematicsRecorder recorder = new PreImpactKinematicsRecorder(windowSeconds: 1.5, capacity: 16);

            // Older samples at t = 0.0 and 0.2 (throttle 0.1, brake 0.9, steer -0.8) must be evicted by t = 2.0
            for (int i = 0; i < 4; i++)
            {
                double t = i * 0.15; // 0.0, 0.15, 0.30, 0.45
                recorder.Record(
                    CreateSyntheticState(i, t, new Vec3(0.0, 0.0, t * 20.0), new Vec3(0.0, 0.0, 20.0), Quat.Identity),
                    new VehicleInputFrame(throttle: 0.1, brake: 0.9, steer: -0.8));
            }

            // Recent samples inside [0.5 .. 2.0] (1.5s window): constant throttle 0.8, brake 0.2, steer +0.6
            for (int i = 0; i <= 15; i++)
            {
                double t = 0.5 + i * 0.1; // 0.5 .. 2.0
                recorder.Record(
                    CreateSyntheticState(10 + i, t, new Vec3(0.0, 0.0, t * 25.0), new Vec3(0.0, 0.0, 25.0), Quat.Identity),
                    new VehicleInputFrame(throttle: 0.8, brake: 0.2, steer: 0.6));
            }

            // Capacity 16 holds all 16 samples from t=0.5..2.0 after evicting t=0.0..0.45
            Assert.Equal(16, recorder.Count);

            PlayerGarageState untouchedGarage = new PlayerGarageState("driver_1", initialCredits: 5000);
            Vec3 targetRightAhead = new Vec3(6.0, 0.0, 60.0); // To the right (+X) when facing +Z
            Vec3 targetVelocity = new Vec3(0.0, 0.0, 5.0);

            PreImpactKinematicsSummary summary = recorder.BuildSummary(targetRightAhead, targetVelocity, relativeImpactSpeedMps: 20.0);

            Assert.Equal(1.5, summary.WindowSeconds, 6);
            Assert.Equal(0.8, summary.AverageThrottle, 6);
            Assert.Equal(0.2, summary.AverageBrake, 6);
            Assert.Equal(0.6, summary.AverageSteer, 6);
            Assert.InRange(summary.ApproachSpeedMps, 19.0, 20.5);
            Assert.Equal(20.0, summary.RelativeImpactSpeedMps, 6);
            Assert.True(summary.SteeredTowardTarget);
            Assert.Equal(5000, untouchedGarage.Credits);
            Assert.Empty(untouchedGarage.Vehicles);

            // 2. Verify steering AWAY from the same target yields SteeredTowardTarget == false
            PreImpactKinematicsRecorder evadingRecorder = new PreImpactKinematicsRecorder(windowSeconds: 1.5, capacity: 32);
            for (int i = 0; i <= 10; i++)
            {
                double t = i * 0.1;
                evadingRecorder.Record(
                    CreateSyntheticState(i, t, new Vec3(0.0, 0.0, t * 20.0), new Vec3(0.0, 0.0, 20.0), Quat.Identity),
                    new VehicleInputFrame(throttle: 0.0, brake: 0.9, steer: -0.7)); // Steering left while target is on the right
            }

            PreImpactKinematicsSummary evadeSummary = evadingRecorder.BuildSummary(targetRightAhead, Vec3.Zero, relativeImpactSpeedMps: 12.0);
            Assert.Equal(-0.7, evadeSummary.AverageSteer, 6);
            Assert.Equal(0.9, evadeSummary.AverageBrake, 6);
            Assert.False(evadeSummary.SteeredTowardTarget);

            // 3. Verify rotated vehicle orientation (facing -Z, target at +X is to the driver's LEFT, so negative steer is toward target)
            PreImpactKinematicsRecorder rotatedRecorder = new PreImpactKinematicsRecorder(windowSeconds: 1.5, capacity: 32);
            Quat facingMinusZ = Quat.FromYawRadians(System.Math.PI);
            for (int i = 0; i <= 10; i++)
            {
                double t = i * 0.1;
                rotatedRecorder.Record(
                    CreateSyntheticState(i, t, new Vec3(0.0, 0.0, -t * 20.0), new Vec3(0.0, 0.0, -20.0), facingMinusZ),
                    new VehicleInputFrame(throttle: 1.0, brake: 0.0, steer: -0.5));
            }

            PreImpactKinematicsSummary rotatedSummary = rotatedRecorder.BuildSummary(
                new Vec3(5.0, 0.0, -30.0),
                Vec3.Zero,
                relativeImpactSpeedMps: 20.0);
            Assert.True(rotatedSummary.SteeredTowardTarget);

            // 4. Verify live 6-DOF VehicleSimulation integration with ring-buffer wraparound
            VehicleSimulation sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

            PreImpactKinematicsRecorder simRecorder = new PreImpactKinematicsRecorder(windowSeconds: 1.5, capacity: 256);
            for (int tick = 0; tick < 300; tick++) // 2.5 seconds at 120Hz -> ring buffer keeps last ~1.5s (~181 samples)
            {
                VehicleInputFrame input = tick < 150
                    ? new VehicleInputFrame(throttle: 1.0, brake: 0.0, steer: 0.0)
                    : new VehicleInputFrame(throttle: 0.9, brake: 0.0, steer: 0.35);
                VehiclePhysicalState state = sim.Step(input);
                simRecorder.Record(state, input);
            }

            Vec3 impactTargetPos = sim.CurrentState.Position + sim.CurrentState.Orientation.Forward * 10.0 + sim.CurrentState.Orientation.Right * 3.0;
            PreImpactKinematicsSummary simSummary = simRecorder.BuildSummary(impactTargetPos, Vec3.Zero, sim.CurrentState.SpeedMetersPerSecond);

            Assert.InRange(simSummary.WindowSeconds, 1.45, 1.51);
            Assert.InRange(simSummary.AverageThrottle, 0.89, 1.0);
            Assert.True(simSummary.AverageSteer > 0.15);
            Assert.True(simSummary.ApproachSpeedMps > 5.0);
            Assert.True(simSummary.SteeredTowardTarget);

            // Emit collision fact onto bus without judging fault
            FactEventBus bus = new FactEventBus();
            VehicleCollisionFact? observed = null;
            bus.Subscribe<VehicleCollisionFact>(f => observed = f);
            bus.Publish(new VehicleCollisionFact(
                eventId: "col_001",
                tick: sim.CurrentState.Tick,
                elapsedSeconds: sim.CurrentState.ElapsedSeconds,
                sourceActor: new ActorContext("driver_1", "open_world_1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("driver_2", "open_world_1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                sourceVehicleId: "veh_1",
                targetVehicleId: "veh_2",
                impactImpulseNewtonSec: 22000.0,
                relativeSpeedMps: simSummary.RelativeImpactSpeedMps,
                preImpactKinematics: simSummary));

            Assert.NotNull(observed);
            Assert.Equal(simSummary.SteeredTowardTarget, observed!.PreImpactKinematics.SteeredTowardTarget);
            Assert.Equal("driver_1", observed.SourceActor.ActorId);
            Assert.Equal("driver_2", observed.TargetActor.ActorId);
        }

        [Fact]
        public void VehicleDestroyedFact_WithinPoliceCaptureRange_ImpoundsWithoutHospitalRespawn()
        {
            FactEventBus bus = new FactEventBus();
            GarageRecoveryAndReliefService service = new GarageRecoveryAndReliefService();
            OwnedVehicleRecord car = new OwnedVehicleRecord(
                vehicleId: "car_coupe_1",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: false,
                resaleValueCredits: 18000,
                scrapValueCredits: 4500,
                repairCostCredits: 1200);
            PlayerGarageState garage = new PlayerGarageState("driver_arrested", initialCredits: 3000, new[] { car });

            List<VehicleRecoveredFact> recoveredEvents = new List<VehicleRecoveredFact>();
            bus.Subscribe<VehicleRecoveredFact>(recoveredEvents.Add);
            service.Subscribe(bus, garage);

            bus.Publish(new VehicleDestroyedFact(
                eventId: "dest_001",
                tick: 1200,
                elapsedSeconds: 10.0,
                driverId: "driver_arrested",
                vehicleId: "car_coupe_1",
                actorContext: new ActorContext("driver_arrested", "pursuit_9", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                withinPoliceCaptureRange: true));

            Assert.Equal(VehicleOperabilityStatus.Impounded, car.Status);
            Assert.Equal(1, garage.ImpoundCount);
            Assert.Equal(0, garage.HospitalRespawnCount);
            Assert.Equal(0, garage.OperableOwnedVehicleCount);

            // Impounded vehicle cannot be repaired directly in garage until released from police impound
            Assert.False(service.RepairVehicle(garage, "car_coupe_1", bus, tick: 1201, elapsedSeconds: 11.0));
            Assert.True(service.ReleaseImpoundedVehicle(garage, "car_coupe_1", impoundReleaseFeeCredits: 800, bus, tick: 1202, elapsedSeconds: 12.0));
            Assert.Equal(2200, garage.Credits);
            Assert.Equal(VehicleOperabilityStatus.DisabledTowed, car.Status);
            Assert.True(service.RepairVehicle(garage, "car_coupe_1", bus, tick: 1203, elapsedSeconds: 13.0));
            Assert.Equal(1000, garage.Credits);
            Assert.Equal(VehicleOperabilityStatus.Operable, car.Status);

            Assert.Equal(2, recoveredEvents.Count);
            Assert.Equal(RecoveryOutcome.ImpoundReleased, recoveredEvents[0].RecoveryOutcome);
            Assert.Equal(RecoveryOutcome.RepairedInGarage, recoveredEvents[1].RecoveryOutcome);
        }

        [Fact]
        public void VehicleDestroyedFact_OutsidePoliceCaptureRange_TowsToGarageAndIncrementsHospitalRespawn()
        {
            FactEventBus bus = new FactEventBus();
            GarageRecoveryAndReliefService service = new GarageRecoveryAndReliefService();
            OwnedVehicleRecord car = new OwnedVehicleRecord(
                vehicleId: "car_coupe_2",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: false,
                resaleValueCredits: 20000,
                scrapValueCredits: 5000,
                repairCostCredits: 1500);
            PlayerGarageState garage = new PlayerGarageState("driver_hospital", initialCredits: 2000, new[] { car });

            List<VehicleRecoveredFact> recoveredEvents = new List<VehicleRecoveredFact>();
            bus.Subscribe<VehicleRecoveredFact>(recoveredEvents.Add);
            service.Subscribe(bus, garage);

            bus.Publish(new VehicleDestroyedFact(
                eventId: "dest_002",
                tick: 2400,
                elapsedSeconds: 20.0,
                driverId: "driver_hospital",
                vehicleId: "car_coupe_2",
                actorContext: new ActorContext("driver_hospital", "open_world_1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                withinPoliceCaptureRange: false));

            Assert.Equal(VehicleOperabilityStatus.DisabledTowed, car.Status);
            Assert.Equal(1, garage.HospitalRespawnCount);
            Assert.Equal(0, garage.ImpoundCount);
            Assert.Equal(0, garage.OperableOwnedVehicleCount);

            // Owner repairs disabled vehicle in garage
            bool repaired = service.RepairVehicle(garage, "car_coupe_2", bus, tick: 2460, elapsedSeconds: 25.0);
            Assert.True(repaired);
            Assert.Equal(500, garage.Credits);
            Assert.Equal(VehicleOperabilityStatus.Operable, car.Status);
            Assert.Equal(1, garage.OperableOwnedVehicleCount);
            Assert.Single(recoveredEvents);
            Assert.Equal(RecoveryOutcome.RepairedInGarage, recoveredEvents[0].RecoveryOutcome);
        }

        [Fact]
        public void BankruptcySafetyNet_AllowsFreeLoanerAndAwardsSingleReliefGrantOnlyWhenZeroOperableVehicles()
        {
            GarageRecoveryAndReliefService service = new GarageRecoveryAndReliefService();
            OwnedVehicleRecord wreckedCar = new OwnedVehicleRecord(
                vehicleId: "wrecked_main",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.DisabledTowed,
                resaleValueCredits: 15000,
                scrapValueCredits: 3500,
                repairCostCredits: 2500);
            PlayerGarageState garage = new PlayerGarageState("driver_bankrupt", initialCredits: 0, new[] { wreckedCar });

            Assert.Equal(0, garage.OperableOwnedVehicleCount);
            Assert.True(service.CanEnterLowestTierPveWithFreeLoaner(garage));

            // First lowest-tier PvE clear awards 1 ReliefGrant car
            OwnedVehicleRecord? relief1 = service.RecordLowestTierPveClear(garage, "relief_car_1");
            Assert.NotNull(relief1);
            Assert.True(relief1!.IsReliefGrant);
            Assert.Equal(0, relief1.ResaleValueCredits);
            Assert.Equal(0, relief1.ScrapValueCredits);
            Assert.Equal(VehicleOperabilityStatus.Operable, relief1.Status);
            Assert.Equal(1, garage.LowestTierPveClearCount);
            Assert.Equal(1, garage.OperableOwnedVehicleCount);

            // Now that player owns >= 1 operable vehicle, free loaner & extra ReliefGrant cars are blocked
            Assert.False(service.CanEnterLowestTierPveWithFreeLoaner(garage));
            OwnedVehicleRecord? relief2 = service.RecordLowestTierPveClear(garage, "relief_car_2");
            Assert.Null(relief2);
            Assert.Equal(2, garage.LowestTierPveClearCount);
            Assert.Null(garage.FindVehicle("relief_car_2"));
        }

        [Fact]
        public void ReliefGrantAntiExploit_ZeroScrapPayout_BlocksStockTransfer_RecoversOnlyPlayerAftermarketParts()
        {
            FactEventBus bus = new FactEventBus();
            GarageRecoveryAndReliefService service = new GarageRecoveryAndReliefService();
            PlayerGarageState garage = new PlayerGarageState("driver_relief", initialCredits: 400);

            List<VehicleRecoveredFact> recoveredEvents = new List<VehicleRecoveredFact>();
            bus.Subscribe<VehicleRecoveredFact>(recoveredEvents.Add);

            OwnedVehicleRecord reliefCar = service.RecordLowestTierPveClear(garage, "relief_grant_1")!;
            Assert.NotNull(reliefCar);
            Assert.True(reliefCar.IsReliefGrant);
            Assert.Equal(0, reliefCar.ResaleValueCredits);
            Assert.Equal(0, reliefCar.ScrapValueCredits);

            // Install a player-purchased aftermarket part onto the ReliefGrant car
            InstalledPartRecord aftermarketTurbo = new InstalledPartRecord(
                partId: "aftermarket_turbo_stage2",
                displayName: "Stage 2 Ball-Bearing Turbo",
                origin: PartOwnershipOrigin.PlayerAftermarket,
                salvageValueCredits: 2400);
            reliefCar.InstalledParts.Add(aftermarketTurbo);

            // Stock parts on a ReliefGrant car can NEVER be transferred/stripped
            string stockPartId = reliefCar.InstalledParts[0].PartId;
            Assert.False(service.TryTransferStockPart(reliefCar, stockPartId));
            Assert.Contains(reliefCar.InstalledParts, p => p.PartId == stockPartId);

            // Non-relief vehicle CAN transfer its stock parts
            OwnedVehicleRecord standardCar = new OwnedVehicleRecord(
                vehicleId: "standard_car",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: false,
                resaleValueCredits: 12000,
                scrapValueCredits: 3000,
                repairCostCredits: 900,
                installedParts: new[]
                {
                    new InstalledPartRecord("std_stock_diff", "Stock Viscous LSD", PartOwnershipOrigin.Stock, 350)
                });
            Assert.True(service.TryTransferStockPart(standardCar, "std_stock_diff"));

            // Salvage and scrap ReliefGrant car: payout MUST be 0, stock parts NOT recovered, aftermarket part IS recovered
            var salvageResult = service.SalvageAndScrapVehicle(garage, reliefCar.VehicleId, bus, tick: 3600, elapsedSeconds: 30.0);

            Assert.True(salvageResult.Allowed);
            Assert.Equal(0, salvageResult.PayoutCredits);
            Assert.Equal(400, garage.Credits);
            Assert.Single(salvageResult.RecoveredAftermarketParts);
            Assert.Equal("aftermarket_turbo_stage2", salvageResult.RecoveredAftermarketParts[0].PartId);
            Assert.Equal(PartOwnershipOrigin.PlayerAftermarket, salvageResult.RecoveredAftermarketParts[0].Origin);
            Assert.Null(garage.FindVehicle("relief_grant_1"));
            Assert.Equal(0, garage.OperableOwnedVehicleCount);

            Assert.Single(recoveredEvents);
            Assert.Equal(RecoveryOutcome.SalvagedAndScrapped, recoveredEvents[0].RecoveryOutcome);
            Assert.Equal("relief_grant_1", recoveredEvents[0].VehicleId);

            // Even if constructed with non-zero resale/scrap arguments, ReliefGrant forces both to 0
            OwnedVehicleRecord forcedZeroRelief = new OwnedVehicleRecord(
                vehicleId: "forced_zero_relief",
                vehicleSpecId: "proto_relief_compact_stock",
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: true,
                resaleValueCredits: 9999,
                scrapValueCredits: 4444,
                repairCostCredits: 100);
            Assert.Equal(0, forcedZeroRelief.ResaleValueCredits);
            Assert.Equal(0, forcedZeroRelief.ScrapValueCredits);
        }

        [Fact]
        public void StandardOwnedVehicle_SalvageAndScrap_PaysScrapValueAndRecoversAftermarketParts()
        {
            FactEventBus bus = new FactEventBus();
            GarageRecoveryAndReliefService service = new GarageRecoveryAndReliefService();
            OwnedVehicleRecord standardCar = new OwnedVehicleRecord(
                vehicleId: "owned_coupe",
                vehicleSpecId: "proto_coupe_rwd_30t",
                status: VehicleOperabilityStatus.DisabledTowed,
                isReliefGrant: false,
                resaleValueCredits: 16000,
                scrapValueCredits: 3200,
                repairCostCredits: 1800,
                installedParts: new[]
                {
                    new InstalledPartRecord("oem_engine", "OEM 3.0L I6", PartOwnershipOrigin.Stock, 500),
                    new InstalledPartRecord("aftermarket_coilovers", "Track Coilovers", PartOwnershipOrigin.PlayerAftermarket, 1400)
                });
            PlayerGarageState garage = new PlayerGarageState("driver_scrap", initialCredits: 1000, new[] { standardCar });

            List<VehicleRecoveredFact> recoveredEvents = new List<VehicleRecoveredFact>();
            bus.Subscribe<VehicleRecoveredFact>(recoveredEvents.Add);

            var result = service.SalvageAndScrapVehicle(garage, "owned_coupe", bus, tick: 4000, elapsedSeconds: 33.3);

            Assert.True(result.Allowed);
            Assert.Equal(3700, result.PayoutCredits);
            Assert.Equal(4700, garage.Credits);
            Assert.Single(result.RecoveredAftermarketParts);
            Assert.Equal("aftermarket_coilovers", result.RecoveredAftermarketParts[0].PartId);
            Assert.Empty(garage.Vehicles);
            Assert.Single(recoveredEvents);
            Assert.Equal(RecoveryOutcome.SalvagedAndScrapped, recoveredEvents[0].RecoveryOutcome);
        }
    }
}
