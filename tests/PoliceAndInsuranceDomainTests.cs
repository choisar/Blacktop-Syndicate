using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class PoliceAndInsuranceDomainTests
    {
        private static PreImpactKinematicsSummary DeliberateRamKinematics(double approachSpeedMps = 22.0) =>
            new PreImpactKinematicsSummary(
                windowSeconds: 1.0,
                averageThrottle: 0.95,
                averageBrake: 0.0,
                averageSteer: 0.35,
                approachSpeedMps: approachSpeedMps,
                relativeImpactSpeedMps: approachSpeedMps,
                steeredTowardTarget: true);

        private static PreImpactKinematicsSummary AccidentalKinematics(double approachSpeedMps = 3.0) =>
            new PreImpactKinematicsSummary(
                windowSeconds: 1.0,
                averageThrottle: 0.2,
                averageBrake: 0.7,
                averageSteer: 0.0,
                approachSpeedMps: approachSpeedMps,
                relativeImpactSpeedMps: approachSpeedMps,
                steeredTowardTarget: false);

        [Theory]
        [InlineData(3, 1, 1, 1)]
        [InlineData(6, 3, 2, 1)]
        [InlineData(10, 4, 3, 3)]
        [InlineData(12, 5, 4, 3)]
        public void AllocatePoliceUnits_MatchesAllPolice02GroundedExamples(
            int totalPoliceUnits,
            int expectedHigh,
            int expectedMid,
            int expectedLow)
        {
            PursuitEncounterService service = new PursuitEncounterService();
            PursuitTargetSnapshot[] targets = new[]
            {
                new PursuitTargetSnapshot("driver-low", 10.0),
                new PursuitTargetSnapshot("driver-high", 90.0),
                new PursuitTargetSnapshot("driver-mid", 50.0)
            };

            IReadOnlyDictionary<string, int> allocation = service.AllocatePoliceUnits(totalPoliceUnits, targets);

            Assert.Equal(3, allocation.Count);
            Assert.Equal(expectedHigh, allocation["driver-high"]);
            Assert.Equal(expectedMid, allocation["driver-mid"]);
            Assert.Equal(expectedLow, allocation["driver-low"]);
            Assert.Equal(totalPoliceUnits, allocation.Values.Sum());
            Assert.All(allocation.Values, count => Assert.True(count >= 1));
        }

        [Fact]
        public void AllocatePoliceUnits_ReallocatesConservingTotalWhenOneTargetEscapesOrIsArrested()
        {
            PursuitEncounterService service = new PursuitEncounterService();
            List<PursuitTargetSnapshot> threeTargets = new List<PursuitTargetSnapshot>
            {
                new PursuitTargetSnapshot("driver-high", 90.0),
                new PursuitTargetSnapshot("driver-mid", 50.0),
                new PursuitTargetSnapshot("driver-low", 10.0)
            };

            IReadOnlyDictionary<string, int> initial = service.AllocatePoliceUnits(6, threeTargets);
            Assert.Equal(3, initial["driver-high"]);
            Assert.Equal(2, initial["driver-mid"]);
            Assert.Equal(1, initial["driver-low"]);

            // Highest-notoriety target escapes -> remaining N=2, P=6 (>= 2*2) => 4:2
            List<PursuitTargetSnapshot> remainingTwo = new List<PursuitTargetSnapshot>
            {
                new PursuitTargetSnapshot("driver-mid", 50.0),
                new PursuitTargetSnapshot("driver-low", 10.0)
            };
            IReadOnlyDictionary<string, int> afterEscape = service.AllocatePoliceUnits(6, remainingTwo);
            Assert.Equal(4, afterEscape["driver-mid"]);
            Assert.Equal(2, afterEscape["driver-low"]);
            Assert.Equal(6, afterEscape.Values.Sum());

            // With P=2 and N=2 (P < 2N), zero-remainder exception must NOT drop low target to 0
            IReadOnlyDictionary<string, int> twoOnTwo = service.AllocatePoliceUnits(2, remainingTwo);
            Assert.Equal(1, twoOnTwo["driver-mid"]);
            Assert.Equal(1, twoOnTwo["driver-low"]);
        }

        [Fact]
        public void AllocatePoliceUnits_DoesNotTransferWhenAllNotorietiesAreEqual()
        {
            PursuitEncounterService service = new PursuitEncounterService();
            PursuitTargetSnapshot[] equalTargets = new[]
            {
                new PursuitTargetSnapshot("driver-b", 40.0),
                new PursuitTargetSnapshot("driver-a", 40.0),
                new PursuitTargetSnapshot("driver-c", 40.0)
            };

            IReadOnlyDictionary<string, int> allocation = service.AllocatePoliceUnits(6, equalTargets);

            Assert.Equal(2, allocation["driver-a"]);
            Assert.Equal(2, allocation["driver-b"]);
            Assert.Equal(2, allocation["driver-c"]);
        }

        [Fact]
        public void PursuitTerminationPriority_CaptureRangeWreckEmitsArrestAndAppliesFineAndImpound()
        {
            PursuitEncounterService service = new PursuitEncounterService();
            FactEventBus bus = new FactEventBus();
            List<PlayerArrestedFact> emittedArrests = new List<PlayerArrestedFact>();
            bus.Subscribe<PlayerArrestedFact>(emittedArrests.Add);

            StreetNotorietyState state = new StreetNotorietyState("driver-1", initialStreetNotoriety: 60.0);
            VehicleDestroyedFact wreckInCaptureRange = new VehicleDestroyedFact(
                eventId: "evt-wreck-1",
                tick: 300,
                elapsedSeconds: 45.0,
                driverId: "driver-1",
                vehicleId: "car-1",
                actorContext: new ActorContext("driver-1", "pursuit-01", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                withinPoliceCaptureRange: true);

            PlayerArrestedFact? emitted = service.HandleVehicleDestroyedDuringPursuit(
                wreckInCaptureRange,
                encounterId: "enc-99",
                driverState: state,
                bus: bus,
                legalFineCredits: 1200,
                impoundReleaseFeeCredits: 650);

            Assert.NotNull(emitted);
            Assert.Single(emittedArrests);
            Assert.True(emittedArrests[0].TriggeredByCaptureRangeWreck);
            Assert.Equal("enc-99", emittedArrests[0].EncounterId);
            Assert.Equal("driver-1", emittedArrests[0].DriverId);
            Assert.Equal("car-1", emittedArrests[0].VehicleId);
            Assert.True(state.StreetNotoriety < 60.0);
            Assert.Equal(1, state.TotalArrests);
            Assert.Equal(1200, state.TotalLegalFinesCredits);
            Assert.Equal(650, state.TotalImpoundFeesCredits);
        }

        [Fact]
        public void PursuitTerminationPriority_FarWreckOutsideCaptureRangeDoesNotArrest()
        {
            PursuitEncounterService service = new PursuitEncounterService();
            FactEventBus bus = new FactEventBus();
            List<PlayerArrestedFact> emittedArrests = new List<PlayerArrestedFact>();
            bus.Subscribe<PlayerArrestedFact>(emittedArrests.Add);

            StreetNotorietyState state = new StreetNotorietyState("driver-1", initialStreetNotoriety: 60.0);
            VehicleDestroyedFact farWreck = new VehicleDestroyedFact(
                eventId: "evt-wreck-2",
                tick: 310,
                elapsedSeconds: 48.0,
                driverId: "driver-1",
                vehicleId: "car-1",
                actorContext: new ActorContext("driver-1", "pursuit-01", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                withinPoliceCaptureRange: false);

            PlayerArrestedFact? emitted = service.HandleVehicleDestroyedDuringPursuit(
                farWreck,
                encounterId: "enc-99",
                driverState: state,
                bus: bus,
                legalFineCredits: 1200,
                impoundReleaseFeeCredits: 650);

            Assert.Null(emitted);
            Assert.Empty(emittedArrests);
            Assert.Equal(60.0, state.StreetNotoriety);
            Assert.Equal(0, state.TotalArrests);
            Assert.Equal(0, state.TotalLegalFinesCredits);
            Assert.Equal(0, state.TotalImpoundFeesCredits);
        }

        [Fact]
        public void HandlePursuitAbandoned_IncreasesOnlyTargetDriverNotoriety()
        {
            PursuitEncounterService service = new PursuitEncounterService();
            StreetNotorietyState escapedDriver = new StreetNotorietyState("driver-a", initialStreetNotoriety: 20.0);
            StreetNotorietyState otherDriver = new StreetNotorietyState("driver-b", initialStreetNotoriety: 20.0);

            PursuitAbandonedFact abandoned = new PursuitAbandonedFact(
                eventId: "evt-escape-1",
                elapsedSeconds: 120.0,
                encounterId: "enc-1",
                driverId: "driver-a");

            service.HandlePursuitAbandoned(abandoned, escapedDriver);

            Assert.True(escapedDriver.StreetNotoriety > 20.0);
            Assert.Equal(1, escapedDriver.TotalEscapes);
            Assert.Equal(20.0, otherDriver.StreetNotoriety);
            Assert.Equal(0, otherDriver.TotalEscapes);
        }

        [Fact]
        public void ApplyCollisionFact_CivilianNpcAndPoliceTrafficDoNotSpikeInsuranceRiskScore()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("acc-1", initialRiskScore: 0.0, cleanDrivingDistanceMeters: 4500.0);

            VehicleCollisionFact civilianBump = new VehicleCollisionFact(
                eventId: "col-civ",
                tick: 100,
                elapsedSeconds: 12.0,
                sourceActor: new ActorContext("player-1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("npc-civ-1", "open-1", SessionType.OpenWorld, ActorRole.CivilianNpc),
                sourceVehicleId: "car-p1",
                targetVehicleId: "car-civ",
                impactImpulseNewtonSec: 9500.0,
                relativeSpeedMps: 20.0,
                preImpactKinematics: DeliberateRamKinematics());

            CollisionIntentClassification civClass = service.ApplyCollisionFact(civilianBump, risk, evaluator);
            Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic, civClass);
            Assert.Equal(0.0, risk.InsuranceRiskScore);
            Assert.Equal(0.0, risk.CleanDrivingDistanceMeters);

            risk = new InsuranceRiskState("acc-1", initialRiskScore: 5.0, cleanDrivingDistanceMeters: 1200.0);
            VehicleCollisionFact policeBump = new VehicleCollisionFact(
                eventId: "col-cop",
                tick: 110,
                elapsedSeconds: 14.0,
                sourceActor: new ActorContext("player-1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("police-1", "open-1", SessionType.OpenWorld, ActorRole.PoliceUnit),
                sourceVehicleId: "car-p1",
                targetVehicleId: "car-cop",
                impactImpulseNewtonSec: 8000.0,
                relativeSpeedMps: 18.0,
                preImpactKinematics: DeliberateRamKinematics());

            CollisionIntentClassification copClass = service.ApplyCollisionFact(policeBump, risk, evaluator);
            Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic, copClass);
            Assert.Equal(5.0, risk.InsuranceRiskScore);
            Assert.Equal(0.0, risk.CleanDrivingDistanceMeters);
        }

        [Fact]
        public void ApplyCollisionFact_HeistNpcTakedownAndMutualRacingContactDoNotIncreaseRiskScore()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("acc-heist", initialRiskScore: 0.0, cleanDrivingDistanceMeters: 2000.0);

            VehicleCollisionFact heistTakedown = new VehicleCollisionFact(
                eventId: "col-heist",
                tick: 200,
                elapsedSeconds: 20.0,
                sourceActor: new ActorContext("player-1", "heist-1", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                targetActor: new ActorContext("npc-convoy", "heist-1", SessionType.VehicleActionHeist, ActorRole.HeistEscortNpc),
                sourceVehicleId: "car-p1",
                targetVehicleId: "truck-escort",
                impactImpulseNewtonSec: 15000.0,
                relativeSpeedMps: 25.0,
                preImpactKinematics: DeliberateRamKinematics());

            CollisionIntentClassification heistClass = service.ApplyCollisionFact(heistTakedown, risk, evaluator);
            Assert.Equal(CollisionIntentClassification.HeistNpcAction, heistClass);
            Assert.Equal(0.0, risk.InsuranceRiskScore);

            VehicleCollisionFact mutualRaceContact = new VehicleCollisionFact(
                eventId: "col-race",
                tick: 210,
                elapsedSeconds: 21.0,
                sourceActor: new ActorContext("player-1", "race-1", SessionType.IllegalRace, ActorRole.RaceParticipant),
                targetActor: new ActorContext("player-2", "race-1", SessionType.IllegalRace, ActorRole.RaceParticipant),
                sourceVehicleId: "car-p1",
                targetVehicleId: "car-p2",
                impactImpulseNewtonSec: 6000.0,
                relativeSpeedMps: 14.0,
                preImpactKinematics: DeliberateRamKinematics(14.0));

            CollisionIntentClassification raceClass = service.ApplyCollisionFact(mutualRaceContact, risk, evaluator);
            Assert.Equal(CollisionIntentClassification.AccidentalOrMutualRacing, raceClass);
            Assert.Equal(0.0, risk.InsuranceRiskScore);
        }

        [Fact]
        public void ApplyCollisionFact_NonparticipantIllegalRaceDisruptionIncreasesRiskMoreHeavilyThanPvpHarm()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();

            InsuranceRiskState pvpAttackerRisk = new InsuranceRiskState("acc-pvp");
            InsuranceRiskState raceDisruptorRisk = new InsuranceRiskState("acc-disruptor");

            VehicleCollisionFact pvpHarm = new VehicleCollisionFact(
                eventId: "col-pvp",
                tick: 400,
                elapsedSeconds: 30.0,
                sourceActor: new ActorContext("attacker", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("victim", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                sourceVehicleId: "car-atk",
                targetVehicleId: "car-vic",
                impactImpulseNewtonSec: 12000.0,
                relativeSpeedMps: 24.0,
                preImpactKinematics: DeliberateRamKinematics());

            VehicleCollisionFact aggravatedDisruption = new VehicleCollisionFact(
                eventId: "col-disrupt",
                tick: 401,
                elapsedSeconds: 31.0,
                sourceActor: new ActorContext("disruptor", "illegal-1", SessionType.IllegalRace, ActorRole.RaceNonParticipant),
                targetActor: new ActorContext("racer", "illegal-1", SessionType.IllegalRace, ActorRole.RaceParticipant),
                sourceVehicleId: "car-dis",
                targetVehicleId: "car-racer",
                impactImpulseNewtonSec: 12000.0,
                relativeSpeedMps: 24.0,
                preImpactKinematics: DeliberateRamKinematics());

            CollisionIntentClassification pvpClass = service.ApplyCollisionFact(pvpHarm, pvpAttackerRisk, evaluator);
            CollisionIntentClassification disruptClass = service.ApplyCollisionFact(aggravatedDisruption, raceDisruptorRisk, evaluator);

            Assert.Equal(CollisionIntentClassification.DeliberatePvpHarm, pvpClass);
            Assert.Equal(CollisionIntentClassification.AggravatedIllegalRaceDisruption, disruptClass);
            Assert.True(pvpAttackerRisk.InsuranceRiskScore > 0.0);
            Assert.True(raceDisruptorRisk.InsuranceRiskScore > pvpAttackerRisk.InsuranceRiskScore);
        }

        [Fact]
        public void ApplyCollisionFact_AccidentalLowSpeedContactDoesNotCountAsDeliberatePvpHarm()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("acc-clean");

            VehicleCollisionFact accidentalTouch = new VehicleCollisionFact(
                eventId: "col-acc",
                tick: 500,
                elapsedSeconds: 50.0,
                sourceActor: new ActorContext("p1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("p2", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                sourceVehicleId: "car-1",
                targetVehicleId: "car-2",
                impactImpulseNewtonSec: 900.0,
                relativeSpeedMps: 3.0,
                preImpactKinematics: AccidentalKinematics());

            CollisionIntentClassification result = service.ApplyCollisionFact(accidentalTouch, risk, evaluator);

            Assert.Equal(CollisionIntentClassification.AccidentalOrMutualRacing, result);
            Assert.Equal(0.0, risk.InsuranceRiskScore);
        }

        [Fact]
        public void CleanDrivingRecovery_ScalesByPriceBandAndSlowsWithRepeatedRiskCycles()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();

            InsuranceRiskState cheapCarAccount = new InsuranceRiskState("acc-cheap", initialRiskScore: 30.0);
            InsuranceRiskState superCarAccount = new InsuranceRiskState("acc-super", initialRiskScore: 30.0);

            double cheapReduction = service.ApplyCleanDrivingRecovery(cheapCarAccount, cleanDistanceMeters: 5000.0, vehiclePriceBandRecoveryScale: 1.5);
            double superReduction = service.ApplyCleanDrivingRecovery(superCarAccount, cleanDistanceMeters: 5000.0, vehiclePriceBandRecoveryScale: 0.6);

            Assert.True(cheapReduction > superReduction);
            Assert.True(cheapCarAccount.InsuranceRiskScore < superCarAccount.InsuranceRiskScore);

            // Complete a rise/fall cycle back to 0, then rise again and compare recovery speed.
            InsuranceRiskState cyclicAccount = new InsuranceRiskState("acc-cycle", initialRiskScore: 15.0);
            service.ApplyCleanDrivingRecovery(cyclicAccount, cleanDistanceMeters: 20000.0, vehiclePriceBandRecoveryScale: 1.0);
            Assert.Equal(0.0, cyclicAccount.InsuranceRiskScore);
            Assert.Equal(1, cyclicAccount.RiskCycleCount);

            VehicleCollisionFact pvpHarm = new VehicleCollisionFact(
                eventId: "col-cycle",
                tick: 600,
                elapsedSeconds: 60.0,
                sourceActor: new ActorContext("p1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                targetActor: new ActorContext("p2", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                sourceVehicleId: "car-1",
                targetVehicleId: "car-2",
                impactImpulseNewtonSec: 11000.0,
                relativeSpeedMps: 20.0,
                preImpactKinematics: DeliberateRamKinematics());
            service.ApplyCollisionFact(pvpHarm, cyclicAccount, evaluator);

            InsuranceRiskState freshAccount = new InsuranceRiskState("acc-fresh", initialRiskScore: cyclicAccount.InsuranceRiskScore);
            double cycledDrop = service.ApplyCleanDrivingRecovery(cyclicAccount, cleanDistanceMeters: 5000.0, vehiclePriceBandRecoveryScale: 1.0);
            double freshDrop = service.ApplyCleanDrivingRecovery(freshAccount, cleanDistanceMeters: 5000.0, vehiclePriceBandRecoveryScale: 1.0);

            Assert.True(cycledDrop < freshDrop);
        }

        [Fact]
        public void ComputeVehicleQuote_ScalesWithAccountRiskTierAndVehicleBaseValue()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            InsuranceRiskState lowRisk = new InsuranceRiskState("acc-low", initialRiskScore: 0.0);
            InsuranceRiskState highRisk = new InsuranceRiskState("acc-high", initialRiskScore: 60.0);

            VehicleInsuranceQuote lowQuote = service.ComputeVehicleQuote(lowRisk, vehicleBaseValueCredits: 40000.0, vehicleId: "coupe-01");
            VehicleInsuranceQuote highQuote = service.ComputeVehicleQuote(highRisk, vehicleBaseValueCredits: 40000.0, vehicleId: "coupe-01");
            VehicleInsuranceQuote expensiveLowQuote = service.ComputeVehicleQuote(lowRisk, vehicleBaseValueCredits: 120000.0, vehicleId: "hyper-01");

            Assert.Equal("coupe-01", lowQuote.VehicleId);
            Assert.True(highQuote.PremiumCredits > lowQuote.PremiumCredits);
            Assert.True(highQuote.DeductibleCapCredits > lowQuote.DeductibleCapCredits);
            Assert.True(expensiveLowQuote.PremiumCredits > lowQuote.PremiumCredits);
            Assert.True(expensiveLowQuote.DeductibleCapCredits > lowQuote.DeductibleCapCredits);
        }

        [Fact]
        public void EvaluateRepairClaim_StructuredWarningExcludesOnlyMatchingSubsystemLeavingCollisionCovered()
        {
            InsuranceDomainService service = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("acc-claim", initialRiskScore: 0.0);

            MechanicalWarningRecord[] warnings = new[]
            {
                new MechanicalWarningRecord(
                    warningId: "warn-cool-1",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Cooling,
                    failureMode: "CoolantOverheat",
                    issuedInGarageBeforeDeparture: true,
                    elapsedSeconds: 0.0)
            };

            MechanicalFailureFact[] failures = new[]
            {
                new MechanicalFailureFact(
                    eventId: "fail-cool-1",
                    tick: 800,
                    elapsedSeconds: 120.0,
                    driverId: "driver-1",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Cooling,
                    failureCause: "CoolantOverheat",
                    sustainedHighLoadAfterWarning: false)
            };

            CoverageClaimResult excludedResult = service.EvaluateRepairClaim(
                accountRisk: risk,
                vehicleBaseValueCredits: 50000.0,
                activeWarnings: warnings,
                failureFacts: failures,
                externalCollisionRepairCredits: 3000.0,
                mechanicalSubsystemRepairCredits: 1500.0);

            // External collision remains covered independently; excluded mechanical portion is paid out of pocket.
            Assert.Equal(MechanicalSubsystem.Cooling, excludedResult.NeglectExcludedSubsystem);
            Assert.False(string.IsNullOrWhiteSpace(excludedResult.ExclusionReason));
            Assert.True(excludedResult.CoveredRepairCredits > 0.0);
            Assert.True(excludedResult.DriverOutOfPocketCredits >= 1500.0);
            Assert.Equal(4500.0, excludedResult.CoveredRepairCredits + excludedResult.DriverOutOfPocketCredits, precision: 6);

            // In-drive sustained high load after critical warning triggers the same structured exclusion.
            MechanicalWarningRecord[] inDriveWarnings = new[]
            {
                new MechanicalWarningRecord(
                    warningId: "warn-eng-2",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Engine,
                    failureMode: "DetonationKnock",
                    issuedInGarageBeforeDeparture: false,
                    elapsedSeconds: 45.0)
            };
            MechanicalFailureFact[] inDriveFailures = new[]
            {
                new MechanicalFailureFact(
                    eventId: "fail-eng-2",
                    tick: 900,
                    elapsedSeconds: 70.0,
                    driverId: "driver-1",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Engine,
                    failureCause: "DetonationKnock",
                    sustainedHighLoadAfterWarning: true)
            };

            CoverageClaimResult inDriveExcluded = service.EvaluateRepairClaim(
                accountRisk: risk,
                vehicleBaseValueCredits: 50000.0,
                activeWarnings: inDriveWarnings,
                failureFacts: inDriveFailures,
                externalCollisionRepairCredits: 2500.0,
                mechanicalSubsystemRepairCredits: 2000.0);

            Assert.Equal(MechanicalSubsystem.Engine, inDriveExcluded.NeglectExcludedSubsystem);
            Assert.True(inDriveExcluded.CoveredRepairCredits > 0.0);
            Assert.True(inDriveExcluded.DriverOutOfPocketCredits >= 2000.0);

            // Mismatched warning (different FailureMode/Subsystem) must NOT exclude mechanical coverage.
            MechanicalWarningRecord[] mismatchedWarnings = new[]
            {
                new MechanicalWarningRecord(
                    warningId: "warn-brakes",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Brakes,
                    failureMode: "PadFade",
                    issuedInGarageBeforeDeparture: true,
                    elapsedSeconds: 0.0)
            };

            CoverageClaimResult coveredBoth = service.EvaluateRepairClaim(
                accountRisk: risk,
                vehicleBaseValueCredits: 50000.0,
                activeWarnings: mismatchedWarnings,
                failureFacts: failures,
                externalCollisionRepairCredits: 3000.0,
                mechanicalSubsystemRepairCredits: 1500.0);

            Assert.Null(coveredBoth.NeglectExcludedSubsystem);
            Assert.Equal(string.Empty, coveredBoth.ExclusionReason);
            Assert.True(coveredBoth.CoveredRepairCredits > excludedResult.CoveredRepairCredits);

            // Without IssuedInGarageBeforeDeparture or SustainedHighLoadAfterWarning, no neglect exclusion applies.
            MechanicalWarningRecord[] nonNeglectWarnings = new[]
            {
                new MechanicalWarningRecord(
                    warningId: "warn-cool-indrive-ok",
                    vehicleId: "car-1",
                    subsystem: MechanicalSubsystem.Cooling,
                    failureMode: "CoolantOverheat",
                    issuedInGarageBeforeDeparture: false,
                    elapsedSeconds: 10.0)
            };
            CoverageClaimResult driverBackedOff = service.EvaluateRepairClaim(
                accountRisk: risk,
                vehicleBaseValueCredits: 50000.0,
                activeWarnings: nonNeglectWarnings,
                failureFacts: failures,
                externalCollisionRepairCredits: 0.0,
                mechanicalSubsystemRepairCredits: 1500.0);

            Assert.Null(driverBackedOff.NeglectExcludedSubsystem);
            Assert.True(driverBackedOff.CoveredRepairCredits > 0.0);
        }

        [Fact]
        public void EvaluateRepairClaim_AndCollisionEvaluator_HandleBoundaryEdgeCases()
        {
            PursuitEncounterService police = new PursuitEncounterService();
            StreetNotorietyState lowNotorietyDriver = new StreetNotorietyState("driver-low", initialStreetNotoriety: 5.0);
            police.HandlePlayerArrested(
                new PlayerArrestedFact("evt-arr-1", 10.0, "enc-1", "driver-low", "car-1", triggeredByCaptureRangeWreck: false),
                lowNotorietyDriver,
                legalFineCredits: 400,
                impoundReleaseFeeCredits: 200);
            Assert.Equal(0.0, lowNotorietyDriver.StreetNotoriety);
            Assert.Equal(1, lowNotorietyDriver.TotalArrests);
            Assert.Equal(400, lowNotorietyDriver.TotalLegalFinesCredits);
            Assert.Equal(200, lowNotorietyDriver.TotalImpoundFeesCredits);

            // Stable ordinal tie-breaking when two targets tie on notoriety with remainder = 1
            IReadOnlyDictionary<string, int> tieAlloc = police.AllocatePoliceUnits(4, new[]
            {
                new PursuitTargetSnapshot("driver-b", 50.0),
                new PursuitTargetSnapshot("driver-a", 50.0),
                new PursuitTargetSnapshot("driver-c", 10.0)
            });
            Assert.Equal(2, tieAlloc["driver-a"]);
            Assert.Equal(1, tieAlloc["driver-b"]);
            Assert.Equal(1, tieAlloc["driver-c"]);

            InsuranceDomainService insurance = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState risk = new InsuranceRiskState("acc-edge");

            // Race participant deliberately attacking uninvolved bystander -> DeliberatePvpHarm (RACE-02)
            VehicleCollisionFact racerAttacksBystander = new VehicleCollisionFact(
                "col-racer-bystander", 700, 70.0,
                new ActorContext("racer-1", "illegal-1", SessionType.IllegalRace, ActorRole.RaceParticipant),
                new ActorContext("bystander-1", "open-1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer),
                "car-racer", "car-bystander", 12000.0, 22.0, DeliberateRamKinematics());
            Assert.Equal(CollisionIntentClassification.DeliberatePvpHarm, insurance.ApplyCollisionFact(racerAttacksBystander, risk, evaluator));
            double scoreAfterPvp = risk.InsuranceRiskScore;
            Assert.True(scoreAfterPvp > 0.0);

            // Accidental contact by nonparticipant against illegal racer -> AccidentalOrMutualRacing (0 delta)
            VehicleCollisionFact accidentalNonParticipant = new VehicleCollisionFact(
                "col-nonpart-acc", 701, 71.0,
                new ActorContext("bystander-2", "open-1", SessionType.OpenWorld, ActorRole.RaceNonParticipant),
                new ActorContext("racer-1", "illegal-1", SessionType.IllegalRace, ActorRole.RaceParticipant),
                "car-b2", "car-racer", 1200.0, 3.0, AccidentalKinematics());
            Assert.Equal(CollisionIntentClassification.AccidentalOrMutualRacing, insurance.ApplyCollisionFact(accidentalNonParticipant, risk, evaluator));
            Assert.Equal(scoreAfterPvp, risk.InsuranceRiskScore);

            // Heist target NPC takedown -> HeistNpcAction (0 delta)
            VehicleCollisionFact heistTargetHit = new VehicleCollisionFact(
                "col-heist-target", 702, 72.0,
                new ActorContext("crew-1", "heist-1", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                new ActorContext("target-1", "heist-1", SessionType.VehicleActionHeist, ActorRole.HeistTargetNpc),
                "car-crew", "tanker-1", 18000.0, 26.0, DeliberateRamKinematics());
            Assert.Equal(CollisionIntentClassification.HeistNpcAction, insurance.ApplyCollisionFact(heistTargetHit, risk, evaluator));
            Assert.Equal(scoreAfterPvp, risk.InsuranceRiskScore);
        }

        [Fact]
        public void InsuranceDomainService_HasZeroCouplingToStreetNotorietyOrPoliceDomain()
        {
            Type serviceType = typeof(InsuranceDomainService);
            Type policeNamespaceSentinel = typeof(StreetNotorietyState);

            foreach (MethodInfo method in serviceType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.NotEqual(policeNamespaceSentinel, method.ReturnType);
                foreach (ParameterInfo param in method.GetParameters())
                {
                    Assert.NotEqual(policeNamespaceSentinel, param.ParameterType);
                    Assert.False(
                        param.ParameterType.Namespace?.StartsWith("Blacktop.Core.Domain.Police", StringComparison.Ordinal) == true,
                        $"InsuranceDomainService.{method.Name} must not depend on Police domain type {param.ParameterType.Name}.");
                }
            }

            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BlacktopSyndicate.sln")))
                dir = dir.Parent;

            Assert.NotNull(dir);
            string insuranceSourcePath = Path.Combine(dir!.FullName, "core", "Runtime", "Domain", "Insurance", "InsuranceDomainService.cs");
            string source = File.ReadAllText(insuranceSourcePath);
            Assert.DoesNotContain("StreetNotorietyState", source, StringComparison.Ordinal);
            Assert.DoesNotContain("PursuitEncounterService", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Blacktop.Core.Domain.Police", source, StringComparison.Ordinal);
        }
    }
}
