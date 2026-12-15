#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Events;
using Blacktop.Core.Physics;
using Blacktop.Core.World;

namespace Blacktop.Core.Network
{
    /// <summary>
    /// In-memory transport with fixed latency in ticks (T3-9). Messages sent on tick T are received on tick T + latency,
    /// in send order. Stand-in for a real transport while the NETWORK topology decision is DEFERRED.
    /// </summary>
    public sealed class LoopbackTransport<TMessage> where TMessage : class
    {
        private readonly List<(long DeliverTick, long Order, TMessage Message)> _inFlight = new List<(long, long, TMessage)>();
        private long _order;

        public int LatencyTicks { get; }

        public LoopbackTransport(int latencyTicks)
        {
            if (latencyTicks < 0)
                throw new ArgumentOutOfRangeException(nameof(latencyTicks));
            LatencyTicks = latencyTicks;
        }

        public int InFlightCount => _inFlight.Count;

        public void Send(TMessage message, long currentTick)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));
            _inFlight.Add((currentTick + LatencyTicks, _order++, message));
        }

        public IReadOnlyList<TMessage> Receive(long currentTick)
        {
            List<(long DeliverTick, long Order, TMessage Message)> due = new List<(long, long, TMessage)>();
            for (int i = _inFlight.Count - 1; i >= 0; i--)
            {
                if (_inFlight[i].DeliverTick <= currentTick)
                {
                    due.Add(_inFlight[i]);
                    _inFlight.RemoveAt(i);
                }
            }
            due.Sort((a, b) => a.Order.CompareTo(b.Order));
            List<TMessage> result = new List<TMessage>(due.Count);
            for (int i = 0; i < due.Count; i++)
                result.Add(due[i].Message);
            return result;
        }
    }

    /// <summary>Client → server messages. Clients send inputs and (untrusted) claims only — never domain results.</summary>
    public abstract class ClientMessage
    {
        public string ClientId { get; }
        public long ClientTick { get; }

        protected ClientMessage(string clientId, long clientTick)
        {
            if (string.IsNullOrWhiteSpace(clientId))
                throw new ArgumentException("ClientId must be non-empty.", nameof(clientId));
            ClientId = clientId;
            ClientTick = clientTick;
        }
    }

    public sealed class ClientInputCommand : ClientMessage
    {
        public long Sequence { get; }
        public VehicleInputFrame Input { get; }

        public ClientInputCommand(string clientId, long clientTick, long sequence, VehicleInputFrame input)
            : base(clientId, clientTick)
        {
            Sequence = sequence;
            Input = input;
        }
    }

    /// <summary>A client's assertion that another player hit it. Server treats it as a hint, never as evidence.</summary>
    public sealed class ClientCollisionClaim : ClientMessage
    {
        public string ClaimedAttackerClientId { get; }

        public ClientCollisionClaim(string clientId, long clientTick, string claimedAttackerClientId)
            : base(clientId, clientTick)
        {
            ClaimedAttackerClientId = claimedAttackerClientId ?? string.Empty;
        }
    }

    /// <summary>Server → client authoritative domain snapshot.</summary>
    public sealed class ServerDomainSnapshot
    {
        public long ServerTick { get; }
        public IReadOnlyDictionary<string, double> InsuranceRiskByClient { get; }
        public IReadOnlyDictionary<string, double> NotorietyByClient { get; }
        public IReadOnlyDictionary<string, int> PoliceAllocationByClient { get; }

        public ServerDomainSnapshot(
            long serverTick,
            IReadOnlyDictionary<string, double> insuranceRiskByClient,
            IReadOnlyDictionary<string, double> notorietyByClient,
            IReadOnlyDictionary<string, int> policeAllocationByClient)
        {
            ServerTick = serverTick;
            InsuranceRiskByClient = insuranceRiskByClient;
            NotorietyByClient = notorietyByClient;
            PoliceAllocationByClient = policeAllocationByClient;
        }
    }

    public sealed class ServerPlayerSession
    {
        public string ClientId { get; }
        public string VehicleId { get; }
        public InsuranceRiskState Risk { get; }
        public StreetNotorietyState Notoriety { get; }
        public bool IsWanted { get; set; }
        public long LastAppliedInputSequence { get; internal set; } = -1;
        public VehicleInputFrame LatestInput { get; internal set; }

        public ServerPlayerSession(string clientId, string vehicleId, double initialNotoriety = 0.0)
        {
            ClientId = clientId;
            VehicleId = vehicleId;
            Risk = new InsuranceRiskState(clientId);
            Notoriety = new StreetNotorietyState(clientId, initialNotoriety);
        }
    }

    /// <summary>
    /// Server-authoritative domain host prototype (T3-9, ARCH-01):
    /// - The server owns the <see cref="VehicleSimulationWorld"/> and its <see cref="FactEventBus"/>; V2V collision facts
    ///   come only from server physics.
    /// - Insurance risk is applied to the SOURCE player's account through <see cref="ICollisionIntentEvaluator"/>.
    /// - Police units for wanted players are split by <see cref="PursuitEncounterService.AllocatePoliceUnits"/> (POLICE-02).
    /// - Client claims are only counted as corroborated/rejected and never change domain state.
    /// Topology, transport, tick rate and player cap remain [NETWORK DEFERRED].
    /// </summary>
    public sealed class ServerAuthorityDomainHost
    {
        // [Prototype / Non-Final — NETWORK DEFERRED] how many recent server facts a client claim is checked against.
        public const int RecentFactHistory = 256;

        private readonly Dictionary<string, ServerPlayerSession> _sessionsByClient = new Dictionary<string, ServerPlayerSession>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _clientByVehicle = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<VehicleCollisionFact> _recentFacts = new List<VehicleCollisionFact>();
        private readonly InsuranceDomainService _insurance;
        private readonly ICollisionIntentEvaluator _evaluator;
        private readonly PursuitEncounterService _pursuit;
        private readonly PoliceTacticsPlanner _tactics;

        public FactEventBus Bus { get; } = new FactEventBus();
        public VehicleSimulationWorld World { get; }
        public long ServerTick { get; private set; }
        public int CorroboratedClaims { get; private set; }
        public int RejectedClaims { get; private set; }
        public int DroppedStaleInputs { get; private set; }
        public IReadOnlyDictionary<string, int> CurrentPoliceAllocation { get; private set; } = new Dictionary<string, int>();

        public ServerAuthorityDomainHost(
            InsuranceDomainService? insurance = null,
            ICollisionIntentEvaluator? evaluator = null,
            PursuitEncounterService? pursuit = null,
            PoliceTacticsPlanner? tactics = null)
        {
            _insurance = insurance ?? new InsuranceDomainService();
            _evaluator = evaluator ?? new PrototypeCollisionIntentEvaluator();
            _pursuit = pursuit ?? new PursuitEncounterService();
            _tactics = tactics ?? new PoliceTacticsPlanner();
            World = new VehicleSimulationWorld(Bus);
            Bus.Subscribe<VehicleCollisionFact>(OnServerCollisionFact);
        }

        public ServerPlayerSession RegisterPlayer(string clientId, VehicleSimulation vehicle, ActorContext actor, double initialNotoriety = 0.0)
        {
            if (vehicle == null)
                throw new ArgumentNullException(nameof(vehicle));
            if (_sessionsByClient.ContainsKey(clientId))
                throw new InvalidOperationException($"Client '{clientId}' already registered.");

            string vehicleId = $"veh_{clientId}";
            World.AddVehicle(vehicleId, vehicle, actor);
            ServerPlayerSession session = new ServerPlayerSession(clientId, vehicleId, initialNotoriety);
            _sessionsByClient[clientId] = session;
            _clientByVehicle[vehicleId] = clientId;
            return session;
        }

        public ServerPlayerSession? FindSession(string clientId) =>
            _sessionsByClient.TryGetValue(clientId, out ServerPlayerSession? s) ? s : null;

        /// <summary>Applies every received client message (inputs in sequence order, claims as hints).</summary>
        public void Receive(IReadOnlyList<ClientMessage> messages)
        {
            if (messages == null)
                throw new ArgumentNullException(nameof(messages));

            for (int i = 0; i < messages.Count; i++)
            {
                ClientMessage msg = messages[i];
                if (!_sessionsByClient.TryGetValue(msg.ClientId, out ServerPlayerSession? session))
                    continue;

                switch (msg)
                {
                    case ClientInputCommand input:
                        if (input.Sequence <= session.LastAppliedInputSequence)
                        {
                            DroppedStaleInputs++;
                            break;
                        }
                        session.LastAppliedInputSequence = input.Sequence;
                        session.LatestInput = input.Input;
                        break;

                    case ClientCollisionClaim claim:
                        if (HasServerFact(claim.ClaimedAttackerClientId, claim.ClientId))
                            CorroboratedClaims++;
                        else
                            RejectedClaims++;
                        break;
                }
            }
        }

        /// <summary>Steps server physics one tick with each player's latest accepted input, then refreshes police allocation.</summary>
        public void StepServer(double fixedDt = VehicleSimulation.DefaultFixedDeltaTime)
        {
            Dictionary<string, VehicleInputFrame> inputs = new Dictionary<string, VehicleInputFrame>(StringComparer.Ordinal);
            foreach (ServerPlayerSession s in _sessionsByClient.Values)
                inputs[s.VehicleId] = s.LatestInput;

            World.StepAll(inputs, fixedDt);
            ServerTick++;
            PruneFacts();
            RefreshPoliceAllocation();
        }

        /// <summary>
        /// Entry point for collisions detected by an external server physics backend (e.g. headless Unity PhysX).
        /// Equivalent to the world publishing the fact itself.
        /// </summary>
        public void ReportServerObservedCollision(VehicleCollisionFact fact) => Bus.Publish(fact ?? throw new ArgumentNullException(nameof(fact)));

        public ServerDomainSnapshot BuildSnapshot()
        {
            Dictionary<string, double> risk = new Dictionary<string, double>(StringComparer.Ordinal);
            Dictionary<string, double> noto = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (ServerPlayerSession s in _sessionsByClient.Values)
            {
                risk[s.ClientId] = s.Risk.InsuranceRiskScore;
                noto[s.ClientId] = s.Notoriety.StreetNotoriety;
            }
            Dictionary<string, int> alloc = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> kv in CurrentPoliceAllocation)
                alloc[kv.Key] = kv.Value;
            return new ServerDomainSnapshot(ServerTick, risk, noto, alloc);
        }

        private void OnServerCollisionFact(VehicleCollisionFact fact)
        {
            _recentFacts.Add(fact);

            string? sourceClient = ResolveClient(fact.SourceVehicleId, fact.SourceActor.ActorId);
            if (sourceClient == null)
                return; // NPC source: never charged to any player account (INS-01)

            ServerPlayerSession session = _sessionsByClient[sourceClient];
            _insurance.ApplyCollisionFact(fact, session.Risk, _evaluator);
        }

        private string? ResolveClient(string vehicleId, string actorId)
        {
            if (!string.IsNullOrEmpty(vehicleId) && _clientByVehicle.TryGetValue(vehicleId, out string? byVehicle))
                return byVehicle;
            if (!string.IsNullOrEmpty(actorId) && _sessionsByClient.ContainsKey(actorId))
                return actorId;
            return null;
        }

        private bool HasServerFact(string attackerClientId, string victimClientId)
        {
            for (int i = 0; i < _recentFacts.Count; i++)
            {
                VehicleCollisionFact f = _recentFacts[i];
                if (string.Equals(ResolveClient(f.SourceVehicleId, f.SourceActor.ActorId), attackerClientId, StringComparison.Ordinal) &&
                    string.Equals(ResolveClient(f.TargetVehicleId, f.TargetActor.ActorId), victimClientId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void PruneFacts()
        {
            if (_recentFacts.Count > RecentFactHistory)
                _recentFacts.RemoveRange(0, _recentFacts.Count - RecentFactHistory);
        }

        private void RefreshPoliceAllocation()
        {
            List<PursuitTargetSnapshot> wanted = new List<PursuitTargetSnapshot>();
            foreach (ServerPlayerSession s in _sessionsByClient.Values)
            {
                if (s.IsWanted)
                    wanted.Add(s.Notoriety.ToSnapshot());
            }

            if (wanted.Count == 0)
            {
                CurrentPoliceAllocation = new Dictionary<string, int>(StringComparer.Ordinal);
                return;
            }

            PoliceResponseTier response = _tactics.ResolveEncounterResponse(wanted);
            CurrentPoliceAllocation = _pursuit.AllocatePoliceUnits(response.MaxUnitsPerEncounter, wanted);
        }
    }
}
