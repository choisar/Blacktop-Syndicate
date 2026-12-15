using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Network;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R08 / T3-9: loopback server-authority harness (NETWORK DEFERRED, no real transport).</summary>
    public sealed class ServerAuthorityLoopbackTests
    {
        private static VehicleSimulation Car(double x, double z, Quat rot) =>
            new VehicleSimulation(
                PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec(),
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeStreetAction(),
                SessionCapabilityFlags.IllegalRaceDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(x, 0.58, z),
                rot);

        private static ActorContext Actor(string id, SessionType session, ActorRole role) => new ActorContext(id, "srv-1", session, role);

        private static VehicleCollisionFact Fact(ServerPlayerSession src, ActorContext srcActor, ServerPlayerSession tgt, ActorContext tgtActor) =>
            new VehicleCollisionFact("f1", 1, 0.1, srcActor, tgtActor, src.VehicleId, tgt.VehicleId, 12000.0, 20.0,
                new PreImpactKinematicsSummary(0.5, 1.0, 0.0, 0.3, 22.0, 20.0, steeredTowardTarget: true));

        [Fact]
        public void LoopbackTransport_DeliversAfterLatencyInSendOrder()
        {
            LoopbackTransport<ClientMessage> t = new LoopbackTransport<ClientMessage>(latencyTicks: 3);
            t.Send(new ClientInputCommand("a", 0, 1, new VehicleInputFrame()), 0);
            t.Send(new ClientInputCommand("a", 1, 2, new VehicleInputFrame()), 1);
            Assert.Empty(t.Receive(2));
            IReadOnlyList<ClientMessage> r3 = t.Receive(3);
            Assert.Single(r3);
            Assert.Equal(1, ((ClientInputCommand)r3[0]).Sequence);
            Assert.Single(t.Receive(10));
            Assert.Equal(0, t.InFlightCount);
        }

        [Fact]
        public void Server_DropsStaleAndDuplicateInputSequences()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            ServerPlayerSession a = host.RegisterPlayer("a", Car(0, 0, Quat.Identity), Actor("a", SessionType.OpenWorld, ActorRole.UninvolvedPlayer));
            host.Receive(new ClientMessage[]
            {
                new ClientInputCommand("a", 0, 5, new VehicleInputFrame(throttle: 1.0)),
                new ClientInputCommand("a", 0, 4, new VehicleInputFrame(brake: 1.0)),
                new ClientInputCommand("a", 0, 5, new VehicleInputFrame(brake: 1.0)),
                new ClientInputCommand("ghost", 0, 9, new VehicleInputFrame(brake: 1.0))
            });
            Assert.Equal(5, a.LastAppliedInputSequence);
            Assert.Equal(1.0, a.LatestInput.Throttle);
            Assert.Equal(2, host.DroppedStaleInputs);
        }

        [Fact]
        public void AggravatedDisruption_ChargesOnlyTheNonParticipantAccount()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            ActorContext spoilerActor = Actor("spoiler", SessionType.IllegalRace, ActorRole.RaceNonParticipant);
            ActorContext racerActor = Actor("racer", SessionType.IllegalRace, ActorRole.RaceParticipant);
            ServerPlayerSession spoiler = host.RegisterPlayer("spoiler", Car(0, 0, Quat.Identity), spoilerActor);
            ServerPlayerSession racer = host.RegisterPlayer("racer", Car(50, 0, Quat.Identity), racerActor);

            host.ReportServerObservedCollision(Fact(spoiler, spoilerActor, racer, racerActor));

            double aggravated = InsuranceDomainService.DefaultPvpHarmRiskDelta * InsuranceDomainService.DefaultAggravatedDisruptionMultiplier;
            Assert.Equal(aggravated, spoiler.Risk.InsuranceRiskScore, 9);
            Assert.Equal(0.0, racer.Risk.InsuranceRiskScore);
        }

        [Fact]
        public void MutualRacingContactFromServerPhysics_ChargesNobody()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            // Two participants: B parked 15 m ahead of A on the same line, A drives into it.
            ServerPlayerSession a = host.RegisterPlayer("a", Car(0, 0, Quat.Identity), Actor("a", SessionType.IllegalRace, ActorRole.RaceParticipant));
            ServerPlayerSession b = host.RegisterPlayer("b", Car(0, 15, Quat.Identity), Actor("b", SessionType.IllegalRace, ActorRole.RaceParticipant));
            int facts = 0;
            host.Bus.Subscribe<VehicleCollisionFact>(_ => facts++);

            LoopbackTransport<ClientMessage> up = new LoopbackTransport<ClientMessage>(latencyTicks: 6);
            for (long tick = 0; tick < 600; tick++)
            {
                up.Send(new ClientInputCommand("a", tick, tick, new VehicleInputFrame(throttle: 1.0)), tick);
                up.Send(new ClientInputCommand("b", tick, tick, new VehicleInputFrame(brake: 1.0)), tick);
                host.Receive(up.Receive(tick));
                host.StepServer();
            }

            Assert.True(facts > 0, "server physics should have produced at least one V2V fact");
            Assert.Equal(0.0, a.Risk.InsuranceRiskScore);
            Assert.Equal(0.0, b.Risk.InsuranceRiskScore);
        }

        [Fact]
        public void ForgedClientClaim_IsRejectedAndChangesNothing()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            ActorContext aa = Actor("a", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
            ActorContext bb = Actor("b", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
            ServerPlayerSession a = host.RegisterPlayer("a", Car(0, 0, Quat.Identity), aa);
            ServerPlayerSession b = host.RegisterPlayer("b", Car(100, 0, Quat.Identity), bb);

            host.Receive(new ClientMessage[] { new ClientCollisionClaim("b", 10, "a") });
            Assert.Equal(1, host.RejectedClaims);
            Assert.Equal(0.0, a.Risk.InsuranceRiskScore);

            host.ReportServerObservedCollision(Fact(a, aa, b, bb));
            double afterFact = a.Risk.InsuranceRiskScore;
            Assert.True(afterFact > 0.0);
            host.Receive(new ClientMessage[] { new ClientCollisionClaim("b", 11, "a") });
            Assert.Equal(1, host.CorroboratedClaims);
            Assert.Equal(afterFact, a.Risk.InsuranceRiskScore);
        }

        [Fact]
        public void PoliceAllocation_IsServerSideAndReachesClientsAfterLatency()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            ServerPlayerSession a = host.RegisterPlayer("a", Car(0, 0, Quat.Identity), Actor("a", SessionType.OpenWorld, ActorRole.UninvolvedPlayer), initialNotoriety: 120.0);
            ServerPlayerSession b = host.RegisterPlayer("b", Car(30, 0, Quat.Identity), Actor("b", SessionType.OpenWorld, ActorRole.UninvolvedPlayer), initialNotoriety: 20.0);
            ServerPlayerSession c = host.RegisterPlayer("c", Car(60, 0, Quat.Identity), Actor("c", SessionType.OpenWorld, ActorRole.UninvolvedPlayer));
            a.IsWanted = true;
            b.IsWanted = true;

            LoopbackTransport<ServerDomainSnapshot> down = new LoopbackTransport<ServerDomainSnapshot>(latencyTicks: 4);
            ServerDomainSnapshot? seen = null;
            for (long tick = 0; tick < 10; tick++)
            {
                host.StepServer();
                down.Send(host.BuildSnapshot(), tick);
                foreach (ServerDomainSnapshot s in down.Receive(tick))
                    seen = s;
            }

            Assert.NotNull(seen);
            Assert.Equal(6, seen!.PoliceAllocationByClient["a"] + seen.PoliceAllocationByClient["b"]); // tier 3 cap
            Assert.True(seen.PoliceAllocationByClient["a"] > seen.PoliceAllocationByClient["b"]);
            Assert.False(seen.PoliceAllocationByClient.ContainsKey("c"));
            Assert.Equal(host.ServerTick - 4, seen.ServerTick);
        }

        [Fact]
        public void NpcSourcedServerFact_IsNeverChargedToAPlayer()
        {
            ServerAuthorityDomainHost host = new ServerAuthorityDomainHost();
            ActorContext pa = Actor("a", SessionType.OpenWorld, ActorRole.UninvolvedPlayer);
            ServerPlayerSession a = host.RegisterPlayer("a", Car(0, 0, Quat.Identity), pa);
            host.ReportServerObservedCollision(new VehicleCollisionFact("n1", 1, 0.1,
                Actor("civ_01", SessionType.OpenWorld, ActorRole.CivilianNpc), pa, "civ_veh_01", a.VehicleId, 15000.0, 25.0,
                new PreImpactKinematicsSummary(0.5, 1, 0, 0.3, 25, 25, true)));
            Assert.Equal(0.0, a.Risk.InsuranceRiskScore);
        }
    }
}
