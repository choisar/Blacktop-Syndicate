#nullable enable
using System;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Heist
{
    public enum HeistMissionStatus
    {
        Inactive = 0,
        InProgress = 1,
        Completed = 2,
        Failed = 3
    }

    /// <summary>
    /// Vehicle-action armored convoy heist runtime (HEIST-01):
    /// Executed strictly via driving/blocking/gadgets (no gunfights).
    /// Never modifies InsuranceRiskState; police pursuit outcomes are evaluated separately under POLICE-01.
    /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
    /// </summary>
    public sealed class HeistMissionRuntime
    {
        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const double DefaultTargetImmobilizeSpeedKph = 12.0;
        public const double DefaultRequiredHoldSeconds = 2.5;
        public const int DefaultRewardCredits = 3500;
        public const double DefaultDestroyDamageThreshold = 0.85;

        public HeistMissionStatus Status { get; private set; } = HeistMissionStatus.Inactive;
        public double ImmobilizeHoldProgressSeconds { get; private set; }
        public double RequiredHoldSeconds { get; set; } = DefaultRequiredHoldSeconds;
        public double TargetImmobilizeSpeedKph { get; set; } = DefaultTargetImmobilizeSpeedKph;
        public int RewardCredits { get; set; } = DefaultRewardCredits;
        public double LastTargetSpeedKph { get; private set; }
        public double LastTargetDamageNormalized { get; private set; }

        public void StartMission()
        {
            Status = HeistMissionStatus.InProgress;
            ImmobilizeHoldProgressSeconds = 0.0;
            LastTargetSpeedKph = 0.0;
            LastTargetDamageNormalized = 0.0;
        }

        public void AbortMission()
        {
            if (Status == HeistMissionStatus.InProgress)
                Status = HeistMissionStatus.Failed;
        }

        public void ResetToInactive()
        {
            Status = HeistMissionStatus.Inactive;
            ImmobilizeHoldProgressSeconds = 0.0;
            LastTargetSpeedKph = 0.0;
            LastTargetDamageNormalized = 0.0;
        }

        public HeistMissionStatus StepMission(
            VehicleSimulation targetConvoySimulation,
            PlayerGarageState playerGarage,
            double fixedDt)
        {
            if (targetConvoySimulation == null) throw new ArgumentNullException(nameof(targetConvoySimulation));
            if (playerGarage == null) throw new ArgumentNullException(nameof(playerGarage));

            if (Status != HeistMissionStatus.InProgress)
                return Status;

            VehiclePhysicalState s = targetConvoySimulation.CurrentState;
            LastTargetSpeedKph = s.SpeedKph;
            LastTargetDamageNormalized = s.CumulativeStructuralDamageNormalized;

            if (s.CumulativeStructuralDamageNormalized >= DefaultDestroyDamageThreshold)
            {
                CompleteMission(playerGarage);
                return Status;
            }

            if (s.SpeedKph <= TargetImmobilizeSpeedKph)
            {
                ImmobilizeHoldProgressSeconds += System.Math.Max(0.0, fixedDt);
                if (ImmobilizeHoldProgressSeconds >= RequiredHoldSeconds)
                    CompleteMission(playerGarage);
            }
            else
            {
                ImmobilizeHoldProgressSeconds = System.Math.Max(0.0, ImmobilizeHoldProgressSeconds - fixedDt * 0.5);
            }

            return Status;
        }

        private void CompleteMission(PlayerGarageState playerGarage)
        {
            Status = HeistMissionStatus.Completed;
            ImmobilizeHoldProgressSeconds = RequiredHoldSeconds;
            playerGarage.Credits += RewardCredits;
        }
    }
}
