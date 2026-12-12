#nullable enable
using System;
using System.Globalization;

namespace Blacktop.Core.Math
{
    public static class MathUtil
    {
        public const double Epsilon = 1e-9;
        public const double Deg2Rad = System.Math.PI / 180.0;
        public const double Rad2Deg = 180.0 / System.Math.PI;

        public static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static double Clamp01(double value) => Clamp(value, 0.0, 1.0);

        public static double Lerp(double a, double b, double t) => a + (b - a) * Clamp01(t);

        public static double MoveTowards(double current, double target, double maxDelta)
        {
            if (System.Math.Abs(target - current) <= maxDelta)
                return target;
            return current + System.Math.Sign(target - current) * maxDelta;
        }
    }

    /// <summary>
    /// Engine-agnostic 3D vector in SI units (+X Right, +Y Up, +Z Forward).
    /// </summary>
    public readonly struct Vec3 : IEquatable<Vec3>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public static readonly Vec3 Zero = new Vec3(0.0, 0.0, 0.0);
        public static readonly Vec3 Right = new Vec3(1.0, 0.0, 0.0);
        public static readonly Vec3 Up = new Vec3(0.0, 1.0, 0.0);
        public static readonly Vec3 Forward = new Vec3(0.0, 0.0, 1.0);

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double LengthSquared => X * X + Y * Y + Z * Z;
        public double Length => System.Math.Sqrt(LengthSquared);

        public Vec3 Normalized()
        {
            double len = Length;
            if (len <= MathUtil.Epsilon)
                return Zero;
            double inv = 1.0 / len;
            return new Vec3(X * inv, Y * inv, Z * inv);
        }

        public static double Dot(in Vec3 a, in Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vec3 Cross(in Vec3 a, in Vec3 b) =>
            new Vec3(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);

        public static Vec3 ProjectOnPlane(in Vec3 vector, in Vec3 planeNormalUnit) =>
            vector - planeNormalUnit * Dot(vector, planeNormalUnit);

        public static Vec3 Lerp(in Vec3 a, in Vec3 b, double t)
        {
            double u = MathUtil.Clamp01(t);
            return new Vec3(
                a.X + (b.X - a.X) * u,
                a.Y + (b.Y - a.Y) * u,
                a.Z + (b.Z - a.Z) * u);
        }

        public static Vec3 operator +(in Vec3 a, in Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(in Vec3 a, in Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(in Vec3 v) => new Vec3(-v.X, -v.Y, -v.Z);
        public static Vec3 operator *(in Vec3 v, double s) => new Vec3(v.X * s, v.Y * s, v.Z * s);
        public static Vec3 operator *(double s, in Vec3 v) => new Vec3(v.X * s, v.Y * s, v.Z * s);
        public static Vec3 operator /(in Vec3 v, double s) => new Vec3(v.X / s, v.Y / s, v.Z / s);

        public bool Equals(Vec3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object? obj) => obj is Vec3 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public static bool operator ==(in Vec3 left, in Vec3 right) => left.Equals(right);
        public static bool operator !=(in Vec3 left, in Vec3 right) => !left.Equals(right);

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:F4}, {1:F4}, {2:F4})", X, Y, Z);
    }

    /// <summary>
    /// Engine-agnostic orientation quaternion (X, Y, Z, W) compatible with +X Right, +Y Up, +Z Forward.
    /// </summary>
    public readonly struct Quat : IEquatable<Quat>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;
        public readonly double W;

        public static readonly Quat Identity = new Quat(0.0, 0.0, 0.0, 1.0);

