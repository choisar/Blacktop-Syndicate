using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;

namespace Blacktop.Tools.EconomySim
{
    /// <summary>
    /// Player behaviour profile for the headless economy/insurance simulator (T4-11).
    /// Every number here is a scenario assumption for decision support, not a game rule. [추정]
    /// </summary>
    public sealed class Persona
    {
        public string Id { get; }
        public string DisplayName { get; }
        public double CleanKmPerDay { get; }
        public double DeliberatePvpHitsPerDay { get; }
        public double IllegalRaceDisruptionsPerDay { get; }
        public double CivilianBumpsPerDay { get; }
        public double HeistsPerDay { get; }
        public double HeistSuccessRate { get; }
        public double PursuitEscapeRate { get; }
        public double LegalRaceIncomePerDay { get; }

        /// <summary>From this day on the persona stops deliberate PvP / race disruption (0 = never). Used to measure Extreme exit.</summary>
        public int ReformFromDay { get; }

        public Persona(string id, string displayName, double cleanKmPerDay, double deliberatePvpHitsPerDay,
            double illegalRaceDisruptionsPerDay, double civilianBumpsPerDay, double heistsPerDay, double heistSuccessRate,
            double pursuitEscapeRate, double legalRaceIncomePerDay, int reformFromDay = 0)
        {
            ReformFromDay = reformFromDay;
            Id = id;
            DisplayName = displayName;
            CleanKmPerDay = cleanKmPerDay;
            DeliberatePvpHitsPerDay = deliberatePvpHitsPerDay;
            IllegalRaceDisruptionsPerDay = illegalRaceDisruptionsPerDay;
            CivilianBumpsPerDay = civilianBumpsPerDay;
            HeistsPerDay = heistsPerDay;
            HeistSuccessRate = heistSuccessRate;
            PursuitEscapeRate = pursuitEscapeRate;
            LegalRaceIncomePerDay = legalRaceIncomePerDay;
        }

        public static IReadOnlyList<Persona> Defaults { get; } = new[]
        {
            new Persona("safe", "안전 운전 레이서", cleanKmPerDay: 60, deliberatePvpHitsPerDay: 0, illegalRaceDisruptionsPerDay: 0,
                civilianBumpsPerDay: 0.3, heistsPerDay: 0, heistSuccessRate: 0, pursuitEscapeRate: 0, legalRaceIncomePerDay: 2500),
            new Persona("pvp", "공격적 PvP", cleanKmPerDay: 25, deliberatePvpHitsPerDay: 1.5, illegalRaceDisruptionsPerDay: 0.3,
                civilianBumpsPerDay: 1.0, heistsPerDay: 0.3, heistSuccessRate: 0.5, pursuitEscapeRate: 0.5, legalRaceIncomePerDay: 800),
            new Persona("heist", "하이스트 중심", cleanKmPerDay: 35, deliberatePvpHitsPerDay: 0.1, illegalRaceDisruptionsPerDay: 0,
                civilianBumpsPerDay: 2.0, heistsPerDay: 1.2, heistSuccessRate: 0.65, pursuitEscapeRate: 0.6, legalRaceIncomePerDay: 300),
            new Persona("pvp_reform", "공격적 PvP → 20일차부터 자제", cleanKmPerDay: 25, deliberatePvpHitsPerDay: 1.5, illegalRaceDisruptionsPerDay: 0.3,
                civilianBumpsPerDay: 1.0, heistsPerDay: 0.3, heistSuccessRate: 0.5, pursuitEscapeRate: 0.5, legalRaceIncomePerDay: 800,
                reformFromDay: 20)
        };
    }

    public sealed class DailyRow
    {
        public int Day { get; set; }
        public int Credits { get; set; }
        public double RiskScore { get; set; }
        public InsuranceRiskTier Tier { get; set; }
        public int RiskCycles { get; set; }
        public double PremiumQuote { get; set; }
        public double DeductibleCapQuote { get; set; }
        public double Notoriety { get; set; }
        public int Arrests { get; set; }
        public int PremiumPaid { get; set; }
        public int ArrestCostPaid { get; set; }
        public int HeistRepairOutOfPocket { get; set; }
        public InsurancePolicyStatus PolicyStatus { get; set; }
    }

