using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.World;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>U-05: lane projection, lane-following AI input, and district lanes matching the ring-circuit layout.</summary>
    public sealed class CivilianLaneFollowTests
    {
        [Fact]
        public void ProjectArc_ReturnsClosestPointArc()
        {
            TrafficLane lane = TrafficLane.CreateRectangleLoop("t", 0, 100, 0, 50, 10);
            // Loop order: (0,0) -> (0,50) -> (100,50) -> (100,0)
            Assert.Equal(20.0, lane.ProjectArc(new Vec3(-3, 0, 20)), 6);
            Assert.Equal(50.0 + 30.0, lane.ProjectArc(new Vec3(30, 0, 55)), 6);
            Assert.Equal(50.0 + 100.0 + 10.0, lane.ProjectArc(new Vec3(104, 0, 40)), 6);
        }

        [Fact]
        public void LaneFollow_KeepsCoreVehicleOnRectangleLoopThroughCorners()
        {
            TrafficLane lane = TrafficLane.CreateRectangleLoop("t", -60, 60, -100, 100, 11.0);
            VehicleSimulation sim = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateCompactFwdEntryCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(-60.0, 0.58, -100.0),
                Quat.Identity);

            double maxDeviation = 0.0;
            const double dt = 0.01;
            for (int i = 0; i < 6000; i++) // 60 s
            {
                VehicleInputFrame input = AiVehicleDriverController.ComputeLaneFollowInput(sim.CurrentState, lane, 11.0 * 3.6);
                sim.Step(in input, dt);
                if (i > 200)
                {
                    Vec3 p = sim.CurrentState.Position;
                    Vec3 onLane = lane.PositionAt(lane.ProjectArc(p), out _);
                    double dev = new Vec3(p.X - onLane.X, 0.0, p.Z - onLane.Z).Length;
                    if (dev > maxDeviation) maxDeviation = dev;
                }
            }

            Assert.True(sim.CurrentState.CumulativeDistanceMeters > 400.0, $"distance {sim.CurrentState.CumulativeDistanceMeters:F0} m");
            Assert.True(maxDeviation < 8.0, $"max lane deviation {maxDeviation:F2} m");
        }

        [Fact]
        public void DistrictLanes_StayInsideTheirDistrictsAndAvoidTheCircuit()
        {
            WorldZoneLayout layout = WorldZoneLayout.CreateRingCircuitPrototypeDistrict();
            foreach (TrafficLane lane in PrototypeCivilianLanes.CreateRingCircuitDistrictLanes())
            {
                string? zoneId = null;
                for (double s = 0; s < lane.LengthMeters; s += 5.0)
                {
                    Vec3 p = lane.PositionAt(s, out _);
                    WorldZoneDefinition? z = layout.FindZoneAt(p);
                    Assert.NotNull(z);
                    Assert.NotEqual("zone_circuit", z!.ZoneId);
                    zoneId ??= z.ZoneId;
                    Assert.Equal(zoneId, z.ZoneId);
                }
            }
        }
    }
}
