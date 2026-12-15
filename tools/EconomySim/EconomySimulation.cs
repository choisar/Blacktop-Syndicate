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

        public Persona(string id, string displayName, double cleanKmPerDay, double deliberatePvpHitsPerDay,
            double illegalRaceDisruptionsPerDay, double civilianBumpsPerDay, double heistsPerDay, double heistSuccessRate,
            double pursuitEscapeRate, double legalRaceIncomePerDay)
        {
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
                civilianBumpsPerDay: 2.0, heistsPerDay: 1.2, heistSuccessRate: 0.65, pursuitEscapeRate: 0.6, legalRaceIncomePerDay: 300)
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
    }

    public sealed class RunResult
    {
        public Persona Persona { get; }
        public VehicleRosterEntry Vehicle { get; }
        public IReadOnlyList<DailyRow> Days { get; }

        public RunResult(Persona persona, VehicleRosterEntry vehicle, IReadOnlyList<DailyRow> days)
        {
            Persona = persona;
            Vehicle = vehicle;
            Days = days;
        }
    }

    /// <summary>
    /// Runs the real core domain services (insurance, intent evaluator, pursuit/notoriety) over simulated days.
    /// It never changes a formula: it only reports what the current prototype constants produce, so the user can
    /// decide INS-FORMULA / INS-POLICY with numbers in hand. Premium is reported as a quote only because the billing
    /// schedule is INS-POLICY DEFERRED (credits are not debited for premiums).
    /// </summary>
    public static class EconomySimulation
    {
        // Scenario assumptions for the sim only. [추정]
        public const int StartingCredits = 60000;
        public const int HeistRewardCredits = 9000;
        public const int LegalFineCredits = 1500;
        public const int ImpoundFeeCredits = 800;

        public static RunResult Run(Persona persona, VehicleRosterEntry vehicle, int days, ulong seed)
        {
            if (persona == null) throw new ArgumentNullException(nameof(persona));
            if (vehicle == null) throw new ArgumentNullException(nameof(vehicle));

            Rng rng = new Rng(seed);
            InsuranceDomainService insurance = new InsuranceDomainService();
            PrototypeCollisionIntentEvaluator evaluator = new PrototypeCollisionIntentEvaluator();
            PursuitEncounterService pursuit = new PursuitEncounterService();
            InsuranceRiskState risk = new InsuranceRiskState("sim");
            StreetNotorietyState noto = new StreetNotorietyState("sim");
            OwnedVehicleRecord car = vehicle.CreateOwnedRecord("sim_car");
            double recoveryScale = VehicleRosterCatalog.ResolveRecoveryScale(car);
            int credits = StartingCredits - vehicle.BaseValueCredits;
            long eventId = 0;
            List<DailyRow> rows = new List<DailyRow>(days);

            for (int day = 1; day <= days; day++)
            {
                int pvp = rng.Poisson(persona.DeliberatePvpHitsPerDay);
                int disrupt = rng.Poisson(persona.IllegalRaceDisruptionsPerDay);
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

                for (int h = 0; h < heists; h++)
                {
                    if (rng.NextUnit() < persona.HeistSuccessRate)
                        credits += HeistRewardCredits;

                    if (rng.NextUnit() < persona.PursuitEscapeRate)
                    {
                        pursuit.HandlePursuitAbandoned(new PursuitAbandonedFact($"ab{++eventId}", day, "enc", "sim"), noto);
                    }
                    else
                    {
                        pursuit.HandlePlayerArrested(new PlayerArrestedFact($"ar{++eventId}", day, "enc", "sim", car.VehicleId, false),
                            noto, LegalFineCredits, ImpoundFeeCredits);
                        credits -= LegalFineCredits + ImpoundFeeCredits;
                    }
                }

                credits += (int)System.Math.Round(persona.LegalRaceIncomePerDay * (0.8 + 0.4 * rng.NextUnit()));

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
                    Arrests = noto.TotalArrests
                });
            }

            return new RunResult(persona, vehicle, rows);
        }

        public static IReadOnlyList<RunResult> RunMatrix(int days, ulong seed)
        {
            List<RunResult> results = new List<RunResult>();
            ulong s = seed;
            foreach (Persona p in Persona.Defaults)
            {
                foreach (VehicleRosterEntry v in VehicleRosterCatalog.All)
                    results.Add(Run(p, v, days, s++));
            }
            return results;
        }

        public static string ToMarkdown(IReadOnlyList<RunResult> results, int days, ulong seed)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"| 페르소나 | 차량 | {days}일 후 크레딧 | 위험도 | 등급 | 상승·회복 사이클 | 보험료 견적(청구 주기 미정) | 자기부담 상한 견적 | 최고 위험도 | 악명 | 체포 |");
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
            sb.AppendLine("persona,vehicle,day,credits,risk,tier,cycles,premium_quote,deductible_cap_quote,notoriety,arrests");
            foreach (RunResult r in results)
            {
                foreach (DailyRow d in r.Days)
                {
                    sb.Append(r.Persona.Id).Append(',').Append(r.Vehicle.SpecId).Append(',').Append(d.Day).Append(',')
                      .Append(d.Credits).Append(',').Append(d.RiskScore.ToString("F3", inv)).Append(',').Append(d.Tier).Append(',')
                      .Append(d.RiskCycles).Append(',').Append(d.PremiumQuote.ToString("F2", inv)).Append(',')
                      .Append(d.DeductibleCapQuote.ToString("F2", inv)).Append(',').Append(d.Notoriety.ToString("F1", inv)).Append(',')
                      .Append(d.Arrests).AppendLine();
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