    public sealed class RunResult
    {
        public Persona Persona { get; }
        public VehicleRosterEntry Vehicle { get; }
        public IReadOnlyList<DailyRow> Days { get; }
        public BalanceCandidate Candidate { get; }

        public RunResult(Persona persona, VehicleRosterEntry vehicle, IReadOnlyList<DailyRow> days, BalanceCandidate candidate)
        {
            Candidate = candidate;
            Persona = persona;
            Vehicle = vehicle;
            Days = days;
        }
    }

    /// <summary>
    /// One tunable parameter set for the comparison run (2026-12-16 decisions 5/7/8/9/10). "A" reproduces the R10
    /// prototype constants; "C" is the set adopted as the core default. [Prototype / Non-Final]
    /// </summary>
    public sealed class BalanceCandidate
    {
        public string Id { get; }
        public string DisplayName { get; }
        public int BaseLegalFine { get; }
        public double FinePerNotorietyPoint { get; }
        public int ImpoundFee { get; }
        public double NotorietyCap { get; }
        public double NotorietyDecayPerDay { get; }
        public double BaseRecoveryPerKm { get; }
        public double DailyRiskDecay { get; }
        public double RampFloor { get; }
        public double RampKm { get; }
        public double BudgetScale { get; }
        public double MidScale { get; }
        public double PremiumScale { get; }
        public double ExoticScale { get; }

        public BalanceCandidate(string id, string displayName, int baseLegalFine, double finePerNotorietyPoint, int impoundFee,
            double notorietyCap, double notorietyDecayPerDay, double baseRecoveryPerKm, double dailyRiskDecay,
            double rampFloor, double rampKm, double budgetScale, double midScale, double premiumScale, double exoticScale)
        {
            Id = id; DisplayName = displayName; BaseLegalFine = baseLegalFine; FinePerNotorietyPoint = finePerNotorietyPoint;
            ImpoundFee = impoundFee; NotorietyCap = notorietyCap; NotorietyDecayPerDay = notorietyDecayPerDay;
            BaseRecoveryPerKm = baseRecoveryPerKm; DailyRiskDecay = dailyRiskDecay; RampFloor = rampFloor; RampKm = rampKm;
            BudgetScale = budgetScale; MidScale = midScale; PremiumScale = premiumScale; ExoticScale = exoticScale;
        }

        public double ScaleFor(VehiclePriceBand band)
        {
            switch (band)
            {
                case VehiclePriceBand.Budget: return BudgetScale;
                case VehiclePriceBand.Mid: return MidScale;
                case VehiclePriceBand.Premium: return PremiumScale;
                case VehiclePriceBand.Exotic: return ExoticScale;
                default: return 1.0;
            }
        }

        /// <summary>A = R10 constants (before), B = mild, C = adopted default (matches core defaults), D = strict.</summary>
        public static IReadOnlyList<BalanceCandidate> All { get; } = new[]
        {
            new BalanceCandidate("A", "A 기존(R10)", 1500, 0.0, 800, double.MaxValue, 0.0, 1.5, 0.0, 1.0, 0.0, 1.6, 1.0, 0.75, 0.5),
            new BalanceCandidate("B", "B 완만", 2500, 20.0, 1200, 150.0, 8.0, 1.75, 6.0, 0.25, 10.0, 1.3, 1.0, 0.85, 0.7),
            new BalanceCandidate("C", "C 기본안(채택)",
                ArrestPenaltySchedule.DefaultBaseLegalFineCredits, ArrestPenaltySchedule.DefaultFinePerNotorietyPoint,
                ArrestPenaltySchedule.DefaultImpoundReleaseFeeCredits,
                PursuitEncounterService.DefaultStreetNotorietyCap, PursuitEncounterService.DefaultNotorietyDecayPerGameDay,
                InsuranceDomainService.DefaultBaseRecoveryPerKm, InsuranceDomainService.DefaultDailyRiskDecayPoints,
                InsuranceDomainService.DefaultRecoveryRampFloor, InsuranceDomainService.DefaultRecoveryRampKm,
                1.3, 1.0, 0.85, 0.7),
            new BalanceCandidate("D", "D 강함", 4500, 45.0, 2500, 120.0, 18.0, 2.5, 15.0, 0.25, 10.0, 1.2, 1.0, 0.9, 0.8)
        };

