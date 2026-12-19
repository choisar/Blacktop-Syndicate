using System.Collections.Generic;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Profiles;
using Blacktop.Core.World;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R04 / T3-1: four-district zone registry, surface grip tags, COMPETITIVE/STREET_ACTION switching with hysteresis.</summary>
    public sealed class WorldZoneTransitionTests
    {
        private static Vec3 P(double x, double z) => new Vec3(x, 0.5, z);

        [Fact]
        public void PrototypeDistrict_HasFourZonesWithExpectedBindings()
        {
            WorldZoneLayout layout = WorldZoneLayout.CreatePrototypeDistrict();
            Assert.Equal(4, layout.Zones.Count);

            Assert.Equal(WorldZoneKind.UrbanGrid, layout.FindZoneAt(P(-100, 100))!.Kind);
            Assert.Equal(WorldZoneKind.HighwayInterchange, layout.FindZoneAt(P(100, 100))!.Kind);
            Assert.Equal(WorldZoneKind.PortContainerYard, layout.FindZoneAt(P(-100, -100))!.Kind);
            WorldZoneDefinition circuit = layout.FindZoneAt(P(100, -100))!;
            Assert.Equal(WorldZoneKind.OfficialCircuit, circuit.Kind);
            Assert.Equal(PhysicsProfilePresets.CompetitiveId, circuit.PhysicsProfileId);
            Assert.Equal(SessionType.OfficialRace, circuit.SessionType);
            Assert.False(circuit.Capabilities.AllowNitrous);

            Assert.Null(layout.FindZoneAt(P(1000, 1000)));
            Assert.Equal(0.82, layout.FindZone("zone_port")!.DefaultGrip);
        }

        [Fact]
        public void SurfaceGripTable_MatchesRoadmapPrototypeValues()
        {
            Assert.Equal(1.0, SurfaceGripTable.Resolve(RoadSurfaceKind.Asphalt));
            Assert.Equal(0.82, SurfaceGripTable.Resolve(RoadSurfaceKind.PortConcreteGravel));
            Assert.Equal(0.65, SurfaceGripTable.Resolve(RoadSurfaceKind.Grass));
        }

        [Fact]
        public void DrivingIntoCircuitAndBack_SwitchesProfileExactlyTwice()
        {
            WorldZoneTracker tracker = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            List<ZoneTransition> transitions = new List<ZoneTransition>();

            // Highway (z>0) -> circuit (z<0) -> highway, 1 m steps along x = 100.
            for (double z = 100; z >= -100; z -= 1.0)
                Collect(tracker.Update(P(100, z)), transitions);
            for (double z = -100; z <= 100; z += 1.0)
                Collect(tracker.Update(P(100, z)), transitions);

            Assert.Equal(2, transitions.Count);
            Assert.Equal("zone_highway", transitions[0].FromZoneId);
            Assert.Equal("zone_circuit", transitions[0].ToZoneId);
            Assert.Equal(PhysicsProfilePresets.StreetActionId, transitions[0].FromProfileId);
            Assert.Equal(PhysicsProfilePresets.CompetitiveId, transitions[0].ToProfileId);
            Assert.True(transitions[0].RequiresProfileSwitch);
            Assert.Equal(PhysicsProfilePresets.StreetActionId, transitions[1].ToProfileId);
            Assert.Equal(PhysicsProfilePresets.StreetActionId, tracker.CurrentProfileId);
        }

        [Fact]
        public void BorderJitter_DoesNotCauseRepeatedTransitions()
        {
            WorldZoneTracker tracker = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            List<ZoneTransition> transitions = new List<ZoneTransition>();
            Collect(tracker.Update(P(100, 50)), transitions);
            Collect(tracker.Update(P(100, -10)), transitions); // clearly inside circuit
            for (int i = 0; i < 200; i++)
                Collect(tracker.Update(P(100, (i % 2 == 0) ? 2.0 : -2.0)), transitions); // jitter on the border

            Assert.Single(transitions);
            Assert.Equal("zone_circuit", tracker.CurrentZoneId);
        }

        [Fact]
        public void UrbanToHighway_SameProfileTransitionNeedsNoSwap()
        {
            WorldZoneTracker tracker = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            tracker.Update(P(-100, 100));
            ZoneTransition? t = null;
            for (double x = -100; x <= 100 && t == null; x += 1.0)
                t = tracker.Update(P(x, 100));
            Assert.NotNull(t);
            Assert.Equal("zone_highway", t!.Value.ToZoneId);
            Assert.False(t.Value.RequiresProfileSwitch);
        }

        [Fact]
        public void LeavingAllZones_FallsBackToStreetActionOpenWorld()
        {
            WorldZoneTracker tracker = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            tracker.Update(P(100, -100));
            Assert.Equal(PhysicsProfilePresets.CompetitiveId, tracker.CurrentProfileId);
            ZoneTransition? t = tracker.Update(P(900, -100));
            Assert.NotNull(t);
            Assert.Equal(WorldZoneTracker.OpenWorldFallbackZoneId, t!.Value.ToZoneId);
            Assert.Equal(PhysicsProfilePresets.StreetActionId, t.Value.ToProfileId);
            Assert.True(tracker.CurrentCapabilities.AllowTacticalGadgets);
        }

        private static void Collect(ZoneTransition? t, List<ZoneTransition> list)
        {
            if (t.HasValue)
                list.Add(t.Value);
        }

        [Fact]
        public void RingCircuitDistrict_KeepsWholeRingInCircuitBlock_AndPlacesThreeDistrictsAround()
        {
            WorldZoneLayout layout = WorldZoneLayout.CreateRingCircuitPrototypeDistrict();
            Assert.Equal(4, layout.Zones.Count);

            // Every point of the ring road (r = 197..223 m) and its outer wall (225 m) is in the circuit block.
            for (int deg = 0; deg < 360; deg += 5)
            {
                double rad = deg * System.Math.PI / 180.0;
                foreach (double r in new[] { 197.0, 210.0, 225.0 })
                    Assert.Equal("zone_circuit", layout.FindZoneAt(P(-r * System.Math.Cos(rad), r * System.Math.Sin(rad)))!.ZoneId);
            }

            Assert.Equal(WorldZoneKind.UrbanGrid, layout.FindZoneAt(P(0, 440))!.Kind);
            Assert.Equal(WorldZoneKind.HighwayInterchange, layout.FindZoneAt(P(640, 0))!.Kind);
            Assert.Equal(WorldZoneKind.PortContainerYard, layout.FindZoneAt(P(0, -440))!.Kind);
            Assert.Null(layout.FindZoneAt(P(-400, 0))); // west: open-world fallback
            Assert.Equal(PhysicsProfilePresets.StreetActionId, layout.FallbackProfileId);

            // Leaving the circuit through the north exit swaps COMPETITIVE -> STREET_ACTION exactly once.
            WorldZoneTracker tracker = new WorldZoneTracker(layout);
            Assert.Null(tracker.Update(P(0, 210)));
            int swaps = 0;
            for (double z = 210; z <= 360; z += 1.0)
            {
                ZoneTransition? t = tracker.Update(P(0, z));
                if (t.HasValue && t.Value.RequiresProfileSwitch)
                {
                    swaps++;
                    Assert.Equal(PhysicsProfilePresets.StreetActionId, t.Value.ToProfileId);
                }
            }
            Assert.Equal(1, swaps);
            Assert.Equal("zone_urban", tracker.CurrentZoneId);
        }
    }
}
