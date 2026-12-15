#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Math;

namespace Blacktop.Core.Domain.Heist
{
    public enum HeistStageKind
    {
        /// <summary>Close to within <see cref="HeistStageSpec.RadiusMeters"/> of the target vehicle.</summary>
        Intercept,

        /// <summary>Hold the target at or below <see cref="HeistStageSpec.SpeedKph"/> near the player for <see cref="HeistStageSpec.HoldSeconds"/>.</summary>
        Immobilize,

        /// <summary>Keep a winch/harpoon tether attached to the target for <see cref="HeistStageSpec.HoldSeconds"/>.</summary>
        Hook,

        /// <summary>Police pursuit must be shaken off (pursuit runtime reports escape).</summary>
        Escape,

        /// <summary>Bring the cargo into the safehouse radius at low speed.</summary>
        Deliver
    }

    public sealed class HeistStageSpec
    {
        public HeistStageKind Kind { get; }
        public double RadiusMeters { get; }
        public double SpeedKph { get; }
        public double HoldSeconds { get; }

        /// <summary>When true the tether to the target must stay attached during this stage (towing missions).</summary>
        public bool RequiresTether { get; }

        public HeistStageSpec(HeistStageKind kind, double radiusMeters = 0.0, double speedKph = 0.0, double holdSeconds = 0.0, bool requiresTether = false)
        {
            if (radiusMeters < 0.0 || speedKph < 0.0 || holdSeconds < 0.0)
                throw new ArgumentOutOfRangeException(nameof(radiusMeters), "Stage parameters cannot be negative.");
            Kind = kind;
            RadiusMeters = radiusMeters;
            SpeedKph = speedKph;
            HoldSeconds = holdSeconds;
            RequiresTether = requiresTether;
        }
    }

    public sealed class MultiStageHeistDefinition
    {
        public string MissionId { get; }
        public string DisplayName { get; }
        public IReadOnlyList<HeistStageSpec> Stages { get; }
        public Vec3 SafehousePosition { get; }
        public int RewardCredits { get; }
        public double TimeLimitSeconds { get; }
        public double CargoDestroyedDamageThreshold { get; }
        public int MaxTetherReattachAttempts { get; }

        public MultiStageHeistDefinition(
            string missionId,
            string displayName,
            IReadOnlyList<HeistStageSpec> stages,
            Vec3 safehousePosition,
            int rewardCredits,
            double timeLimitSeconds,
            double cargoDestroyedDamageThreshold = 0.95,
            int maxTetherReattachAttempts = 3)
        {
            if (string.IsNullOrWhiteSpace(missionId))
                throw new ArgumentException("MissionId must be non-empty.", nameof(missionId));
            if (stages == null || stages.Count == 0)
                throw new ArgumentException("At least one stage is required.", nameof(stages));
            if (stages[stages.Count - 1].Kind != HeistStageKind.Deliver)
                throw new ArgumentException("The last stage must be Deliver.", nameof(stages));
            if (rewardCredits < 0 || timeLimitSeconds <= 0.0 || maxTetherReattachAttempts < 0)
                throw new ArgumentOutOfRangeException(nameof(rewardCredits));

            MissionId = missionId;
            DisplayName = displayName ?? string.Empty;
            Stages = new List<HeistStageSpec>(stages).AsReadOnly();
            SafehousePosition = safehousePosition;
            RewardCredits = rewardCredits;
            TimeLimitSeconds = timeLimitSeconds;
            CargoDestroyedDamageThreshold = cargoDestroyedDamageThreshold;
            MaxTetherReattachAttempts = maxTetherReattachAttempts;
        }

        public bool IsTowingMission
        {
            get
            {
                for (int i = 0; i < Stages.Count; i++)
                {
                    if (Stages[i].Kind == HeistStageKind.Hook)
                        return true;
                }
                return false;
            }
        }
    }

    /// <summary>
    /// Phase 3 heist definitions (T3-6). Positions assume the prototype district (port block = safehouse side).
    /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
    /// </summary>
    public static class PrototypeHeistCatalog
    {
        public static MultiStageHeistDefinition CreateArmoredCashTruckHeist() =>
            new MultiStageHeistDefinition(
                "heist_armored_cash_truck",
                "Armored Cash Truck Hijack",
                new[]
                {
                    new HeistStageSpec(HeistStageKind.Intercept, radiusMeters: 25.0),
                    new HeistStageSpec(HeistStageKind.Immobilize, radiusMeters: 15.0, speedKph: 12.0, holdSeconds: 2.5),
                    new HeistStageSpec(HeistStageKind.Escape),
                    new HeistStageSpec(HeistStageKind.Deliver, radiusMeters: 12.0, speedKph: 15.0)
                },
                safehousePosition: new Vec3(-300.0, 0.0, -300.0),
                rewardCredits: 9000,
                timeLimitSeconds: 600.0);

