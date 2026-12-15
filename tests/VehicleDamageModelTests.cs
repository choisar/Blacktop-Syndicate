#nullable enable
using System;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class VehicleDamageModelTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;
        private static readonly Vec3 CoupeHalfExtents = new Vec3(0.92, 0.56, 2.24);

        private static VehicleSimulation CreateSimulation(PhysicsProfile? profile = null)
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile ?? PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        [Fact]
        public void DirectionalZoneDamage_FrontalImpactDamagesFrontEngineAndCooling_WithoutDamagingRear()
        {
            VehicleDamageModel model = new VehicleDamageModel();
            Vec3 frontPoint = new Vec3(0.0, 0.0, CoupeHalfExtents.Z);
            Vec3 frontNormal = new Vec3(0.0, 0.0, -1.0);

            // raw = (20200 - 2200) / 36000 = 0.50 -> Front = 0.575, Engine = 0.35, Cooling = 0.325
            model.ApplyImpact(frontPoint, frontNormal, impulseNewtonSec: 20200.0, damageScale: 1.0, CoupeHalfExtents);
            VehicleDamageSnapshot snap = model.ToSnapshot();

            Assert.Equal(DamageZone.Front, snap.LastImpactZone);
            Assert.Equal(1, snap.ImpactEventCounter);
            Assert.InRange(snap.Front, 0.57, 0.58);
            Assert.InRange(snap.EngineDamage, 0.34, 0.36);
            Assert.InRange(snap.CoolingDamage, 0.32, 0.33);
            Assert.Equal(0.0, snap.Rear, 8);
            Assert.Equal(0.0, snap.Left, 8);
            Assert.Equal(0.0, snap.Right, 8);
            Assert.False(snap.IsWrecked);
            Assert.True(snap.IsPartDetached(DetachablePartKind.FrontBumper));
            Assert.False(snap.IsPartDetached(DetachablePartKind.RearSpoiler));
        }

        [Fact]
        public void DirectionalZoneDamage_RearImpactDamagesRearAndDetachesSpoiler_WithoutDamagingFront()
        {
            VehicleDamageModel model = new VehicleDamageModel();
            Vec3 rearPoint = new Vec3(0.0, 0.0, -CoupeHalfExtents.Z);
            Vec3 rearNormal = new Vec3(0.0, 0.0, 1.0);

            // raw = (20200 - 2200) / 36000 = 0.50 -> Rear = 0.575 >= 0.42 (RearSpoiler detaches)
            model.ApplyImpact(rearPoint, rearNormal, impulseNewtonSec: 20200.0, damageScale: 1.0, CoupeHalfExtents);
            VehicleDamageSnapshot snap = model.ToSnapshot();

            Assert.Equal(DamageZone.Rear, snap.LastImpactZone);
            Assert.InRange(snap.Rear, 0.57, 0.58);
            Assert.True(snap.IsPartDetached(DetachablePartKind.RearSpoiler));
            Assert.Equal(0.0, snap.Front, 8);
            Assert.Equal(0.0, snap.EngineDamage, 8);
            Assert.Equal(0.0, snap.CoolingDamage, 8);
            Assert.False(snap.IsWrecked);
        }

        [Fact]
        public void ImpactsBelowMinThresholdOrZeroScale_CauseNoDamage()
        {
            VehicleDamageModel model = new VehicleDamageModel();

            model.ApplyImpact(new Vec3(0.0, 0.0, CoupeHalfExtents.Z), new Vec3(0.0, 0.0, -1.0), 2200.0, 1.0, CoupeHalfExtents);
            model.ApplyImpact(new Vec3(0.0, 0.0, CoupeHalfExtents.Z), new Vec3(0.0, 0.0, -1.0), 25000.0, 0.0, CoupeHalfExtents);

            VehicleDamageSnapshot snap = model.ToSnapshot();
            Assert.Equal(0, snap.ImpactEventCounter);
            Assert.Equal(0.0, snap.OverallDamageNormalized, 8);
            Assert.Equal(0, snap.DetachedPartsMask);
            Assert.Equal(1.0, snap.EngineTorqueMultiplier, 8);
            Assert.False(snap.IsWrecked);
        }

        [Fact]
        public void EngineTorqueDerateAndCoolingHeatAcceleration_ReducesAccelerationAndIncreasesCoolantRise()
        {
            VehicleSimulation healthySim = CreateSimulation();
            VehicleSimulation damagedSim = CreateSimulation();

            VehicleInputFrame settleBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 120; i++)
            {
                healthySim.Step(settleBrake, Dt);
                damagedSim.Step(settleBrake, Dt);
            }

            // Apply moderate frontal collision (EngineDamage ~ 0.424, CoolingDamage ~ 0.394, non-wrecked)
            Vec3 frontWorldPoint = damagedSim.CurrentState.Position + new Vec3(0.0, -0.08, CoupeHalfExtents.Z);
            damagedSim.ApplyExternalCollisionImpulse(
                frontWorldPoint,
                new Vec3(0.0, 0.0, -24000.0),
                Vec3.Zero,
                damageMultiplier: 1.0);

            Assert.False(damagedSim.DamageSnapshot.IsWrecked);
            Assert.True(damagedSim.DamageSnapshot.EngineDamage > 0.35);
            Assert.True(damagedSim.DamageSnapshot.CoolingDamage > 0.30);
            Assert.True(damagedSim.DamageSnapshot.EngineTorqueMultiplier < 1.0);
            Assert.Equal(1.0, healthySim.DamageSnapshot.EngineTorqueMultiplier, 8);

            // Brake damaged vehicle back to a full standstill before side-by-side WOT launch
            for (int i = 0; i < 300; i++)
            {
                healthySim.Step(settleBrake, Dt);
                damagedSim.Step(settleBrake, Dt);
            }
            Assert.True(healthySim.CurrentState.SpeedKph < 0.2);
            Assert.True(damagedSim.CurrentState.SpeedKph < 0.2);

            double healthyStartCoolantC = healthySim.CurrentState.Powertrain.CoolantTemperatureCelsius;
            double damagedStartCoolantC = damagedSim.CurrentState.Powertrain.CoolantTemperatureCelsius;
            double healthyStartDistM = healthySim.CurrentState.CumulativeDistanceMeters;
            double damagedStartDistM = damagedSim.CurrentState.CumulativeDistanceMeters;

            VehicleInputFrame fullThrottle = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < 720; i++)
            {
                healthySim.Step(fullThrottle, Dt);
                damagedSim.Step(fullThrottle, Dt);
            }

            double healthyCoolantRiseC = healthySim.CurrentState.Powertrain.CoolantTemperatureCelsius - healthyStartCoolantC;
            double damagedCoolantRiseC = damagedSim.CurrentState.Powertrain.CoolantTemperatureCelsius - damagedStartCoolantC;
            double healthyWotDistM = healthySim.CurrentState.CumulativeDistanceMeters - healthyStartDistM;
            double damagedWotDistM = damagedSim.CurrentState.CumulativeDistanceMeters - damagedStartDistM;

            Assert.True(
                damagedSim.CurrentState.ForwardSpeedMps < healthySim.CurrentState.ForwardSpeedMps - 2.0,
                $"Expected damaged engine torque derate to lower speed: healthy={healthySim.CurrentState.ForwardSpeedMps:F2} m/s, damaged={damagedSim.CurrentState.ForwardSpeedMps:F2} m/s");
            Assert.True(
                damagedWotDistM < healthyWotDistM - 5.0,
                $"Expected damaged vehicle to cover less distance during WOT: healthy={healthyWotDistM:F2} m, damaged={damagedWotDistM:F2} m");
            Assert.True(
                damagedCoolantRiseC > healthyCoolantRiseC + 0.5,
                $"Expected cooling damage to accelerate coolant temperature rise: healthyRise={healthyCoolantRiseC:F2} C, damagedRise={damagedCoolantRiseC:F2} C");
        }

        [Fact]
        public void LeftFrontImpact_DetachesFrontLeftWheelAndCausesSteeringPull_WhileOtherThreeWheelsStayGrounded()
        {
            VehicleSimulation sim = CreateSimulation();
            VehicleInputFrame settleBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);

            for (int i = 0; i < 120; i++)
                sim.Step(settleBrake, Dt);

            // Repeated left-front impacts (Z >= 0, X = -HalfExtents.X -> Left zone -> WheelFL += raw * 0.90)
            // Each 12000 N*s impulse has raw = (12000 - 2200) / 36000 = 0.2722; 4 hits -> WheelFL = 0.98 >= 0.85
            for (int hit = 0; hit < 4; hit++)
            {
                Vec3 leftFrontWorldPoint = sim.CurrentState.Position + sim.CurrentState.Orientation.Rotate(new Vec3(-CoupeHalfExtents.X, -0.08, 0.80));
                Vec3 inwardImpulse = sim.CurrentState.Orientation.Rotate(new Vec3(12000.0, 0.0, 0.0));
                sim.ApplyExternalCollisionImpulse(leftFrontWorldPoint, inwardImpulse, Vec3.Zero, damageMultiplier: 1.0);

                for (int i = 0; i < 180; i++)
                    sim.Step(settleBrake, Dt);
            }

            VehicleDamageSnapshot dmg = sim.DamageSnapshot;
            Assert.True(dmg.IsWheelDetached(WheelIndex.FrontLeft));
            Assert.True(dmg.IsPartDetached(DetachablePartKind.WheelFL));
            Assert.False(dmg.IsWheelDetached(WheelIndex.FrontRight));
            Assert.False(dmg.IsWheelDetached(WheelIndex.RearLeft));
            Assert.False(dmg.IsWheelDetached(WheelIndex.RearRight));
            Assert.False(dmg.IsWrecked);

            Assert.True(dmg.SteeringPullNormalized > 0.05, $"Expected positive steering pull from FL damage, got {dmg.SteeringPullNormalized:F4}");
            Assert.True(dmg.SteeringAuthorityMultiplier < 1.0, $"Expected reduced steering authority, got {dmg.SteeringAuthorityMultiplier:F4}");

            // Step forward with zero driver steering input: FL stays ungrounded with 0 load, other 3 stay grounded, and pull steers FR wheel
            VehicleInputFrame zeroSteerDrive = new VehicleInputFrame(throttle: 0.45, steer: 0.0, requestElectronicAssists: false);
            VehiclePhysicalState state = sim.Step(zeroSteerDrive, Dt);

            Assert.False(state.FrontLeft.IsGrounded);
            Assert.Equal(0.0, state.FrontLeft.NormalLoadNewton, 8);
            Assert.True(state.FrontRight.IsGrounded);
            Assert.True(state.FrontRight.NormalLoadNewton > 500.0);
            Assert.True(state.RearLeft.IsGrounded);
            Assert.True(state.RearLeft.NormalLoadNewton > 500.0);
            Assert.True(state.RearRight.IsGrounded);
            Assert.True(state.RearRight.NormalLoadNewton > 500.0);
            Assert.True(System.Math.Abs(state.FrontRight.SteerAngleRadians) > 0.02,
                $"Expected steering pull to deflect grounded front-right wheel with steer=0, got {state.FrontRight.SteerAngleRadians:F4} rad");

            for (int i = 0; i < 120; i++)
                state = sim.Step(zeroSteerDrive, Dt);

            Assert.False(state.FrontLeft.IsGrounded);
            Assert.Equal(0.0, state.FrontLeft.NormalLoadNewton, 8);
            Assert.True(state.FrontRight.IsGrounded && state.RearLeft.IsGrounded && state.RearRight.IsGrounded);
            Assert.True(System.Math.Abs(state.YawRateDegPerSec) > 1.0,
                $"Expected steering pull + missing FL wheel to yaw vehicle off-line, got YawRate={state.YawRateDegPerSec:F2} deg/s");
        }

        [Fact]
        public void DetachablePartsBitmask_TracksAllBodyPanelsAcrossZoneThresholds()
        {
            VehicleDamageModel model = new VehicleDamageModel();
            int expectedMask = 0;

            // 1. Moderate front hit (raw = 0.35 -> Front = 0.4025 >= 0.38): detaches FrontBumper, not Hood
            model.ApplyImpact(new Vec3(0.0, 0.0, CoupeHalfExtents.Z), new Vec3(0.0, 0.0, -1.0), 14800.0, 1.0, CoupeHalfExtents);
            expectedMask |= 1 << (int)DetachablePartKind.FrontBumper;
            Assert.Equal(expectedMask, model.ToSnapshot().DetachedPartsMask);
            Assert.True(model.ToSnapshot().IsPartDetached(DetachablePartKind.FrontBumper));
            Assert.False(model.ToSnapshot().IsPartDetached(DetachablePartKind.Hood));
            Assert.Equal(1, model.ToSnapshot().PartDetachmentEventCounter);

            // 2. Second front hit pushes Front >= 0.65: detaches Hood
            model.ApplyImpact(new Vec3(0.0, 0.0, CoupeHalfExtents.Z), new Vec3(0.0, 0.0, -1.0), 14800.0, 1.0, CoupeHalfExtents);
            expectedMask |= 1 << (int)DetachablePartKind.Hood;
            Assert.Equal(expectedMask, model.ToSnapshot().DetachedPartsMask);
            Assert.True(model.ToSnapshot().IsPartDetached(DetachablePartKind.Hood));
            Assert.Equal(2, model.ToSnapshot().PartDetachmentEventCounter);

            // 3. Rear hit (raw = 0.40 -> Rear = 0.46 >= 0.42): detaches RearSpoiler
            model.ApplyImpact(new Vec3(0.0, 0.0, -CoupeHalfExtents.Z), new Vec3(0.0, 0.0, 1.0), 16600.0, 1.0, CoupeHalfExtents);
            expectedMask |= 1 << (int)DetachablePartKind.RearSpoiler;
            Assert.Equal(expectedMask, model.ToSnapshot().DetachedPartsMask);
            Assert.True(model.ToSnapshot().IsPartDetached(DetachablePartKind.RearSpoiler));
            Assert.Equal(3, model.ToSnapshot().PartDetachmentEventCounter);

            // 4. Left hit (raw = 0.55 -> Left = 0.6325 >= 0.58): detaches LeftDoor
            model.ApplyImpact(new Vec3(-CoupeHalfExtents.X, 0.0, -0.30), new Vec3(1.0, 0.0, 0.0), 22000.0, 1.0, CoupeHalfExtents);
            expectedMask |= 1 << (int)DetachablePartKind.LeftDoor;
            Assert.Equal(expectedMask, model.ToSnapshot().DetachedPartsMask);
            Assert.True(model.ToSnapshot().IsPartDetached(DetachablePartKind.LeftDoor));
            Assert.Equal(4, model.ToSnapshot().PartDetachmentEventCounter);

            // 5. Right hit (raw = 0.55 -> Right = 0.6325 >= 0.58): detaches RightDoor
            model.ApplyImpact(new Vec3(CoupeHalfExtents.X, 0.0, -0.30), new Vec3(-1.0, 0.0, 0.0), 22000.0, 1.0, CoupeHalfExtents);
            expectedMask |= 1 << (int)DetachablePartKind.RightDoor;
            VehicleDamageSnapshot finalSnap = model.ToSnapshot();

            Assert.Equal(expectedMask, finalSnap.DetachedPartsMask);
            Assert.True(finalSnap.IsPartDetached(DetachablePartKind.FrontBumper));
            Assert.True(finalSnap.IsPartDetached(DetachablePartKind.Hood));
            Assert.True(finalSnap.IsPartDetached(DetachablePartKind.RearSpoiler));
            Assert.True(finalSnap.IsPartDetached(DetachablePartKind.LeftDoor));
            Assert.True(finalSnap.IsPartDetached(DetachablePartKind.RightDoor));
            Assert.Equal(5, finalSnap.PartDetachmentEventCounter);
        }

        [Fact]
        public void TotalWreck_KillsThrottleDriveAndBringsMovingVehicleToHalt()
        {
            VehicleSimulation sim = CreateSimulation();
            VehicleInputFrame settleBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, requestElectronicAssists: false);

            for (int i = 0; i < 120; i++)
                sim.Step(settleBrake, Dt);

            // Accelerate up to cruising speed (> 80 km/h)
            VehicleInputFrame fullThrottle = new VehicleInputFrame(throttle: 1.0, nitrousPressed: true, requestElectronicAssists: false);
            for (int i = 0; i < 600; i++)
                sim.Step(fullThrottle, Dt);

            double preWreckSpeedKph = sim.CurrentState.SpeedKph;
            Assert.True(preWreckSpeedKph > 80.0, $"Expected pre-wreck speed > 80 km/h, got {preWreckSpeedKph:F2} km/h");

            // Balanced opposing lateral front impacts detach both front wheels (detachedWheelCount == 2 -> IsWrecked == true)
            // while preserving forward velocity so we observe IsWrecked bringing the moving vehicle to a halt under full throttle.
            Vec3 leftFrontWorld = sim.CurrentState.Position + sim.CurrentState.Orientation.Rotate(new Vec3(-CoupeHalfExtents.X, -0.08, 0.04));
            Vec3 rightFrontWorld = sim.CurrentState.Position + sim.CurrentState.Orientation.Rotate(new Vec3(CoupeHalfExtents.X, -0.08, 0.04));
            sim.ApplyExternalCollisionImpulse(leftFrontWorld, sim.CurrentState.Orientation.Rotate(new Vec3(37000.0, 0.0, 0.0)), Vec3.Zero, 1.0);
            sim.ApplyExternalCollisionImpulse(rightFrontWorld, sim.CurrentState.Orientation.Rotate(new Vec3(-37000.0, 0.0, 0.0)), Vec3.Zero, 1.0);

            Assert.True(sim.DamageSnapshot.IsWrecked);
            Assert.Equal(0.0, sim.DamageSnapshot.EngineTorqueMultiplier, 8);
            Assert.True(sim.CurrentState.SpeedKph > 60.0, $"Expected vehicle still moving right after wreck, got {sim.CurrentState.SpeedKph:F2} km/h");

            // Continue commanding full throttle + nitrous + steer: wrecked override must cut throttle and halt the vehicle
            VehicleInputFrame desperateThrottle = new VehicleInputFrame(throttle: 1.0, brake: 0.0, steer: 0.6, nitrousPressed: true, requestElectronicAssists: false);
            for (int i = 0; i < 1440; i++)
                sim.Step(desperateThrottle, Dt);

            Assert.True(sim.DamageSnapshot.IsWrecked);
            Assert.Equal(0.0, sim.DamageSnapshot.EngineTorqueMultiplier, 8);
            Assert.False(sim.CurrentState.Powertrain.IsNitrousActive);
            Assert.True(sim.CurrentState.Powertrain.CurrentEngineTorqueNm <= 0.0,
                $"Expected zero/negative engine torque when wrecked, got {sim.CurrentState.Powertrain.CurrentEngineTorqueNm:F2} Nm");
            Assert.True(sim.CurrentState.SpeedKph < 1.0,
                $"Expected wrecked moving vehicle to come to a halt, got {sim.CurrentState.SpeedKph:F2} km/h");
        }

        [Fact]
        public void TotalWreck_TriggeredBySevereEngineDamageThreshold()
        {
            VehicleDamageModel model = new VehicleDamageModel();

            // Two heavy frontal impacts: each raw = (29000 - 2200) / 36000 = 0.7444 -> EngineDamage = 2 * 0.521 = 1.0 >= 0.98
            Vec3 frontPt = new Vec3(0.0, 0.0, CoupeHalfExtents.Z);
            Vec3 frontNormal = new Vec3(0.0, 0.0, -1.0);
            model.ApplyImpact(frontPt, frontNormal, 29000.0, 1.0, CoupeHalfExtents);
            Assert.False(model.IsWrecked);

            model.ApplyImpact(frontPt, frontNormal, 29000.0, 1.0, CoupeHalfExtents);
            VehicleDamageSnapshot snap = model.ToSnapshot();

            Assert.True(snap.EngineDamage >= 0.98);
            Assert.True(snap.IsWrecked);
            Assert.Equal(0.0, snap.EngineTorqueMultiplier, 8);
        }
    }
}
