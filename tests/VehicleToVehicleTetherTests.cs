#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class VehicleToVehicleTetherTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static VehicleSimulation CreateSimulation(
            Vec3 position,
            VehicleSpec? spec = null,
            PhysicsProfile? profile = null,
            SessionCapabilityFlags? capabilities = null,
            IWorldCollisionQuery? world = null)
        {
            return new VehicleSimulation(
                spec ?? PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile ?? PhysicsProfilePresets.CreatePrototypeStreetAction(),
                capabilities ?? SessionCapabilityFlags.OpenWorldAndHeistDirection,
                world ?? new AnalyticWorldCollisionQuery(0.0, 1.0),
                position,
                Quat.Identity);
        }

        private static void Settle(VehicleSimulation sim, int ticks = 240)
        {
            VehicleInputFrame parked = new VehicleInputFrame(throttle: 0.0, brake: 0.8, requestElectronicAssists: false);
            for (int i = 0; i < ticks; i++)
                sim.Step(parked, Dt);
        }

        private static VehicleSpec CreateSpecWithDownforce(double frontClA, double rearClA)
        {
            VehicleSpec baseSpec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            return new VehicleSpec(
                vehicleId: baseSpec.VehicleId,
                displayName: baseSpec.DisplayName,
                baseMassKg: baseSpec.BaseMassKg,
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
                frontDownforceAreaTimesCl: frontClA,
                rearDownforceAreaTimesCl: rearClA,
                idleRpm: baseSpec.IdleRpm,
                redlineRpm: baseSpec.RedlineRpm,
                engineInertiaKgM2: baseSpec.EngineInertiaKgM2,
                engineFrictionTorqueNmPerKRpm: baseSpec.EngineFrictionTorqueNmPerKRpm,
                torqueCurveRpmPoints: baseSpec.TorqueCurveRpmPoints,
                torqueCurveNmValues: baseSpec.TorqueCurveNmValues,
                nitrousBonusTorqueNm: baseSpec.NitrousBonusTorqueNm,
                nitrousCapacitySeconds: baseSpec.NitrousCapacitySeconds,
                nitrousThermalPowerScale: baseSpec.NitrousThermalPowerScale,
                maxTotalBrakeTorqueNm: baseSpec.MaxTotalBrakeTorqueNm,
                handbrakeRearTorqueNm: baseSpec.HandbrakeRearTorqueNm,
                baseTireFrictionMu: baseSpec.BaseTireFrictionMu,
                tireLoadSensitivity: baseSpec.TireLoadSensitivity,
                nominalCornerLoadNewton: baseSpec.NominalCornerLoadNewton);
        }

        [Fact]
        public void VehicleToVehicleTetherSource_AppliesEqualAndOppositeWorldForces_AndPullsBothVehicles()
        {
            VehicleSimulation source = CreateSimulation(new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation target = CreateSimulation(new Vec3(0.0, 0.58, 16.0));
            Settle(source);
            Settle(target);

            VehicleToVehicleTetherSource tether = new VehicleToVehicleTetherSource(
                tetherId: "v2v_harpoon_01",
                sourceVehicle: source,
                targetVehicle: target,
                sourceLocalOffset: new Vec3(0.0, 0.0, 2.0),
                targetLocalOffset: new Vec3(0.0, 0.0, -2.0),
                initialRestLengthMeters: 10.0,
                targetRestLengthMeters: 10.0,
                isReeling: false,
                springStiffnessNPerM: 4000.0,
                dampingNSecPerM: 800.0,
                maxTensionNewton: 24000.0,
                breakForceNewton: 40000.0);

            // Instantaneous action-reaction force check (+F on source, -F on target)
            Assert.True(tether.SourceForceEnd.TryComputeForce(source.CurrentState, Dt, out PointForceCommand srcCmd));
            Assert.True(tether.TargetForceEnd.TryComputeForce(target.CurrentState, Dt, out PointForceCommand tgtCmd));
            Assert.True(srcCmd.WorldForceNewton.Z > 1000.0);
            Assert.True(tgtCmd.WorldForceNewton.Z < -1000.0);
            Assert.InRange((srcCmd.WorldForceNewton + tgtCmd.WorldForceNewton).Length, 0.0, 1e-6);

            // Stepped dynamics check: both vehicles pull toward each other
            tether.RegisterBoth();
            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 180; i++)
            {
                source.Step(coast, Dt);
                target.Step(coast, Dt);
            }

            Assert.True(source.CurrentState.Position.Z > 1.0,
                $"Expected source vehicle pulled toward +Z target, got Z={source.CurrentState.Position.Z:F3}");
            Assert.True(target.CurrentState.Position.Z < 15.0,
                $"Expected target vehicle pulled toward -Z source, got Z={target.CurrentState.Position.Z:F3}");
        }

        [Fact]
        public void VehicleToVehicleTetherSource_WinchReeling_ShortensRestLengthAndPullsVehiclesTogether()
        {
            VehicleSimulation source = CreateSimulation(new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation target = CreateSimulation(new Vec3(0.0, 0.58, 18.0));
            Settle(source);
            Settle(target);

            double initialBodySeparation = (target.CurrentState.Position - source.CurrentState.Position).Length;

            VehicleToVehicleTetherSource winch = new VehicleToVehicleTetherSource(
                tetherId: "v2v_winch_01",
                sourceVehicle: source,
                targetVehicle: target,
                sourceLocalOffset: new Vec3(0.0, 0.0, 2.0),
                targetLocalOffset: new Vec3(0.0, 0.0, -2.0),
                initialRestLengthMeters: 16.0,
                targetRestLengthMeters: 4.0,
                isReeling: true,
                reelSpeedMetersPerSec: 6.0,
                springStiffnessNPerM: 6000.0,
                dampingNSecPerM: 1000.0,
                maxTensionNewton: 18000.0,
                breakForceNewton: 36000.0);

            winch.RegisterBoth();

            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 420; i++) // 3.5 s
            {
                source.Step(coast, Dt);
                target.Step(coast, Dt);
            }

            double finalBodySeparation = (target.CurrentState.Position - source.CurrentState.Position).Length;

            Assert.True(winch.CurrentRestLengthMeters < 16.0,
                $"Expected CurrentRestLengthMeters to shorten while reeling, got {winch.CurrentRestLengthMeters:F3}");
            Assert.True(winch.CurrentRestLengthMeters >= winch.TargetRestLengthMeters - 1e-6);
            Assert.True(finalBodySeparation < initialBodySeparation - 3.0,
                $"Expected winch reeling to pull vehicles together ({initialBodySeparation:F2} -> {finalBodySeparation:F2} m).");
            Assert.True(source.CurrentState.Position.Z > 1.5);
            Assert.True(target.CurrentState.Position.Z < 16.5);
        }

        [Fact]
        public void VehicleToVehicleTetherSource_ExcessiveStretchAboveBreakForce_SnapsBothEnds()
        {
            VehicleSimulation source = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.FromYawRadians(System.Math.PI));
            VehicleSimulation target = CreateSimulation(new Vec3(0.0, 0.58, 12.0));
            Settle(source);
            Settle(target);

            // Rear-to-rear opposing full-throttle pull with initial slack builds kinetic energy and snaps on shock load
            VehicleToVehicleTetherSource tether = new VehicleToVehicleTetherSource(
                tetherId: "v2v_snap_01",
                sourceVehicle: source,
                targetVehicle: target,
                sourceLocalOffset: new Vec3(0.0, 0.0, -2.0),
                targetLocalOffset: new Vec3(0.0, 0.0, -2.0),
                initialRestLengthMeters: 18.0,
                targetRestLengthMeters: 18.0,
                isReeling: false,
                springStiffnessNPerM: 12000.0,
                dampingNSecPerM: 1500.0,
                maxTensionNewton: 22000.0,
                breakForceNewton: 30000.0);

            tether.RegisterBoth();

            VehicleInputFrame fullThrottle = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);

            int snapTick = -1;
            for (int tick = 0; tick < 720; tick++)
            {
                source.Step(fullThrottle, Dt);
                target.Step(fullThrottle, Dt);
                if (tether.IsBroken)
                {
                    snapTick = tick;
                    break;
                }
            }

            Assert.True(snapTick > 0, "Expected stretching tether above BreakForceNewton to snap.");
            Assert.True(tether.IsBroken);
            Assert.False(tether.IsActive);
            Assert.False(tether.SourceForceEnd.IsActive);
            Assert.False(tether.TargetForceEnd.IsActive);
            Assert.True(tether.LastComputedRawForceNewton > tether.BreakForceNewton);
            Assert.False(tether.SourceForceEnd.TryComputeForce(source.CurrentState, Dt, out _));
            Assert.False(tether.TargetForceEnd.TryComputeForce(target.CurrentState, Dt, out _));
        }

        [Fact]
        public void EmpEmitterController_Enforces12SecondCooldown_AndCapsThrottleAndDisablesAssistsWithoutInstantStop()
        {
            EmpEmitterController emp = new EmpEmitterController();

            // Disallowed in official/illegal race sessions or when unequipped
            Assert.False(emp.CanTrigger(SessionCapabilityFlags.OfficialRaceDirection, isEquipped: true));
            Assert.False(emp.TryTrigger(SessionCapabilityFlags.OfficialRaceDirection, isEquipped: true));
            Assert.False(emp.CanTrigger(SessionCapabilityFlags.IllegalRaceDirection, isEquipped: true));
            Assert.False(emp.TryTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: false));

            // Allowed in OpenWorld/Heist when equipped -> starts 12 s cooldown
            Assert.True(emp.TryTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));
            Assert.Equal(12.0, emp.CooldownRemainingSeconds, 8);
            Assert.False(emp.TryTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));

            emp.Tick(11.9);
            Assert.InRange(emp.CooldownRemainingSeconds, 0.09, 0.11);
            Assert.False(emp.CanTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));
            Assert.False(emp.TryTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));

            emp.Tick(0.1);
            Assert.Equal(0.0, emp.CooldownRemainingSeconds, 8);
            Assert.True(emp.CanTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));
            Assert.True(emp.TryTrigger(SessionCapabilityFlags.OpenWorldAndHeistDirection, isEquipped: true));

            // ApplyDisruptionToInput caps throttle <= 0.45 and disables assists & nitrous
            VehicleInputFrame wotWithNosAndAssists = new VehicleInputFrame(
                throttle: 1.0,
                brake: 0.15,
                steer: -0.45,
                handbrake: 0.25,
                clutchDisengage: 0.0,
                manualShiftDelta: 0,
                autoShiftAssist: true,
                nitrousPressed: true,
                requestElectronicAssists: true);

            VehicleInputFrame undisrupted = EmpEmitterController.ApplyDisruptionToInput(wotWithNosAndAssists, 0.0);
            Assert.Equal(1.0, undisrupted.Throttle, 8);
            Assert.True(undisrupted.NitrousPressed);
            Assert.True(undisrupted.RequestElectronicAssists);

            VehicleInputFrame disrupted = EmpEmitterController.ApplyDisruptionToInput(wotWithNosAndAssists, 3.5);
            Assert.True(disrupted.Throttle <= EmpEmitterController.DefaultDisruptedThrottleCap + 1e-9);
            Assert.Equal(0.45, disrupted.Throttle, 8);
            Assert.False(disrupted.NitrousPressed);
            Assert.False(disrupted.RequestElectronicAssists);
            Assert.Equal(0.15, disrupted.Brake, 8);
            Assert.Equal(-0.45, disrupted.Steer, 8);
            Assert.Equal(0.25, disrupted.Handbrake, 8);

            // Lower raw throttle stays below 0.45
            VehicleInputFrame partialThrottle = new VehicleInputFrame(throttle: 0.20, nitrousPressed: true, requestElectronicAssists: true);
            VehicleInputFrame disruptedPartial = EmpEmitterController.ApplyDisruptionToInput(partialThrottle, 1.0);
            Assert.Equal(0.20, disruptedPartial.Throttle, 8);
            Assert.False(disruptedPartial.NitrousPressed);
            Assert.False(disruptedPartial.RequestElectronicAssists);

            // Live physics check: EMP disruption limits power rather than causing an instant zero-velocity stop
            VehicleSimulation simDisrupted = CreateSimulation(Vec3.Zero + new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation simUndisrupted = CreateSimulation(Vec3.Zero + new Vec3(0.0, 0.58, 0.0));
            Settle(simDisrupted, 120);
            Settle(simUndisrupted, 120);

            VehicleInputFrame launchWot = new VehicleInputFrame(throttle: 1.0, nitrousPressed: true, requestElectronicAssists: true);
            for (int i = 0; i < 600; i++)
            {
                simDisrupted.Step(launchWot, Dt);
                simUndisrupted.Step(launchWot, Dt);
            }
            Assert.True(simDisrupted.CurrentState.SpeedKph > 80.0);

            for (int i = 0; i < 120; i++)
            {
                VehicleInputFrame empInput = EmpEmitterController.ApplyDisruptionToInput(launchWot, 3.5 - i * Dt);
                simDisrupted.Step(empInput, Dt);
                simUndisrupted.Step(launchWot, Dt);
            }

            Assert.True(simDisrupted.CurrentState.SpeedKph > 50.0,
                $"EMP must not cause an instant magical zero-velocity stop, got {simDisrupted.CurrentState.SpeedKph:F2} km/h");
            Assert.False(simDisrupted.CurrentState.Powertrain.IsNitrousActive);
            Assert.True(simUndisrupted.CurrentState.Powertrain.IsNitrousActive);
            Assert.True(simDisrupted.CurrentState.SpeedKph < simUndisrupted.CurrentState.SpeedKph - 5.0);
        }

        [Fact]
        public void RammingBumperEvaluator_Returns045OnlyWhenAllowedAndBumperMounted()
        {
            IReadOnlyList<MountedGadgetSpec> withBumper = new[]
            {
                PrototypeGadgetCatalog.CreatePrototypeFrontWinch(),
                PrototypeGadgetCatalog.CreatePrototypeRammingBumper()
            };
            IReadOnlyList<MountedGadgetSpec> withoutBumper = new[]
            {
                PrototypeGadgetCatalog.CreatePrototypeFrontWinch(),
                PrototypeGadgetCatalog.CreatePrototypeEmpEmitter(),
                PrototypeGadgetCatalog.CreatePrototypeSmokeDispenser()
            };

            Assert.Equal(0.45, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                withBumper, SessionCapabilityFlags.OpenWorldAndHeistDirection), 8);

            Assert.Equal(1.0, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                withBumper, SessionCapabilityFlags.OfficialRaceDirection), 8);
            Assert.Equal(1.0, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                withBumper, SessionCapabilityFlags.IllegalRaceDirection), 8);

            Assert.Equal(1.0, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                withoutBumper, SessionCapabilityFlags.OpenWorldAndHeistDirection), 8);
            Assert.Equal(1.0, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                Array.Empty<MountedGadgetSpec>(), SessionCapabilityFlags.OpenWorldAndHeistDirection), 8);
            Assert.Equal(1.0, RammingBumperEvaluator.ComputeFrontalDamageAttenuation(
                null, SessionCapabilityFlags.OpenWorldAndHeistDirection), 8);
        }

        [Fact]
        public void VehicleSimulation_DisablesChassisAeroDownforce_WhenAllFourWheelsAreAirborne()
        {
            VehicleSpec noAeroSpec = CreateSpecWithDownforce(0.0, 0.0);
            VehicleSpec highAeroSpec = CreateSpecWithDownforce(5.0, 5.0);
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();

            // 1. Direct RigidBody6Dof check for applyAeroDownforce true vs false
            RigidBody6Dof rbWithAero = new RigidBody6Dof(highAeroSpec, setup, new Vec3(0.0, 50.0, 0.0), Quat.Identity);
            RigidBody6Dof rbNoAero = new RigidBody6Dof(highAeroSpec, setup, new Vec3(0.0, 50.0, 0.0), Quat.Identity);
            rbWithAero.LinearVelocity = new Vec3(0.0, 0.0, 60.0);
            rbNoAero.LinearVelocity = new Vec3(0.0, 0.0, 60.0);

            AnalyticWorldCollisionQuery deepAirWorld = new AnalyticWorldCollisionQuery(-1000.0, 1.0);
            rbWithAero.ApplyGravityAndAerodynamics(highAeroSpec, applyAeroDownforce: true);
            rbNoAero.ApplyGravityAndAerodynamics(highAeroSpec, applyAeroDownforce: false);
            rbWithAero.Integrate(highAeroSpec, deepAirWorld, Dt);
            rbNoAero.Integrate(highAeroSpec, deepAirWorld, Dt);

            Assert.InRange(rbNoAero.LastLinearAccelerationWorld.Y, -RigidBody6Dof.GravityMps2 - 1e-6, -RigidBody6Dof.GravityMps2 + 1e-6);
            Assert.True(rbWithAero.LastLinearAccelerationWorld.Y < -RigidBody6Dof.GravityMps2 - 5.0,
                $"Expected aero downforce to add downward acceleration when enabled, got Ay={rbWithAero.LastLinearAccelerationWorld.Y:F3}");

            // 2. Full VehicleSimulation airborne check (IsAirborne == true)
            VehicleSimulation airborneNoAeroSim = CreateSimulation(
                new Vec3(0.0, 80.0, 0.0),
                noAeroSpec,
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);
            VehicleSimulation airborneHighAeroSim = CreateSimulation(
                new Vec3(0.0, 80.0, 0.0),
                highAeroSpec,
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);

            Vec3 launchImpulse = new Vec3(0.0, 0.0, highAeroSpec.BaseMassKg * 50.0);
            airborneNoAeroSim.ApplyExternalCollisionImpulse(airborneNoAeroSim.WorldCenterOfMass, launchImpulse, Vec3.Zero, damageMultiplier: 0.0);
            airborneHighAeroSim.ApplyExternalCollisionImpulse(airborneHighAeroSim.WorldCenterOfMass, launchImpulse, Vec3.Zero, damageMultiplier: 0.0);

            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 120; i++)
            {
                VehiclePhysicalState s0 = airborneNoAeroSim.Step(coast, Dt);
                VehiclePhysicalState s1 = airborneHighAeroSim.Step(coast, Dt);
                Assert.True(s0.IsAirborne);
                Assert.True(s1.IsAirborne);
            }

            Assert.Equal(airborneNoAeroSim.CurrentState.Position.Y, airborneHighAeroSim.CurrentState.Position.Y, 9);
            Assert.Equal(airborneNoAeroSim.CurrentState.LinearVelocity.Y, airborneHighAeroSim.CurrentState.LinearVelocity.Y, 9);

            // 3. Contrast with grounded state at same 50 m/s forward speed: aero downforce IS active when grounded
            VehicleSimulation groundedNoAeroSim = CreateSimulation(
                new Vec3(0.0, 0.58, 0.0),
                noAeroSpec,
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);
            VehicleSimulation groundedHighAeroSim = CreateSimulation(
                new Vec3(0.0, 0.58, 0.0),
                highAeroSpec,
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);

            Settle(groundedNoAeroSim, 180);
            Settle(groundedHighAeroSim, 180);

            groundedNoAeroSim.ApplyExternalCollisionImpulse(groundedNoAeroSim.WorldCenterOfMass, launchImpulse, Vec3.Zero, damageMultiplier: 0.0);
            groundedHighAeroSim.ApplyExternalCollisionImpulse(groundedHighAeroSim.WorldCenterOfMass, launchImpulse, Vec3.Zero, damageMultiplier: 0.0);

            for (int i = 0; i < 60; i++)
            {
                groundedNoAeroSim.Step(coast, Dt);
                groundedHighAeroSim.Step(coast, Dt);
            }

            Assert.False(groundedNoAeroSim.CurrentState.IsAirborne);
            Assert.False(groundedHighAeroSim.CurrentState.IsAirborne);

            double groundedLoadNoAero = TotalNormalLoad(groundedNoAeroSim.CurrentState);
            double groundedLoadHighAero = TotalNormalLoad(groundedHighAeroSim.CurrentState);
            Assert.True(groundedLoadHighAero > groundedLoadNoAero + 5000.0,
                $"Expected grounded aero downforce to add substantial normal load ({groundedLoadHighAero:F1} N vs {groundedLoadNoAero:F1} N).");
        }

        private static double TotalNormalLoad(in VehiclePhysicalState s) =>
            s.FrontLeft.NormalLoadNewton +
            s.FrontRight.NormalLoadNewton +
            s.RearLeft.NormalLoadNewton +
            s.RearRight.NormalLoadNewton;
    }
}