        public static MultiStageHeistDefinition CreateTankerTowHeist() =>
            new MultiStageHeistDefinition(
                "heist_tanker_tow",
                "Tanker Trailer Tow Job",
                new[]
                {
                    new HeistStageSpec(HeistStageKind.Intercept, radiusMeters: 25.0),
                    new HeistStageSpec(HeistStageKind.Hook, holdSeconds: 1.0, requiresTether: true),
                    new HeistStageSpec(HeistStageKind.Escape, requiresTether: true),
                    new HeistStageSpec(HeistStageKind.Deliver, radiusMeters: 15.0, speedKph: 10.0, requiresTether: true)
                },
                safehousePosition: new Vec3(-300.0, 0.0, -300.0),
                rewardCredits: 12000,
                timeLimitSeconds: 720.0);
    }

    /// <summary>Per-tick world facts the engine layer reports to the heist runtime (engine-agnostic, ARCH-01).</summary>
    public readonly struct HeistTickObservation
    {
        public readonly Vec3 PlayerPosition;
        public readonly double PlayerSpeedKph;
        public readonly Vec3 TargetPosition;
        public readonly double TargetSpeedKph;
        public readonly double TargetDamageNormalized;
        public readonly bool TetherAttachedToTarget;
        public readonly bool PursuitEscaped;
        public readonly bool PlayerArrested;
        public readonly bool PlayerVehicleDestroyed;

        public HeistTickObservation(
            Vec3 playerPosition,
            double playerSpeedKph,
            Vec3 targetPosition,
            double targetSpeedKph,
            double targetDamageNormalized = 0.0,
            bool tetherAttachedToTarget = false,
            bool pursuitEscaped = false,
            bool playerArrested = false,
            bool playerVehicleDestroyed = false)
        {
            PlayerPosition = playerPosition;
            PlayerSpeedKph = playerSpeedKph;
            TargetPosition = targetPosition;
            TargetSpeedKph = targetSpeedKph;
            TargetDamageNormalized = targetDamageNormalized;
            TetherAttachedToTarget = tetherAttachedToTarget;
            PursuitEscaped = pursuitEscaped;
            PlayerArrested = playerArrested;
            PlayerVehicleDestroyed = playerVehicleDestroyed;
        }
    }

    public enum HeistFailureReason
    {
        None,
        PlayerArrested,
        PlayerVehicleDestroyed,
        CargoDestroyed,
        TimeLimitExceeded,
        TetherLostTooManyTimes,
        Aborted
    }

    /// <summary>
    /// Multi-stage vehicle-action heist state machine (T3-6, HEIST-01).
    /// Pays the reward exactly once on completion. Never touches insurance risk, and never changes street_notoriety:
    /// notoriety still moves only through police pursuit outcomes (POLICE-01).
    /// </summary>
    public sealed class MultiStageHeistRuntime
    {
        private double _holdSeconds;
        private bool _rewardPaid;

        public MultiStageHeistDefinition Definition { get; }
        public HeistMissionStatus Status { get; private set; } = HeistMissionStatus.Inactive;
        public int CurrentStageIndex { get; private set; }
        public double ElapsedSeconds { get; private set; }
        public int TetherDetachCount { get; private set; }
        public HeistFailureReason FailureReason { get; private set; }

        public HeistStageSpec? CurrentStage =>
            Status == HeistMissionStatus.InProgress ? Definition.Stages[CurrentStageIndex] : null;

        public double CurrentHoldSeconds => _holdSeconds;

        public MultiStageHeistRuntime(MultiStageHeistDefinition definition)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public void Start()
        {
            Status = HeistMissionStatus.InProgress;
            CurrentStageIndex = 0;
            ElapsedSeconds = 0.0;
            TetherDetachCount = 0;
            FailureReason = HeistFailureReason.None;
            _holdSeconds = 0.0;
            _rewardPaid = false;
        }

        public void Abort() => Fail(HeistFailureReason.Aborted);

