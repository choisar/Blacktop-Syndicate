#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Gadgets
{
    /// <summary>
    /// Bounded electronic-disruption EMP emitter controller (PHYS-01 / POLICE-01 / HEIST-01).
    /// Applies temporary throttle-cap / assist disruption rather than an instant magical stop.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class EmpEmitterController
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultCooldownSeconds = 12.0;
        public const double DefaultDisruptionDurationSeconds = 3.5;
        public const double DefaultEffectiveRadiusMeters = 35.0;
        public const double DefaultDisruptedThrottleCap = 0.45;

        public double CooldownRemainingSeconds { get; private set; }
        public double ActivePulseVisualSeconds { get; private set; }

        public bool CanTrigger(SessionCapabilityFlags capabilities, bool isEquipped) =>
            capabilities.AllowTacticalGadgets && isEquipped && CooldownRemainingSeconds <= 0.0;

        public void Tick(double dt)
        {
            if (dt <= 0.0)
                return;
            CooldownRemainingSeconds = System.Math.Max(0.0, CooldownRemainingSeconds - dt);
            ActivePulseVisualSeconds = System.Math.Max(0.0, ActivePulseVisualSeconds - dt);
        }

        public void Reset()
        {
            CooldownRemainingSeconds = 0.0;
            ActivePulseVisualSeconds = 0.0;
        }

        public bool TryTrigger(SessionCapabilityFlags capabilities, bool isEquipped)
        {
            if (!CanTrigger(capabilities, isEquipped))
                return false;

            CooldownRemainingSeconds = DefaultCooldownSeconds;
            ActivePulseVisualSeconds = 0.65;
            return true;
        }

        public static VehicleInputFrame ApplyDisruptionToInput(in VehicleInputFrame rawInput, double disruptionRemainingSeconds)
        {
            if (disruptionRemainingSeconds <= 0.0)
                return rawInput;

            return new VehicleInputFrame(
                throttle: System.Math.Min(rawInput.Throttle, DefaultDisruptedThrottleCap),
                brake: rawInput.Brake,
                steer: rawInput.Steer,
                handbrake: rawInput.Handbrake,
                clutchDisengage: rawInput.ClutchDisengage,
                manualShiftDelta: rawInput.ManualShiftDelta,
                autoShiftAssist: rawInput.AutoShiftAssist,
                nitrousPressed: false,
                requestElectronicAssists: false);
        }
    }

    /// <summary>
    /// Rear-diffuser smoke dispenser state controller (PHYS-01).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class SmokeDispenserController
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultCooldownSeconds = 10.0;
        public const double DefaultSmokeDurationSeconds = 5.0;

        public double CooldownRemainingSeconds { get; private set; }
        public double SmokeActiveRemainingSeconds { get; private set; }
        public bool IsSmokeActive => SmokeActiveRemainingSeconds > 0.0;

        public bool CanTrigger(SessionCapabilityFlags capabilities, bool isEquipped) =>
            capabilities.AllowTacticalGadgets && isEquipped && CooldownRemainingSeconds <= 0.0;

        public void Tick(double dt)
        {
            if (dt <= 0.0)
                return;
            CooldownRemainingSeconds = System.Math.Max(0.0, CooldownRemainingSeconds - dt);
            SmokeActiveRemainingSeconds = System.Math.Max(0.0, SmokeActiveRemainingSeconds - dt);
        }

        public void Reset()
        {
            CooldownRemainingSeconds = 0.0;
            SmokeActiveRemainingSeconds = 0.0;
        }

        public bool TryTrigger(SessionCapabilityFlags capabilities, bool isEquipped)
        {
            if (!CanTrigger(capabilities, isEquipped))
                return false;

            CooldownRemainingSeconds = DefaultCooldownSeconds;
            SmokeActiveRemainingSeconds = DefaultSmokeDurationSeconds;
            return true;
        }
    }

    /// <summary>
    /// Computes frontal collision structural-damage attenuation when a RammingBumper is mounted and allowed.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class RammingBumperEvaluator
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double MountedFrontalDamageScale = 0.45;

        public static double ComputeFrontalDamageAttenuation(
            IReadOnlyList<MountedGadgetSpec>? gadgets,
            SessionCapabilityFlags capabilities)
        {
            if (!capabilities.AllowTacticalGadgets || gadgets == null)
                return 1.0;

            for (int i = 0; i < gadgets.Count; i++)
            {
                if (gadgets[i]?.Kind == TacticalGadgetKind.RammingBumper)
                    return MountedFrontalDamageScale;
            }
            return 1.0;
        }
    }
}
