#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Police
{
    public enum PursuitRuntimeOutcome
    {
        None = 0,
        Ongoing = 1,
        Escaped = 2,
        Arrested = 3
    }

    /// <summary>
    /// Live fixed-timestep police pursuit state machine enforcing POLICE-01 (capture-range arrest priority
    /// over hospital respawn; official abandonment search timer before StreetNotoriety gain) and POLICE-02 allocation.
    /// [Prototype / Non-Final — POLICE-EDGE DEFERRED]
    /// </summary>
    public sealed class PursuitEncounterRuntime
    {
        // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
        public const double DefaultCaptureRadiusMeters = 28.0;
        public const double DefaultEscapeRadiusMeters = 95.0;
        public const double DefaultSearchEscapeSeconds = 8.0;

        private readonly PursuitEncounterService _service;
        private int _eventSeq;

        public bool IsActive { get; private set; }
        public string EncounterId { get; private set; } = string.Empty;
        public double CaptureRadiusMeters { get; set; } = DefaultCaptureRadiusMeters;
        public double EscapeRadiusMeters { get; set; } = DefaultEscapeRadiusMeters;
        public double SearchEscapeSeconds { get; set; } = DefaultSearchEscapeSeconds;
        public double SearchEscapeProgressSeconds { get; private set; }
        public double NearestPoliceDistanceMeters { get; private set; } = double.PositiveInfinity;
        public PursuitRuntimeOutcome LastOutcome { get; private set; }
        public IReadOnlyDictionary<string, int> CurrentAllocation { get; private set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);

        public PursuitEncounterRuntime(PursuitEncounterService? service = null)
        {
            _service = service ?? new PursuitEncounterService();
        }

        public void StartEncounter(string encounterId = "enc_live_01")
        {
            EncounterId = string.IsNullOrWhiteSpace(encounterId) ? "enc_live_01" : encounterId;
            IsActive = true;
            SearchEscapeProgressSeconds = 0.0;
            NearestPoliceDistanceMeters = double.PositiveInfinity;
            LastOutcome = PursuitRuntimeOutcome.Ongoing;
        }

        public void StopEncounter()
        {
            IsActive = false;
            SearchEscapeProgressSeconds = 0.0;
        }

        public PursuitRuntimeOutcome StepEncounter(
            VehicleSimulation playerSimulation,
            string playerVehicleId,
            IReadOnlyList<VehicleSimulation> policeSimulations,
            IReadOnlyList<PursuitTargetSnapshot> rivalTargets,
            StreetNotorietyState playerNotoriety,
            IFactEventBus factBus,
            double fixedDt,
            int legalFineCredits = 600,
            int impoundReleaseFeeCredits = 400)
        {
            if (playerSimulation == null) throw new ArgumentNullException(nameof(playerSimulation));
            if (policeSimulations == null) throw new ArgumentNullException(nameof(policeSimulations));
            if (rivalTargets == null) throw new ArgumentNullException(nameof(rivalTargets));
            if (playerNotoriety == null) throw new ArgumentNullException(nameof(playerNotoriety));
            if (factBus == null) throw new ArgumentNullException(nameof(factBus));

            if (!IsActive)
                return PursuitRuntimeOutcome.None;

            List<PursuitTargetSnapshot> allTargets = new List<PursuitTargetSnapshot>(1 + rivalTargets.Count)
            {
                playerNotoriety.ToSnapshot()
            };
            for (int i = 0; i < rivalTargets.Count; i++)
                allTargets.Add(rivalTargets[i]);

            CurrentAllocation = _service.AllocatePoliceUnits(policeSimulations.Count, allTargets);

            Vec3 playerPos = playerSimulation.CurrentState.Position;
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < policeSimulations.Count; i++)
            {
                double dist = (policeSimulations[i].CurrentState.Position - playerPos).Length;
                if (dist < nearest)
                    nearest = dist;
            }
            NearestPoliceDistanceMeters = nearest;

            // POLICE-01: Wreck/disablement within police capture range triggers PlayerArrested priority.
            if (playerSimulation.CurrentState.CumulativeStructuralDamageNormalized >= 0.99 &&
                nearest <= CaptureRadiusMeters)
            {
                long tick = playerSimulation.CurrentState.Tick;
                double elapsed = playerSimulation.CurrentState.ElapsedSeconds;
                ActorContext actorCtx = new ActorContext(
                    playerNotoriety.DriverId,
                    EncounterId,
                    SessionType.OpenWorld,
                    ActorRole.UninvolvedPlayer);

                factBus.Publish(new VehicleDestroyedFact(
                    eventId: $"p_dest_{++_eventSeq:D4}",
                    tick: tick,
                    elapsedSeconds: elapsed,
                    driverId: playerNotoriety.DriverId,
                    vehicleId: playerVehicleId ?? string.Empty,
                    actorContext: actorCtx,
                    withinPoliceCaptureRange: true));

                PlayerArrestedFact arrestFact = new PlayerArrestedFact(
                    eventId: $"p_arr_{++_eventSeq:D4}",
                    elapsedSeconds: elapsed,
                    encounterId: EncounterId,
                    driverId: playerNotoriety.DriverId,
                    vehicleId: playerVehicleId ?? string.Empty,
                    triggeredByCaptureRangeWreck: true);

                factBus.Publish(arrestFact);
                _service.HandlePlayerArrested(arrestFact, playerNotoriety, legalFineCredits, impoundReleaseFeeCredits);

                IsActive = false;
                SearchEscapeProgressSeconds = 0.0;
                LastOutcome = PursuitRuntimeOutcome.Arrested;
                return PursuitRuntimeOutcome.Arrested;
            }

            if (nearest >= EscapeRadiusMeters)
            {
                SearchEscapeProgressSeconds += System.Math.Max(0.0, fixedDt);
                if (SearchEscapeProgressSeconds >= SearchEscapeSeconds)
                {
                    PursuitAbandonedFact escapedFact = new PursuitAbandonedFact(
                        eventId: $"p_esc_{++_eventSeq:D4}",
                        elapsedSeconds: playerSimulation.CurrentState.ElapsedSeconds,
                        encounterId: EncounterId,
                        driverId: playerNotoriety.DriverId);

                    factBus.Publish(escapedFact);
                    _service.HandlePursuitAbandoned(escapedFact, playerNotoriety);

                    IsActive = false;
                    SearchEscapeProgressSeconds = 0.0;
                    LastOutcome = PursuitRuntimeOutcome.Escaped;
                    return PursuitRuntimeOutcome.Escaped;
                }
            }
            else
            {
                SearchEscapeProgressSeconds = 0.0;
            }

            LastOutcome = PursuitRuntimeOutcome.Ongoing;
            return PursuitRuntimeOutcome.Ongoing;
        }
    }
}
