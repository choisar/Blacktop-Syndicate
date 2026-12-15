using System.Linq;
using System.Reflection;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Persistence;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R11 / T4-10 (record only): race finish history survives save/load; no ranking is computed (RACE-RANK DEFERRED).</summary>
    public sealed class RaceHistoryPersistenceTests
    {
        [Fact]
        public void RaceHistory_RoundTripsAllFields()
        {
            RaceScrutineeringAndResultService svc = new RaceScrutineeringAndResultService();
            RaceCompetitionState race = new RaceCompetitionState("p1");
            svc.RecordOfficialRaceFinish(race, "off_01", "car_1", 2, 95.25, cleanLapsDelta: 3);
            svc.RecordIllegalRaceFinish(race, "ill_01", "car_1", 1, 61.5, activePolicePursuit: true);

            GaragePersistenceSnapshot snap = new GaragePersistenceSnapshot(
                new PlayerGarageState("p1"), new StreetNotorietyState("p1"), new InsuranceRiskState("p1"), race);
            GaragePersistenceSnapshot back = GaragePersistenceSerializer.Deserialize(GaragePersistenceSerializer.Serialize(snap));

            Assert.Equal(2, back.RaceState.History.Count);
            for (int i = 0; i < 2; i++)
            {
                RaceFinishRecord a = race.History[i], b = back.RaceState.History[i];
                Assert.Equal(a.RaceId, b.RaceId);
                Assert.Equal(a.DriverId, b.DriverId);
                Assert.Equal(a.VehicleId, b.VehicleId);
                Assert.Equal(a.Position, b.Position);
                Assert.Equal(a.ElapsedSeconds, b.ElapsedSeconds);
                Assert.Equal(a.IsOfficial, b.IsOfficial);
                Assert.Equal(a.PlacementLocked, b.PlacementLocked);
                Assert.Equal(a.PursuitContinuesPostFinish, b.PursuitContinuesPostFinish);
            }
            Assert.Equal(race.OfficialRacesCompleted, back.RaceState.OfficialRacesCompleted);
            Assert.Equal(race.IllegalWins, back.RaceState.IllegalWins);
        }

        [Fact]
        public void LegacySaveWithoutHistory_LoadsEmpty()
        {
            GaragePersistenceSnapshot snap = new GaragePersistenceSnapshot(
                new PlayerGarageState("p1"), new StreetNotorietyState("p1"), new InsuranceRiskState("p1"), new RaceCompetitionState("p1"));
            string json = GaragePersistenceSerializer.Serialize(snap).Replace("\"history\"", "\"legacyIgnored\"");
            Assert.Empty(GaragePersistenceSerializer.Deserialize(json).RaceState.History);
        }

        [Fact]
        public void RaceDomain_ExposesNoRankingOrRatingApi()
        {
            string[] forbidden = { "Rank", "Elo", "Mmr", "Leaderboard" };
            foreach (System.Type t in new[] { typeof(RaceCompetitionState), typeof(RaceScrutineeringAndResultService), typeof(RaceFinishRecord) })
            {
                foreach (MemberInfo m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                    Assert.DoesNotContain(forbidden, f => m.Name.Contains(f));
            }
        }
    }
}
