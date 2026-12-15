using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R06 / T3-5: notoriety tiers, tactic sets, spike strip puncture -> grip loss -> wheel detachment.</summary>
    public sealed class PoliceTacticsAndSpikeStripTests
    {
        private static VehicleSimulation NewSim() =>
            new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);

        [Fact]
        public void NotorietyTiers_HaveMonotonicUnitsSpeedAndTactics()
        {
            PoliceTacticsPlanner planner = new PoliceTacticsPlanner();
            Assert.Equal(1, planner.ResolveTier(0.0));
            Assert.Equal(1, planner.ResolveTier(39.9));
            Assert.Equal(2, planner.ResolveTier(40.0));
            Assert.Equal(3, planner.ResolveTier(100.0));

            PoliceResponseTier t1 = planner.ResolveResponse(0), t2 = planner.ResolveResponse(50), t3 = planner.ResolveResponse(150);
            Assert.True(t1.MaxUnitsPerEncounter < t2.MaxUnitsPerEncounter && t2.MaxUnitsPerEncounter < t3.MaxUnitsPerEncounter);
            Assert.True(t1.PursuitMaxSpeedKph < t2.PursuitMaxSpeedKph && t2.PursuitMaxSpeedKph < t3.PursuitMaxSpeedKph);
            Assert.False(t1.Allows(PoliceTactic.SpikeStrip));
            Assert.True(t2.Allows(PoliceTactic.SpikeStrip | PoliceTactic.Roadblock));
            Assert.False(t2.Allows(PoliceTactic.PitManeuver));
            Assert.True(t3.Allows(PoliceTactic.PitManeuver));
            Assert.Equal(t2.AllowedTactics, t2.AllowedTactics & t3.AllowedTactics); // tier 3 is a superset
        }

        [Fact]
        public void EncounterResponse_UsesHighestNotorietyAndFeedsExistingAllocation()
        {
            PoliceTacticsPlanner planner = new PoliceTacticsPlanner();
            List<PursuitTargetSnapshot> targets = new List<PursuitTargetSnapshot>
            {
                new PursuitTargetSnapshot("a", 10.0),
                new PursuitTargetSnapshot("b", 120.0)
            };
            PoliceResponseTier r = planner.ResolveEncounterResponse(targets);
            Assert.Equal(3, r.Tier);

            IReadOnlyDictionary<string, int> alloc = new PursuitEncounterService().AllocatePoliceUnits(r.MaxUnitsPerEncounter, targets);
            Assert.Equal(r.MaxUnitsPerEncounter, alloc["a"] + alloc["b"]);
            Assert.True(alloc["b"] > alloc["a"]);
        }

        [Fact]
        public void PitOffsets_OnlyAtTierThreeAndAlternateSides()
        {
            PoliceTacticsPlanner planner = new PoliceTacticsPlanner();
            Assert.Equal(0.0, PoliceTacticsPlanner.SelectPursuitLateralOffsetMeters(planner.ResolveResponse(50), 0));
            double o0 = PoliceTacticsPlanner.SelectPursuitLateralOffsetMeters(planner.ResolveResponse(150), 0);
            double o1 = PoliceTacticsPlanner.SelectPursuitLateralOffsetMeters(planner.ResolveResponse(150), 1);
            Assert.True(o0 > 0.0 && o1 < 0.0);
        }

        [Fact]
        public void DrivingOverFullWidthStrip_PuncturesEachWheelExactlyOnce()
        {
            VehicleSimulation sim = NewSim();
            SpikeStripInstance strip = new SpikeStripInstance("s1", new Vec3(-5, 0, 12), new Vec3(5, 0, 12));
            for (int i = 0; i < 120; i++) sim.Step(new VehicleInputFrame(brake: 1.0));

            List<WheelIndex> hits = new List<WheelIndex>();
            for (int i = 0; i < 900 && sim.CurrentState.Position.Z < 30.0; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.5));
                hits.AddRange(strip.ResolveContacts("player", sim));
            }

            Assert.True(sim.CurrentState.Position.Z >= 18.0, $"car only reached z={sim.CurrentState.Position.Z:F1}");
            Assert.Equal(4, hits.Count);
            Assert.Equal(4, new HashSet<WheelIndex>(hits).Count);
            Assert.Equal(SpikeStripInstance.DefaultPunctureSeverityPerPass, sim.GetWheelPunctureSeverity(WheelIndex.FrontLeft), 9);
        }

        [Fact]
        public void HalfWidthStrip_PuncturesOnlyLeftSideWheelsAndReducesTheirGrip()
        {
            VehicleSimulation sim = NewSim();
            SpikeStripInstance strip = new SpikeStripInstance("s2", new Vec3(-3, 0, 12), new Vec3(-0.1, 0, 12));
            for (int i = 0; i < 120; i++) sim.Step(new VehicleInputFrame(brake: 1.0));
            for (int i = 0; i < 900 && sim.CurrentState.Position.Z < 30.0; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.5));
                strip.ResolveContacts("player", sim);
            }

            Assert.True(sim.GetWheelPunctureSeverity(WheelIndex.FrontLeft) > 0.0);
            Assert.True(sim.GetWheelPunctureSeverity(WheelIndex.RearLeft) > 0.0);
            Assert.Equal(0.0, sim.GetWheelPunctureSeverity(WheelIndex.FrontRight));
            Assert.Equal(0.0, sim.GetWheelPunctureSeverity(WheelIndex.RearRight));

            sim.Step(new VehicleInputFrame(throttle: 0.2));
            VehiclePhysicalState s = sim.CurrentState;
            Assert.True(s.FrontLeft.SurfaceFrictionScale < s.FrontRight.SurfaceFrictionScale);
            Assert.True(s.RearLeft.SurfaceFrictionScale < s.RearRight.SurfaceFrictionScale);
        }

        [Fact]
        public void RepeatedPunctures_DetachTheWheel()
        {
            VehicleSimulation sim = NewSim();
            sim.ApplyWheelPuncture(WheelIndex.RearRight, SpikeStripInstance.DefaultPunctureSeverityPerPass);
            Assert.False(sim.DamageSnapshot.IsWheelDetached(WheelIndex.RearRight));
            sim.ApplyWheelPuncture(WheelIndex.RearRight, SpikeStripInstance.DefaultPunctureSeverityPerPass);
            sim.ApplyWheelPuncture(WheelIndex.RearRight, SpikeStripInstance.DefaultPunctureSeverityPerPass);
            Assert.True(sim.DamageSnapshot.IsWheelDetached(WheelIndex.RearRight));
            Assert.False(sim.DamageSnapshot.IsWheelDetached(WheelIndex.FrontLeft));
            Assert.Equal(0.0, sim.DamageSnapshot.Front);
        }

        [Fact]
        public void PuncturedCar_PullsTowardDeflatedSideUnderBraking()
        {
            double LateralDrift(bool puncture)
            {
                VehicleSimulation sim = NewSim();
                for (int i = 0; i < 120; i++) sim.Step(new VehicleInputFrame(brake: 1.0));
                for (int i = 0; i < 480; i++) sim.Step(new VehicleInputFrame(throttle: 1.0));
                if (puncture)
                {
                    sim.ApplyWheelPuncture(WheelIndex.FrontLeft, 1.0);
                    sim.ApplyWheelPuncture(WheelIndex.RearLeft, 1.0);
                }
                double x0 = sim.CurrentState.Position.X;
                for (int i = 0; i < 240; i++) sim.Step(new VehicleInputFrame(brake: 1.0, requestElectronicAssists: false));
                return sim.CurrentState.Position.X - x0;
            }

            double clean = LateralDrift(false);
            double flat = LateralDrift(true);
            Assert.True(System.Math.Abs(flat - clean) > 0.05, $"clean {clean:F3} m vs punctured {flat:F3} m");
        }

        [Fact]
        public void StowedStrip_DoesNothing()
        {
            SpikeStripInstance strip = new SpikeStripInstance("s3", new Vec3(-5, 0, 0), new Vec3(5, 0, 0)) { IsDeployed = false };
            WheelDynamicState w = WheelDynamicState.CreateInitial();
            w.IsGrounded = true;
            w.ContactPointWorld = new Vec3(0, 0, 0);
            int calls = 0;
            strip.ResolveContacts("v", new[] { w, w, w, w }, (_, __) => calls++);
            Assert.Equal(0, calls);
        }
    }
}
