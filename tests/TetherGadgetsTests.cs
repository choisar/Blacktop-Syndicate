using System;
using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class TetherGadgetsTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static VehicleSimulation CreateSimulation(
            PhysicsProfile profile,
            SessionCapabilityFlags capabilities,
            VehicleSetup? setup = null)
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                setup ?? PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile,
                capabilities,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        private static void SettleVehicle(VehicleSimulation sim, int ticks = 240)
        {
            VehicleInputFrame parked = new VehicleInputFrame(throttle: 0.0, brake: 0.8, requestElectronicAssists: false);
            for (int i = 0; i < ticks; i++)
                sim.Step(parked, Dt);
        }

        [Fact]
        public void CompetitiveProfile_IgnoresActiveHarpoonAndWinchExternalForces()
        {
            // Harpoon test: COMPETITIVE vs STREET_ACTION
            VehicleSimulation compHarpoonSim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);
            VehicleSimulation actionHarpoonSim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);

            SettleVehicle(compHarpoonSim);
            SettleVehicle(actionHarpoonSim);

            HarpoonTetherForceSource compHarpoon = new HarpoonTetherForceSource(
                sourceId: "harpoon_comp",
                anchorPointWorld: new Vec3(40.0, 0.58, 0.0),
                tetherRestLengthMeters: 25.0,
                springStiffnessNPerM: 2500.0,
                dampingNSecPerM: 1200.0,
                maxTensionNewton: 24000.0,
                breakForceNewton: 100000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 1.5));

            HarpoonTetherForceSource actionHarpoon = new HarpoonTetherForceSource(
                sourceId: "harpoon_action",
                anchorPointWorld: new Vec3(40.0, 0.58, 0.0),
                tetherRestLengthMeters: 25.0,
                springStiffnessNPerM: 2500.0,
                dampingNSecPerM: 1200.0,
                maxTensionNewton: 24000.0,
                breakForceNewton: 100000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 1.5));

            compHarpoonSim.RegisterExternalForceSource(compHarpoon);
            actionHarpoonSim.RegisterExternalForceSource(actionHarpoon);

            // Winch test: COMPETITIVE vs STREET_ACTION
            VehicleSimulation compWinchSim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection);
            VehicleSimulation actionWinchSim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);

            SettleVehicle(compWinchSim);
            SettleVehicle(actionWinchSim);

            WinchPullForceSource compWinch = new WinchPullForceSource(
                sourceId: "winch_comp",
                targetAnchorWorld: new Vec3(35.0, 0.58, 0.0),
                targetRestLengthMeters: 2.0,
                reelSpeedMetersPerSec: 6.0,
                maxPullForceNewton: 18000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.0));

            WinchPullForceSource actionWinch = new WinchPullForceSource(
                sourceId: "winch_action",
                targetAnchorWorld: new Vec3(35.0, 0.58, 0.0),
                targetRestLengthMeters: 2.0,
                reelSpeedMetersPerSec: 6.0,
                maxPullForceNewton: 18000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.0));

            compWinchSim.RegisterExternalForceSource(compWinch);
            actionWinchSim.RegisterExternalForceSource(actionWinch);

            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 180; i++)
            {
                compHarpoonSim.Step(coast, Dt);
                actionHarpoonSim.Step(coast, Dt);
                compWinchSim.Step(coast, Dt);
                actionWinchSim.Step(coast, Dt);
            }

            Assert.False(compHarpoonSim.ActiveProfile.AllowExternalForceAttachments);
            Assert.True(actionHarpoonSim.ActiveProfile.AllowExternalForceAttachments);

            Assert.True(System.Math.Abs(compHarpoonSim.CurrentState.Position.X) < 0.05,
                $"COMPETITIVE must ignore HarpoonTetherForceSource, got X={compHarpoonSim.CurrentState.Position.X:F4}");
            Assert.True(actionHarpoonSim.CurrentState.Position.X > 1.5,
                $"STREET_ACTION must pull vehicle toward harpoon anchor, got X={actionHarpoonSim.CurrentState.Position.X:F4}");

            Assert.True(System.Math.Abs(compWinchSim.CurrentState.Position.X) < 0.05,
                $"COMPETITIVE must ignore WinchPullForceSource, got X={compWinchSim.CurrentState.Position.X:F4}");
            Assert.True(actionWinchSim.CurrentState.Position.X > 1.0,
                $"STREET_ACTION must reel vehicle toward winch anchor, got X={actionWinchSim.CurrentState.Position.X:F4}");
        }

        [Fact]
        public void HarpoonTether_ObeysSlack_AndPullsVehicleCausallyWithAttachmentTorque()
        {
            VehicleSimulation simSlack = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);
            VehicleSimulation simBaseline = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);

            SettleVehicle(simSlack);
            SettleVehicle(simBaseline);

            // Anchor within TetherRestLengthMeters (distance = 8.0 <= 12.0) -> slack!
            HarpoonTetherForceSource slackTether = new HarpoonTetherForceSource(
                sourceId: "slack_tether",
                anchorPointWorld: new Vec3(8.0, 0.58, 0.0),
                tetherRestLengthMeters: 12.0,
                springStiffnessNPerM: 15000.0,
                dampingNSecPerM: 1200.0,
                maxTensionNewton: 24000.0,
                breakForceNewton: 40000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.0));

            Assert.False(slackTether.TryComputeForce(simSlack.CurrentState, Dt, out _));

            simSlack.RegisterExternalForceSource(slackTether);
            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);
            for (int i = 0; i < 120; i++)
            {
                simSlack.Step(coast, Dt);
                simBaseline.Step(coast, Dt);
            }

            Assert.Equal(simBaseline.CurrentState.Position, simSlack.CurrentState.Position);

            // Now pull taut from front-right anchor beyond rest length -> lateral pull + causal yaw torque
            VehicleSimulation simTaut = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);
            SettleVehicle(simTaut);

            HarpoonTetherForceSource tautTether = new HarpoonTetherForceSource(
                PrototypeGadgetCatalog.CreatePrototypeHarpoonTether(),
                anchorPointWorld: new Vec3(24.0, 0.58, 2.0),
                tetherRestLengthMeters: 18.0,
                springStiffnessNPerM: 4500.0);
            tautTether.LocalAttachmentOffset = new Vec3(0.0, 0.15, 2.1);

            simTaut.RegisterExternalForceSource(tautTether);
            for (int i = 0; i < 180; i++)
                simTaut.Step(coast, Dt);

            Assert.True(simTaut.CurrentState.Position.X > 1.5,
                $"Expected taut harpoon to pull vehicle along +X, got X={simTaut.CurrentState.Position.X:F3}");
            Assert.True(simTaut.CurrentState.LinearVelocity.X > 1.0,
                $"Expected taut harpoon to accelerate vehicle along +X, got Vx={simTaut.CurrentState.LinearVelocity.X:F3}");
            Assert.True(simTaut.CurrentState.Orientation.YawDegrees > 5.0,
                $"Expected front-bumper attachment offset to yaw nose toward +X anchor, got yaw={simTaut.CurrentState.Orientation.YawDegrees:F2} deg");
        }

        [Fact]
        public void HarpoonTether_AppliesDirectionalVelocityDamping_AndClampsAtMaxTensionNewton()
        {
            HarpoonTetherForceSource tether = new HarpoonTetherForceSource(
                sourceId: "clamp_test",
                anchorPointWorld: new Vec3(0.0, 0.58, 30.0),
                tetherRestLengthMeters: 10.0,
                springStiffnessNPerM: 2000.0,
                dampingNSecPerM: 500.0,
                maxTensionNewton: 15000.0,
                breakForceNewton: 100000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.0));

            // Stationary vehicle: attachWorld = (0, 0.58, 2.0), distance = 28.0, stretch = 18.0, raw = 36,000 -> clamped to 15,000
            VehiclePhysicalState stationary = CreateSyntheticState(new Vec3(0.0, 0.58, 0.0), Vec3.Zero);
            Assert.True(tether.TryComputeForce(stationary, Dt, out PointForceCommand stationaryCmd));
            Assert.False(tether.IsBroken);
            Assert.True(tether.IsActive);
            Assert.Equal(new Vec3(0.0, 0.58, 2.0), stationaryCmd.WorldApplicationPoint);
            Assert.InRange(stationaryCmd.WorldForceNewton.Length, 14999.99, 15000.01);
            Assert.True(stationaryCmd.WorldForceNewton.Z > 0.0);

            // Moderate stretch without hitting clamp: distance = 12.0, stretch = 2.0 -> spring = 4000 N
            tether.AnchorPointWorld = new Vec3(0.0, 0.58, 14.0);
            Assert.True(tether.TryComputeForce(stationary, Dt, out PointForceCommand midCmd));
            Assert.InRange(midCmd.WorldForceNewton.Z, 3999.9, 4000.1);

            // Moving away from anchor (-Z) increases tension via along-tether damping
            VehiclePhysicalState pullingAway = CreateSyntheticState(new Vec3(0.0, 0.58, 0.0), new Vec3(0.0, 0.0, -4.0));
            Assert.True(tether.TryComputeForce(pullingAway, Dt, out PointForceCommand awayCmd));
            Assert.InRange(awayCmd.WorldForceNewton.Z, 5999.9, 6000.1); // 4000 + 500*4

            // Moving toward anchor (+Z) reduces tension via along-tether damping
            VehiclePhysicalState movingToward = CreateSyntheticState(new Vec3(0.0, 0.58, 0.0), new Vec3(0.0, 0.0, 4.0));
            Assert.True(tether.TryComputeForce(movingToward, Dt, out PointForceCommand towardCmd));
            Assert.InRange(towardCmd.WorldForceNewton.Z, 1999.9, 2000.1); // 4000 - 500*4

            // Moving fast enough toward anchor unloads cable -> zero force (cable cannot push)
            VehiclePhysicalState rushingIn = CreateSyntheticState(new Vec3(0.0, 0.58, 0.0), new Vec3(0.0, 0.0, 12.0));
            Assert.False(tether.TryComputeForce(rushingIn, Dt, out _));
        }

        [Fact]
        public void HarpoonTether_SnapsAndDeactivatesWhenExceedingBreakForceNewton()
        {
            VehicleSimulation sim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);
            SettleVehicle(sim);

            // Anchor behind the car; car drives forward (+Z) until tension exceeds BreakForceNewton
            HarpoonTetherForceSource tether = new HarpoonTetherForceSource(
                sourceId: "snap_tether",
                anchorPointWorld: new Vec3(0.0, 0.58, 0.0),
                tetherRestLengthMeters: 8.0,
                springStiffnessNPerM: 12000.0,
                dampingNSecPerM: 1500.0,
                maxTensionNewton: 22000.0,
                breakForceNewton: 32000.0,
                localAttachmentOffset: new Vec3(0.0, 0.10, -2.0));

            sim.RegisterExternalForceSource(tether);

            int snapTick = -1;
            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            for (int tick = 0; tick < 120 * 6; tick++)
            {
                sim.Step(wot, Dt);
                if (tether.IsBroken && snapTick < 0)
                {
                    snapTick = tick;
                    break;
                }
            }

            Assert.True(snapTick > 0, "Expected high-speed forward pull to exceed BreakForceNewton and snap tether.");
            Assert.True(tether.IsBroken);
            Assert.False(tether.IsActive);
            Assert.False(tether.TryComputeForce(sim.CurrentState, Dt, out _));

            // Vehicle accelerates freely after snap
            double speedAtSnap = sim.CurrentState.SpeedKph;
            for (int i = 0; i < 120; i++)
                sim.Step(wot, Dt);
            Assert.True(sim.CurrentState.SpeedKph > speedAtSnap + 15.0,
                "Expected vehicle to accelerate unimpeded after tether snaps.");
        }

        [Fact]
        public void WinchPullForceSource_ReelsTowardTargetRestLength_ClampsMaxPullForce_AndStopsAtTarget()
        {
            VehicleSimulation sim = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection);
            SettleVehicle(sim);

            // Direct clamp check on WinchPullForceSource
            WinchPullForceSource clampCheck = new WinchPullForceSource(
                sourceId: "winch_clamp",
                targetAnchorWorld: new Vec3(0.0, 0.58, 30.0),
                targetRestLengthMeters: 2.0,
                reelSpeedMetersPerSec: 5.0,
                maxPullForceNewton: 9000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.2),
                springStiffnessNPerM: 25000.0,
                dampingNSecPerM: 2000.0,
                initialCableLengthMeters: 15.0);

            Assert.True(clampCheck.TryComputeForce(sim.CurrentState, Dt, out PointForceCommand clampedCmd));
            Vec3 expectedAttach = sim.CurrentState.Position + sim.CurrentState.Orientation.Rotate(clampCheck.LocalAttachmentOffset);
            Assert.InRange((clampedCmd.WorldApplicationPoint - expectedAttach).Length, 0.0, 1e-6);
            Assert.InRange(clampedCmd.WorldForceNewton.Length, 8999.99, 9000.01);

            // Verify rotated orientation rotates LocalAttachmentOffset into world coordinates
            VehiclePhysicalState yawedState = CreateSyntheticState(
                new Vec3(0.0, 0.58, 0.0),
                Vec3.Zero,
                Quat.FromYawRadians(System.Math.PI * 0.5));
            Assert.True(clampCheck.TryComputeForce(yawedState, Dt, out PointForceCommand yawedCmd));
            Vec3 expectedYawedAttach = yawedState.Position + yawedState.Orientation.Rotate(clampCheck.LocalAttachmentOffset);
            Assert.InRange((yawedCmd.WorldApplicationPoint - expectedYawedAttach).Length, 0.0, 1e-6);

            // Slack / target-reached check: anchor inside TargetRestLengthMeters -> returns false
            WinchPullForceSource reachedWinch = new WinchPullForceSource(
                sourceId: "winch_reached",
                targetAnchorWorld: new Vec3(0.0, 0.58, 3.5),
                targetRestLengthMeters: 2.0,
                reelSpeedMetersPerSec: 4.0,
                maxPullForceNewton: 14000.0,
                localAttachmentOffset: new Vec3(0.0, 0.0, 2.2));
            Assert.False(reachedWinch.TryComputeForce(sim.CurrentState, Dt, out _));

            // Active reel-in pull test in STREET_ACTION
            WinchPullForceSource activeWinch = new WinchPullForceSource(
                PrototypeGadgetCatalog.CreatePrototypeFrontWinch(),
                targetAnchorWorld: new Vec3(0.0, 0.58, 22.0),
                targetRestLengthMeters: 3.0,
                reelSpeedMetersPerSec: 6.0);

            sim.RegisterExternalForceSource(activeWinch);

            double initialRestLen = double.NaN;
            double maxForceObserved = 0.0;
            VehicleInputFrame coast = new VehicleInputFrame(throttle: 0.0, brake: 0.0, requestElectronicAssists: false);

            for (int i = 0; i < 120 * 5; i++)
            {
                sim.Step(coast, Dt);
                if (i == 0)
                    initialRestLen = activeWinch.CurrentRestLengthMeters;
                maxForceObserved = System.Math.Max(maxForceObserved, activeWinch.LastAppliedPullForceNewton);
            }

            Assert.True(activeWinch.CurrentRestLengthMeters < initialRestLen,
                $"Expected winch cable rest length to reel in ({initialRestLen:F2} -> {activeWinch.CurrentRestLengthMeters:F2}).");
            Assert.True(activeWinch.CurrentRestLengthMeters >= activeWinch.TargetRestLengthMeters - 1e-6);
            Assert.True(maxForceObserved > 1000.0 && maxForceObserved <= activeWinch.MaxPullForceNewton + 1e-6,
                $"Expected winch pull force in (1000, {activeWinch.MaxPullForceNewton}], got {maxForceObserved:F1} N.");
            Assert.True(sim.CurrentState.Position.Z > 10.0,
                $"Expected winch to pull vehicle toward Z=22 anchor, got Z={sim.CurrentState.Position.Z:F2}");
        }

        [Fact]
        public void GadgetLoadoutComposer_ObeysSessionCapabilityFlags_AndComputesMassWeightedComOffset()
        {
            VehicleSetup baseSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
            baseSetup.AdditionalMountedMassKg = 99.0;
            baseSetup.AdditionalMassLocalOffset = new Vec3(1.0, 2.0, 3.0);

            IReadOnlyList<MountedGadgetSpec> loadout = new[]
            {
                new MountedGadgetSpec("bumper", "Bumper", TacticalGadgetKind.RammingBumper, 80.0, new Vec3(0.0, -0.10, 2.20)),
                new MountedGadgetSpec("winch", "Winch", TacticalGadgetKind.Winch, 40.0, new Vec3(0.0, 0.20, 1.60), 18000.0, 32000.0),
                new MountedGadgetSpec("emp", "EMP", TacticalGadgetKind.EmpEmitter, 40.0, new Vec3(0.0, 0.30, -1.40))
            };

            // OfficialRaceDirection & IllegalRaceDirection disallow tactical gadgets -> unmounted clone
            VehicleSetup officialSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, loadout, SessionCapabilityFlags.OfficialRaceDirection);
            VehicleSetup illegalSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, loadout, SessionCapabilityFlags.IllegalRaceDirection);
            VehicleSetup emptyOpenSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, Array.Empty<MountedGadgetSpec>(), SessionCapabilityFlags.OpenWorldAndHeistDirection);

            Assert.Equal(0.0, officialSetup.AdditionalMountedMassKg, 8);
            Assert.Equal(Vec3.Zero, officialSetup.AdditionalMassLocalOffset);
            Assert.Equal(0.0, illegalSetup.AdditionalMountedMassKg, 8);
            Assert.Equal(Vec3.Zero, illegalSetup.AdditionalMassLocalOffset);
            Assert.Equal(0.0, emptyOpenSetup.AdditionalMountedMassKg, 8);
            Assert.Equal(Vec3.Zero, emptyOpenSetup.AdditionalMassLocalOffset);

            // Base setup must remain unmutated (cloned)
            Assert.Equal(99.0, baseSetup.AdditionalMountedMassKg, 8);

            // OpenWorldAndHeistDirection mounts loadout with summed mass & mass-weighted local offset
            VehicleSetup heistSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, loadout, SessionCapabilityFlags.OpenWorldAndHeistDirection);

            // Total mass = 80 + 40 + 40 = 160 kg
            // Weighted Y = (80*(-0.10) + 40*(0.20) + 40*(0.30)) / 160 = (-8 + 8 + 12) / 160 = 0.075
            // Weighted Z = (80*(2.20) + 40*(1.60) + 40*(-1.40)) / 160 = (176 + 64 - 56) / 160 = 1.15
            Assert.Equal(160.0, heistSetup.AdditionalMountedMassKg, 8);
            Assert.InRange(heistSetup.AdditionalMassLocalOffset.X, -1e-9, 1e-9);
            Assert.InRange(heistSetup.AdditionalMassLocalOffset.Y, 0.075 - 1e-9, 0.075 + 1e-9);
            Assert.InRange(heistSetup.AdditionalMassLocalOffset.Z, 1.15 - 1e-9, 1.15 + 1e-9);
        }

        [Fact]
        public void MountedGadgetLoadout_CausallyIncreasesCurbMass_ShiftsCom_SlowsZeroTo100_AndAltersPitchDynamics()
        {
            VehicleSetup baseSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
            IReadOnlyList<MountedGadgetSpec> frontHeavyLoadout = new[]
            {
                new MountedGadgetSpec("heavy_ram", "Heavy Ramming Bumper", TacticalGadgetKind.RammingBumper, 110.0, new Vec3(0.0, 0.15, 2.25)),
                new MountedGadgetSpec("heavy_winch", "Heavy Front Winch", TacticalGadgetKind.Winch, 65.0, new Vec3(0.0, 0.15, 1.95), 20000.0, 34000.0)
            };
            IReadOnlyList<MountedGadgetSpec> rearHeavyLoadout = new[]
            {
                new MountedGadgetSpec("rear_rig", "Rear Tactical Rig", TacticalGadgetKind.HarpoonTether, 175.0, new Vec3(0.0, 0.25, -2.05), 24000.0, 38000.0)
            };

            // Same STREET_ACTION profile so only gadget mass & CG shift differ
            PhysicsProfile streetProfile = PhysicsProfilePresets.CreatePrototypeStreetAction();
            VehicleSetup unmountedSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, frontHeavyLoadout, SessionCapabilityFlags.IllegalRaceDirection);
            VehicleSetup frontMountedSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, frontHeavyLoadout, SessionCapabilityFlags.OpenWorldAndHeistDirection);
            VehicleSetup rearMountedSetup = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                baseSetup, rearHeavyLoadout, SessionCapabilityFlags.OpenWorldAndHeistDirection);

            VehicleSimulation simUnmounted = CreateSimulation(streetProfile, SessionCapabilityFlags.IllegalRaceDirection, unmountedSetup);
            VehicleSimulation simFrontHeavy = CreateSimulation(streetProfile, SessionCapabilityFlags.OpenWorldAndHeistDirection, frontMountedSetup);
            VehicleSimulation simRearHeavy = CreateSimulation(streetProfile, SessionCapabilityFlags.OpenWorldAndHeistDirection, rearMountedSetup);

            SettleVehicle(simUnmounted, 360);
            SettleVehicle(simFrontHeavy, 360);
            SettleVehicle(simRearHeavy, 360);

            // 1. Causal curb mass increase in ObservableSetupSnapshot & static tire normal loads
            var recUnmounted = new TelemetryRecorder();
            var recFront = new TelemetryRecorder();
            recUnmounted.ObserveStep(simUnmounted);
            recFront.ObserveStep(simFrontHeavy);
            double unmountedCurbMass = recUnmounted.BuildBundle(simUnmounted).Setup.TotalCurbMassKg;
            double frontMountedCurbMass = recFront.BuildBundle(simFrontHeavy).Setup.TotalCurbMassKg;
            Assert.Equal(1420.0, unmountedCurbMass, 3);
            Assert.Equal(1595.0, frontMountedCurbMass, 3);

            double unmountedStaticWeightN = TotalNormalLoad(simUnmounted.CurrentState);
            double frontMountedStaticWeightN = TotalNormalLoad(simFrontHeavy.CurrentState);
            double expectedAddedWeightN = 175.0 * RigidBody6Dof.GravityMps2;
            Assert.InRange(frontMountedStaticWeightN - unmountedStaticWeightN, expectedAddedWeightN * 0.96, expectedAddedWeightN * 1.04);

            // 2. Causal CoM shift alters front/rear axle weight distribution & static pitch angle
            double unmountedFrontRatio = FrontAxleLoadRatio(simUnmounted.CurrentState);
            double frontHeavyFrontRatio = FrontAxleLoadRatio(simFrontHeavy.CurrentState);
            double rearHeavyFrontRatio = FrontAxleLoadRatio(simRearHeavy.CurrentState);

            Assert.True(frontHeavyFrontRatio > unmountedFrontRatio + 0.02,
                $"Expected front-mounted gadgets to shift weight forward: front={frontHeavyFrontRatio:F4} > base={unmountedFrontRatio:F4}");
            Assert.True(rearHeavyFrontRatio < unmountedFrontRatio - 0.02,
                $"Expected rear-mounted gadgets to shift weight rearward: rear={rearHeavyFrontRatio:F4} < base={unmountedFrontRatio:F4}");

            double unmountedStaticPitch = simUnmounted.CurrentState.Orientation.PitchDegrees;
            double frontStaticPitch = simFrontHeavy.CurrentState.Orientation.PitchDegrees;
            double rearStaticPitch = simRearHeavy.CurrentState.Orientation.PitchDegrees;
            Assert.True(frontStaticPitch < unmountedStaticPitch - 0.05,
                $"Expected front-heavy gadgets to pitch nose down vs unmounted: {frontStaticPitch:F3} < {unmountedStaticPitch:F3}");
            Assert.True(rearStaticPitch > unmountedStaticPitch + 0.05,
                $"Expected rear-heavy gadgets to pitch nose up vs unmounted: {rearStaticPitch:F3} > {unmountedStaticPitch:F3}");

            // 3. Causal 0-100 km/h slowdown & launch pitch difference under full-throttle launch
            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            double time100Unmounted = -1.0;
            double time100FrontMounted = -1.0;
            double speedAt4sUnmounted = 0.0;
            double speedAt4sFrontMounted = 0.0;
            double peakLaunchPitchUnmounted = double.MinValue;
            double peakLaunchPitchFrontMounted = double.MinValue;

            for (int tick = 0; tick < 120 * 10; tick++)
            {
                VehiclePhysicalState su = simUnmounted.Step(wot, Dt);
                VehiclePhysicalState sf = simFrontHeavy.Step(wot, Dt);

                peakLaunchPitchUnmounted = System.Math.Max(peakLaunchPitchUnmounted, su.Orientation.PitchDegrees);
                peakLaunchPitchFrontMounted = System.Math.Max(peakLaunchPitchFrontMounted, sf.Orientation.PitchDegrees);

                if (tick == 479) // t = 4.0 s
                {
                    speedAt4sUnmounted = su.SpeedKph;
                    speedAt4sFrontMounted = sf.SpeedKph;
                }

                if (time100Unmounted < 0.0 && su.SpeedKph >= 100.0)
                    time100Unmounted = (tick + 1) * Dt;
                if (time100FrontMounted < 0.0 && sf.SpeedKph >= 100.0)
                    time100FrontMounted = (tick + 1) * Dt;
            }

            Assert.True(time100Unmounted > 0.0 && time100FrontMounted > 0.0,
                $"Both cars must reach 100 km/h within 10s (unmounted={time100Unmounted:F2}s, mounted={time100FrontMounted:F2}s).");
            Assert.True(time100FrontMounted > time100Unmounted + 0.15,
                $"Expected heavy mounted gadgets to slow 0-100 km/h: mounted={time100FrontMounted:F3}s > unmounted={time100Unmounted:F3}s.");
            Assert.True(speedAt4sFrontMounted < speedAt4sUnmounted - 2.0,
                $"Expected slower 4.0s speed with gadgets: mounted={speedAt4sFrontMounted:F2} < unmounted={speedAt4sUnmounted:F2} km/h.");
            Assert.True(peakLaunchPitchFrontMounted < peakLaunchPitchUnmounted - 0.10,
                $"Expected front-mounted gadget mass/CG shift to alter launch squat pitch: mounted={peakLaunchPitchFrontMounted:F3} < unmounted={peakLaunchPitchUnmounted:F3} deg.");
        }

        private static double TotalNormalLoad(in VehiclePhysicalState s) =>
            s.FrontLeft.NormalLoadNewton +
            s.FrontRight.NormalLoadNewton +
            s.RearLeft.NormalLoadNewton +
            s.RearRight.NormalLoadNewton;

        private static double FrontAxleLoadRatio(in VehiclePhysicalState s)
        {
            double front = s.FrontLeft.NormalLoadNewton + s.FrontRight.NormalLoadNewton;
            double total = TotalNormalLoad(s);
            return total > 1e-6 ? front / total : 0.0;
        }

        private static VehiclePhysicalState CreateSyntheticState(in Vec3 position, in Vec3 linearVelocity, in Quat? orientation = null) =>
            new VehiclePhysicalState(
                tick: 1,
                elapsedSeconds: Dt,
                cumulativeDistanceMeters: 0.0,
                position: position,
                orientation: orientation ?? Quat.Identity,
                linearVelocity: linearVelocity,
                angularVelocity: Vec3.Zero,
                speedMps: linearVelocity.Length,
                forwardSpeedMps: linearVelocity.Z,
                lateralSpeedMps: linearVelocity.X,
                longitudinalG: 0.0,
                lateralG: 0.0,
                yawRateDegPerSec: 0.0,
                powertrain: PowertrainState.CreateInitial(PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec()),
                fl: WheelDynamicState.CreateInitial(),
                fr: WheelDynamicState.CreateInitial(),
                rl: WheelDynamicState.CreateInitial(),
                rr: WheelDynamicState.CreateInitial(),
                cumulativeStructuralDamageNormalized: 0.0,
                frontTireSlipIntensity: 0.0,
                rearTireSlipIntensity: 0.0);
    }
}