        public static BalanceCandidate Adopted => All[2];
    }

    /// <summary>
    /// Runs the real core domain services (insurance, intent evaluator, pursuit/notoriety) over simulated days.
    /// It never changes a formula: it reports what a <see cref="BalanceCandidate"/> produces. Since 2026-12-16 premiums are
    /// billed per in-game day (decision 11), heist self-damage is partially insured (decision 6), and notoriety/risk decay daily.
    /// </summary>
    public static class EconomySimulation
    {
        // Scenario assumptions for the sim only. [추정]
        public const int StartingCredits = 60000;
        public const int HeistRewardCredits = 9000;

        public static RunResult Run(Persona persona, VehicleRosterEntry vehicle, int days, ulong seed) =>
            Run(persona, vehicle, days, seed, BalanceCandidate.Adopted);

        public static RunResult Run(Persona persona, VehicleRosterEntry vehicle, int days, ulong seed, BalanceCandidate c)
        {
            if (persona == null) throw new ArgumentNullException(nameof(persona));
            if (vehicle == null) throw new ArgumentNullException(nameof(vehicle));
            if (c == null) throw new ArgumentNullException(nameof(c));

            Rng rng = new Rng(seed);
            InsuranceDomainService insurance = new InsuranceDomainService(
                baseRecoveryPerKm: c.BaseRecoveryPerKm, recoveryRampFloor: c.RampFloor, recoveryRampKm: c.RampKm,
                dailyRiskDecayPoints: c.DailyRiskDecay);
            InsuranceBillingService billing = new InsuranceBillingService(insurance);
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            PursuitEncounterService pursuit = new PursuitEncounterService(
                notorietyCap: c.NotorietyCap, notorietyDecayPerGameDay: c.NotorietyDecayPerDay);
            ArrestPenaltySchedule arrestSchedule = new ArrestPenaltySchedule(c.BaseLegalFine, c.FinePerNotorietyPoint, c.ImpoundFee);
            InsuranceRiskState risk = new InsuranceRiskState("sim");
            StreetNotorietyState noto = new StreetNotorietyState("sim");
            OwnedVehicleRecord car = vehicle.CreateOwnedRecord("sim_car");
            VehicleInsurancePolicy policy = new VehicleInsurancePolicy(car.VehicleId, vehicle.BaseValueCredits);
            VehicleInsurancePolicy[] policies = { policy };
            double recoveryScale = c.ScaleFor(vehicle.PriceBand);
            MechanicalWarningRecord[] noWarnings = Array.Empty<MechanicalWarningRecord>();
            MechanicalFailureFact[] noFailures = Array.Empty<MechanicalFailureFact>();
            int credits = StartingCredits - vehicle.BaseValueCredits;
            long eventId = 0;
            List<DailyRow> rows = new List<DailyRow>(days);

            for (int day = 1; day <= days; day++)
            {
                bool reformed = persona.ReformFromDay > 0 && day >= persona.ReformFromDay;
                int pvp = reformed ? 0 : rng.Poisson(persona.DeliberatePvpHitsPerDay);
                int disrupt = reformed ? 0 : rng.Poisson(persona.IllegalRaceDisruptionsPerDay);
                int civ = rng.Poisson(persona.CivilianBumpsPerDay);
                int heists = rng.Poisson(persona.HeistsPerDay);

                // Split the day's clean distance into segments between incidents, in a random order.
                int incidents = pvp + disrupt + civ;
                double segmentKm = persona.CleanKmPerDay / (incidents + 1);
                List<int> order = new List<int>();
                for (int i = 0; i < pvp; i++) order.Add(0);
                for (int i = 0; i < disrupt; i++) order.Add(1);
                for (int i = 0; i < civ; i++) order.Add(2);
                rng.Shuffle(order);

                insurance.ApplyCleanDrivingRecovery(risk, segmentKm * 1000.0, recoveryScale);
                foreach (int kind in order)
                {
                    insurance.ApplyCollisionFact(MakeFact(kind, ++eventId), risk, evaluator);
                    insurance.ApplyCleanDrivingRecovery(risk, segmentKm * 1000.0, recoveryScale);
                }

                int arrestCost = 0, heistRepair = 0;
                for (int h = 0; h < heists; h++)
                {
                    if (rng.NextUnit() < persona.HeistSuccessRate)
                        credits += HeistRewardCredits;

                    // Self-damage during the heist: 1x..3x the vehicle's base repair cost, partially insured (decision 6).
                    double damage = vehicle.BaseRepairCostCredits * (1.0 + 2.0 * rng.NextUnit());
                    CoverageClaimResult claim = InsuranceBillingService.ApplyPolicyStatus(policy,
                        insurance.EvaluateRepairClaim(risk, vehicle.BaseValueCredits, noWarnings, noFailures, 0.0, 0.0, damage));
                    heistRepair += (int)System.Math.Round(claim.DriverOutOfPocketCredits);

                    if (rng.NextUnit() < persona.PursuitEscapeRate)
                    {
                        pursuit.HandlePursuitAbandoned(new PursuitAbandonedFact($"ab{++eventId}", day, "enc", "sim"), noto);
                    }
                    else
                    {
                        ArrestPenalty penalty = pursuit.HandlePlayerArrested(
                            new PlayerArrestedFact($"ar{++eventId}", day, "enc", "sim", car.VehicleId, false), noto, arrestSchedule);
                        arrestCost += penalty.TotalCredits;
                    }
                }
                credits -= arrestCost + heistRepair;

                credits += (int)System.Math.Round(persona.LegalRaceIncomePerDay * (0.8 + 0.4 * rng.NextUnit()));

                // End of in-game day: time-based decays, then the daily insurance bill (decision 11).
                insurance.ApplyDailyRiskDecay(risk, 1.0);
                pursuit.ApplyDailyNotorietyDecay(noto, 1.0);
                if (policy.Status == InsurancePolicyStatus.Lapsed)
                    credits -= billing.TryReinstate(policy, credits); // the player reinstates as soon as arrears are affordable
                DailyBillingResult bill = billing.BillGameDay(day, risk, policies, credits);
                credits -= bill.TotalPaidCredits;

                VehicleInsuranceQuote quote = insurance.ComputeVehicleQuote(risk, vehicle.BaseValueCredits, car.VehicleId);
                rows.Add(new DailyRow
                {
                    Day = day,
                    Credits = credits,
                    RiskScore = risk.InsuranceRiskScore,
                    Tier = risk.RiskTier,
                    RiskCycles = risk.RiskCycleCount,
                    PremiumQuote = quote.PremiumCredits,
                    DeductibleCapQuote = quote.DeductibleCapCredits,
                    Notoriety = noto.StreetNotoriety,
                    Arrests = noto.TotalArrests,
                    PremiumPaid = bill.TotalPaidCredits,
                    ArrestCostPaid = arrestCost,
                    HeistRepairOutOfPocket = heistRepair,
                    PolicyStatus = policy.Status
                });
            }

            return new RunResult(persona, vehicle, rows, c);
        }

