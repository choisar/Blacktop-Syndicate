#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class RaceScrutineeringTests
    {
        private static VehicleSimulation CreateCoupeSimulation()
        {
            return new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OfficialRaceDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.58, 0.0),
                Quat.Identity);
        }

        [Fact]
        public void EvaluateOfficialScrutineering_PassesCleanUnequippedVehicle_WithoutAutoHealingState()
        {
            VehicleSimulation sim = CreateCoupeSimulation();
            sim.RestorePersistedCondition(
                cumulativeDamageNormalized: 0.20,
                flWear: 0.45,
                frWear: 0.40,
                rlWear: 0.50,
                rrWear: 0.35);

            VehicleConditionSnapshot snapshot = VehicleConditionSnapshot.FromSimulation(
                sim,
                overrideVehicleId: "car_clean_01",
                highestPartTier: 2);
            OfficialRaceClassRules rules = OfficialRaceClassRules.CreatePrototypeStreetClassRules();
            RaceScrutineeringAndResultService service = new RaceScrutineeringAndResultService();

            double coolantBefore = sim.CurrentState.Powertrain.CoolantTemperatureCelsius;

            ScrutineeringResult emptyResult = service.EvaluateOfficialScrutineering(
                snapshot,
                Array.Empty<MountedGadgetSpec>(),
                rules);
            ScrutineeringResult nullGadgetsResult = service.EvaluateOfficialScrutineering(
                snapshot,
                null,
                rules);

            Assert.True(emptyResult.Passed);
            Assert.Empty(emptyResult.FailureReasons);
            Assert.Same(snapshot, emptyResult.ObservedConditionUnmodified);
            Assert.True(nullGadgetsResult.Passed);
            Assert.Empty(nullGadgetsResult.FailureReasons);

            // Scrutineering must NEVER auto-heal or reset partial wear/damage/temperature
            Assert.Equal(0.50, emptyResult.ObservedConditionUnmodified.MaxTireWearNormalized, 8);
            Assert.Equal(0.20, emptyResult.ObservedConditionUnmodified.StructuralDamageNormalized, 8);
            Assert.Equal(coolantBefore, emptyResult.ObservedConditionUnmodified.CoolantTemperatureCelsius, 8);

            Assert.Equal(0.20, sim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.45, sim.CurrentState.FrontLeft.WearNormalized, 8);
            Assert.Equal(0.40, sim.CurrentState.FrontRight.WearNormalized, 8);
            Assert.Equal(0.50, sim.CurrentState.RearLeft.WearNormalized, 8);
            Assert.Equal(0.35, sim.CurrentState.RearRight.WearNormalized, 8);
            Assert.Equal(coolantBefore, sim.CurrentState.Powertrain.CoolantTemperatureCelsius, 8);
        }

        [Fact]
        public void EvaluateOfficialScrutineering_RejectsMountedTacticalGadgets_WhenDisallowed()
        {
            VehicleConditionSnapshot cleanSnapshot = new VehicleConditionSnapshot(
                vehicleId: "car_gadget_01",
                peakPowerKw: 300.0,
                curbMassKg: 1420.0,
                highestPartTier: 2,
                maxTireWearNormalized: 0.05,
                structuralDamageNormalized: 0.0,
                coolantTemperatureCelsius: 88.0);

            IReadOnlyList<MountedGadgetSpec> mountedGadgets = new[]
            {
                PrototypeGadgetCatalog.CreatePrototypeRammingBumper(),
                PrototypeGadgetCatalog.CreatePrototypeEmpEmitter()
            };

            OfficialRaceClassRules strictRules = OfficialRaceClassRules.CreatePrototypeStreetClassRules();
            RaceScrutineeringAndResultService service = new RaceScrutineeringAndResultService();

            ScrutineeringResult rejected = service.EvaluateOfficialScrutineering(
                cleanSnapshot,
                mountedGadgets,
                strictRules);

            Assert.False(strictRules.AllowTacticalGadgets);
            Assert.False(rejected.Passed);
            Assert.Contains(rejected.FailureReasons, r => r.Contains("tactical gadgets", StringComparison.OrdinalIgnoreCase));

            OfficialRaceClassRules openGadgetRules = new OfficialRaceClassRules(
                classId: "proto_open_gadget",
                maxPeakPowerKw: 340.0,
                minMassKg: 1180.0,
                maxPartTier: 3,
                maxAllowedTireWearNormalized: 0.70,
                maxAllowedStructuralDamageNormalized: 0.35,
                allowTacticalGadgets: true);

            ScrutineeringResult allowed = service.EvaluateOfficialScrutineering(
                cleanSnapshot,
                mountedGadgets,
                openGadgetRules);

            Assert.True(allowed.Passed);
            Assert.Empty(allowed.FailureReasons);
        }

        [Fact]
        public void EvaluateOfficialScrutineering_RejectsExcessiveWearOrDamage_WithoutResettingConditionOrSimulation()
        {
            OfficialRaceClassRules rules = OfficialRaceClassRules.CreatePrototypeStreetClassRules();
            RaceScrutineeringAndResultService service = new RaceScrutineeringAndResultService();

            // Case 1: Excessive tire wear (> MaxAllowedTireWearNormalized = 0.70)
            VehicleSimulation wornSim = CreateCoupeSimulation();
            wornSim.RestorePersistedCondition(
                cumulativeDamageNormalized: 0.12,
                flWear: 0.75,
                frWear: 0.22,
                rlWear: 0.18,
                rrWear: 0.20);
            VehicleConditionSnapshot wornSnapshot = VehicleConditionSnapshot.FromSimulation(wornSim);

            ScrutineeringResult wornResult = service.EvaluateOfficialScrutineering(
                wornSnapshot,
                Array.Empty<MountedGadgetSpec>(),
                rules);

            Assert.False(wornResult.Passed);
            Assert.Contains(wornResult.FailureReasons, r => r.Contains("Tire wear", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0.75, wornResult.ObservedConditionUnmodified.MaxTireWearNormalized, 8);
            Assert.Equal(0.12, wornResult.ObservedConditionUnmodified.StructuralDamageNormalized, 8);
            Assert.Equal(0.75, wornSim.CurrentState.FrontLeft.WearNormalized, 8);
            Assert.Equal(0.12, wornSim.CurrentState.CumulativeStructuralDamageNormalized, 8);

            // Case 2: Excessive structural damage (> MaxAllowedStructuralDamageNormalized = 0.35)
            VehicleSimulation damagedSim = CreateCoupeSimulation();
            damagedSim.RestorePersistedCondition(
                cumulativeDamageNormalized: 0.48,
                flWear: 0.15,
                frWear: 0.15,
                rlWear: 0.15,
                rrWear: 0.15);
            VehicleConditionSnapshot damagedSnapshot = VehicleConditionSnapshot.FromSimulation(damagedSim);

            ScrutineeringResult damagedResult = service.EvaluateOfficialScrutineering(
                damagedSnapshot,
                Array.Empty<MountedGadgetSpec>(),
                rules);

            Assert.False(damagedResult.Passed);
            Assert.Contains(damagedResult.FailureReasons, r => r.Contains("Structural damage", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0.48, damagedResult.ObservedConditionUnmodified.StructuralDamageNormalized, 8);
            Assert.Equal(0.15, damagedResult.ObservedConditionUnmodified.MaxTireWearNormalized, 8);
            Assert.Equal(0.48, damagedSim.CurrentState.CumulativeStructuralDamageNormalized, 8);
            Assert.Equal(0.15, damagedSim.CurrentState.FrontLeft.WearNormalized, 8);

            // Case 3: Power, mass, and part tier class rule violations
            VehicleConditionSnapshot outOfSpecSnapshot = new VehicleConditionSnapshot(
                vehicleId: "car_illegal_spec",
                peakPowerKw: 410.0,
                curbMassKg: 1050.0,
                highestPartTier: 4,
                maxTireWearNormalized: 0.10,
                structuralDamageNormalized: 0.05,
                coolantTemperatureCelsius: 90.0);

            ScrutineeringResult outOfSpecResult = service.EvaluateOfficialScrutineering(
                outOfSpecSnapshot,
                Array.Empty<MountedGadgetSpec>(),
                rules);

            Assert.False(outOfSpecResult.Passed);
            Assert.Equal(3, outOfSpecResult.FailureReasons.Count);
        }

        [Fact]
        public void RecordOfficialAndIllegalRaceFinish_UpdatesCompetitionLedgerAndPursuitContinuityFlags()
        {
            RaceScrutineeringAndResultService service = new RaceScrutineeringAndResultService();
            RaceCompetitionState competition = new RaceCompetitionState("driver_race_01");

            RaceFinishRecord officialPodium = service.RecordOfficialRaceFinish(
                competition,
                raceId: "off_race_01",
                vehicleId: "coupe_01",
                position: 2,
                elapsedSeconds: 142.35,
                cleanLapsDelta: 4,
                conductIncidents: 0);

            Assert.True(officialPodium.IsOfficial);
            Assert.True(officialPodium.PlacementLocked);
            Assert.False(officialPodium.PursuitContinuesPostFinish);
            Assert.Equal(2, officialPodium.Position);
            Assert.Equal(1, competition.OfficialRacesCompleted);
            Assert.Equal(1, competition.OfficialPodiums);
            Assert.Equal(1.20, competition.PrototypeSafetyRating, 8);

            RaceFinishRecord officialFifth = service.RecordOfficialRaceFinish(
                competition,
                raceId: "off_race_02",
                vehicleId: "coupe_01",
                position: 5,
                elapsedSeconds: 158.10,
                cleanLapsDelta: 1,
                conductIncidents: 2);

            Assert.True(officialFifth.IsOfficial);
            Assert.True(officialFifth.PlacementLocked);
            Assert.False(officialFifth.PursuitContinuesPostFinish);
            Assert.Equal(2, competition.OfficialRacesCompleted);
            Assert.Equal(1, competition.OfficialPodiums);
            Assert.Equal(0.95, competition.PrototypeSafetyRating, 8);

            RaceFinishRecord illegalWithPursuit = service.RecordIllegalRaceFinish(
                competition,
                raceId: "ill_race_01",
                vehicleId: "coupe_01",
                position: 1,
                elapsedSeconds: 98.50,
                activePolicePursuit: true);

            Assert.False(illegalWithPursuit.IsOfficial);
            Assert.True(illegalWithPursuit.PlacementLocked);
            Assert.True(illegalWithPursuit.PursuitContinuesPostFinish);
            Assert.Equal(1, competition.IllegalRacesCompleted);
            Assert.Equal(1, competition.IllegalWins);
            Assert.Equal(0.95, competition.PrototypeSafetyRating, 8);

            RaceFinishRecord illegalNoPursuit = service.RecordIllegalRaceFinish(
                competition,
                raceId: "ill_race_02",
                vehicleId: "coupe_01",
                position: 3,
                elapsedSeconds: 103.20,
                activePolicePursuit: false);

            Assert.False(illegalNoPursuit.IsOfficial);
            Assert.True(illegalNoPursuit.PlacementLocked);
            Assert.False(illegalNoPursuit.PursuitContinuesPostFinish);
            Assert.Equal(2, competition.IllegalRacesCompleted);
            Assert.Equal(1, competition.IllegalWins);
            Assert.Equal(4, competition.History.Count);
        }

        [Fact]
        public void RaceRankingsAndHistory_NeverAlterStreetNotorietyOrInsuranceRiskState()
        {
            StreetNotorietyState notoriety = new StreetNotorietyState(
                driverId: "driver_isolated",
                initialStreetNotoriety: 42.5,
                totalEscapes: 2,
                totalArrests: 1,
                totalLegalFinesCredits: 500,
                totalImpoundFeesCredits: 300);

            InsuranceRiskState insuranceRisk = new InsuranceRiskState(
                accountId: "acc_isolated",
                initialRiskScore: 18.0,
                cleanDrivingDistanceMeters: 1234.0,
                riskCycleCount: 1);

            RaceScrutineeringAndResultService service = new RaceScrutineeringAndResultService();
            RaceCompetitionState competition = new RaceCompetitionState("driver_isolated");

            VehicleSimulation sim = CreateCoupeSimulation();
            VehicleConditionSnapshot snapshot = VehicleConditionSnapshot.FromSimulation(sim);
            service.EvaluateOfficialScrutineering(snapshot, Array.Empty<MountedGadgetSpec>(), OfficialRaceClassRules.CreatePrototypeStreetClassRules());
            service.RecordOfficialRaceFinish(competition, "off_1", "car_1", 1, 90.0, 5, 0);
            service.RecordIllegalRaceFinish(competition, "ill_1", "car_1", 1, 75.0, activePolicePursuit: true);
            service.RecordIllegalRaceFinish(competition, "ill_2", "car_1", 4, 82.0, activePolicePursuit: false);

            Assert.Equal(42.5, notoriety.StreetNotoriety, 8);
            Assert.Equal(2, notoriety.TotalEscapes);
            Assert.Equal(1, notoriety.TotalArrests);
            Assert.Equal(500, notoriety.TotalLegalFinesCredits);
            Assert.Equal(300, notoriety.TotalImpoundFeesCredits);

            Assert.Equal(18.0, insuranceRisk.InsuranceRiskScore, 8);
            Assert.Equal(InsuranceRiskTier.Standard, insuranceRisk.RiskTier);
            Assert.Equal(1234.0, insuranceRisk.CleanDrivingDistanceMeters, 8);
            Assert.Equal(1, insuranceRisk.RiskCycleCount);

            // Reflection guardrail: race service and state never take Police or Insurance types
            Type[] isolatedTypes = new[] { typeof(RaceScrutineeringAndResultService), typeof(RaceCompetitionState) };
            foreach (Type type in isolatedTypes)
            {
                foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                {
                    Assert.False(IsPoliceOrInsuranceType(method.ReturnType), $"{type.Name}.{method.Name} return type leaked domain coupling.");
                    foreach (ParameterInfo p in method.GetParameters())
                        Assert.False(IsPoliceOrInsuranceType(p.ParameterType), $"{type.Name}.{method.Name} parameter {p.Name} leaked domain coupling.");
                }
            }
        }

        private static bool IsPoliceOrInsuranceType(Type t)
        {
            string? ns = t.Namespace;
            if (ns == null)
                return false;
            return ns.StartsWith("Blacktop.Core.Domain.Police", StringComparison.Ordinal) ||
                   ns.StartsWith("Blacktop.Core.Domain.Insurance", StringComparison.Ordinal);
        }
    }
}
