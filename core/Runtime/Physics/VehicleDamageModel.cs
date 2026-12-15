// Conceptually inspired by JustInvoke/Randomation-Vehicle-Physics (MIT License, Copyright (c) Justin Couch).
// Re-implemented as a pure C# .NET Standard 2.1 deterministic subsystem for Blacktop Syndicate (ARCH-01 / PHYS-01).
// [Prototype / Non-Final — PHYS-MODEL DEFERRED]

using Blacktop.Core.Math;

namespace Blacktop.Core.Physics
{
    public enum DamageZone
    {
        Front = 0,
        Rear = 1,
        Left = 2,
        Right = 3,
        Roof = 4,
        Underbody = 5
    }

    public enum DetachablePartKind
    {
        FrontBumper = 0,
        Hood = 1,
        RearSpoiler = 2,
        LeftDoor = 3,
        RightDoor = 4,
        WheelFL = 5,
        WheelFR = 6,
        WheelRL = 7,
        WheelRR = 8
    }

    /// <summary>
    /// Immutable snapshot of per-zone, per-subsystem, and detachable-part vehicle damage (ARCH-01 / PHYS-01).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public readonly struct VehicleDamageSnapshot
    {
        public readonly double Front;
        public readonly double Rear;
        public readonly double Left;
        public readonly double Right;
        public readonly double Roof;
        public readonly double Underbody;

        public readonly double EngineDamage;
        public readonly double SteeringDamage;
        public readonly double CoolingDamage;

        public readonly double WheelFLDamage;
        public readonly double WheelFRDamage;
        public readonly double WheelRLDamage;
        public readonly double WheelRRDamage;

        public readonly int DetachedPartsMask;
        public readonly double OverallDamageNormalized;
        public readonly bool IsWrecked;

        public readonly Vec3 LastImpactLocalPoint;
        public readonly Vec3 LastImpactLocalNormal;
        public readonly double LastImpactImpulseNewtonSec;
        public readonly DamageZone LastImpactZone;
        public readonly int ImpactEventCounter;
        public readonly int PartDetachmentEventCounter;

        public VehicleDamageSnapshot(
            double front,
            double rear,
            double left,
            double right,
            double roof,
            double underbody,
            double engineDamage,
            double steeringDamage,
            double coolingDamage,
            double wheelFlDamage,
            double wheelFrDamage,
            double wheelRlDamage,
            double wheelRrDamage,
            int detachedPartsMask,
            double overallDamageNormalized,
            bool isWrecked,
            in Vec3 lastImpactLocalPoint,
            in Vec3 lastImpactLocalNormal,
            double lastImpactImpulseNewtonSec,
            DamageZone lastImpactZone,
            int impactEventCounter,
            int partDetachmentEventCounter)
        {
            Front = front;
            Rear = rear;
            Left = left;
            Right = right;
            Roof = roof;
            Underbody = underbody;
            EngineDamage = engineDamage;
            SteeringDamage = steeringDamage;
            CoolingDamage = coolingDamage;
            WheelFLDamage = wheelFlDamage;
            WheelFRDamage = wheelFrDamage;
            WheelRLDamage = wheelRlDamage;
            WheelRRDamage = wheelRrDamage;
            DetachedPartsMask = detachedPartsMask;
            OverallDamageNormalized = overallDamageNormalized;
            IsWrecked = isWrecked;
            LastImpactLocalPoint = lastImpactLocalPoint;
            LastImpactLocalNormal = lastImpactLocalNormal;
            LastImpactImpulseNewtonSec = lastImpactImpulseNewtonSec;
            LastImpactZone = lastImpactZone;
            ImpactEventCounter = impactEventCounter;
            PartDetachmentEventCounter = partDetachmentEventCounter;
        }

        public static VehicleDamageSnapshot CreateUndamaged() => new VehicleDamageSnapshot();

        public bool IsPartDetached(DetachablePartKind part) => (DetachedPartsMask & (1 << (int)part)) != 0;

        public bool IsWheelDetached(WheelIndex wheel)
        {
            switch (wheel)
            {
                case WheelIndex.FrontLeft: return IsPartDetached(DetachablePartKind.WheelFL);
                case WheelIndex.FrontRight: return IsPartDetached(DetachablePartKind.WheelFR);
                case WheelIndex.RearLeft: return IsPartDetached(DetachablePartKind.WheelRL);
                case WheelIndex.RearRight: return IsPartDetached(DetachablePartKind.WheelRR);
                default: return false;
            }
        }

        public int GetDetachedWheelsBitmask4()
        {
            int m = 0;
            if (IsPartDetached(DetachablePartKind.WheelFL)) m |= 1;
            if (IsPartDetached(DetachablePartKind.WheelFR)) m |= 2;
            if (IsPartDetached(DetachablePartKind.WheelRL)) m |= 4;
            if (IsPartDetached(DetachablePartKind.WheelRR)) m |= 8;
            return m;
        }

        public double GetWheelDamage(WheelIndex wheel)
        {
            switch (wheel)
            {
                case WheelIndex.FrontLeft: return WheelFLDamage;
                case WheelIndex.FrontRight: return WheelFRDamage;
                case WheelIndex.RearLeft: return WheelRLDamage;
                case WheelIndex.RearRight: return WheelRRDamage;
                default: return 0.0;
            }
        }

        public double GetZoneDamage(DamageZone zone)
        {
            switch (zone)
            {
                case DamageZone.Front: return Front;
                case DamageZone.Rear: return Rear;
                case DamageZone.Left: return Left;
                case DamageZone.Right: return Right;
                case DamageZone.Roof: return Roof;
                case DamageZone.Underbody: return Underbody;
                default: return 0.0;
            }
        }

        public double EngineTorqueMultiplier =>
            IsWrecked ? 0.0 : MathUtil.Lerp(1.0, 0.35, MathUtil.Clamp01(EngineDamage));

        public double SteeringPullNormalized =>
            MathUtil.Clamp((WheelFLDamage - WheelFRDamage) * 0.22, -0.25, 0.25);

        public double SteeringAuthorityMultiplier =>
            MathUtil.Lerp(1.0, 0.50, MathUtil.Clamp01(SteeringDamage));
    }

