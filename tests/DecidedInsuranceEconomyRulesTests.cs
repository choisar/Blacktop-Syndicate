using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Tools.EconomySim;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>
    /// Owner decisions of 2026-12-16 applied to the core rules (insurance recovery, heist coverage, notoriety decay,
    /// arrest costs, price-band spread, per-in-game-day billing). Numbers are prototype values.
    /// </summary>
    public sealed class DecidedInsuranceEconomyRulesTests
    {
        private static readonly MechanicalWarningRecord[] NoWarnings = Array.Empty<MechanicalWarningRecord>();
        private static readonly MechanicalFailureFact[] NoFailures = Array.Empty<MechanicalFailureFact>();

        private static PreImpactKinematicsSummary Ram() =>
            new PreImpactKinematicsSummary(1.0, 0.95, 0.0, 0.35, 22.0, 22.0, steeredTowardTarget: true);

        private static VehicleCollisionFact Collision(string id, ActorRole sourceRole, ActorRole targetRole) =>
            new VehicleCollisionFact(id, 1, 1.0,
                new ActorContext("src", "open", SessionType.OpenWorld, sourceRole),
                new ActorContext("dst", "open", SessionType.OpenWorld, targetRole),
                "car-src", "car-dst", 12000.0, 22.0, Ram());

        // ---- Decision 1 + 9: civilian reset stays, and now really slows recovery -------------------------------

        [Fact]
        public void CivilianBump_KeepsScore_ButResetMakesNextRecoverySlower()
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator eval = new PrototypeCollisionIntentEvaluator();
            InsuranceRiskState clean = new InsuranceRiskState("clean", initialRiskScore: 80.0);
            InsuranceRiskState bumped = new InsuranceRiskState("bumped", initialRiskScore: 80.0);

            ins.ApplyCleanDrivingRecovery(clean, 10000.0, 1.0);
            ins.ApplyCleanDrivingRecovery(bumped, 10000.0, 1.0);
            Assert.Equal(clean.InsuranceRiskScore, bumped.InsuranceRiskScore, 9);

            double before = bumped.InsuranceRiskScore;
            Assert.Equal(CollisionIntentClassification.CivilianNpcTraffic,
                ins.ApplyCollisionFact(Collision("c1", ActorRole.UninvolvedPlayer, ActorRole.CivilianNpc), bumped, eval));
            Assert.Equal(before, bumped.InsuranceRiskScore);
            Assert.Equal(0.0, bumped.CleanDrivingDistanceMeters);

            double cleanDrop = ins.ApplyCleanDrivingRecovery(clean, 5000.0, 1.0);
            double bumpedDrop = ins.ApplyCleanDrivingRecovery(bumped, 5000.0, 1.0);
            Assert.True(bumpedDrop < cleanDrop * 0.75, $"after reset {bumpedDrop:F3} vs uninterrupted {cleanDrop:F3}");

            // After the ramp (10 km) the full rate applies: 5 km * base * 1.0.
            Assert.Equal(5.0 * InsuranceDomainService.DefaultBaseRecoveryPerKm, cleanDrop, 9);
        }

        [Fact]
        public void CumulativeRecovery_IsPathIndependentForSplitSegments()
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceRiskState one = new InsuranceRiskState("one", initialRiskScore: 90.0);
            InsuranceRiskState many = new InsuranceRiskState("many", initialRiskScore: 90.0);

            ins.ApplyCleanDrivingRecovery(one, 14000.0, 0.85);
            for (int i = 0; i < 140; i++)
                ins.ApplyCleanDrivingRecovery(many, 100.0, 0.85);

            Assert.Equal(one.InsuranceRiskScore, many.InsuranceRiskScore, 6);
            Assert.Equal(14000.0, many.CleanDrivingDistanceMeters, 6);

            // 0..10 km ramp averages (floor + 1) / 2, then 4 km at full rate.
            double expectedKm = 10.0 * (InsuranceDomainService.DefaultRecoveryRampFloor + 1.0) / 2.0 + 4.0;
            Assert.Equal(90.0 - expectedKm * InsuranceDomainService.DefaultBaseRecoveryPerKm * 0.85, one.InsuranceRiskScore, 6);
        }

        // ---- R05 review: NPC sources are never PvP ------------------------------------------------------------

        [Theory]
        [InlineData(ActorRole.CivilianNpc, CollisionIntentClassification.CivilianNpcTraffic)]
        [InlineData(ActorRole.PoliceUnit, CollisionIntentClassification.CivilianNpcTraffic)]
        [InlineData(ActorRole.HeistTargetNpc, CollisionIntentClassification.HeistNpcAction)]
        [InlineData(ActorRole.HeistEscortNpc, CollisionIntentClassification.HeistNpcAction)]
        public void NpcSourceRammingPlayer_IsNeverPvp_AndNeverRaisesRisk(ActorRole npcRole, CollisionIntentClassification expected)
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("victim");
            CollisionIntentClassification got = ins.ApplyCollisionFact(
                Collision("npc", npcRole, ActorRole.UninvolvedPlayer), risk, new PrototypeCollisionIntentEvaluator());

            Assert.Equal(expected, got);
            Assert.Equal(0.0, risk.InsuranceRiskScore);
        }

        // ---- Decision 6: heist self-damage partially covered ---------------------------------------------------

        [Fact]
        public void HeistSelfDamage_IsPartiallyCovered_AndDefaultArgumentKeepsOldClaims()
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("acc"); // Low tier: copay 10%, deductible cap 4% of value
            const double value = 50000.0;

            CoverageClaimResult heist = ins.EvaluateRepairClaim(risk, value, NoWarnings, NoFailures, 0.0, 0.0, heistSelfDamageRepairCredits: 4000.0);
            double ratio = InsuranceDomainService.DefaultHeistSelfDamageCoverageRatio;
            double coveredShare = 4000.0 * ratio;
            double copay = System.Math.Min(coveredShare * 0.10, value * 0.04);
            Assert.Equal(4000.0 * (1.0 - ratio), heist.HeistUncoveredCredits, 9);
            Assert.Equal(coveredShare - copay, heist.CoveredRepairCredits, 9);
            Assert.Equal(4000.0 * (1.0 - ratio) + copay, heist.DriverOutOfPocketCredits, 9);

            CoverageClaimResult normal = ins.EvaluateRepairClaim(risk, value, NoWarnings, NoFailures, 4000.0, 0.0);
            Assert.Equal(0.0, normal.HeistUncoveredCredits);
            Assert.True(normal.CoveredRepairCredits > heist.CoveredRepairCredits);

            CoverageClaimResult none = new InsuranceDomainService(heistSelfDamageCoverageRatio: 0.0)
                .EvaluateRepairClaim(risk, value, NoWarnings, NoFailures, 0.0, 0.0, 4000.0);
            Assert.Equal(0.0, none.CoveredRepairCredits);
            Assert.Equal(4000.0, none.DriverOutOfPocketCredits, 9);
        }

        // ---- Decision 8: weights kept, time decay added ----------------------------------------------------------

        [Fact]
        public void PvpWeightsUnchanged_AndDailyDecayLowersRiskWithoutTouchingCleanDistance()
        {
            Assert.Equal(15.0, InsuranceDomainService.DefaultPvpHarmRiskDelta);
            Assert.Equal(2.0, InsuranceDomainService.DefaultAggravatedDisruptionMultiplier);

            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("acc", initialRiskScore: 100.0, cleanDrivingDistanceMeters: 1234.0, riskCycleCount: 2);
            double dropped = ins.ApplyDailyRiskDecay(risk, 1.0);

            Assert.Equal(InsuranceDomainService.DefaultDailyRiskDecayPoints / (1.0 + 0.35 * 2), dropped, 9);
            Assert.Equal(1234.0, risk.CleanDrivingDistanceMeters);
            Assert.Equal(0.0, ins.ApplyDailyRiskDecay(risk, 0.0));

            InsuranceRiskState small = new InsuranceRiskState("small", initialRiskScore: 3.0);
            ins.ApplyDailyRiskDecay(small, 1.0);
            Assert.Equal(0.0, small.InsuranceRiskScore);
            Assert.Equal(1, small.RiskCycleCount);
        }

        // ---- Decision 7: notoriety cap/decay, higher arrest cost -------------------------------------------------

        [Fact]
        public void Notoriety_IsCapped_AndDecaysPerGameDay()
        {
            PursuitEncounterService pursuit = new PursuitEncounterService();
            StreetNotorietyState noto = new StreetNotorietyState("d1", initialStreetNotoriety: 140.0);
            pursuit.HandlePursuitAbandoned(new PursuitAbandonedFact("ab", 1.0, "enc", "d1"), noto);
            Assert.Equal(PursuitEncounterService.DefaultStreetNotorietyCap, noto.StreetNotoriety);
            Assert.True(PursuitEncounterService.DefaultStreetNotorietyCap > PoliceTacticsPlanner.DefaultTier3Threshold);

            double removed = pursuit.ApplyDailyNotorietyDecay(noto, 2.0);
            Assert.Equal(2.0 * PursuitEncounterService.DefaultNotorietyDecayPerGameDay, removed, 9);

            StreetNotorietyState low = new StreetNotorietyState("d2", initialStreetNotoriety: 5.0);
            pursuit.ApplyDailyNotorietyDecay(low, 1.0);
            Assert.Equal(0.0, low.StreetNotoriety);
        }

        [Fact]
        public void ArrestPenalty_ScalesWithNotorietyBeforeTheArrestDrop_AndExceedsOldCost()
        {
            PursuitEncounterService pursuit = new PursuitEncounterService();
            ArrestPenaltySchedule schedule = new ArrestPenaltySchedule();
            StreetNotorietyState noto = new StreetNotorietyState("d1", initialStreetNotoriety: 100.0);

            ArrestPenalty p = pursuit.HandlePlayerArrested(
                new PlayerArrestedFact("ar", 1.0, "enc", "d1", "car", false), noto, schedule);

            Assert.Equal(ArrestPenaltySchedule.DefaultBaseLegalFineCredits + 3000, p.LegalFineCredits);
            Assert.Equal(ArrestPenaltySchedule.DefaultImpoundReleaseFeeCredits, p.ImpoundReleaseFeeCredits);
            Assert.Equal(p.LegalFineCredits, noto.TotalLegalFinesCredits);
            Assert.Equal(100.0 - PursuitEncounterService.DefaultArrestNotorietyLoss, noto.StreetNotoriety);
            Assert.True(schedule.Compute(0.0).TotalCredits > 1500 + 800, "arrest at zero notoriety must cost more than the R10 1,500 + 800");
        }

        // ---- Decision 10: narrower price-band spread -------------------------------------------------------------

        [Fact]
        public void PriceBandRecoveryScales_AreNarrowed()
        {
            double[] scales = VehicleRosterCatalog.All.Select(e => e.PriceBandRecoveryScale).ToArray();
            Assert.Equal(new[] { 1.3, 1.0, 0.85, 0.7 }, scales);
            Assert.True(scales.Max() / scales.Min() < 2.0);
        }

        // ---- Decision 11: per in-game-day billing ---------------------------------------------------------------

        [Fact]
        public void DailyBill_IsPremiumOverTerm_StorageIsDiscounted_AndSameDayIsNotBilledTwice()
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceBillingService billing = new InsuranceBillingService(ins);
            InsuranceRiskState risk = new InsuranceRiskState("acc");
            VehicleInsurancePolicy driven = new VehicleInsurancePolicy("a", 70000.0);
            VehicleInsurancePolicy stored = new VehicleInsurancePolicy("b", 70000.0, inStorage: true);

            int dailyFull = (int)System.Math.Round(70000.0 * 0.015 / InsuranceDomainService.PremiumTermGameDays, MidpointRounding.AwayFromZero);
            Assert.Equal(dailyFull, billing.ComputeDailyPremiumCredits(risk, driven));
            Assert.Equal((int)System.Math.Round(70000.0 * 0.015 / InsuranceDomainService.PremiumTermGameDays * InsuranceBillingService.DefaultStorageRateFraction,
                MidpointRounding.AwayFromZero), billing.ComputeDailyPremiumCredits(risk, stored));

            var policies = new[] { driven, stored };
            DailyBillingResult day1 = billing.BillGameDay(1, risk, policies, 100000);
            Assert.Equal(day1.Lines.Sum(l => l.PaidCredits), day1.TotalPaidCredits);
            Assert.Equal(0, billing.BillGameDay(1, risk, policies, 100000).TotalPaidCredits);
            Assert.Equal(day1.TotalPaidCredits, billing.BillGameDay(2, risk, policies, 100000).TotalPaidCredits);
        }

        [Fact]
        public void NonPayment_GoesOverdueThenLapses_LapsedClaimsAreUncovered_AndReinstateRestores()
        {
            InsuranceDomainService ins = new InsuranceDomainService();
            InsuranceBillingService billing = new InsuranceBillingService(ins);
            InsuranceRiskState risk = new InsuranceRiskState("acc");
            VehicleInsurancePolicy p = new VehicleInsurancePolicy("a", 70000.0);
            var policies = new[] { p };
            int daily = billing.ComputeDailyPremiumCredits(risk, p);

            for (int day = 1; day <= InsuranceBillingService.DefaultGracePeriodGameDays; day++)
            {
                billing.BillGameDay(day, risk, policies, 0);
                Assert.Equal(InsurancePolicyStatus.Overdue, p.Status);
                Assert.True(p.IsCoverageActive);
            }
            Assert.True(p.ArrearsCredits > daily * InsuranceBillingService.DefaultGracePeriodGameDays, "late fees accrue on arrears");

            billing.BillGameDay(InsuranceBillingService.DefaultGracePeriodGameDays + 1, risk, policies, 0);
            Assert.Equal(InsurancePolicyStatus.Lapsed, p.Status);
            int arrearsAtLapse = p.ArrearsCredits;

            DailyBillingResult whileLapsed = billing.BillGameDay(10, risk, policies, 1_000_000);
            Assert.Equal(0, whileLapsed.TotalPaidCredits);
            Assert.Equal(arrearsAtLapse, p.ArrearsCredits);

            CoverageClaimResult claim = ins.EvaluateRepairClaim(risk, 70000.0, NoWarnings, NoFailures, 5000.0, 0.0);
            CoverageClaimResult lapsedClaim = InsuranceBillingService.ApplyPolicyStatus(p, claim);
            Assert.Equal(0.0, lapsedClaim.CoveredRepairCredits);
            Assert.Equal(5000.0, lapsedClaim.DriverOutOfPocketCredits, 9);

            Assert.Equal(0, billing.TryReinstate(p, arrearsAtLapse - 1));
            Assert.Equal(arrearsAtLapse, billing.TryReinstate(p, arrearsAtLapse));
            Assert.Equal(InsurancePolicyStatus.Active, p.Status);
            Assert.Same(claim, InsuranceBillingService.ApplyPolicyStatus(p, claim));
        }

        [Fact]
        public void PayingInFullDuringGrace_ClearsArrears()
        {
            InsuranceBillingService billing = new InsuranceBillingService(new InsuranceDomainService());
            InsuranceRiskState risk = new InsuranceRiskState("acc");
            VehicleInsurancePolicy p = new VehicleInsurancePolicy("a", 70000.0);
            billing.BillGameDay(1, risk, new[] { p }, 0);
            Assert.Equal(InsurancePolicyStatus.Overdue, p.Status);

            DailyBillingResult r = billing.BillGameDay(2, risk, new[] { p }, 100000);
            Assert.Equal(InsurancePolicyStatus.Active, p.Status);
            Assert.Equal(0, p.ArrearsCredits);
            Assert.True(r.Lines[0].LateFeeCredits > 0);
        }

        // ---- EconomySim comparison ------------------------------------------------------------------------------

        [Fact]
        public void AdoptedCandidate_MatchesCoreDefaults_AndImprovesOnR10()
        {
            BalanceCandidate c = BalanceCandidate.Adopted;
            Assert.Equal(InsuranceDomainService.DefaultBaseRecoveryPerKm, c.BaseRecoveryPerKm);
            Assert.Equal(InsuranceDomainService.DefaultDailyRiskDecayPoints, c.DailyRiskDecay);
            Assert.Equal(PursuitEncounterService.DefaultStreetNotorietyCap, c.NotorietyCap);
            double[] roster = VehicleRosterCatalog.All.Select(e => e.PriceBandRecoveryScale).ToArray();
            Assert.Equal(roster, new[] { c.BudgetScale, c.MidScale, c.PremiumScale, c.ExoticScale });

            BalanceCandidate r10 = BalanceCandidate.All[0];
            int before = EconomySimulation.DaysToRecover(r10, r10.ExoticScale, 200.0, 85.0, 25.0);
            int after = EconomySimulation.DaysToRecover(c, c.ExoticScale, 200.0, 85.0, 25.0);
            Assert.True(after > 0 && after < before, $"exotic Extreme exit {after} vs R10 {before}");

            var heistBefore = EconomySimulation.RunMatrix(30, 20261215, r10).Where(r => r.Persona.Id == "heist").ToList();
            var heistAfter = EconomySimulation.RunMatrix(30, 20261215, c).Where(r => r.Persona.Id == "heist").ToList();
            Assert.True(heistAfter.Max(r => r.Days.Max(d => d.Notoriety)) <= PursuitEncounterService.DefaultStreetNotorietyCap);
            Assert.True(heistAfter.Average(r => r.Days.Last().Credits) < heistBefore.Average(r => r.Days.Last().Credits));

            var reform = EconomySimulation.RunMatrix(30, 20261215, c).Where(r => r.Persona.Id == "pvp_reform");
            Assert.All(reform, r => Assert.NotEqual(InsuranceRiskTier.Extreme, r.Days.Last().Tier));

            Assert.Contains("| 후보 |", EconomySimulation.ToComparisonMarkdown(10, 1));
        }
    }
}