        public HeistMissionStatus Step(in HeistTickObservation obs, PlayerGarageState playerGarage, double dt)
        {
            if (playerGarage == null)
                throw new ArgumentNullException(nameof(playerGarage));
            if (Status != HeistMissionStatus.InProgress)
                return Status;

            dt = System.Math.Max(0.0, dt);
            ElapsedSeconds += dt;

            if (obs.PlayerArrested) return Fail(HeistFailureReason.PlayerArrested);
            if (obs.PlayerVehicleDestroyed) return Fail(HeistFailureReason.PlayerVehicleDestroyed);
            if (obs.TargetDamageNormalized >= Definition.CargoDestroyedDamageThreshold) return Fail(HeistFailureReason.CargoDestroyed);
            if (ElapsedSeconds > Definition.TimeLimitSeconds) return Fail(HeistFailureReason.TimeLimitExceeded);

            HeistStageSpec stage = Definition.Stages[CurrentStageIndex];

            // Towing missions: losing the tether after it was hooked sends the crew back to the Hook stage.
            if (stage.RequiresTether && stage.Kind != HeistStageKind.Hook && !obs.TetherAttachedToTarget)
            {
                TetherDetachCount++;
                if (TetherDetachCount > Definition.MaxTetherReattachAttempts)
                    return Fail(HeistFailureReason.TetherLostTooManyTimes);
                CurrentStageIndex = IndexOfStage(HeistStageKind.Hook);
                _holdSeconds = 0.0;
                return Status;
            }

            if (IsStageSatisfied(stage, obs, dt))
                Advance(playerGarage);

            return Status;
        }

        private bool IsStageSatisfied(HeistStageSpec stage, in HeistTickObservation obs, double dt)
        {
            switch (stage.Kind)
            {
                case HeistStageKind.Intercept:
                    return FlatDistance(obs.PlayerPosition, obs.TargetPosition) <= stage.RadiusMeters;

                case HeistStageKind.Immobilize:
                    return AccumulateHold(
                        obs.TargetSpeedKph <= stage.SpeedKph &&
                        FlatDistance(obs.PlayerPosition, obs.TargetPosition) <= stage.RadiusMeters,
                        stage.HoldSeconds, dt);

                case HeistStageKind.Hook:
                    return AccumulateHold(obs.TetherAttachedToTarget, stage.HoldSeconds, dt);

                case HeistStageKind.Escape:
                    return obs.PursuitEscaped;

                case HeistStageKind.Deliver:
                {
                    // Towing: the trailer/target is the cargo. Otherwise the cargo rides in the player's car.
                    Vec3 cargoPos = Definition.IsTowingMission ? obs.TargetPosition : obs.PlayerPosition;
                    double cargoSpeed = Definition.IsTowingMission ? obs.TargetSpeedKph : obs.PlayerSpeedKph;
                    return FlatDistance(cargoPos, Definition.SafehousePosition) <= stage.RadiusMeters &&
                           cargoSpeed <= stage.SpeedKph;
                }

                default:
                    return false;
            }
        }

        private bool AccumulateHold(bool conditionMet, double requiredSeconds, double dt)
        {
            // Holds decay at half rate when the condition breaks, like the Phase 2 heist runtime.
            _holdSeconds = conditionMet ? _holdSeconds + dt : System.Math.Max(0.0, _holdSeconds - dt * 0.5);
            return _holdSeconds >= requiredSeconds;
        }

        private void Advance(PlayerGarageState playerGarage)
        {
            _holdSeconds = 0.0;
            if (CurrentStageIndex + 1 < Definition.Stages.Count)
            {
                CurrentStageIndex++;
                return;
            }

            Status = HeistMissionStatus.Completed;
            if (!_rewardPaid)
            {
                playerGarage.Credits = checked(playerGarage.Credits + Definition.RewardCredits);
                _rewardPaid = true;
            }
        }

        private HeistMissionStatus Fail(HeistFailureReason reason)
        {
            if (Status == HeistMissionStatus.InProgress)
            {
                Status = HeistMissionStatus.Failed;
                FailureReason = reason;
            }
            return Status;
        }

        private int IndexOfStage(HeistStageKind kind)
        {
            for (int i = 0; i < Definition.Stages.Count; i++)
            {
                if (Definition.Stages[i].Kind == kind)
                    return i;
            }
            return 0;
        }

        private static double FlatDistance(in Vec3 a, in Vec3 b)
        {
            double dx = a.X - b.X;
            double dz = a.Z - b.Z;
            return System.Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
