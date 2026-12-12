using System;
using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Physics
{
    /// <summary>
    /// Deterministic pure-C# driver input conditioner shared between Unity presentation and headless benchmarks.
    /// Applies optimal-slip speed-sensitive steering limiting, profile-driven self-aligning countersteer,
    /// and snappy progressive keyboard/pad input smoothing without referencing engine or mode-name strings (ARCH-01 / PHYS-01).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class DriverInputConditioner
    {
        private const double SteerTurnInRate = 8.5; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        private const double SteerReturnRate = 11.5; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        private const double SteerCounterRate = 16.0; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        private const double ThrottleRiseRate = 10.5; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        private const double BrakeRiseRate = 12.5; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]

        private double _smoothedSteer;
        private double _smoothedThrottle;
        private double _smoothedBrake;

        public double SmoothedSteer => _smoothedSteer;
        public double SmoothedThrottle => _smoothedThrottle;
        public double SmoothedBrake => _smoothedBrake;

        public void Reset()
        {
            _smoothedSteer = 0.0;
            _smoothedThrottle = 0.0;
            _smoothedBrake = 0.0;
        }

        public VehicleInputFrame Condition(
            double rawThrottle,
            double rawBrake,
            double rawSteer,
            double handbrake,
            int manualShiftDelta,
            bool autoShiftAssist,
            bool nitrousPressed,
            bool requestElectronicAssists,
            in VehicleSpec spec,
            in PhysicsProfile profile,
            in VehiclePhysicalState state,
            double dt)
        {
            double clampedDt = dt > 0.0 ? dt : 0.0;
            double maxSteerRad = System.Math.Max(1e-3, spec.MaxSteerAngleDegrees * MathUtil.Deg2Rad);

            // 1. Optimal-slip speed-sensitive steering authority limit
            double vFwd = System.Math.Max(0.0, state.ForwardSpeedMps);
            double linearLimitRad = MathUtil.Lerp(maxSteerRad, maxSteerRad * 0.42, MathUtil.Clamp01(state.SpeedKph / 220.0));

            double aLatRef = 12.2 * profile.LateralGripMultiplier;
            double optimalAngleRad = MathUtil.Clamp(
                System.Math.Atan(spec.WheelbaseMeters * aLatRef / System.Math.Max(vFwd * vFwd, 16.0)) + (9.5 * MathUtil.Deg2Rad),
                7.5 * MathUtil.Deg2Rad,
                maxSteerRad);

            double effectiveLimitRad = MathUtil.Lerp(
                linearLimitRad,
                optimalAngleRad,
                MathUtil.Clamp01(profile.OptimalSlipSteerLimitGain));

            double desiredSteerRad = MathUtil.Clamp(rawSteer, -1.0, 1.0) * effectiveLimitRad;

            // 2. Profile-driven self-aligning countersteer assist when sliding
            bool rearGrounded = state.RearLeft.IsGrounded || state.RearRight.IsGrounded;
            if (profile.SelfAligningCountersteerGain > 0.0 && rearGrounded && state.ForwardSpeedMps > 4.0)
            {
                double sideslipRad = System.Math.Atan2(state.LateralSpeedMps, state.ForwardSpeedMps);
                double counterSteerRad = MathUtil.Clamp(
                    profile.SelfAligningCountersteerGain * sideslipRad,
                    -maxSteerRad * 0.65,
                    maxSteerRad * 0.65);
                desiredSteerRad += counterSteerRad;
            }

            double targetSteerNorm = MathUtil.Clamp(desiredSteerRad / maxSteerRad, -1.0, 1.0);

            // 3. Progressive smoothing (fast counter-steer, crisp turn-in, clean return)
            double steerRate;
            if (targetSteerNorm * _smoothedSteer < -1e-4)
                steerRate = SteerCounterRate;
            else if (System.Math.Abs(targetSteerNorm) > System.Math.Abs(_smoothedSteer))
                steerRate = SteerTurnInRate;
            else
                steerRate = SteerReturnRate;

            _smoothedSteer = MathUtil.MoveTowards(_smoothedSteer, targetSteerNorm, steerRate * clampedDt);
            _smoothedThrottle = MathUtil.MoveTowards(_smoothedThrottle, MathUtil.Clamp01(rawThrottle), ThrottleRiseRate * clampedDt);
            _smoothedBrake = MathUtil.MoveTowards(_smoothedBrake, MathUtil.Clamp01(rawBrake), BrakeRiseRate * clampedDt);

            return new VehicleInputFrame(
                throttle: _smoothedThrottle,
                brake: _smoothedBrake,
                steer: _smoothedSteer,
                handbrake: MathUtil.Clamp01(handbrake),
                clutchDisengage: 0.0,
                manualShiftDelta: manualShiftDelta,
                autoShiftAssist: autoShiftAssist,
                nitrousPressed: nitrousPressed,
                requestElectronicAssists: requestElectronicAssists);
        }
    }
}
