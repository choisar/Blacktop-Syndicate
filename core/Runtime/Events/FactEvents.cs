using System;
using System.Collections.Generic;

namespace Blacktop.Core.Events
{
    public enum SessionType
    {
        OfficialRace,
        DedicatedTestTrack,
        OpenWorld,
        IllegalRace,
        VehicleActionHeist
    }

    public enum ActorRole
    {
        UninvolvedPlayer,
        RaceParticipant,
        RaceNonParticipant,
        HeistCrew,
        HeistTargetNpc,
        HeistEscortNpc,
        CivilianNpc,
        PoliceUnit
    }

    public enum MechanicalSubsystem
    {
        Engine,
        Cooling,
        Transmission,
        Brakes,
        Suspension,
        Tires,
        Electronics
    }

    public enum RecoveryOutcome
    {
        RepairedInGarage,
        SalvagedAndScrapped,
        ImpoundReleased
    }

    public readonly struct ActorContext
    {
        public readonly string ActorId;
        public readonly string SessionId;
        public readonly SessionType SessionType;
        public readonly ActorRole Role;

        public ActorContext(string actorId, string sessionId, SessionType sessionType, ActorRole role)
        {
            ActorId = actorId ?? string.Empty;
            SessionId = sessionId ?? string.Empty;
            SessionType = sessionType;
            Role = role;
        }
    }

    /// <summary>
    /// Pure pre-impact kinematic and input summary emitted by simulation without judging fault or intent (ARCH-01).
    /// </summary>
    public readonly struct PreImpactKinematicsSummary
    {
        public readonly double WindowSeconds;
        public readonly double AverageThrottle;
        public readonly double AverageBrake;
        public readonly double AverageSteer;
        public readonly double ApproachSpeedMps;
        public readonly double RelativeImpactSpeedMps;
        public readonly bool SteeredTowardTarget;

        public PreImpactKinematicsSummary(
            double windowSeconds,
            double averageThrottle,
            double averageBrake,
            double averageSteer,
            double approachSpeedMps,
            double relativeImpactSpeedMps,
            bool steeredTowardTarget)
        {
            WindowSeconds = windowSeconds;
            AverageThrottle = averageThrottle;
            AverageBrake = averageBrake;
            AverageSteer = averageSteer;
            ApproachSpeedMps = approachSpeedMps;
            RelativeImpactSpeedMps = relativeImpactSpeedMps;
            SteeredTowardTarget = steeredTowardTarget;
        }
    }

    public sealed class VehicleCollisionFact
    {
        public string EventId { get; }
        public long Tick { get; }
        public double ElapsedSeconds { get; }
        public ActorContext SourceActor { get; }
        public ActorContext TargetActor { get; }
        public string SourceVehicleId { get; }
        public string TargetVehicleId { get; }
        public double ImpactImpulseNewtonSec { get; }
        public double RelativeSpeedMps { get; }
        public PreImpactKinematicsSummary PreImpactKinematics { get; }

