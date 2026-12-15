#nullable enable
using System;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.World;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class GameModeWinLoseFlowTests
    {
        private const double RingRadiusMeters = 210.0;

        private static Vec3 RingPositionAtAngle(double angleRadians, double radiusMeters = RingRadiusMeters) =>
            new Vec3(-radiusMeters * System.Math.Cos(angleRadians), 0.0, radiusMeters * System.Math.Sin(angleRadians));

        private static void AdvanceClockwiseLaps(CircuitLapTracker tracker, string racerId, double totalRadians, int steps)
        {
            for (int i = 1; i <= steps; i++)
            {
                double theta = totalRadians * i / steps;
                tracker.UpdateRacer(racerId, RingPositionAtAngle(theta));
            }
        }

        [Fact]
        public void CircuitLapTracker_Clockwise210mRingThroughEightCheckpoints_CompletesTwoLapsAndRanksFourRacers()
        {
            CircuitLapTracker tracker = new CircuitLapTracker(checkpointCount: 8, targetLaps: 2);
            string[] racers = new[] { "player", "rival_1", "rival_2", "rival_3" };
            tracker.Reset(racers);

            Assert.Equal(8, tracker.CheckpointCount);
            Assert.Equal(2, tracker.TargetLaps);
            Assert.Equal(0, tracker.GetCompletedLaps("player"));
            Assert.Equal(1, tracker.GetNextCheckpointIndex("player"));
            Assert.False(tracker.HasFinished("player"));

            // Step player clockwise around 1 full lap on the 210 m ring (checkpoints 1..7 -> wraps to cp 0 with 1 completed lap)
            for (int cp = 1; cp <= 7; cp++)
            {
                double theta = cp * (2.0 * System.Math.PI / 8.0);
                tracker.UpdateRacer("player", RingPositionAtAngle(theta));

                if (cp < 7)
                {
                    Assert.Equal(0, tracker.GetCompletedLaps("player"));
                    Assert.Equal(cp + 1, tracker.GetNextCheckpointIndex("player"));
                }
                else
                {
                    Assert.Equal(1, tracker.GetCompletedLaps("player"));
                    Assert.Equal(0, tracker.GetNextCheckpointIndex("player"));
                }
            }
            Assert.False(tracker.HasFinished("player"));

            // Cross start/finish (cp 0) and complete lap 2 through checkpoints 1..7
            tracker.UpdateRacer("player", RingPositionAtAngle(0.0));
            Assert.Equal(1, tracker.GetNextCheckpointIndex("player"));
            for (int cp = 1; cp <= 7; cp++)
            {
                double theta = cp * (2.0 * System.Math.PI / 8.0);
                tracker.UpdateRacer("player", RingPositionAtAngle(theta));
            }

            Assert.Equal(2, tracker.GetCompletedLaps("player"));
            Assert.True(tracker.HasFinished("player"));

            // Verify 1st..4th ranking across staggered progress on the 210 m ring
            CircuitLapTracker raceTracker = new CircuitLapTracker(checkpointCount: 8, targetLaps: 2);
            raceTracker.Reset(racers);

            // player: finished 2 laps (1st)
            AdvanceClockwiseLaps(raceTracker, "player", 2.0 * 2.0 * System.Math.PI, 64);
            // rival_1: 1.50 laps (2nd)
            AdvanceClockwiseLaps(raceTracker, "rival_1", 1.50 * 2.0 * System.Math.PI, 48);
            // rival_2: 0.75 laps (3rd)
            AdvanceClockwiseLaps(raceTracker, "rival_2", 0.75 * 2.0 * System.Math.PI, 24);
            // rival_3: 0.30 laps (4th)
            AdvanceClockwiseLaps(raceTracker, "rival_3", 0.30 * 2.0 * System.Math.PI, 12);

            Assert.True(raceTracker.HasFinished("player"));
            Assert.False(raceTracker.HasFinished("rival_1"));
            Assert.Equal(1, raceTracker.GetPosition("player"));
            Assert.Equal(2, raceTracker.GetPosition("rival_1"));
            Assert.Equal(3, raceTracker.GetPosition("rival_2"));
            Assert.Equal(4, raceTracker.GetPosition("rival_3"));
        }

        [Fact]
        public void CircuitLapTracker_AiRingCruiseVehicle_AdvancesCheckpointsClockwiseFromStart()
        {
            VehicleSimulation aiCar = new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.IllegalRaceDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(-RingRadiusMeters, 0.58, 0.0),
                Quat.Identity);

            CircuitLapTracker tracker = new CircuitLapTracker(checkpointCount: 8, targetLaps: 2);
            tracker.Reset(new[] { "ai_ring" });

            double dt = VehicleSimulation.DefaultFixedDeltaTime;
            for (int tick = 0; tick < 1200; tick++)
            {
                VehicleInputFrame input = AiVehicleDriverController.ComputeRingCruiseInput(
                    aiCar.CurrentState,
                    RingRadiusMeters,
                    targetSpeedKph: 140.0);
                VehiclePhysicalState state = aiCar.Step(input, dt);
                tracker.UpdateRacer("ai_ring", state.Position);
            }

            Assert.True(tracker.GetNextCheckpointIndex("ai_ring") >= 2 || tracker.GetCompletedLaps("ai_ring") >= 1,
                $"Expected clockwise AI ring cruiser to pass checkpoints, nextCp={tracker.GetNextCheckpointIndex("ai_ring")}, laps={tracker.GetCompletedLaps("ai_ring")}");
        }

        [Fact]
        public void GameModeSessionEvaluator_HeistSuccess_Awards3500CreditsAndLeavesInsuranceRiskAtZero()
        {
            InsuranceRiskState insuranceRisk = new InsuranceRiskState("acc_heist_flow", initialRiskScore: 0.0);
            InsuranceDomainService insuranceService = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator intentEvaluator = new PrototypeCollisionIntentEvaluator();

            VehicleCollisionFact heistTakedownFact = new VehicleCollisionFact(
                eventId: "heist_col_01",
                tick: 420,
                elapsedSeconds: 3.5,
                sourceActor: new ActorContext("driver_1", "heist_flow_01", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                targetActor: new ActorContext("convoy_1", "heist_flow_01", SessionType.VehicleActionHeist, ActorRole.HeistTargetNpc),
                sourceVehicleId: "player_car",
                targetVehicleId: "convoy_truck",
                impactImpulseNewtonSec: 18500.0,
                relativeSpeedMps: 22.0,
                preImpactKinematics: new PreImpactKinematicsSummary(1.0, 0.9, 0.0, 0.1, 22.0, 22.0, true));

            CollisionIntentClassification classification = insuranceService.ApplyCollisionFact(heistTakedownFact, insuranceRisk, intentEvaluator);
            Assert.Equal(CollisionIntentClassification.HeistNpcAction, classification);

            GameRunResultSummary summary = GameModeSessionEvaluator.BuildHeistSuccessResult(
                elapsedSeconds: 42.5,
                finalDamagePercent: 31.0);

            Assert.Equal(PlayableGameMode.ArmoredConvoyHeist, summary.Mode);
            Assert.Equal(RunOutcomeKind.MissionSuccess, summary.Outcome);
            Assert.True(summary.IsWin);
            Assert.Equal(3500, summary.CreditsDelta);
            Assert.Equal(HeistMissionRuntime.DefaultRewardCredits, summary.CreditsDelta);
            Assert.Equal(0.0, summary.NotorietyDelta, 8);
            Assert.False(summary.VehicleImpounded);
            Assert.False(summary.AwardedReliefGrant);
            Assert.Equal("MISSION SUCCESS!", summary.Headline);
            Assert.Equal(0.0, insuranceRisk.InsuranceRiskScore, 8);
        }

        [Fact]
        public void GameModeSessionEvaluator_FailureTimeUp_MarksIsWinFalse()
        {
            GameRunResultSummary summary = GameModeSessionEvaluator.BuildFailureResult(
                PlayableGameMode.ArmoredConvoyHeist,
                RunOutcomeKind.TimeUp,
                "Convoy reached safehouse before immobilization.",
                elapsedSeconds: GameModeSessionEvaluator.DefaultHeistTimeLimitSeconds,
                finalDamagePercent: 24.0);

            Assert.Equal(PlayableGameMode.ArmoredConvoyHeist, summary.Mode);
            Assert.Equal(RunOutcomeKind.TimeUp, summary.Outcome);
            Assert.False(summary.IsWin);
            Assert.Equal(0, summary.CreditsDelta);
            Assert.Equal(0.0, summary.NotorietyDelta, 8);
            Assert.Equal("TIME UP!", summary.Headline);
            Assert.Equal("Convoy reached safehouse before immobilization.", summary.Details);
            Assert.False(summary.VehicleImpounded);
            Assert.False(summary.AwardedReliefGrant);
        }

        [Theory]
        [InlineData(1, RunOutcomeKind.Victory, true, 2500)]
        [InlineData(2, RunOutcomeKind.Podium, true, 1400)]
        [InlineData(3, RunOutcomeKind.Podium, true, 800)]
        [InlineData(4, RunOutcomeKind.Finished, false, 300)]
        public void GameModeSessionEvaluator_OfficialRaceFinish_EvaluatesOutcomeWinAndCredits(
            int position,
            RunOutcomeKind expectedOutcome,
            bool expectedIsWin,
            int expectedCredits)
        {
            GameRunResultSummary summary = GameModeSessionEvaluator.BuildRaceFinishResult(
                PlayableGameMode.OfficialCircuitRace,
                position: position,
                totalRacers: 4,
                elapsedSeconds: 64.2,
                finalDamagePercent: 8.5,
                pursuitContinuesPostFinish: false);

            Assert.Equal(PlayableGameMode.OfficialCircuitRace, summary.Mode);
            Assert.Equal(expectedOutcome, summary.Outcome);
            Assert.Equal(expectedIsWin, summary.IsWin);
            Assert.Equal(expectedCredits, summary.CreditsDelta);
            Assert.Equal(position, summary.FinalPosition);
            Assert.Equal(4, summary.TotalRacers);
            Assert.DoesNotContain("Police pursuit continues", summary.Details, StringComparison.Ordinal);
        }

        [Fact]
        public void GameModeSessionEvaluator_IllegalRaceFinish_NotesPursuitContinuationPostFinish()
        {
            GameRunResultSummary summary = GameModeSessionEvaluator.BuildRaceFinishResult(
                PlayableGameMode.IllegalStreetRace,
                position: 1,
                totalRacers: 4,
                elapsedSeconds: 58.7,
                finalDamagePercent: 15.0,
                pursuitContinuesPostFinish: true);

            Assert.Equal(PlayableGameMode.IllegalStreetRace, summary.Mode);
            Assert.Equal(RunOutcomeKind.Victory, summary.Outcome);
            Assert.True(summary.IsWin);
            Assert.Equal(2500, summary.CreditsDelta);
            Assert.Contains("Police pursuit continues in open world!", summary.Details, StringComparison.Ordinal);
        }

        [Fact]
        public void GameModeSessionEvaluator_PursuitOutcome_EvaluatesEscapedAndArrestedBranches()
        {
            GameRunResultSummary escaped = GameModeSessionEvaluator.BuildPursuitOutcomeResult(
                PlayableGameMode.PursuitEscape,
                PursuitRuntimeOutcome.Escaped,
                totalRacers: 1,
                elapsedSeconds: 29.4,
                finalDamagePercent: 19.0);

            Assert.Equal(PlayableGameMode.PursuitEscape, escaped.Mode);
            Assert.Equal(RunOutcomeKind.Escaped, escaped.Outcome);
            Assert.True(escaped.IsWin);
            Assert.Equal(1500, escaped.CreditsDelta);
            Assert.Equal(25.0, escaped.NotorietyDelta, 8);
            Assert.False(escaped.VehicleImpounded);
            Assert.Equal("ESCAPED!", escaped.Headline);

            GameRunResultSummary arrested = GameModeSessionEvaluator.BuildPursuitOutcomeResult(
                PlayableGameMode.PursuitEscape,
                PursuitRuntimeOutcome.Arrested,
                totalRacers: 4,
                elapsedSeconds: 18.2,
                finalDamagePercent: 100.0,
                legalFineCredits: 600,
                impoundFeeCredits: 400);

            Assert.Equal(PlayableGameMode.PursuitEscape, arrested.Mode);
            Assert.Equal(RunOutcomeKind.Busted, arrested.Outcome);
            Assert.False(arrested.IsWin);
            Assert.True(arrested.VehicleImpounded);
            Assert.Equal(-1000, arrested.CreditsDelta);
            Assert.True(arrested.CreditsDelta < 0);
            Assert.Equal(-PursuitEncounterService.DefaultArrestNotorietyLoss, arrested.NotorietyDelta, 8);
            Assert.True(arrested.NotorietyDelta < 0.0);
            Assert.Equal(4, arrested.FinalPosition);
            Assert.Equal("BUSTED!", arrested.Headline);
        }

        [Fact]
        public void GameModeSessionEvaluator_BankruptcyLoanerPve_MarksReliefGrantAwardedWithZeroPayout()
        {
            PlayerGarageState bankruptGarage = new PlayerGarageState("driver_bankrupt", initialCredits: 0);
            GarageRecoveryAndReliefService reliefService = new GarageRecoveryAndReliefService();
            Assert.True(reliefService.CanEnterLowestTierPveWithFreeLoaner(bankruptGarage));

            OwnedVehicleRecord? grantedVehicle = reliefService.RecordLowestTierPveClear(bankruptGarage, "veh_relief_01");
            Assert.NotNull(grantedVehicle);
            Assert.True(grantedVehicle!.IsReliefGrant);
            Assert.Equal(0, grantedVehicle.ResaleValueCredits);
            Assert.Equal(0, grantedVehicle.ScrapValueCredits);

            GameRunResultSummary summary = GameModeSessionEvaluator.BuildRaceFinishResult(
                PlayableGameMode.BankruptcyLoanerPve,
                position: 4,
                totalRacers: 4,
                elapsedSeconds: 74.0,
                finalDamagePercent: 12.0,
                pursuitContinuesPostFinish: false,
                awardedReliefGrant: grantedVehicle != null);

            Assert.Equal(PlayableGameMode.BankruptcyLoanerPve, summary.Mode);
            Assert.True(summary.IsWin);
            Assert.True(summary.AwardedReliefGrant);
            Assert.Equal(0, summary.CreditsDelta);
            Assert.False(summary.VehicleImpounded);
            Assert.Contains("ReliefGrant vehicle awarded", summary.Details, StringComparison.Ordinal);

            // Even 1st place in BankruptcyLoanerPve awards 0 race credits
            GameRunResultSummary p1Summary = GameModeSessionEvaluator.BuildRaceFinishResult(
                PlayableGameMode.BankruptcyLoanerPve,
                position: 1,
                totalRacers: 4,
                elapsedSeconds: 61.0,
                finalDamagePercent: 5.0,
                pursuitContinuesPostFinish: false,
                awardedReliefGrant: true);

            Assert.True(p1Summary.IsWin);
            Assert.True(p1Summary.AwardedReliefGrant);
            Assert.Equal(0, p1Summary.CreditsDelta);
        }
    }
}
