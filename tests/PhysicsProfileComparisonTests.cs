using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class PhysicsProfileComparisonTests
    {
        private static VehicleSimulation CreateSim(PhysicsProfile profile)
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile,
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        [Fact]
        public void CompetitiveVsStreetAction_DemonstratesDistinctThermalWearAndStabilityBehaviorOnSameVehicle()
        {
            VehicleSimulation simComp = CreateSim(PhysicsProfilePresets.CreatePrototypeCompetitive());
            VehicleSimulation simAction = CreateSim(PhysicsProfilePresets.CreatePrototypeStreetAction());

            // Settle & bring both cars to ~52 km/h in manual 2nd gear (high RWD torque multiplication)
            for (int i = 0; i < 120; i++)
            {
                VehicleInputFrame settle = new VehicleInputFrame(brake: 0.4, autoShiftAssist: false);
                simComp.Step(settle);
                simAction.Step(settle);
            }

            for (int i = 0; i < 220; i++)
            {
                int shift = (i == 160) ? 1 : 0; // shift 1st -> 2nd
                VehicleInputFrame build = new VehicleInputFrame(
                    throttle: 0.75,
                    manualShiftDelta: shift,
                    autoShiftAssist: false,
                    requestElectronicAssists: false);
                simComp.Step(build);
                simAction.Step(build);
            }

            // Aggressive 2nd-gear power-oversteer provocation: front tires near peak bite (steer=0.30) + sudden WOT & Nitrous
            double maxSideslipDegComp = 0.0;
            double maxSideslipDegAction = 0.0;

            for (int i = 0; i < 360; i++)
            {
                VehicleInputFrame aggressiveCorner = new VehicleInputFrame(
                    throttle: 1.0,
                    steer: 0.30,
                    autoShiftAssist: false,
                    nitrousPressed: true,
                    requestElectronicAssists: false);

                VehiclePhysicalState sc = simComp.Step(aggressiveCorner);
                VehiclePhysicalState sa = simAction.Step(aggressiveCorner);

                if (sc.ForwardSpeedMps > 5.0)
                {
                    double betaComp = System.Math.Abs(System.Math.Atan2(sc.LateralSpeedMps, sc.ForwardSpeedMps) * MathUtil.Rad2Deg);
                    if (betaComp > maxSideslipDegComp) maxSideslipDegComp = betaComp;
                }

                if (sa.ForwardSpeedMps > 5.0)
                {
                    double betaAction = System.Math.Abs(System.Math.Atan2(sa.LateralSpeedMps, sa.ForwardSpeedMps) * MathUtil.Rad2Deg);
                    if (betaAction > maxSideslipDegAction) maxSideslipDegAction = betaAction;
                }
            }

            // 1. COMPETITIVE accumulates tire wear and significantly higher tire surface heat
            double compRearWear = simComp.CurrentState.RearLeft.WearNormalized + simComp.CurrentState.RearRight.WearNormalized;
            double actionRearWear = simAction.CurrentState.RearLeft.WearNormalized + simAction.CurrentState.RearRight.WearNormalized;
            Assert.True(compRearWear > 0.0, "COMPETITIVE profile must simulate tire wear.");
            Assert.Equal(0.0, actionRearWear, 8);

            double compMaxRearTemp = System.Math.Max(
                simComp.CurrentState.RearLeft.SurfaceTemperatureCelsius,
                simComp.CurrentState.RearRight.SurfaceTemperatureCelsius);
            double actionMaxRearTemp = System.Math.Max(
                simAction.CurrentState.RearLeft.SurfaceTemperatureCelsius,
                simAction.CurrentState.RearRight.SurfaceTemperatureCelsius);
            Assert.True(compMaxRearTemp > actionMaxRearTemp + 5.0,
                $"Expected COMPETITIVE rear tire temp ({compMaxRearTemp:F1} C) > STREET_ACTION ({actionMaxRearTemp:F1} C).");

            // 2. STREET_ACTION maintains higher cornering speed / more controlled sideslip under identical violent input
            Assert.True(maxSideslipDegComp > maxSideslipDegAction,
                $"Expected COMPETITIVE peak sideslip ({maxSideslipDegComp:F2} deg) to exceed STREET_ACTION ({maxSideslipDegAction:F2} deg).");
        }

        [Fact]
        public void LiveSwitchPhysicsProfile_PreservesKinematicContinuityWithoutNaNOrVelocityJumps()
        {
            VehicleSimulation sim = CreateSim(PhysicsProfilePresets.CreatePrototypeCompetitive());

            for (int i = 0; i < 420; i++)
                sim.Step(new VehicleInputFrame(throttle: 0.9, steer: i > 300 ? 0.35 : 0.0));

            VehiclePhysicalState beforeSwitch = sim.CurrentState;
            sim.SwitchPhysicsProfile(PhysicsProfilePresets.CreatePrototypeStreetAction());
            VehiclePhysicalState afterOneTick = sim.Step(new VehicleInputFrame(throttle: 0.9, steer: 0.35));

            Assert.Equal(PhysicsProfilePresets.StreetActionId, sim.ActiveProfile.ProfileId);
            Assert.False(double.IsNaN(afterOneTick.Position.X) || double.IsNaN(afterOneTick.Position.Y) || double.IsNaN(afterOneTick.Position.Z));
            Assert.False(double.IsNaN(afterOneTick.SpeedKph));

            double posDelta = (afterOneTick.Position - beforeSwitch.Position).Length;
            double speedDeltaKph = System.Math.Abs(afterOneTick.SpeedKph - beforeSwitch.SpeedKph);

            Assert.True(posDelta < 1.0, $"Expected smooth 1-tick displacement, got {posDelta:F4} m.");
            Assert.True(speedDeltaKph < 3.0, $"Expected continuous speed across profile switch, got delta {speedDeltaKph:F3} km/h.");
        }
    }
}