        public Quat(double x, double y, double z, double w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public Quat Conjugate => new Quat(-X, -Y, -Z, W);

        public Quat Normalized()
        {
            double normSq = X * X + Y * Y + Z * Z + W * W;
            if (normSq <= MathUtil.Epsilon)
                return Identity;
            double inv = 1.0 / System.Math.Sqrt(normSq);
            return new Quat(X * inv, Y * inv, Z * inv, W * inv);
        }

        public static Quat FromAxisAngle(in Vec3 axis, double angleRadians)
        {
            Vec3 unit = axis.Normalized();
            if (unit.LengthSquared <= MathUtil.Epsilon)
                return Identity;
            double half = angleRadians * 0.5;
            double s = System.Math.Sin(half);
            double c = System.Math.Cos(half);
            return new Quat(unit.X * s, unit.Y * s, unit.Z * s, c).Normalized();
        }

        public static Quat FromYawRadians(double yawRadians) => FromAxisAngle(Vec3.Up, yawRadians);

        public static Quat operator *(in Quat a, in Quat b) =>
            new Quat(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public Vec3 Rotate(in Vec3 v)
        {
            Vec3 u = new Vec3(X, Y, Z);
            Vec3 t = 2.0 * Vec3.Cross(u, v);
            return v + W * t + Vec3.Cross(u, t);
        }

        public Vec3 InverseRotate(in Vec3 v) => Conjugate.Rotate(v);

        public Vec3 Right => Rotate(Vec3.Right);
        public Vec3 Up => Rotate(Vec3.Up);
        public Vec3 Forward => Rotate(Vec3.Forward);

        /// <summary>
        /// Nose-up pitch in degrees (+ nose up, - nose down under braking).
        /// </summary>
        public double PitchDegrees => System.Math.Asin(MathUtil.Clamp(Forward.Y, -1.0, 1.0)) * MathUtil.Rad2Deg;

        /// <summary>
        /// Chassis roll in degrees (+ right side lifted / left lean, - left side lifted / right lean).
        /// </summary>
        public double RollDegrees => System.Math.Asin(MathUtil.Clamp(Right.Y, -1.0, 1.0)) * MathUtil.Rad2Deg;

        /// <summary>
        /// Heading yaw angle in degrees around +Y (0 = +Z Forward, +90 = +X Right).
        /// </summary>
        public double YawDegrees
        {
            get
            {
                Vec3 fwd = Forward;
                return System.Math.Atan2(fwd.X, fwd.Z) * MathUtil.Rad2Deg;
            }
        }

        public static Quat IntegrateAngularVelocity(in Quat current, in Vec3 worldOmega, double dt)
        {
            Quat omegaQuat = new Quat(worldOmega.X, worldOmega.Y, worldOmega.Z, 0.0);
            Quat dq = omegaQuat * current;
            double halfDt = 0.5 * dt;
            return new Quat(
                current.X + dq.X * halfDt,
                current.Y + dq.Y * halfDt,
                current.Z + dq.Z * halfDt,
                current.W + dq.W * halfDt).Normalized();
        }

        public static Quat Slerp(in Quat a, in Quat b, double t)
        {
            double u = MathUtil.Clamp01(t);
            double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            Quat target = b;
            if (dot < 0.0)
            {
                dot = -dot;
                target = new Quat(-b.X, -b.Y, -b.Z, -b.W);
            }

            if (dot > 0.9995)
            {
                return new Quat(
                    a.X + (target.X - a.X) * u,
                    a.Y + (target.Y - a.Y) * u,
                    a.Z + (target.Z - a.Z) * u,
                    a.W + (target.W - a.W) * u).Normalized();
            }

            double theta0 = System.Math.Acos(MathUtil.Clamp(dot, -1.0, 1.0));
            double theta = theta0 * u;
            double sinTheta = System.Math.Sin(theta);
            double sinTheta0 = System.Math.Sin(theta0);
            double s0 = System.Math.Cos(theta) - dot * sinTheta / sinTheta0;
            double s1 = sinTheta / sinTheta0;

            return new Quat(
                s0 * a.X + s1 * target.X,
                s0 * a.Y + s1 * target.Y,
                s0 * a.Z + s1 * target.Z,
                s0 * a.W + s1 * target.W).Normalized();
        }

        public bool Equals(Quat other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);

        public override bool Equals(object? obj) => obj is Quat other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:F4}, {1:F4}, {2:F4}, {3:F4})", X, Y, Z, W);
    }

    public readonly struct Ray3
    {
        public readonly Vec3 Origin;
        public readonly Vec3 Direction;

        public Ray3(in Vec3 origin, in Vec3 direction)
        {
            Origin = origin;
            Direction = direction.Normalized();
        }

        public Vec3 GetPoint(double distance) => Origin + Direction * distance;
    }
}
