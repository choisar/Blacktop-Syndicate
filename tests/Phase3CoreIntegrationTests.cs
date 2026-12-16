using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Diagnostics;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Persistence;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Blacktop.Core.World;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>
    /// R09 / T3-11 (core part): one session that chains R01-R08 —
    /// buy car -> buy/install parts -> drive into port -> police tier 2 spike strip -> cash-truck heist -> escape ->
    /// insurance recovery -> credit report -> save/load -> circuit profile switch.
    /// </summary>
    public sealed class Phase3CoreIntegrationTests
    {
        [Fact]
        public void FullPhase3CoreLoop_StaysConsistentAcrossDomains()
        {
            // --- Garage economy (R01/R02)
            PlayerGarageState garage = new PlayerGarageState("p1", 60000);
            Assert.Equal(VehiclePurchaseResult.Ok, new VehicleDealerService().TryPurchase(garage, "proto_heavy_awd_45", "h45"));
            Assert.Equal(VehiclePurchaseResult.DuplicateVehicleId, new VehicleDealerService().TryPurchase(garage, "proto_compact_fwd_16", "h45"));
            PartsShopService shop = new PartsShopService();
            Assert.Equal(PartsShopResult.Ok, shop.TryPurchase(garage, "am_turbo_stage1"));
            Assert.Equal(PartsShopResult.Ok, shop.TryPurchase(garage, "am_gadget_rack"));
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, "h45", "am_turbo_stage1"));
            Assert.Equal(PartsShopResult.Ok, shop.TryInstall(garage, "h45", "am_gadget_rack"));
            Assert.Equal(60000 - 32000 - 4500 - 3000, garage.Credits);

            OwnedVehicleRecord car = garage.FindVehicle("h45")!;
            VehicleRosterEntry model = VehicleRosterCatalog.Find(car.VehicleSpecId)!;
            VehicleSpec spec = PartEffectComposer.ComposeSpec(model.CreateSpec(), car.InstalledParts);
            VehicleSetup setup = PartEffectComposer.ComposeSetup(PrototypeVehicleCatalog.CreateBaselineSetup(), car.InstalledParts);
            Assert.Equal(DrivetrainLayout.AllWheelDrive, spec.Drivetrain);

            // --- World zone (R04): start on the highway in STREET_ACTION, enter the port.
            WorldZoneTracker zones = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            zones.Update(new Vec3(100, 0, 100));
            VehicleSimulation sim = new VehicleSimulation(spec, setup, PhysicsProfilePresets.CreatePrototypeStreetAction(),
                zones.CurrentCapabilities, new AnalyticWorldCollisionQuery(0.0, 1.0), new Vec3(0, 0.7, 0), Quat.Identity);
            Assert.True(sim.SessionCapabilities.AllowTacticalGadgets);
            int transitions = 0;
            for (double x = 100; x >= -100; x -= 2)
                transitions += zones.Update(new Vec3(x, 0, 100)).HasValue ? 1 : 0; // highway -> urban
            for (double z = 100; z >= -100; z -= 2)
                transitions += zones.Update(new Vec3(-100, 0, z)).HasValue ? 1 : 0; // urban -> port
            Assert.Equal(2, transitions);
            Assert.Equal("zone_port", zones.CurrentZoneId);
            Assert.Equal(0.82, zones.CurrentDefaultGrip);

            // --- Police tier 2 deploys a spike strip (R06).
            StreetNotorietyState noto = new StreetNotorietyState("p1", 55.0);
            PoliceResponseTier response = new PoliceTacticsPlanner().ResolveResponse(noto.StreetNotoriety);
            Assert.True(response.Allows(PoliceTactic.SpikeStrip));
            sim.ApplyWheelPuncture(WheelIndex.FrontRight, SpikeStripInstance.DefaultPunctureSeverityPerPass);
            Assert.False(sim.DamageSnapshot.IsWrecked);

            // --- Cash-truck heist (R07) with NPC hits that must not touch insurance (INS-01).
            InsuranceDomainService insurance = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("p1", initialRiskScore: 20.0);
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            insurance.ApplyCollisionFact(new VehicleCollisionFact("h1", 1, 0.1,
                new ActorContext("p1", "heist", SessionType.VehicleActionHeist, ActorRole.HeistCrew),
                new ActorContext("escort", "heist", SessionType.VehicleActionHeist, ActorRole.HeistEscortNpc),
                "h45", "escort_v", 14000, 20, new PreImpactKinematicsSummary(0.5, 1, 0, 0.4, 22, 20, true)), risk, evaluator);
            Assert.Equal(20.0, risk.InsuranceRiskScore);

            MultiStageHeistRuntime heist = new MultiStageHeistRuntime(PrototypeHeistCatalog.CreateArmoredCashTruckHeist());
            heist.Start();
            Vec3 truck = new Vec3(-150, 0, -150);
            int creditsBeforeHeist = garage.Credits;
            heist.Step(new HeistTickObservation(new Vec3(-145, 0, -150), 40, truck, 30), garage, 0.1);
            for (int i = 0; i < 30; i++)
                heist.Step(new HeistTickObservation(new Vec3(-145, 0, -150), 5, truck, 3), garage, 0.1);
            Assert.Equal(HeistStageKind.Escape, heist.CurrentStage!.Kind);

            // Escape is decided by police abandoning pursuit, which is the only notoriety gain path (POLICE-01).
            PursuitEncounterService pursuit = new PursuitEncounterService();
            pursuit.HandlePursuitAbandoned(new PursuitAbandonedFact("ab1", 30.0, "enc1", "p1"), noto);
            Assert.Equal(55.0 + PursuitEncounterService.DefaultEscapeNotorietyGain, noto.StreetNotoriety);
            heist.Step(new HeistTickObservation(new Vec3(-250, 0, -250), 50, truck, 0, pursuitEscaped: true), garage, 0.1);
            heist.Step(new HeistTickObservation(new Vec3(-300, 0, -302), 6, truck, 0, pursuitEscaped: true), garage, 0.1);
            Assert.Equal(HeistMissionStatus.Completed, heist.Status);
            Assert.Equal(creditsBeforeHeist + 9000, garage.Credits);

            // --- Clean driving recovery uses the roster price band (Premium 0.85), never notoriety (INS-02).
            // Cumulative clean distance starts at 0 here, so the first 4 km run on the recovery ramp (decision 9).
            double startKm = risk.CleanDrivingDistanceMeters / 1000.0;
            double rampEffectiveKm = 0.5 * (insurance.RecoveryRateMultiplierAt(startKm) + insurance.RecoveryRateMultiplierAt(startKm + 4.0)) * 4.0;
            double recovered = insurance.ApplyCleanDrivingRecovery(risk, 4000.0, VehicleRosterCatalog.ResolveRecoveryScale(car));
            Assert.Equal(rampEffectiveKm * InsuranceDomainService.DefaultBaseRecoveryPerKm * 0.85, recovered, 9);

            // --- Credit comparison report (R03) from two observable stints.
            TelemetryRecorder recA = new TelemetryRecorder(120.0, 4), recB = new TelemetryRecorder(120.0, 4);
            VehicleSimulation stintB = new VehicleSimulation(spec, setup, PhysicsProfilePresets.CreatePrototypeStreetAction(),
                zones.CurrentCapabilities, new AnalyticWorldCollisionQuery(0.0, 1.0), new Vec3(0, 0.7, 0), Quat.Identity);
            for (int i = 0; i < 360; i++)
            {
                sim.Step(new VehicleInputFrame(throttle: 0.8)); recA.ObserveStep(sim);
                stintB.Step(new VehicleInputFrame(throttle: 0.8)); recB.ObserveStep(stintB);
            }
            int creditsBeforeReport = garage.Credits;
            var report = new DiagnosticsTierService().PurchaseComparisonReport(garage, recB.BuildBundle(stintB), recA.BuildBundle(sim), "clean", "punctured");
            Assert.Equal(DiagnosticPurchaseResult.Ok, report.Result);
            Assert.Equal(creditsBeforeReport - DiagnosticsTierService.DefaultComparisonReportCostCredits, garage.Credits);

            // --- Save / load round trip keeps garage, parts, notoriety and risk (R02 persistence).
            GaragePersistenceSnapshot saved = new GaragePersistenceSnapshot(garage, noto, risk, new RaceCompetitionState("p1"));
            GaragePersistenceSnapshot loaded = GaragePersistenceSerializer.Deserialize(GaragePersistenceSerializer.Serialize(saved));
            Assert.Equal(garage.Credits, loaded.Garage.Credits);
            Assert.Equal(2, loaded.Garage.FindVehicle("h45")!.InstalledParts.FindAll(p => p.Origin == PartOwnershipOrigin.PlayerAftermarket).Count);
            Assert.Equal(noto.StreetNotoriety, loaded.Notoriety.StreetNotoriety, 9);
            Assert.Equal(risk.InsuranceRiskScore, loaded.AccountRisk.InsuranceRiskScore, 9);

            // --- Entering the circuit switches to COMPETITIVE and drops gadget capability (R04 / PHYS-01).
            ZoneTransition? toCircuit = null;
            zones = new WorldZoneTracker(WorldZoneLayout.CreatePrototypeDistrict());
            zones.Update(new Vec3(100, 0, 100));
            for (double z = 100; z > -100 && toCircuit == null; z -= 2)
                toCircuit = zones.Update(new Vec3(100, 0, z));
            Assert.True(toCircuit!.Value.RequiresProfileSwitch);
            sim.SwitchPhysicsProfile(PhysicsProfilePresets.CreatePrototypeCompetitive(), toCircuit.Value.ToCapabilities);
            Assert.Equal(PhysicsProfilePresets.CompetitiveId, sim.ActiveProfile.ProfileId);
            Assert.False(sim.SessionCapabilities.AllowTacticalGadgets);
            Assert.True(PartEffectComposer.Summarize(car.InstalledParts).HasTacticalGadgetHardware); // gadget rack must come off before official grid
        }
    }
}
