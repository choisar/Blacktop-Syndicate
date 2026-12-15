using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R07 / T3-6: armored cash truck and tanker tow heists as stage machines.</summary>
    public sealed class MultiStageHeistTests
    {
        private const double Dt = 0.1;
        private static readonly Vec3 Safehouse = new Vec3(-300, 0, -300);

        private static HeistTickObservation Obs(Vec3 player, double playerKph, Vec3 target, double targetKph,
            bool tether = false, bool escaped = false, double dmg = 0.0, bool arrested = false, bool destroyed = false) =>
            new HeistTickObservation(player, playerKph, target, targetKph, dmg, tether, escaped, arrested, destroyed);

        private static void StepFor(MultiStageHeistRuntime rt, PlayerGarageState g, double seconds, HeistTickObservation o)
        {
            for (double t = 0; t < seconds - 1e-9; t += Dt)
                rt.Step(o, g, Dt);
        }

        [Fact]
        public void CashTruck_HappyPathWalksAllStagesAndPaysOnce()
        {
            PlayerGarageState g = new PlayerGarageState("drv", 100);
            MultiStageHeistRuntime rt = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateArmoredCashTruckHeist());
            rt.Start();

            Vec3 truck = new Vec3(100, 0, 100);
            rt.Step(Obs(new Vec3(0, 0, 0), 90, truck, 60), g, Dt);
            Assert.Equal(HeistStageKind.Intercept, rt.CurrentStage!.Kind);

            rt.Step(Obs(new Vec3(90, 0, 95), 80, truck, 60), g, Dt);
            Assert.Equal(HeistStageKind.Immobilize, rt.CurrentStage!.Kind);

            StepFor(rt, g, 1.5, Obs(new Vec3(95, 0, 100), 5, truck, 5));
            Assert.Equal(HeistStageKind.Immobilize, rt.CurrentStage!.Kind); // 1.5 s < 2.5 s hold
            StepFor(rt, g, 1.2, Obs(new Vec3(95, 0, 100), 5, truck, 5));
            Assert.Equal(HeistStageKind.Escape, rt.CurrentStage!.Kind);

            StepFor(rt, g, 3.0, Obs(new Vec3(0, 0, 0), 150, truck, 0));
            Assert.Equal(HeistStageKind.Escape, rt.CurrentStage!.Kind);
            rt.Step(Obs(new Vec3(-100, 0, -100), 120, truck, 0, escaped: true), g, Dt);
            Assert.Equal(HeistStageKind.Deliver, rt.CurrentStage!.Kind);

            rt.Step(Obs(Safehouse, 60, truck, 0, escaped: true), g, Dt); // too fast
            Assert.Equal(HeistMissionStatus.InProgress, rt.Status);
            rt.Step(Obs(Safehouse, 8, truck, 0, escaped: true), g, Dt);
            Assert.Equal(HeistMissionStatus.Completed, rt.Status);
            Assert.Equal(100 + 9000, g.Credits);

            rt.Step(Obs(Safehouse, 8, truck, 0, escaped: true), g, Dt);
            Assert.Equal(100 + 9000, g.Credits);
        }

        [Fact]
        public void CashTruck_FailurePaths()
        {
            Vec3 truck = new Vec3(10, 0, 0);
            (HeistTickObservation obs, HeistFailureReason reason)[] cases =
            {
                (Obs(Vec3.Zero, 50, truck, 50, arrested: true), HeistFailureReason.PlayerArrested),
                (Obs(Vec3.Zero, 50, truck, 50, destroyed: true), HeistFailureReason.PlayerVehicleDestroyed),
                (Obs(Vec3.Zero, 50, truck, 50, dmg: 0.97), HeistFailureReason.CargoDestroyed)
            };
            foreach (var c in cases)
            {
                PlayerGarageState g = new PlayerGarageState("drv", 0);
                MultiStageHeistRuntime rt = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateArmoredCashTruckHeist());
                rt.Start();
                Assert.Equal(HeistMissionStatus.Failed, rt.Step(c.obs, g, Dt));
                Assert.Equal(c.reason, rt.FailureReason);
                Assert.Equal(0, g.Credits);
            }

            PlayerGarageState g2 = new PlayerGarageState("drv", 0);
            MultiStageHeistRuntime slow = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateArmoredCashTruckHeist());
            slow.Start();
            StepFor(slow, g2, 601.0, Obs(new Vec3(500, 0, 500), 50, truck, 50));
            Assert.Equal(HeistFailureReason.TimeLimitExceeded, slow.FailureReason);
        }

        [Fact]
        public void Tow_HappyPathRequiresTetherThroughDelivery()
        {
            PlayerGarageState g = new PlayerGarageState("drv", 0);
            MultiStageHeistRuntime rt = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateTankerTowHeist());
            Assert.True(rt.Definition.IsTowingMission);
            rt.Start();

            Vec3 tanker = new Vec3(50, 0, 50);
            rt.Step(Obs(new Vec3(40, 0, 50), 30, tanker, 20), g, Dt);
            Assert.Equal(HeistStageKind.Hook, rt.CurrentStage!.Kind);
            StepFor(rt, g, 1.1, Obs(new Vec3(40, 0, 50), 10, tanker, 10, tether: true));
            Assert.Equal(HeistStageKind.Escape, rt.CurrentStage!.Kind);
            rt.Step(Obs(new Vec3(0, 0, 0), 60, tanker, 60, tether: true, escaped: true), g, Dt);
            Assert.Equal(HeistStageKind.Deliver, rt.CurrentStage!.Kind);

            // Player at safehouse but the trailer (cargo) is still far away -> not delivered.
            rt.Step(Obs(Safehouse, 5, new Vec3(-250, 0, -250), 5, tether: true, escaped: true), g, Dt);
            Assert.Equal(HeistMissionStatus.InProgress, rt.Status);
            rt.Step(Obs(new Vec3(-290, 0, -295), 5, new Vec3(-302, 0, -302), 5, tether: true, escaped: true), g, Dt);
            Assert.Equal(HeistMissionStatus.Completed, rt.Status);
            Assert.Equal(12000, g.Credits);
        }

        [Fact]
        public void Tow_LosingTetherReturnsToHookAndFailsAfterTooManyDetaches()
        {
            PlayerGarageState g = new PlayerGarageState("drv", 0);
            MultiStageHeistRuntime rt = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateTankerTowHeist());
            rt.Start();
            Vec3 tanker = new Vec3(5, 0, 0);

            rt.Step(Obs(Vec3.Zero, 10, tanker, 10), g, Dt);
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                StepFor(rt, g, 1.1, Obs(Vec3.Zero, 10, tanker, 10, tether: true));
                Assert.Equal(HeistStageKind.Escape, rt.CurrentStage!.Kind);
                rt.Step(Obs(Vec3.Zero, 10, tanker, 10, tether: false), g, Dt);
                Assert.Equal(HeistStageKind.Hook, rt.CurrentStage!.Kind);
                Assert.Equal(attempt, rt.TetherDetachCount);
            }

            StepFor(rt, g, 1.1, Obs(Vec3.Zero, 10, tanker, 10, tether: true));
            rt.Step(Obs(Vec3.Zero, 10, tanker, 10, tether: false), g, Dt);
            Assert.Equal(HeistMissionStatus.Failed, rt.Status);
            Assert.Equal(HeistFailureReason.TetherLostTooManyTimes, rt.FailureReason);
        }

        [Fact]
        public void HeistNpcHits_NeverRaiseInsuranceAndRuntimeLeavesNotorietyToPolice()
        {
            InsuranceDomainService insurance = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("player-1", cleanDrivingDistanceMeters: 1500.0);
            StreetNotorietyState noto = new StreetNotorietyState("player-1");

            foreach (ActorRole role in new[] { ActorRole.HeistTargetNpc, ActorRole.HeistEscortNpc })
            {
                for (int i = 0; i < 10; i++)
                {
                    VehicleCollisionFact f = new VehicleCollisionFact($"h{i}", i, i * 0.1,
                        new ActorContext("player-1", "heist-1", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                        new ActorContext($"npc-{i}", "heist-1", SessionType.VehicleActionHeist, role),
                        "p", "n", 15000.0, 25.0, new PreImpactKinematicsSummary(0.5, 1, 0, 0.5, 30, 25, true));
                    Assert.Equal(CollisionIntentClassification.HeistNpcAction, insurance.ApplyCollisionFact(f, risk, evaluator));
                }
            }
            Assert.Equal(0.0, risk.InsuranceRiskScore);
            Assert.Equal(1500.0, risk.CleanDrivingDistanceMeters);

            PlayerGarageState g = new PlayerGarageState("player-1", 0);
            MultiStageHeistRuntime rt = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateArmoredCashTruckHeist());
            rt.Start();
            rt.Step(Obs(Vec3.Zero, 0, Vec3.Zero, 0), g, Dt);
            StepFor(rt, g, 3.0, Obs(Vec3.Zero, 0, Vec3.Zero, 0));
            rt.Step(Obs(Vec3.Zero, 0, Vec3.Zero, 0, escaped: true), g, Dt);
            rt.Step(Obs(Safehouse, 0, Vec3.Zero, 0, escaped: true), g, Dt);
            Assert.Equal(HeistMissionStatus.Completed, rt.Status);
            Assert.Equal(0.0, noto.StreetNotoriety);
        }
    }
}