    /// <summary>
    /// Stateful pure C# vehicle zone/subsystem damage &amp; part-detachment accumulator (ARCH-01 / PHYS-01).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class VehicleDamageModel
    {
        private const double MinDamageImpulseNewtonSec = 2200.0;
        private const double FullWreckImpulseScaleNewtonSec = 36000.0;

        private readonly double[] _zones = new double[6];
        private readonly double[] _wheels = new double[4];
        private readonly double[] _punctures = new double[4];

        // [Prototype / Non-Final — POLICE-EDGE / PHYS-MODEL DEFERRED] fraction of tire grip lost at full deflation.
        public const double FullPunctureGripLoss = 0.55;

        // [Prototype / Non-Final — POLICE-EDGE DEFERRED] structural wheel damage added per unit of puncture severity.
        public const double PunctureWheelDamagePerSeverity = 0.5;

        private double _engineDamage;
        private double _steeringDamage;
        private double _coolingDamage;
        private int _detachedPartsMask;
        private double _overallDamageNormalized;
        private bool _isWrecked;

        private Vec3 _lastImpactLocalPoint;
        private Vec3 _lastImpactLocalNormal;
        private double _lastImpactImpulseNewtonSec;
        private DamageZone _lastImpactZone;
        private int _impactEventCounter;
        private int _partDetachmentEventCounter;

        public double OverallDamageNormalized => _overallDamageNormalized;
        public bool IsWrecked => _isWrecked;

        public void Reset()
        {
            for (int i = 0; i < _zones.Length; i++) _zones[i] = 0.0;
            for (int i = 0; i < _wheels.Length; i++) _wheels[i] = 0.0;
            for (int i = 0; i < _punctures.Length; i++) _punctures[i] = 0.0;
            _engineDamage = 0.0;
            _steeringDamage = 0.0;
            _coolingDamage = 0.0;
            _detachedPartsMask = 0;
            _overallDamageNormalized = 0.0;
            _isWrecked = false;
            _lastImpactLocalPoint = Vec3.Zero;
            _lastImpactLocalNormal = Vec3.Up;
            _lastImpactImpulseNewtonSec = 0.0;
            _lastImpactZone = DamageZone.Front;
            _impactEventCounter = 0;
            _partDetachmentEventCounter = 0;
        }

        public void ApplyImpact(
            in Vec3 localPoint,
            in Vec3 localNormal,
            double impulseNewtonSec,
            double damageScale,
            in Vec3 chassisHalfExtents)
        {
            if (impulseNewtonSec <= MinDamageImpulseNewtonSec || damageScale <= 0.0)
                return;

            double raw = ((impulseNewtonSec - MinDamageImpulseNewtonSec) / FullWreckImpulseScaleNewtonSec) * damageScale;
            if (raw <= 0.0)
                return;

            DamageZone zone = ResolvePrimaryZone(in localPoint, in chassisHalfExtents);
            _zones[(int)zone] = MathUtil.Clamp01(_zones[(int)zone] + raw * 1.15);

            // Secondary spillover to neighboring zones and subsystems
            switch (zone)
            {
                case DamageZone.Front:
                    _engineDamage = MathUtil.Clamp01(_engineDamage + raw * 0.70);
                    _coolingDamage = MathUtil.Clamp01(_coolingDamage + raw * 0.65);
                    _steeringDamage = MathUtil.Clamp01(_steeringDamage + raw * 0.35);
                    if (localPoint.X < -0.15)
                        _wheels[0] = MathUtil.Clamp01(_wheels[0] + raw * 0.75);
                    else if (localPoint.X > 0.15)
                        _wheels[1] = MathUtil.Clamp01(_wheels[1] + raw * 0.75);
                    else
                    {
                        _wheels[0] = MathUtil.Clamp01(_wheels[0] + raw * 0.40);
                        _wheels[1] = MathUtil.Clamp01(_wheels[1] + raw * 0.40);
                    }
                    break;

                case DamageZone.Rear:
                    if (localPoint.X < -0.15)
                        _wheels[2] = MathUtil.Clamp01(_wheels[2] + raw * 0.70);
                    else if (localPoint.X > 0.15)
                        _wheels[3] = MathUtil.Clamp01(_wheels[3] + raw * 0.70);
                    break;

                case DamageZone.Left:
                    _steeringDamage = MathUtil.Clamp01(_steeringDamage + raw * 0.28);
                    if (localPoint.Z >= 0.0)
                        _wheels[0] = MathUtil.Clamp01(_wheels[0] + raw * 0.90);
                    else
                        _wheels[2] = MathUtil.Clamp01(_wheels[2] + raw * 0.90);
                    break;

                case DamageZone.Right:
                    _steeringDamage = MathUtil.Clamp01(_steeringDamage + raw * 0.28);
                    if (localPoint.Z >= 0.0)
                        _wheels[1] = MathUtil.Clamp01(_wheels[1] + raw * 0.90);
                    else
                        _wheels[3] = MathUtil.Clamp01(_wheels[3] + raw * 0.90);
                    break;

                case DamageZone.Roof:
                    _engineDamage = MathUtil.Clamp01(_engineDamage + raw * 0.30);
                    break;

                case DamageZone.Underbody:
                    _engineDamage = MathUtil.Clamp01(_engineDamage + raw * 0.35);
                    _coolingDamage = MathUtil.Clamp01(_coolingDamage + raw * 0.40);
                    _steeringDamage = MathUtil.Clamp01(_steeringDamage + raw * 0.25);
                    break;
            }

            _lastImpactLocalPoint = localPoint;
            _lastImpactLocalNormal = localNormal.LengthSquared > 1e-6 ? localNormal.Normalized() : Vec3.Up;
            _lastImpactImpulseNewtonSec = impulseNewtonSec;
            _lastImpactZone = zone;
            _impactEventCounter++;

            RecomputeDetachedPartsAndTotals();
        }

        /// <summary>
        /// Tire puncture on one corner (e.g. police spike strip, T3-5). Deflation reduces that tire's grip and adds
        /// structural wheel damage, so repeated punctures reach the existing wheel-detachment threshold.
        /// Does not touch other wheels or body zones.
        /// </summary>
        public void ApplyWheelPuncture(WheelIndex wheel, double severity)
        {
            if (severity <= 0.0)
                return;
            int i = (int)wheel;
            if (i < 0 || i > 3)
                return;

            _punctures[i] = MathUtil.Clamp01(_punctures[i] + severity);
            _wheels[i] = MathUtil.Clamp01(_wheels[i] + severity * PunctureWheelDamagePerSeverity);
            _impactEventCounter++;
            RecomputeDetachedPartsAndTotals();
        }

        public double GetPunctureSeverity(WheelIndex wheel) => _punctures[(int)wheel];

        /// <summary>Grip multiplier for a corner from tire deflation only (1.0 when not punctured).</summary>
        public double GetPunctureGripMultiplier(WheelIndex wheel) => 1.0 - FullPunctureGripLoss * _punctures[(int)wheel];

        public void ApplyUniformDamage(double deltaNormalized)
        {
            if (deltaNormalized == 0.0)
                return;
            RestoreUniformDamage(_overallDamageNormalized + deltaNormalized);
        }

        public void RestoreUniformDamage(double normalized)
        {
            double d = MathUtil.Clamp01(normalized);
            for (int i = 0; i < _zones.Length; i++) _zones[i] = d;
            for (int i = 0; i < _wheels.Length; i++) _wheels[i] = d * 0.80;
            _engineDamage = d;
            _steeringDamage = d * 0.70;
            _coolingDamage = d * 0.75;
            _overallDamageNormalized = d;
            RecomputeDetachedPartsAndTotals();
        }

        public VehicleDamageSnapshot ToSnapshot() =>
            new VehicleDamageSnapshot(
                front: _zones[(int)DamageZone.Front],
                rear: _zones[(int)DamageZone.Rear],
                left: _zones[(int)DamageZone.Left],
                right: _zones[(int)DamageZone.Right],
                roof: _zones[(int)DamageZone.Roof],
                underbody: _zones[(int)DamageZone.Underbody],
                engineDamage: _engineDamage,
                steeringDamage: _steeringDamage,
                coolingDamage: _coolingDamage,
                wheelFlDamage: _wheels[0],
                wheelFrDamage: _wheels[1],
                wheelRlDamage: _wheels[2],
                wheelRrDamage: _wheels[3],
                detachedPartsMask: _detachedPartsMask,
                overallDamageNormalized: _overallDamageNormalized,
                isWrecked: _isWrecked,
                lastImpactLocalPoint: _lastImpactLocalPoint,
                lastImpactLocalNormal: _lastImpactLocalNormal,
                lastImpactImpulseNewtonSec: _lastImpactImpulseNewtonSec,
                lastImpactZone: _lastImpactZone,
                impactEventCounter: _impactEventCounter,
                partDetachmentEventCounter: _partDetachmentEventCounter);

        private void RecomputeDetachedPartsAndTotals()
        {
            int prevMask = _detachedPartsMask;
            int nextMask = prevMask;

            if (_zones[(int)DamageZone.Front] >= 0.38) nextMask |= 1 << (int)DetachablePartKind.FrontBumper;
            if (_zones[(int)DamageZone.Front] >= 0.65) nextMask |= 1 << (int)DetachablePartKind.Hood;
            if (_zones[(int)DamageZone.Rear] >= 0.42) nextMask |= 1 << (int)DetachablePartKind.RearSpoiler;
            if (_zones[(int)DamageZone.Left] >= 0.58) nextMask |= 1 << (int)DetachablePartKind.LeftDoor;
            if (_zones[(int)DamageZone.Right] >= 0.58) nextMask |= 1 << (int)DetachablePartKind.RightDoor;

            if (_wheels[0] >= 0.85) nextMask |= 1 << (int)DetachablePartKind.WheelFL;
            if (_wheels[1] >= 0.85) nextMask |= 1 << (int)DetachablePartKind.WheelFR;
            if (_wheels[2] >= 0.85) nextMask |= 1 << (int)DetachablePartKind.WheelRL;
            if (_wheels[3] >= 0.85) nextMask |= 1 << (int)DetachablePartKind.WheelRR;

            _detachedPartsMask = nextMask;
            if (nextMask != prevMask)
                _partDetachmentEventCounter++;

            double weightedZones =
                _zones[(int)DamageZone.Front] * 0.28 +
                _zones[(int)DamageZone.Rear] * 0.18 +
                _zones[(int)DamageZone.Left] * 0.18 +
                _zones[(int)DamageZone.Right] * 0.18 +
                _zones[(int)DamageZone.Roof] * 0.10 +
                _zones[(int)DamageZone.Underbody] * 0.08;

            double peakZone = 0.0;
            for (int i = 0; i < _zones.Length; i++)
            {
                if (_zones[i] > peakZone)
                    peakZone = _zones[i];
            }

            _overallDamageNormalized = MathUtil.Clamp01(System.Math.Max(
                weightedZones,
                System.Math.Max(_engineDamage, peakZone * 0.90)));

            int detachedWheelCount = 0;
            if ((nextMask & (1 << (int)DetachablePartKind.WheelFL)) != 0) detachedWheelCount++;
            if ((nextMask & (1 << (int)DetachablePartKind.WheelFR)) != 0) detachedWheelCount++;
            if ((nextMask & (1 << (int)DetachablePartKind.WheelRL)) != 0) detachedWheelCount++;
            if ((nextMask & (1 << (int)DetachablePartKind.WheelRR)) != 0) detachedWheelCount++;

            _isWrecked =
                _overallDamageNormalized >= 0.99 ||
                _engineDamage >= 0.98 ||
                detachedWheelCount >= 2;
        }

        private static DamageZone ResolvePrimaryZone(in Vec3 localPoint, in Vec3 halfExtents)
        {
            double nx = halfExtents.X > 1e-4 ? localPoint.X / halfExtents.X : localPoint.X;
            double ny = halfExtents.Y > 1e-4 ? localPoint.Y / halfExtents.Y : localPoint.Y;
            double nz = halfExtents.Z > 1e-4 ? localPoint.Z / halfExtents.Z : localPoint.Z;

            double ax = System.Math.Abs(nx);
            double ay = System.Math.Abs(ny);
            double az = System.Math.Abs(nz);

            if (ay > ax * 1.35 && ay > az * 1.35)
                return ny >= 0.0 ? DamageZone.Roof : DamageZone.Underbody;

            if (az >= ax)
                return nz >= 0.0 ? DamageZone.Front : DamageZone.Rear;

            return nx >= 0.0 ? DamageZone.Right : DamageZone.Left;
        }
    }
}
