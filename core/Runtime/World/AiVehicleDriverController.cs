#nullable enable
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.World
{
    public enum AiDriverBehaviorMode
    {
        CruiseRing = 0,
        PursueTarget = 1,
        ConvoyEscort = 2
    }

    /// <summary>
    /// Deterministic pure C# AI driver producing VehicleInputFrame for police interceptors,
    /// heist convoy targets, and race opponents (ARCH-01).
    /// [Prototype / Non-Final — POLICE-EDGE / WORLD-CONTENT DEFERRED]
    /// </summary>
    public static class AiVehicleDriverController
    {
        public static VehicleInputFrame ComputeRingCruiseInput(
            in VehiclePhysicalState state,
            double ringRadiusMeters,
            double targetSpeedKph,
            double maxThrottleScale = 1.0)
        {
            Vec3 flatPos = new Vec3(state.Position.X, 0.0, state.Position.Z);
            double r = flatPos.Length;
            Vec3 radialOut = r > 1.0 ? flatPos / r : new Vec3(-1.0, 0.0, 0.0);
            // Clockwise tangent matching PrototypeTrackBootstrap (at (-210, 0, 0), forward is +Z)
            Vec3 tangent = new Vec3(radialOut.Z, 0.0, -radialOut.X);

            double radialError = r - ringRadiusMeters;
            Vec3 desiredDir = (tangent * 28.0 - radialOut * MathUtil.Clamp(radialError * 1.4, -18.0, 18.0)).Normalized();
            return ComputeSteerAndPedalsTowardDirection(in state, in desiredDir, targetSpeedKph, maxThrottleScale);
        }

        public static VehicleInputFrame ComputePursuitInput(
            in VehiclePhysicalState pursuerState,
            in VehiclePhysicalState targetState,
            double maxSpeedKph = 185.0,
            double maxThrottleScale = 1.0,
            double lateralOffsetMeters = 0.0)
        {
            double dist = (targetState.Position - pursuerState.Position).Length;
            double leadSeconds = MathUtil.Clamp(dist / 45.0, 0.05, 0.85);
            Vec3 predictedPos = targetState.Position
                + targetState.LinearVelocity * leadSeconds
                + targetState.Orientation.Right * lateralOffsetMeters;

            Vec3 toTarget = predictedPos - pursuerState.Position;
            Vec3 flat = new Vec3(toTarget.X, 0.0, toTarget.Z);
            Vec3 desiredDir = flat.LengthSquared > 1e-4 ? flat.Normalized() : pursuerState.Orientation.Forward;

            double desiredSpeedKph = dist > 22.0
                ? maxSpeedKph
                : System.Math.Max(targetState.SpeedKph + 15.0, 55.0);

            return ComputeSteerAndPedalsTowardDirection(in pursuerState, in desiredDir, desiredSpeedKph, maxThrottleScale);
        }

        /// <summary>
        /// U-05: pure-pursuit lane following for civilian traffic. Projects the vehicle onto <paramref name="lane"/>,
        /// aims at the lane point <paramref name="lookaheadMeters"/> ahead and slows to 55 % of the target speed when the
        /// aim point needs a sharp turn (rectangular lane corners). [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        /// </summary>
        public static VehicleInputFrame ComputeLaneFollowInput(
            in VehiclePhysicalState state,
            TrafficLane lane,
            double targetSpeedKph,
            double lookaheadMeters = 14.0)
        {
            if (lane == null)
                throw new System.ArgumentNullException(nameof(lane));

            double arc = lane.ProjectArc(state.Position);
            Vec3 aim = lane.PositionAt(arc + System.Math.Max(4.0, lookaheadMeters), out _);
            Vec3 cornerProbe = lane.PositionAt(arc + System.Math.Max(4.0, lookaheadMeters) * 2.2, out Vec3 farForward);
            lane.PositionAt(arc, out Vec3 hereForward);

            Vec3 toAim = aim - state.Position;
            Vec3 flat = new Vec3(toAim.X, 0.0, toAim.Z);
            Vec3 desiredDir = flat.LengthSquared > 1e-4 ? flat.Normalized() : hereForward;

            bool cornerAhead = Vec3.Dot(hereForward, farForward) < 0.5 || (cornerProbe - aim).LengthSquared < 1e-6;
            double speed = cornerAhead ? targetSpeedKph * 0.55 : targetSpeedKph;
            return ComputeSteerAndPedalsTowardDirection(in state, in desiredDir, speed, 0.85);
        }

        private static VehicleInputFrame ComputeSteerAndPedalsTowardDirection(
            in VehiclePhysicalState state,
            in Vec3 desiredDirWorld,
            double targetSpeedKph,
            double maxThrottleScale)
        {
            Vec3 fwd = new Vec3(state.Orientation.Forward.X, 0.0, state.Orientation.Forward.Z);
            if (fwd.LengthSquared <= 1e-4)
                fwd = new Vec3(0.0, 0.0, 1.0);
            else
                fwd = fwd.Normalized();

            Vec3 right = new Vec3(fwd.Z, 0.0, -fwd.X);
            double forwardDot = Vec3.Dot(fwd, desiredDirWorld);
            double rightDot = Vec3.Dot(right, desiredDirWorld);

            double steer = MathUtil.Clamp(rightDot * 2.2, -1.0, 1.0);
            if (forwardDot < 0.0)
                steer = rightDot >= 0.0 ? 1.0 : -1.0;

            double speedErrorKph = targetSpeedKph - state.SpeedKph;
            double throttle = 0.0;
            double brake = 0.0;

            if (speedErrorKph > 2.0)
                throttle = MathUtil.Clamp01(speedErrorKph / 18.0) * MathUtil.Clamp01(maxThrottleScale);
            else if (speedErrorKph < -8.0)
                brake = MathUtil.Clamp01((-speedErrorKph - 8.0) / 25.0);

            if (System.Math.Abs(steer) > 0.75 && state.SpeedKph > 85.0)
                throttle *= 0.65;

            return new VehicleInputFrame(
                throttle: throttle,
                brake: brake,
                steer: steer,
                handbrake: 0.0,
                clutchDisengage: 0.0,
                manualShiftDelta: 0,
                autoShiftAssist: true,
                nitrousPressed: false,
                requestElectronicAssists: true);
        }
    }
}