        public static IReadOnlyList<RunResult> RunMatrix(int days, ulong seed) => RunMatrix(days, seed, BalanceCandidate.Adopted);

        public static IReadOnlyList<RunResult> RunMatrix(int days, ulong seed, BalanceCandidate candidate)
        {
            List<RunResult> results = new List<RunResult>();
            ulong s = seed;
            foreach (Persona p in Persona.Defaults)
            {
                foreach (VehicleRosterEntry v in VehicleRosterCatalog.All)
                    results.Add(Run(p, v, days, s++, candidate));
            }
            return results;
        }

        /// <summary>
        /// Candidate comparison: same seeds for every candidate, so differences come only from the parameters.
        /// </summary>
        public static string ToComparisonMarkdown(int days, ulong seed)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"| 후보 | 안전 운전 평균 크레딧 | 하이스트 평균 크레딧 | 하이스트÷안전 | 체포 1회 평균 비용 | 하이스트 악명 최고/마지막 | 악명 100 이상 일수(하이스트) | PvP 마지막 등급(4대) | PvP Extreme 일수 비율 | PvP 평균 최종 위험도 | 자제 직전 위험도 | 자제 후 Extreme 탈출(일) | 자제 후 Low 복귀(일) | 미납·실효 일수 |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---|---:|---:|---|---:|---:|---:|");
            foreach (BalanceCandidate c in BalanceCandidate.All)
            {
                IReadOnlyList<RunResult> rs = RunMatrix(days, seed, c);
                double safe = Avg(rs, "safe", r => r.Days[r.Days.Count - 1].Credits);
                double heist = Avg(rs, "heist", r => r.Days[r.Days.Count - 1].Credits);
                int arrests = 0; long arrestCost = 0; double notoPeak = 0, notoLast = 0; int notoHighDays = 0, heistRuns = 0;
                int pvpExtremeDays = 0, pvpDays = 0, overdue = 0;
                List<string> pvpTiers = new List<string>();
                List<string> exitDays = new List<string>(), lowDays = new List<string>(), reformScores = new List<string>();
                double pvpFinal = 0; int pvpRuns = 0;
                foreach (RunResult r in rs)
                {
                    foreach (DailyRow d in r.Days)
                    {
                        arrestCost += d.ArrestCostPaid;
                        if (d.PolicyStatus != InsurancePolicyStatus.Active) overdue++;
                    }
                    arrests += r.Days[r.Days.Count - 1].Arrests;
                    if (r.Persona.Id == "heist")
                    {
                        heistRuns++;
                        foreach (DailyRow d in r.Days) { notoPeak = System.Math.Max(notoPeak, d.Notoriety); if (d.Notoriety >= 100.0) notoHighDays++; }
                        notoLast += r.Days[r.Days.Count - 1].Notoriety;
                    }
                    if (r.Persona.Id == "pvp")
                    {
                        pvpTiers.Add(r.Days[r.Days.Count - 1].Tier.ToString());
                        pvpFinal += r.Days[r.Days.Count - 1].RiskScore; pvpRuns++;
                        foreach (DailyRow d in r.Days) { pvpDays++; if (d.Tier == InsuranceRiskTier.Extreme) pvpExtremeDays++; }
                    }
                    if (r.Persona.Id == "pvp_reform")
                    {
                        int before = r.Persona.ReformFromDay - 2; // row index of the last aggressive day
                        reformScores.Add(before >= 0 && before < r.Days.Count ? r.Days[before].RiskScore.ToString("F0", CultureInfo.InvariantCulture) : "-");
                        exitDays.Add(DaysUntil(r, d => d.Tier != InsuranceRiskTier.Extreme));
                        lowDays.Add(DaysUntil(r, d => d.Tier == InsuranceRiskTier.Low));
                    }
                }
                sb.Append("| ").Append(c.DisplayName)
                  .Append(" | ").Append(safe.ToString("N0", inv))
                  .Append(" | ").Append(heist.ToString("N0", inv))
                  .Append(" | ").Append((heist / safe).ToString("F2", inv))
                  .Append(" | ").Append(arrests == 0 ? "-" : ((double)arrestCost / arrests).ToString("N0", inv))
                  .Append(" | ").Append(notoPeak.ToString("F0", inv)).Append(" / ").Append((notoLast / System.Math.Max(1, heistRuns)).ToString("F0", inv))
                  .Append(" | ").Append(((double)notoHighDays / System.Math.Max(1, heistRuns)).ToString("F1", inv))
                  .Append(" | ").Append(string.Join(", ", pvpTiers))
                  .Append(" | ").Append(((double)pvpExtremeDays / System.Math.Max(1, pvpDays)).ToString("P0", inv))
                  .Append(" | ").Append((pvpFinal / System.Math.Max(1, pvpRuns)).ToString("F0", inv))
                  .Append(" | ").Append(string.Join(" / ", reformScores))
                  .Append(" | ").Append(string.Join(" / ", exitDays))
                  .Append(" | ").Append(string.Join(" / ", lowDays))
                  .Append(" | ").Append(overdue)
                  .AppendLine(" |");
            }
            sb.AppendLine();
            sb.AppendLine($"_seed={seed}, days={days}. 차량 순서: C-16 / RS-30T / H-45 / GT-50. \"자제\" 열은 20일차부터 PvP를 멈춘 페르소나 기준, \"-\"는 {days}일 안에 도달 못 함._");
            return sb.ToString();
        }

        /// <summary>
        /// Deterministic recovery check: in-game days of clean driving (<paramref name="kmPerDay"/>, no incidents, cycle 0,
        /// cumulative clean distance starting at 0) needed to drop from <paramref name="startScore"/> below <paramref name="targetScore"/>.
        /// </summary>
        public static int DaysToRecover(BalanceCandidate c, double priceBandScale, double startScore, double targetScore, double kmPerDay, int maxDays = 60)
        {
            InsuranceDomainService ins = new InsuranceDomainService(
                baseRecoveryPerKm: c.BaseRecoveryPerKm, recoveryRampFloor: c.RampFloor, recoveryRampKm: c.RampKm,
                dailyRiskDecayPoints: c.DailyRiskDecay);
            InsuranceRiskState risk = new InsuranceRiskState("calc", initialRiskScore: startScore);
            for (int day = 1; day <= maxDays; day++)
            {
                ins.ApplyCleanDrivingRecovery(risk, kmPerDay * 1000.0, priceBandScale);
                ins.ApplyDailyRiskDecay(risk, 1.0);
                if (risk.InsuranceRiskScore < targetScore)
                    return day;
            }
            return -1;
        }

        public static string ToRecoveryTableMarkdown(double startScore, double kmPerDay)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"| 후보 | 가격대 배율 (C-16/RS-30T/H-45/GT-50) | Extreme 탈출 일수 (위험도 {startScore:F0} → 85 미만) | Low 복귀 일수 (→ 15 미만) |");
            sb.AppendLine("|---|---|---|---|");
            foreach (BalanceCandidate c in BalanceCandidate.All)
            {
                double[] scales = { c.BudgetScale, c.MidScale, c.PremiumScale, c.ExoticScale };
                List<string> ex = new List<string>(), low = new List<string>(), sc = new List<string>();
                foreach (double k in scales)
                {
                    sc.Add(k.ToString("0.##", inv));
                    int a = DaysToRecover(c, k, startScore, 85.0, kmPerDay);
                    int b = DaysToRecover(c, k, startScore, 15.0, kmPerDay);
                    ex.Add(a < 0 ? "60+" : a.ToString(inv));
                    low.Add(b < 0 ? "60+" : b.ToString(inv));
                }
                sb.Append("| ").Append(c.DisplayName).Append(" | ").Append(string.Join(" / ", sc))
                  .Append(" | ").Append(string.Join(" / ", ex)).Append(" | ").Append(string.Join(" / ", low)).AppendLine(" |");
            }
            sb.AppendLine();
            sb.AppendLine($"_하루 {kmPerDay:F0}km 무사고 주행, 사이클 0, 누적 무사고 거리 0에서 시작 (결정론적 계산)._");
            return sb.ToString();
        }

        private static string DaysUntil(RunResult r, Func<DailyRow, bool> pred)
        {
            int from = r.Persona.ReformFromDay;
            foreach (DailyRow d in r.Days)
            {
                if (d.Day >= from && pred(d))
                    return (d.Day - from).ToString(CultureInfo.InvariantCulture);
            }
            return "-";
        }

        private static double Avg(IReadOnlyList<RunResult> rs, string personaId, Func<RunResult, double> f)
        {
            double sum = 0; int n = 0;
            foreach (RunResult r in rs)
            {
                if (r.Persona.Id != personaId) continue;
                sum += f(r); n++;
            }
            return n == 0 ? 0 : sum / n;
        }

        public static string ToMarkdown(IReadOnlyList<RunResult> results, int days, ulong seed)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"| 페르소나 | 차량 | {days}일 후 크레딧 | 위험도 | 등급 | 상승·회복 사이클 | 보험료 견적(7일 기간) | 자기부담 상한 견적 | 최고 위험도 | 악명 | 체포 |");
            sb.AppendLine("|---|---|---:|---:|---|---:|---:|---:|---:|---:|---:|");
            foreach (RunResult r in results)
            {
                DailyRow last = r.Days[r.Days.Count - 1];
                double peak = 0.0;
                foreach (DailyRow d in r.Days) peak = System.Math.Max(peak, d.RiskScore);
                sb.Append("| ").Append(r.Persona.DisplayName)
                  .Append(" | ").Append(r.Vehicle.DisplayName)
                  .Append(" | ").Append(last.Credits.ToString("N0", inv))
                  .Append(" | ").Append(last.RiskScore.ToString("F1", inv))
                  .Append(" | ").Append(last.Tier)
                  .Append(" | ").Append(last.RiskCycles)
                  .Append(" | ").Append(last.PremiumQuote.ToString("N0", inv))
                  .Append(" | ").Append(last.DeductibleCapQuote.ToString("N0", inv))
                  .Append(" | ").Append(peak.ToString("F1", inv))
                  .Append(" | ").Append(last.Notoriety.ToString("F0", inv))
                  .Append(" | ").Append(last.Arrests)
                  .AppendLine(" |");
            }
            sb.AppendLine();
            sb.AppendLine($"_seed={seed}, days={days}_");
            return sb.ToString();
        }

        public static string ToCsv(IReadOnlyList<RunResult> results)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("candidate,persona,vehicle,day,credits,risk,tier,cycles,premium_quote,deductible_cap_quote,notoriety,arrests,premium_paid,arrest_cost,heist_repair_oop,policy");
            foreach (RunResult r in results)
            {
                foreach (DailyRow d in r.Days)
                {
                    sb.Append(r.Candidate.Id).Append(',').Append(r.Persona.Id).Append(',').Append(r.Vehicle.SpecId).Append(',').Append(d.Day).Append(',')
                      .Append(d.Credits).Append(',').Append(d.RiskScore.ToString("F3", inv)).Append(',').Append(d.Tier).Append(',')
                      .Append(d.RiskCycles).Append(',').Append(d.PremiumQuote.ToString("F2", inv)).Append(',')
                      .Append(d.DeductibleCapQuote.ToString("F2", inv)).Append(',').Append(d.Notoriety.ToString("F1", inv)).Append(',')
                      .Append(d.Arrests).Append(',').Append(d.PremiumPaid).Append(',').Append(d.ArrestCostPaid).Append(',')
                      .Append(d.HeistRepairOutOfPocket).Append(',').Append(d.PolicyStatus).AppendLine();
                }
            }
            return sb.ToString();
        }

        private static VehicleCollisionFact MakeFact(int kind, long id)
        {
            ActorContext player = new ActorContext("sim", "sim", kind == 1 ? SessionType.IllegalRace : SessionType.OpenWorld,
                kind == 1 ? ActorRole.RaceNonParticipant : ActorRole.UninvolvedPlayer);
            ActorContext target;
            switch (kind)
            {
                case 0: target = new ActorContext("victim", "sim", SessionType.OpenWorld, ActorRole.UninvolvedPlayer); break;
                case 1: target = new ActorContext("racer", "sim", SessionType.IllegalRace, ActorRole.RaceParticipant); break;
                default: target = new ActorContext("civ", "sim", SessionType.OpenWorld, ActorRole.CivilianNpc); break;
            }
            return new VehicleCollisionFact($"sim{id}", id, id, player, target, "sim_car", "other", 12000.0, 18.0,
                new PreImpactKinematicsSummary(0.5, 1.0, 0.0, 0.3, 20.0, 18.0, steeredTowardTarget: true));
        }

        private sealed class Rng
        {
            private ulong _s;
            public Rng(ulong seed) { _s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

            public ulong Next()
            {
                ulong x = _s;
                x ^= x << 13; x ^= x >> 7; x ^= x << 17;
                _s = x;
                return x;
            }

            public double NextUnit() => (Next() >> 11) * (1.0 / 9007199254740992.0);

            public int Poisson(double lambda)
            {
                if (lambda <= 0.0) return 0;
                double l = System.Math.Exp(-lambda), p = 1.0;
                int k = 0;
                do { k++; p *= NextUnit(); } while (p > l);
                return k - 1;
            }

            public void Shuffle(List<int> list)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = (int)(Next() % (ulong)(i + 1));
                    (list[i], list[j]) = (list[j], list[i]);
                }
            }
        }
    }
}
