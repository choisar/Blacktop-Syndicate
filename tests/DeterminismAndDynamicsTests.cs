using System;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class DeterminismAndDynamicsTests
    {
        private static VehicleSimulation CreateSimulation(
            PhysicsProfile? profile = null,
            SessionCapabilityFlags? flags = null,
            VehicleSetup? customSetup = null,
            IWorldCollisionQuery? customWorld = null)
        {
            VehicleSpec spec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            VehicleSetup setup = customSetup ?? PrototypeVehicleCatalog.CreateBaselineSetup();
            PhysicsProfile activeProfile = profile ?? PhysicsProfilePresets.CreatePrototypeCompetitive();
            SessionCapabilityFlags activeFlags = flags ?? SessionCapabilityFlags.OpenWorldAndHeistDirection;
            IWorldCollisionQuery world = customWorld ?? new AnalyticWorldCollisionQuery(0.0, 1.0);

            // Spawn resting slightly above flat ground (wheel mount Y=-0.10, rest=0.34, radius=0.335 -> ~0.58m spawn height)
            return new VehicleSimulation(
                spec,
                setup,
                activeProfile,
                activeFlags,
                world,
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        private sealed class ConstantPullForceSource : IExternalForceSource
        {
            private readonly Vec3 _worldForce;
            public string SourceId => "test_winch_pull";
            public bool IsActive { get; set; } = true;

            public ConstantPullForceSource(Vec3 worldForce)
            {
                _worldForce = worldForce;
            }

            public bool TryComputeForce(in VehiclePhysicalState state, double fixedDt, out PointForceCommand command)
            {
                command = new PointForceCommand(state.Position, _worldForce);
                return true;
            }
        }

        [Fact]
        public void FixedTimestepSimulation_IsBitwiseDeterministicAcrossRuns()
        {
            VehicleSimulation simA = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive());
            VehicleSimulation simB = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive());
            TelemetryRecorder recA = new TelemetryRecorder();
            TelemetryRecorder recB = new TelemetryRecorder();

            for (int tick = 0; tick < 1440; tick++)
            {
                VehicleInputFrame input = BuildRepeatableManeuverInput(tick);
                simA.Step(input);
                simB.Step(input);
                recA.ObserveStep(simA);
                recB.ObserveStep(simB);
            }

            Assert.Equal(simA.CurrentState.Position, simB.CurrentState.Position);
            Assert.Equal(simA.CurrentState.Orientation, simB.CurrentState.Orientation);
            Assert.Equal(simA.CurrentState.LinearVelocity, simB.CurrentState.LinearVelocity);
            Assert.Equal(simA.CurrentState.Powertrain.EngineRpm, simB.CurrentState.Powertrain.EngineRpm);
            Assert.Equal(simA.CurrentState.RearLeft.SurfaceTemperatureCelsius, simB.CurrentState.RearLeft.SurfaceTemperatureCelsius);
            Assert.Equal(simA.CurrentState.RearLeft.WearNormalized, simB.CurrentState.RearLeft.WearNormalized);

            string jsonA = TelemetryJsonExporter.ToJson(recA.BuildBundle(simA));
            string jsonB = TelemetryJsonExporter.ToJson(recB.BuildBundle(simB));
            Assert.Equal(jsonA, jsonB);
        }

        [Fact]
        public void StaticEquilibrium_SettlesToTotalVehicleWeightWithoutPlanarDrift()
        {
            VehicleSimulation sim = CreateSimulation();
            VehicleInputFrame parked = new VehicleInputFrame(throttle: 0.0, brake: 1.0);

            for (int i = 0; i < 360; i++)
                sim.Step(parked);

            VehiclePhysicalState s = sim.CurrentState;
            double totalNormalLoad =
                s.FrontLeft.NormalLoadNewton +
                s.FrontRight.NormalLoadNewton +
                s.RearLeft.NormalLoadNewton +
                s.RearRight.NormalLoadNewton;
            double expectedWeight = sim.Spec.BaseMassKg * RigidBody6Dof.GravityMps2;

            Assert.True(s.FrontLeft.IsGrounded && s.FrontRight.IsGrounded && s.RearLeft.IsGrounded && s.RearRight.IsGrounded);
            Assert.InRange(totalNormalLoad, expectedWeight * 0.98, expectedWeight * 1.02);
            Assert.True(s.SpeedMetersPerSecond < 0.05, $"Expected stationary settle, got {s.SpeedMetersPerSecond:F4} m/s");
        }

        [Fact]
        public void CausalWeightTransfer_ProducesRearSquatOnAccelerationAndFrontNosediveOnBraking()
        {
            VehicleSimulation sim = CreateSimulation();
            VehicleInputFrame settle = new VehicleInputFrame(brake: 0.5);
            for (int i = 0; i < 240; i++)
                sim.Step(settle);

            double staticFrontLoad = sim.CurrentState.FrontLeft.NormalLoadNewton + sim.CurrentState.FrontRight.NormalLoadNewton;
            double staticRearLoad = sim.CurrentState.RearLeft.NormalLoadNewton + sim.CurrentState.RearRight.NormalLoadNewton;

            // 1. Full-throttle 1.5s RWD launch (~0.58 G traction-limited launch => ~31 km/h at 1.5s, ~0-100 in 4.9s) -> rear squat & nose-up pitch
            VehicleInputFrame launch = new VehicleInputFrame(throttle: 1.0);
            for (int i = 0; i < 180; i++)
                sim.Step(launch);

            double accelRearLoad = sim.CurrentState.RearLeft.NormalLoadNewton + sim.CurrentState.RearRight.NormalLoadNewton;
            Assert.True(sim.CurrentState.SpeedKph > 28.0, $"Expected RWD 1.5s launch > 28 km/h, got {sim.CurrentState.SpeedKph:F1}");
            Assert.True(accelRearLoad > staticRearLoad + 150.0, "Expected rear normal load to increase (squat) under acceleration.");
            Assert.True(sim.CurrentState.Orientation.PitchDegrees > 0.05, "Expected positive nose-up pitch under acceleration.");

            // Bring up to higher speed before hard braking
            for (int i = 0; i < 240; i++)
                sim.Step(launch);

            double speedBeforeBraking = sim.CurrentState.SpeedKph;

            // 2. Hard threshold braking -> front nosedive
            VehicleInputFrame hardBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0);
            for (int i = 0; i < 45; i++)
                sim.Step(hardBrake);

            double brakeFrontLoad = sim.CurrentState.FrontLeft.NormalLoadNewton + sim.CurrentState.FrontRight.NormalLoadNewton;
            Assert.True(sim.CurrentState.SpeedKph < speedBeforeBraking - 10.0);
            Assert.True(brakeFrontLoad > staticFrontLoad + 400.0, "Expected front normal load to spike (nosedive) under hard braking.");
            Assert.True(sim.CurrentState.Orientation.PitchDegrees < -0.1, "Expected negative nose-down pitch under hard braking.");
        }

        [Fact]
        public void NitrousBoost_IncreasesSpeedAndCoolantHeatOnlyWhenAllowedBySessionCapabilities()
        {
            VehicleSimulation simNoNos = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OfficialRaceDirection); // AllowNitrous = false

            VehicleSimulation simWithNos = CreateSimulation(
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.IllegalRaceDirection); // AllowNitrous = true

            // Accelerate into power-limited 3rd gear (~95 km/h) where RWD tires hook up cleanly, then trigger Nitrous pull
            for (int i = 0; i < 540; i++)
            {
                VehicleInputFrame warmup = new VehicleInputFrame(throttle: 0.90, nitrousPressed: false);
                simNoNos.Step(warmup);
                simWithNos.Step(warmup);
            }

            for (int i = 0; i < 480; i++)
            {
                VehicleInputFrame nosRun = new VehicleInputFrame(throttle: 1.0, nitrousPressed: true);
                simNoNos.Step(nosRun);
                simWithNos.Step(nosRun);
            }

            Assert.Equal(simNoNos.Spec.NitrousCapacitySeconds, simNoNos.CurrentState.Powertrain.NitrousRemainingSeconds, 5);
            Assert.True(simWithNos.CurrentState.Powertrain.NitrousRemainingSeconds < simWithNos.Spec.NitrousCapacitySeconds - 2.0);
            Assert.True(simWithNos.CurrentState.SpeedKph > simNoNos.CurrentState.SpeedKph + 8.0,
                $"Expected Nitrous 3rd/4th-gear pull ({simWithNos.CurrentState.SpeedKph:F1} km/h) to outpace non-Nitrous ({simNoNos.CurrentState.SpeedKph:F1} km/h).");
            Assert.True(simWithNos.CurrentState.Powertrain.CoolantTemperatureCelsius >
                        simNoNos.CurrentState.Powertrain.CoolantTemperatureCelsius + 0.5,
                "Expected Nitrous combustion load to causally increase coolant temperature.");
        }

        [Fact]
        public void AntiRollBarBalance_CausallyAltersSteadyCorneringYawResponse()
        {
            VehicleSetup understeerSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
            understeerSetup.FrontAntiRollStiffnessNPerM = 58000.0;
            understeerSetup.RearAntiRollStiffnessNPerM = 2000.0;

            VehicleSetup oversteerSetup = PrototypeVehicleCatalog.CreateBaselineSetup();
            oversteerSetup.FrontAntiRollStiffnessNPerM = 2000.0;
            oversteerSetup.RearAntiRollStiffnessNPerM = 58000.0;

            VehicleSimulation simUnder = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive(), customSetup: understeerSetup);
            VehicleSimulation simOver = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive(), customSetup: oversteerSetup);

            // Accelerate straight to ~80 km/h
            for (int i = 0; i < 420; i++)
            {
                VehicleInputFrame straight = new VehicleInputFrame(throttle: 0.65);
                simUnder.Step(straight);
                simOver.Step(straight);
            }

            // Enter steady constant-steer right-hand corner
            for (int i = 0; i < 240; i++)
            {
                VehicleInputFrame corner = new VehicleInputFrame(throttle: 0.32, steer: 0.38);
                simUnder.Step(corner);
                simOver.Step(corner);
            }

            Assert.True(simOver.CurrentState.Orientation.YawDegrees > simUnder.CurrentState.Orientation.YawDegrees + 2.0,
                $"Expected rear-stiff ARB setup ({simOver.CurrentState.Orientation.YawDegrees:F2} deg) to rotate more than front-stiff ARB setup ({simUnder.CurrentState.Orientation.YawDegrees:F2} deg).");
        }

        [Fact]
        public void ExternalForceHook_AppliesPointForcesOnlyWhenProfileAllowsAttachments()
        {
            ConstantPullForceSource lateralWinch = new ConstantPullForceSource(new Vec3(9500.0, 0.0, 0.0));

            VehicleSimulation simCompetitive = CreateSimulation(PhysicsProfilePresets.CreatePrototypeCompetitive());
            VehicleSimulation simStreetAction = CreateSimulation(PhysicsProfilePresets.CreatePrototypeStreetAction());

            simCompetitive.RegisterExternalForceSource(lateralWinch);
            simStreetAction.RegisterExternalForceSource(lateralWinch);

            for (int i = 0; i < 180; i++)
            {
                VehicleInputFrame neutralCoast = new VehicleInputFrame(throttle: 0.0);
                simCompetitive.Step(neutralCoast);
                simStreetAction.Step(neutralCoast);
            }

            Assert.True(System.Math.Abs(simCompetitive.CurrentState.Position.X) < 0.05,
                "COMPETITIVE profile must ignore external tether forces when AllowExternalForceAttachments is false.");
            Assert.True(simStreetAction.CurrentState.Position.X > 0.35,
                "STREET_ACTION profile must integrate active IExternalForceSource forces.");
        }

        private static VehicleInputFrame BuildRepeatableManeuverInput(int tick)
        {
            if (tick < 120)
                return new VehicleInputFrame(brake: 0.5); // settle
            if (tick < 600)
                return new VehicleInputFrame(throttle: 1.0, nitrousPressed: tick >= 360); // launch + NOS
            if (tick < 780)
                return new VehicleInputFrame(brake: 0.85); // braking zone
            if (tick < 1200)
                return new VehicleInputFrame(throttle: 0.55, steer: 0.45); // sweeping right corner
            return new VehicleInputFrame(throttle: 0.80, steer: -0.35, handbrake: tick < 1260 ? 0.8 : 0.0);
        }
    }
}