        public VehicleCollisionFact(
            string eventId,
            long tick,
            double elapsedSeconds,
            ActorContext sourceActor,
            ActorContext targetActor,
            string sourceVehicleId,
            string targetVehicleId,
            double impactImpulseNewtonSec,
            double relativeSpeedMps,
            PreImpactKinematicsSummary preImpactKinematics)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            Tick = tick;
            ElapsedSeconds = elapsedSeconds;
            SourceActor = sourceActor;
            TargetActor = targetActor;
            SourceVehicleId = sourceVehicleId ?? string.Empty;
            TargetVehicleId = targetVehicleId ?? string.Empty;
            ImpactImpulseNewtonSec = impactImpulseNewtonSec;
            RelativeSpeedMps = relativeSpeedMps;
            PreImpactKinematics = preImpactKinematics;
        }
    }

    public sealed class VehicleDestroyedFact
    {
        public string EventId { get; }
        public long Tick { get; }
        public double ElapsedSeconds { get; }
        public string DriverId { get; }
        public string VehicleId { get; }
        public ActorContext ActorContext { get; }
        public bool WithinPoliceCaptureRange { get; }
        public ActorContext? LastAttackerContext { get; }

        public VehicleDestroyedFact(
            string eventId,
            long tick,
            double elapsedSeconds,
            string driverId,
            string vehicleId,
            ActorContext actorContext,
            bool withinPoliceCaptureRange,
            ActorContext? lastAttackerContext = null)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            Tick = tick;
            ElapsedSeconds = elapsedSeconds;
            DriverId = driverId ?? string.Empty;
            VehicleId = vehicleId ?? string.Empty;
            ActorContext = actorContext;
            WithinPoliceCaptureRange = withinPoliceCaptureRange;
            LastAttackerContext = lastAttackerContext;
        }
    }

    public sealed class VehicleRecoveredFact
    {
        public string EventId { get; }
        public long Tick { get; }
        public double ElapsedSeconds { get; }
        public string DriverId { get; }
        public string VehicleId { get; }
        public RecoveryOutcome RecoveryOutcome { get; }

        public VehicleRecoveredFact(
            string eventId,
            long tick,
            double elapsedSeconds,
            string driverId,
            string vehicleId,
            RecoveryOutcome recoveryOutcome)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            Tick = tick;
            ElapsedSeconds = elapsedSeconds;
            DriverId = driverId ?? string.Empty;
            VehicleId = vehicleId ?? string.Empty;
            RecoveryOutcome = recoveryOutcome;
        }
    }

    public sealed class MechanicalWarningRecord
    {
        public string WarningId { get; }
        public string VehicleId { get; }
        public MechanicalSubsystem Subsystem { get; }
        public string FailureMode { get; }
        public bool IssuedInGarageBeforeDeparture { get; }
        public double ElapsedSeconds { get; }

        public MechanicalWarningRecord(
            string warningId,
            string vehicleId,
            MechanicalSubsystem subsystem,
            string failureMode,
            bool issuedInGarageBeforeDeparture,
            double elapsedSeconds)
        {
            WarningId = warningId ?? throw new ArgumentNullException(nameof(warningId));
            VehicleId = vehicleId ?? string.Empty;
            Subsystem = subsystem;
            FailureMode = failureMode ?? string.Empty;
            IssuedInGarageBeforeDeparture = issuedInGarageBeforeDeparture;
            ElapsedSeconds = elapsedSeconds;
        }
    }

    public sealed class MechanicalFailureFact
    {
        public string EventId { get; }
        public long Tick { get; }
        public double ElapsedSeconds { get; }
        public string DriverId { get; }
        public string VehicleId { get; }
        public MechanicalSubsystem Subsystem { get; }
        public string FailureCause { get; }
        public bool SustainedHighLoadAfterWarning { get; }

        public MechanicalFailureFact(
            string eventId,
            long tick,
            double elapsedSeconds,
            string driverId,
            string vehicleId,
            MechanicalSubsystem subsystem,
            string failureCause,
            bool sustainedHighLoadAfterWarning)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            Tick = tick;
            ElapsedSeconds = elapsedSeconds;
            DriverId = driverId ?? string.Empty;
            VehicleId = vehicleId ?? string.Empty;
            Subsystem = subsystem;
            FailureCause = failureCause ?? string.Empty;
            SustainedHighLoadAfterWarning = sustainedHighLoadAfterWarning;
        }
    }

    public sealed class PursuitAbandonedFact
    {
        public string EventId { get; }
        public double ElapsedSeconds { get; }
        public string EncounterId { get; }
        public string DriverId { get; }

        public PursuitAbandonedFact(string eventId, double elapsedSeconds, string encounterId, string driverId)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            ElapsedSeconds = elapsedSeconds;
            EncounterId = encounterId ?? string.Empty;
            DriverId = driverId ?? string.Empty;
        }
    }

    public sealed class PlayerArrestedFact
    {
        public string EventId { get; }
        public double ElapsedSeconds { get; }
        public string EncounterId { get; }
        public string DriverId { get; }
        public string VehicleId { get; }
        public bool TriggeredByCaptureRangeWreck { get; }

        public PlayerArrestedFact(
            string eventId,
            double elapsedSeconds,
            string encounterId,
            string driverId,
            string vehicleId,
            bool triggeredByCaptureRangeWreck)
        {
            EventId = eventId ?? throw new ArgumentNullException(nameof(eventId));
            ElapsedSeconds = elapsedSeconds;
            EncounterId = encounterId ?? string.Empty;
            DriverId = driverId ?? string.Empty;
            VehicleId = vehicleId ?? string.Empty;
            TriggeredByCaptureRangeWreck = triggeredByCaptureRangeWreck;
        }
    }

    public interface IFactEventBus
    {
        void Publish<T>(T fact) where T : class;
        void Subscribe<T>(Action<T> handler) where T : class;
    }

    /// <summary>
    /// Deterministic synchronous unidirectional Fact Event bus (ARCH-01).
    /// </summary>
    public sealed class FactEventBus : IFactEventBus
    {
        private readonly Dictionary<Type, List<Delegate>> _handlers = new Dictionary<Type, List<Delegate>>();

        public void Subscribe<T>(Action<T> handler) where T : class
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));

            Type key = typeof(T);
            if (!_handlers.TryGetValue(key, out List<Delegate>? list))
            {
                list = new List<Delegate>();
                _handlers[key] = list;
            }
            list.Add(handler);
        }

        public void Publish<T>(T fact) where T : class
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));

            if (!_handlers.TryGetValue(typeof(T), out List<Delegate>? list))
                return;

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Action<T> typed)
                    typed(fact);
            }
        }
    }
}
