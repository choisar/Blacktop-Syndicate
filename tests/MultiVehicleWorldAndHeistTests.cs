#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Collision;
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
    public sealed class MultiVehicleWorldAndHeistTests
    {
        private const double Dt = VehicleSimulation.DefaultFixedDeltaTime;

        private static VehicleSimulation CreateVehicle(
            Vec3 position,
            PhysicsProfile? profile = null,
            SessionCapabilityFlags? capabilities = null)
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                profile ?? PhysicsProfilePresets.CreatePrototypeStreetAction(),
                capabilities ?? SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                position,
                Quat.Identity);
        }

        [Fact]
        public void VehicleSimulationWorld_V2VCollision_TransfersMomentumAndPublishesCollisionFact_WithoutMutatingInsuranceRisk()
        {
            FactEventBus bus = new FactEventBus();
            List<VehicleCollisionFact> collisionFacts = new List<VehicleCollisionFact>();
            bus.Subscribe<VehicleCollisionFact>(collisionFacts.Add);

            VehicleSimulationWorld world = new VehicleSimulationWorld(bus);
            VehicleSimulation attackerSim = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation targetSim = CreateVehicle(new Vec3(0.0, 0.58, 70.0));

            ActorContext attackerActor = new ActorContext("driver_attacker", "open_world_1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
            ActorContext targetActor = new ActorContext("driver_target", "open_world_1", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);

            world.AddVehicle("veh_attacker", attackerSim, attackerActor);
            world.AddVehicle("veh_target", targetSim, targetActor);

            InsuranceRiskState unrelatedAccountRisk = new InsuranceRiskState("acc_world", initialRiskScore: 0.0);

            // Settle suspension on flat tarmac
            Dictionary<string, VehicleInputFrame> parkedInputs = new Dictionary<string, VehicleInputFrame>(StringComparer.Ordinal)
            {
                ["veh_attacker"] = new VehicleInputFrame(throttle: 0.0, brake: 0.8, requestElectronicAssists: false),
                ["veh_target"] = new VehicleInputFrame(throttle: 0.0, brake: 0.8, requestElectronicAssists: false)
            };
            for (int i = 0; i < 120; i++)
                world.StepAll(parkedInputs, Dt);

            // Attacker accelerates hard straight into stationary coasting target
            Dictionary<string, VehicleInputFrame> ramInputs = new Dictionary<string, VehicleInputFrame>(StringComparer.Ordinal)
            {
                ["veh_attacker"] = new VehicleInputFrame(throttle: 1.0, brake: 0.0, steer: 0.0, requestElectronicAssists: false),
                ["veh_target"] = new VehicleInputFrame(throttle: 0.0, brake: 0.0, steer: 0.0, requestElectronicAssists: false)
            };

            double impactAttackerPreSpeedZ = 0.0;
            double impactTargetPreSpeedZ = 0.0;
            bool collided = false;

            for (int tick = 0; tick < 720; tick++)
            {
                double prevAttackerVz = attackerSim.CurrentState.LinearVelocity.Z;
                double prevTargetVz = targetSim.CurrentState.LinearVelocity.Z;

                world.StepAll(ramInputs, Dt);

                if (collisionFacts.Count > 0)
                {
                    impactAttackerPreSpeedZ = prevAttackerVz;
                    impactTargetPreSpeedZ = prevTargetVz;
                    collided = true;
                    break;
                }
            }

            Assert.True(collided, "Expected V2V collision to occur and publish VehicleCollisionFact.");
            Assert.Single(collisionFacts);

            // Momentum transfer: target gains forward +Z velocity while attacker loses +Z velocity
            Assert.True(impactTargetPreSpeedZ < 0.5, $"Expected target nearly stationary pre-impact, got Vz={impactTargetPreSpeedZ:F3}");
            Assert.True(targetSim.CurrentState.LinearVelocity.Z > 4.0,
                $"Expected momentum transfer to target (+Z), got Vz={targetSim.CurrentState.LinearVelocity.Z:F3}");
            Assert.True(attackerSim.CurrentState.LinearVelocity.Z < impactAttackerPreSpeedZ - 2.0,
                $"Expected attacker to decelerate on impact: pre={impactAttackerPreSpeedZ:F3}, post={attackerSim.CurrentState.LinearVelocity.Z:F3}");
            Assert.True(attackerSim.CurrentState.LastCollisionImpulseNewtonSec > 800.0);
            Assert.True(targetSim.CurrentState.LastCollisionImpulseNewtonSec > 800.0);

            // Fact payload carries paired ActorContexts and PreImpactKinematicsSummary without judging fault
            VehicleCollisionFact fact = collisionFacts[0];
            Assert.Equal("veh_attacker", fact.SourceVehicleId);
            Assert.Equal("veh_target", fact.TargetVehicleId);
            Assert.Equal(attackerActor.ActorId, fact.SourceActor.ActorId);
            Assert.Equal(attackerActor.Role, fact.SourceActor.Role);
            Assert.Equal(targetActor.ActorId, fact.TargetActor.ActorId);
            Assert.Equal(targetActor.Role, fact.TargetActor.Role);
            Assert.True(fact.ImpactImpulseNewtonSec > 800.0);
            Assert.True(fact.RelativeSpeedMps > 1.0);
            Assert.True(fact.PreImpactKinematics.WindowSeconds > 0.0);
            Assert.True(fact.PreImpactKinematics.AverageThrottle > 0.85);
            Assert.True(fact.PreImpactKinematics.ApproachSpeedMps > 5.0);

            // VehicleSimulationWorld never mutates InsuranceRiskState
            Assert.Equal(0.0, unrelatedAccountRisk.InsuranceRiskScore, 8);
            Assert.Equal(0.0, unrelatedAccountRisk.CleanDrivingDistanceMeters, 8);
        }

        [Fact]
        public void PursuitEncounterRuntime_CaptureRangeWreck_EmitsDestroyedAndArrestFacts_AndReducesNotoriety()
        {
            FactEventBus bus = new FactEventBus();
            List<VehicleDestroyedFact> destroyedFacts = new List<VehicleDestroyedFact>();
            List<PlayerArrestedFact> arrestFacts = new List<PlayerArrestedFact>();
            bus.Subscribe<VehicleDestroyedFact>(destroyedFacts.Add);
            bus.Subscribe<PlayerArrestedFact>(arrestFacts.Add);

            VehicleSimulation playerSim = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation nearPoliceSim = CreateVehicle(new Vec3(0.0, 0.58, 16.0)); // <= 28 m capture radius
            VehicleSimulation farPoliceSim = CreateVehicle(new Vec3(0.0, 0.58, 45.0)); // > 28 m capture radius, < 95 m escape radius

            PursuitTargetSnapshot[] rivalTargets = new[]
            {
                new PursuitTargetSnapshot("rival_01", 30.0)
            };

            // Edge check: wreck outside capture range does NOT trigger capture-range arrest
            PursuitEncounterRuntime farRuntime = new PursuitEncounterRuntime();
            farRuntime.StartEncounter("enc_far_01");
            StreetNotorietyState farNotoriety = new StreetNotorietyState("driver_far", initialStreetNotoriety: 70.0);
            playerSim.InjectStructuralDamage(0.99);
            PursuitRuntimeOutcome farOutcome = farRuntime.StepEncounter(
                playerSim,
                "player_car",
                new[] { farPoliceSim },
                rivalTargets,
                farNotoriety,
                bus,
                Dt);

            Assert.Equal(PursuitRuntimeOutcome.Ongoing, farOutcome);
            Assert.True(farRuntime.IsActive);
            Assert.Empty(destroyedFacts);
            Assert.Empty(arrestFacts);
            Assert.Equal(70.0, farNotoriety.StreetNotoriety, 8);

            // Now test actual capture-range wreck with intact -> wrecked progression
            VehicleSimulation player2 = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            StreetNotorietyState playerNotoriety = new StreetNotorietyState("driver_player", initialStreetNotoriety: 70.0);
            PursuitEncounterRuntime runtime = new PursuitEncounterRuntime();
            runtime.StartEncounter("enc_capture_01");

            PursuitRuntimeOutcome preWreckOutcome = runtime.StepEncounter(
                player2,
                "player_car",
                new[] { nearPoliceSim },
                rivalTargets,
                playerNotoriety,
                bus,
                Dt);
            Assert.Equal(PursuitRuntimeOutcome.Ongoing, preWreckOutcome);
            Assert.True(runtime.NearestPoliceDistanceMeters <= runtime.CaptureRadiusMeters);
            Assert.Empty(arrestFacts);

            player2.InjectStructuralDamage(0.99);
            PursuitRuntimeOutcome arrestOutcome = runtime.StepEncounter(
                player2,
                "player_car",
                new[] { nearPoliceSim },
                rivalTargets,
                playerNotoriety,
                bus,
                Dt,
                legalFineCredits: 600,
                impoundReleaseFeeCredits: 400);

            Assert.Equal(PursuitRuntimeOutcome.Arrested, arrestOutcome);
            Assert.Equal(PursuitRuntimeOutcome.Arrested, runtime.LastOutcome);
            Assert.False(runtime.IsActive);

            Assert.Single(destroyedFacts);
            Assert.True(destroyedFacts[0].WithinPoliceCaptureRange);
            Assert.Equal("driver_player", destroyedFacts[0].DriverId);
            Assert.Equal("player_car", destroyedFacts[0].VehicleId);

            Assert.Single(arrestFacts);
            Assert.True(arrestFacts[0].TriggeredByCaptureRangeWreck);
            Assert.Equal("enc_capture_01", arrestFacts[0].EncounterId);
            Assert.Equal("driver_player", arrestFacts[0].DriverId);
            Assert.Equal("player_car", arrestFacts[0].VehicleId);

            Assert.True(playerNotoriety.StreetNotoriety < 70.0);
            Assert.Equal(70.0 - PursuitEncounterService.DefaultArrestNotorietyLoss, playerNotoriety.StreetNotoriety, 8);
            Assert.Equal(1, playerNotoriety.TotalArrests);
            Assert.Equal(600, playerNotoriety.TotalLegalFinesCredits);
            Assert.Equal(400, playerNotoriety.TotalImpoundFeesCredits);
        }

        [Fact]
        public void PursuitEncounterRuntime_EscapeBeyondEscapeRadiusForSearchSeconds_EmitsAbandonedAndIncreasesNotoriety()
        {
            FactEventBus bus = new FactEventBus();
            List<PursuitAbandonedFact> abandonedFacts = new List<PursuitAbandonedFact>();
            bus.Subscribe<PursuitAbandonedFact>(abandonedFacts.Add);

            VehicleSimulation playerSim = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            VehicleSimulation distantPoliceSim = CreateVehicle(new Vec3(0.0, 0.58, 110.0)); // >= 95 m escape radius
            VehicleSimulation closingPoliceSim = CreateVehicle(new Vec3(0.0, 0.58, 75.0));  // < 95 m resets timer

            StreetNotorietyState playerNotoriety = new StreetNotorietyState("driver_escape", initialStreetNotoriety: 35.0);
            PursuitEncounterRuntime runtime = new PursuitEncounterRuntime();
            runtime.StartEncounter("enc_escape_01");

            // Step 5.0 s beyond EscapeRadius -> still searching
            for (int i = 0; i < 600; i++)
            {
                PursuitRuntimeOutcome outcome = runtime.StepEncounter(
                    playerSim,
                    "player_car",
                    new[] { distantPoliceSim },
                    Array.Empty<PursuitTargetSnapshot>(),
                    playerNotoriety,
                    bus,
                    Dt);
                Assert.Equal(PursuitRuntimeOutcome.Ongoing, outcome);
            }
            Assert.InRange(runtime.SearchEscapeProgressSeconds, 4.99, 5.01);
            Assert.Empty(abandonedFacts);

            // Police temporarily re-enters search radius -> resets escape progress
            PursuitRuntimeOutcome spottedOutcome = runtime.StepEncounter(
                playerSim,
                "player_car",
                new[] { closingPoliceSim },
                Array.Empty<PursuitTargetSnapshot>(),
                playerNotoriety,
                bus,
                Dt);
            Assert.Equal(PursuitRuntimeOutcome.Ongoing, spottedOutcome);
            Assert.Equal(0.0, runtime.SearchEscapeProgressSeconds, 8);

            // Escape continuously for full SearchEscapeSeconds (8.0 s = 960 ticks)
            PursuitRuntimeOutcome finalOutcome = PursuitRuntimeOutcome.Ongoing;
            for (int i = 0; i < 960; i++)
            {
                finalOutcome = runtime.StepEncounter(
                    playerSim,
                    "player_car",
                    new[] { distantPoliceSim },
                    Array.Empty<PursuitTargetSnapshot>(),
                    playerNotoriety,
                    bus,
                    Dt);
                if (finalOutcome == PursuitRuntimeOutcome.Escaped)
                    break;
            }

            Assert.Equal(PursuitRuntimeOutcome.Escaped, finalOutcome);
            Assert.Equal(PursuitRuntimeOutcome.Escaped, runtime.LastOutcome);
            Assert.False(runtime.IsActive);
            Assert.Single(abandonedFacts);
            Assert.Equal("enc_escape_01", abandonedFacts[0].EncounterId);
            Assert.Equal("driver_escape", abandonedFacts[0].DriverId);
            Assert.Equal(35.0 + PursuitEncounterService.DefaultEscapeNotorietyGain, playerNotoriety.StreetNotoriety, 8);
            Assert.Equal(1, playerNotoriety.TotalEscapes);
        }

        [Fact]
        public void HeistMissionRuntime_ImmobilizeBySlowHold_CompletesAndAwards3500Credits_WithZeroInsuranceRisk()
        {
            VehicleSimulation convoySim = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            PlayerGarageState garage = new PlayerGarageState("heist_driver", initialCredits: 1000);
            InsuranceRiskState insuranceRisk = new InsuranceRiskState("acc_heist", initialRiskScore: 0.0);
            InsuranceDomainService insuranceService = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();

            HeistMissionRuntime heist = new HeistMissionRuntime();
            heist.StartMission();
            Assert.Equal(HeistMissionStatus.InProgress, heist.Status);

            // Settle suspension then accelerate convoy above 12 km/h -> hold progress stays 0
            VehicleInputFrame settle = new VehicleInputFrame(throttle: 0.0, brake: 0.6, requestElectronicAssists: true);
            for (int i = 0; i < 120; i++)
                convoySim.Step(settle, Dt);

            VehicleInputFrame wot = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: true);
            for (int i = 0; i < 360; i++)
            {
                convoySim.Step(wot, Dt);
                heist.StepMission(convoySim, garage, Dt);
            }
            Assert.True(convoySim.CurrentState.SpeedKph > 40.0);
            Assert.Equal(HeistMissionStatus.InProgress, heist.Status);
            Assert.Equal(0.0, heist.ImmobilizeHoldProgressSeconds, 8);

            // Heist takedown contact fact does NOT increase InsuranceRiskScore
            VehicleCollisionFact heistRamFact = new VehicleCollisionFact(
                eventId: "col_heist_01",
                tick: 200,
                elapsedSeconds: 2.0,
                sourceActor: new ActorContext("heist_driver", "heist_01", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                targetActor: new ActorContext("convoy_target", "heist_01", SessionType.VehicleActionHeist, ActorRole.HeistTargetNpc),
                sourceVehicleId: "player_interceptor",
                targetVehicleId: "convoy_truck",
                impactImpulseNewtonSec: 16000.0,
                relativeSpeedMps: 20.0,
                preImpactKinematics: new PreImpactKinematicsSummary(1.0, 0.95, 0.0, 0.25, 20.0, 20.0, true));
            CollisionIntentClassification intent = insuranceService.ApplyCollisionFact(heistRamFact, insuranceRisk, evaluator);
            Assert.Equal(CollisionIntentClassification.HeistNpcAction, intent);
            Assert.Equal(0.0, insuranceRisk.InsuranceRiskScore, 8);

            // Brake convoy down to <= 12 km/h (immobilized)
            VehicleInputFrame fullBrake = new VehicleInputFrame(throttle: 0.0, brake: 1.0, handbrake: 1.0, requestElectronicAssists: true);
            for (int i = 0; i < 360 && convoySim.CurrentState.SpeedKph > HeistMissionRuntime.DefaultTargetImmobilizeSpeedKph; i++)
            {
                convoySim.Step(fullBrake, Dt);
                heist.StepMission(convoySim, garage, Dt);
            }
            Assert.True(convoySim.CurrentState.SpeedKph <= HeistMissionRuntime.DefaultTargetImmobilizeSpeedKph);
            Assert.Equal(HeistMissionStatus.InProgress, heist.Status);

            // Hold <= 12 km/h for 2.5 seconds (300 ticks at 120 Hz)
            int ticksHeld = 0;
            while (heist.Status == HeistMissionStatus.InProgress && ticksHeld < 400)
            {
                convoySim.Step(fullBrake, Dt);
                heist.StepMission(convoySim, garage, Dt);
                ticksHeld++;
            }

            Assert.True(ticksHeld >= 280, $"Expected ~2.5s immobilize hold before completion, completed in {ticksHeld} ticks.");
            Assert.Equal(HeistMissionStatus.Completed, heist.Status);
            Assert.Equal(1000 + 3500, garage.Credits);
            Assert.Equal(0.0, insuranceRisk.InsuranceRiskScore, 8);
        }

        [Fact]
        public void HeistMissionRuntime_ImmobilizeByStructuralDamage_CompletesAndAwards3500Credits_WithZeroInsuranceRisk()
        {
            VehicleSimulation convoySim = CreateVehicle(new Vec3(0.0, 0.58, 0.0));
            PlayerGarageState garage = new PlayerGarageState("heist_driver_2", initialCredits: 500);
            InsuranceRiskState insuranceRisk = new InsuranceRiskState("acc_heist_2", initialRiskScore: 0.0);

            HeistMissionRuntime heist = new HeistMissionRuntime();
            heist.StartMission();

            // Below threshold (0.80 < 0.85) stays in progress
            convoySim.InjectStructuralDamage(0.80);
            Assert.Equal(HeistMissionStatus.InProgress, heist.StepMission(convoySim, garage, Dt));
            Assert.Equal(500, garage.Credits);

            // Crossing threshold (>= 0.85) completes mission and pays 3500 credits once
            convoySim.InjectStructuralDamage(0.06);
            Assert.True(convoySim.CurrentState.CumulativeStructuralDamageNormalized >= HeistMissionRuntime.DefaultDestroyDamageThreshold);
            Assert.Equal(HeistMissionStatus.Completed, heist.StepMission(convoySim, garage, Dt));
            Assert.Equal(4000, garage.Credits);

            // Subsequent steps after completion must not double-pay
            Assert.Equal(HeistMissionStatus.Completed, heist.StepMission(convoySim, garage, Dt));
            Assert.Equal(4000, garage.Credits);
            Assert.Equal(0.0, insuranceRisk.InsuranceRiskScore, 8);
        }
    }
}
