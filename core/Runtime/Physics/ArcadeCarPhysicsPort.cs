// Adapted from SergeyMakeev/ArcadeCarPhysics (MIT License, Copyright (c) 2018 Sergey Makeev)
// Ported into pure C# .NET Standard 2.1 for Blacktop Syndicate's 6-DOF vehicle simulation core (ARCH-01 / PHYS-01).

using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Physics
{
    public struct ArcadeHandlingTimers
    {
        public double AfterFlightSlipperyRemainingSec;
        public double HandbrakeSlipperyRemainingSec;
    }

    /// <summary>
    /// Pure C# port of SergeyMakeev/ArcadeCarPhysics (MIT) stabilization, normalized lateral velocity cancellation,
    /// smootherstep handbrake drift decay, and post-jump grip recovery parameterized strictly by PhysicsProfile.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class ArcadeCarPhysicsPort
    {
        public static void UpdateTimers(
            ref ArcadeHandlingTimers timers,
            bool allWheelsAirborne,
            bool handbrakePressed,
            in PhysicsProfile profile,
            double fixedDt)
        {
            if (allWheelsAirborne && profile.AfterFlightSlipperySeconds > 0.0)
                timers.AfterFlightSlipperyRemainingSec = profile.AfterFlightSlipperySeconds;
            else
                timers.AfterFlightSlipperyRemainingSec = System.Math.Max(0.0, timers.AfterFlightSlipperyRemainingSec - fixedDt);

            if (handbrakePressed && profile.HandbrakeDriftDecaySeconds > 0.0)
                timers.HandbrakeSlipperyRemainingSec = profile.HandbrakeDriftDecaySeconds;
            else
                timers.HandbrakeSlipperyRemainingSec = System.Math.Max(0.0, timers.HandbrakeSlipperyRemainingSec - fixedDt);
        }

        public static double ComputeSmootherstepHandbrakeK(in ArcadeHandlingTimers timers, in PhysicsProfile profile)
        {
            if (profile.HandbrakeDriftDecaySeconds <= 0.0 || timers.HandbrakeSlipperyRemainingSec <= 0.0)
                return 0.0;

            double denom = System.Math.Max(0.1, profile.HandbrakeDriftDecaySeconds);
            double x = MathUtil.Clamp01(timers.HandbrakeSlipperyRemainingSec / denom);
            return x * x * x * (x * (x * 6.0 - 15.0) + 10.0);
        }

        public static double ComputeSlipperyLateralScale(
            in ArcadeHandlingTimers timers,
            in PhysicsProfile profile,
            bool isRearWheel)
        {
            double scale = 1.0;

            if (timers.AfterFlightSlipperyRemainingSec > 0.0 && profile.AfterFlightSlipperySeconds > 0.0)
            {
                double t = MathUtil.Clamp01(timers.AfterFlightSlipperyRemainingSec / profile.AfterFlightSlipperySeconds);
                double afterFlightScale = MathUtil.Lerp(1.0, 0.45, t);
                if (afterFlightScale < scale)
                    scale = afterFlightScale;
            }

            if (isRearWheel)
            {
                double hbK = ComputeSmootherstepHandbrakeK(in timers, in profile);
                if (hbK > 0.0)
                {
                    double hbScale = MathUtil.Lerp(1.0, 0.22, hbK);
                    if (hbScale < scale)
                        scale = hbScale;
                }
            }

            return scale;
        }

        public static double ComputeArcadeLateralForceNewton(
            double vLat,
            double totalMassKg,
            double maxLatForceNewton,
            double slipperyScale,
            double fixedDt)
        {
            double dtSafe = System.Math.Max(1e-4, fixedDt);
            double rawCancel = -vLat * (totalMassKg * 0.25) / dtSafe * 0.36 * slipperyScale;
            return MathUtil.Clamp(rawCancel, -maxLatForceNewton, maxLatForceNewton);
        }

        public static void ApplyInFlightStabilization(
            RigidBody6Dof rb,
            in PhysicsProfile profile,
            double fixedDt)
        {
            if (profile.FlightStabilizationGain <= 0.0)
                return;

            // Leveling cross-product torque (Makeev / btKart): proportional to tilt, zero jitter near upright
            Vec3 carUp = rb.Orientation.Up;
            Vec3 axis = Vec3.Cross(carUp, Vec3.Up);
            rb.AddTorque(axis * (profile.FlightStabilizationGain * rb.TotalMassKg));

            // Damp pitch & roll angular velocity while preserving yaw rotation
            if (profile.FlightAngularDamping > 0.0)
            {
                Vec3 localOmega = rb.Orientation.InverseRotate(rb.AngularVelocity);
                double damp = MathUtil.Clamp01(profile.FlightAngularDamping * fixedDt);
                localOmega = new Vec3(
                    localOmega.X * (1.0 - damp),
                    localOmega.Y,
                    localOmega.Z * (1.0 - damp));
                rb.AngularVelocity = rb.Orientation.Rotate(localOmega);
            }
        }
    }
}
