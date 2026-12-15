using System.Collections.Generic;
using System.Linq;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.World;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R05 / T3-2: deterministic civilian traffic pool + INS-01 civilian collision invariant.</summary>
    public sealed class CivilianTrafficTests
    {
        private static List<TrafficLane> Lanes() => new List<TrafficLane>
        {
            TrafficLane.CreateRectangleLoop("urban_outer", -380, -20, 20, 380, 13.9),
            TrafficLane.CreateRectangleLoop("highway_loop", 20, 380, 20, 380, 27.8),
            TrafficLane.CreateRectangleLoop("port_loop", -380, -20, -380, -20, 11.1)
        };

        private static double Flat(Vec3 a, Vec3 b) => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

        [Fact]
        public void Scheduler_FillsPoolOnceAndKeepsTargetCount()
        {
            CivilianTrafficScheduler sched = new CivilianTrafficScheduler(Lanes(), 8, seed: 42);
            IReadOnlyList<TrafficSlotEvent> first = sched.Step(new Vec3(0, 0, 0), 1.0 / 30.0);
            Assert.Equal(8, first.Count(e => e.Kind == TrafficSlotEventKind.Spawned));
            for (int i = 0; i < 600; i++)
            {
                IReadOnlyList<TrafficSlotEvent> ev = sched.Step(new Vec3(i * 0.5, 0, 0), 1.0 / 30.0);
                Assert.DoesNotContain(ev, e => e.Kind == TrafficSlotEventKind.Spawned);
            }
            Assert.Equal(8, sched.Slots.Count);
            Assert.Equal(8, sched.Slots.Select(s => s.VehicleId).Distinct().Count());
        }

        [Fact]
        public void Scheduler_IsDeterministicForSameSeed()
        {
            CivilianTrafficScheduler a = new CivilianTrafficScheduler(Lanes(), 10, seed: 7);
            CivilianTrafficScheduler b = new CivilianTrafficScheduler(Lanes(), 10, seed: 7);
            for (int i = 0; i < 900; i++)
            {
                Vec3 player = new Vec3(-300 + i * 0.7, 0, 100);
                a.Step(player, 1.0 / 30.0);
                b.Step(player, 1.0 / 30.0);
            }
            for (int i = 0; i < 10; i++)
            {
                Assert.Equal(a.Slots[i].Position, b.Slots[i].Position);
                Assert.Equal(a.Slots[i].RecycleCount, b.Slots[i].RecycleCount);
            }
        }

        [Fact]
        public void PlayerCrossingMap_RecyclesFarVehiclesIntoSpawnRing()
        {
            CivilianTrafficScheduler sched = new CivilianTrafficScheduler(Lanes(), 8, seed: 1234);
            int recycled = 0;
            for (int i = 0; i < 1800; i++)
            {
                // Drive from the port across the urban block into the highway block.
                Vec3 player = i < 900 ? new Vec3(-200, 0, -200 + i * 0.5) : new Vec3(-200 + (i - 900) * 0.5, 0, 250);
                foreach (TrafficSlotEvent e in sched.Step(player, 1.0 / 30.0))
                {
                    if (e.Kind != TrafficSlotEventKind.Recycled)
                        continue;
                    recycled++;
                    double d = Flat(e.Position, player);
                    Assert.True(d < CivilianTrafficScheduler.DefaultDespawnRadiusMeters, $"recycled at {d:F0} m");
                }
                foreach (CivilianTrafficSlot s in sched.Slots)
                    Assert.True(Flat(s.Position, player) <= CivilianTrafficScheduler.DefaultDespawnRadiusMeters + 1.0);
            }
            Assert.True(recycled > 0);
        }

        [Fact]
        public void SlotsFollowLanes()
        {
            List<TrafficLane> lanes = Lanes();
            CivilianTrafficScheduler sched = new CivilianTrafficScheduler(lanes, 6, seed: 99);
            for (int i = 0; i < 300; i++)
                sched.Step(new Vec3(0, 0, 0), 1.0 / 30.0);
            foreach (CivilianTrafficSlot s in sched.Slots)
            {
                TrafficLane lane = lanes[s.LaneIndex];
                Assert.Equal(lane.PositionAt(s.ArcMeters, out _), s.Position);
                Assert.InRange(s.CruiseSpeedMps, lane.SpeedLimitMps * 0.75, lane.SpeedLimitMps * 0.95 + 1e-9);
            }
        }

        private static VehicleCollisionFact Hit(int n, ActorRole sourceRole, ActorRole targetRole) =>
            new VehicleCollisionFact(
                eventId: $"c{n}",
                tick: n,
                elapsedSeconds: n * 0.1,
                sourceActor: new ActorContext(sourceRole == ActorRole.UninvolvedPlayer ? "player-1" : $"npc-{n}", "open-1", SessionType.OpenWorld, sourceRole),
                targetActor: new ActorContext(targetRole == ActorRole.UninvolvedPlayer ? "player-1" : $"npc-{n}", "open-1", SessionType.OpenWorld, targetRole),
                sourceVehicleId: "a",
                targetVehicleId: "b",
                impactImpulseNewtonSec: 9000.0,
                relativeSpeedMps: 20.0,
                preImpactKinematics: new PreImpactKinematicsSummary(0.5, 1.0, 0.0, 0.4, 25.0, 20.0, steeredTowardTarget: true));

        [Fact]
        public void RepeatedDeliberateCivilianHits_NeverRaiseInsuranceRiskButResetCleanDistance()
        {
            InsuranceDomainService insurance = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("player-1", cleanDrivingDistanceMeters: 4000.0);

            for (int i = 0; i < 25; i++)
            {
                CollisionIntentClassification c = insurance.ApplyCollisionFact(Hit(i, ActorRole.UninvolvedPlayer, ActorRole.CivilianNpc), risk, evaluator);
                Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic, c);
            }

            Assert.Equal(0.0, risk.InsuranceRiskScore);
            Assert.Equal(0.0, risk.CleanDrivingDistanceMeters);
        }

        [Fact]
        public void NpcSourcedRamming_IsNeverScoredAsPlayerPvpHarm()
        {
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic, evaluator.Evaluate(Hit(1, ActorRole.CivilianNpc, ActorRole.UninvolvedPlayer)));
            Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic, evaluator.Evaluate(Hit(2, ActorRole.PoliceUnit, ActorRole.UninvolvedPlayer)));
            Assert.Equal(CollisionIntentClassification.HeistNpcAction, evaluator.Evaluate(Hit(3, ActorRole.HeistEscortNpc, ActorRole.UninvolvedPlayer)));
            // Unchanged: a player deliberately ramming another uninvolved player is still PvP harm.
            VehicleCollisionFact pvp = new VehicleCollisionFact("p", 1, 0.1,
                new ActorContext("player-1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                new ActorContext("player-2", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                "a", "b", 9000.0, 20.0, new PreImpactKinematicsSummary(0.5, 1.0, 0.0, 0.4, 25.0, 20.0, true));
            Assert.Equal(CollisionIntentClassification.DeliberatePvpHarm, evaluator.Evaluate(pvp));
        }
    }
}
