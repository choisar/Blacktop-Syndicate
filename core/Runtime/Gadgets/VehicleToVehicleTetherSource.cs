#nullable enable
using System;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Gadgets
{
    /// <summary>
    /// Bidirectional action-reaction tether connecting two VehicleSimulation instances (PHYS-01 / HEIST-01).
    /// Supports both elastic Harpoon mode and reeling Winch mode, applying equal-and-opposite
    /// world forces (+F on source, -F on target) and snapping both ends if tension exceeds BreakForceNewton.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class VehicleToVehicleTetherSource
    {
        public string TetherId { get; }
        public VehicleSimulation SourceVehicle { get; }
        public VehicleSimulation TargetVehicle { get; }
        public Vec3 SourceLocalOffset { get; set; }
        public Vec3 TargetLocalOffset { get; set; }
        public double CurrentRestLengthMeters { get; private set; }
        public double TargetRestLengthMeters { get; set; }
        public bool IsReeling { get; set; }
        public double ReelSpeedMetersPerSec { get; set; }
        public double SpringStiffnessNPerM { get; set; }
        public double DampingNSecPerM { get; set; }
        public double MaxTensionNewton { get; set; }
        public double BreakForceNewton { get; set; }
        public bool IsActive { get; set; }
        public bool IsBroken { get; private set; }
        public double LastComputedRawForceNewton { get; private set; }
        public double LastAppliedTensionNewton { get; private set; }

        public IExternalForceSource SourceForceEnd { get; }
        public IExternalForceSource TargetForceEnd { get; }

        private long _lastEvaluatedTick = -1;
        private PointForceCommand _cachedSourceCmd;
        private PointForceCommand _cachedTargetCmd;
        private bool _cachedHasForce;

        public VehicleToVehicleTetherSource(
            string tetherId,
            VehicleSimulation sourceVehicle,
            VehicleSimulation targetVehicle,
            Vec3 sourceLocalOffset,
            Vec3 targetLocalOffset,
            double initialRestLengthMeters,
            double targetRestLengthMeters,
            bool isReeling = false,
            double reelSpeedMetersPerSec = 5.0,
            double springStiffnessNPerM = HarpoonTetherForceSource.DefaultSpringStiffnessNPerM,
            double dampingNSecPerM = HarpoonTetherForceSource.DefaultDampingNSecPerM,
            double maxTensionNewton = HarpoonTetherForceSource.DefaultMaxTensionNewton,
            double breakForceNewton = HarpoonTetherForceSource.DefaultBreakForceNewton)
        {
            if (string.IsNullOrWhiteSpace(tetherId))
                throw new ArgumentException("TetherId cannot be null or whitespace.", nameof(tetherId));

            TetherId = tetherId;
            SourceVehicle = sourceVehicle ?? throw new ArgumentNullException(nameof(sourceVehicle));
            TargetVehicle = targetVehicle ?? throw new ArgumentNullException(nameof(targetVehicle));
            SourceLocalOffset = sourceLocalOffset;
            TargetLocalOffset = targetLocalOffset;
            CurrentRestLengthMeters = System.Math.Max(0.5, initialRestLengthMeters);
            TargetRestLengthMeters = System.Math.Max(0.5, targetRestLengthMeters);
            IsReeling = isReeling;
            ReelSpeedMetersPerSec = System.Math.Max(0.0, reelSpeedMetersPerSec);
            SpringStiffnessNPerM = System.Math.Max(0.0, springStiffnessNPerM);
            DampingNSecPerM = System.Math.Max(0.0, dampingNSecPerM);
            MaxTensionNewton = System.Math.Max(0.0, maxTensionNewton);
            BreakForceNewton = System.Math.Max(0.0, breakForceNewton);
            IsActive = true;

            SourceForceEnd = new TetherEndForceSource(this, isSourceEnd: true);
            TargetForceEnd = new TetherEndForceSource(this, isSourceEnd: false);
        }

        public void RegisterBoth()
        {
            SourceVehicle.RegisterExternalForceSource(SourceForceEnd);
            TargetVehicle.RegisterExternalForceSource(TargetForceEnd);
        }

        public void UnregisterBoth()
        {
            IsActive = false;
            SourceVehicle.UnregisterExternalForceSource(SourceForceEnd);
            TargetVehicle.UnregisterExternalForceSource(TargetForceEnd);
        }

        public void Reset(double initialRestLengthMeters, bool reactivate = true)
        {
            IsBroken = false;
            IsActive = reactivate;
            CurrentRestLengthMeters = System.Math.Max(0.5, initialRestLengthMeters);
            LastComputedRawForceNewton = 0.0;
            LastAppliedTensionNewton = 0.0;
            _lastEvaluatedTick = -1;
            _cachedHasForce = false;
        }

        private bool TryEvaluateStep(double fixedDt)
        {
            long tick = SourceVehicle.CurrentState.Tick;
            if (tick == _lastEvaluatedTick)
                return _cachedHasForce;

            _lastEvaluatedTick = tick;
            _cachedHasForce = false;
            LastComputedRawForceNewton = 0.0;
            LastAppliedTensionNewton = 0.0;

            if (!IsActive || IsBroken)
                return false;

            if (IsReeling && fixedDt > 0.0)
            {
                CurrentRestLengthMeters = MathUtil.MoveTowards(
                    CurrentRestLengthMeters,
                    TargetRestLengthMeters,
                    ReelSpeedMetersPerSec * fixedDt);
            }

            VehiclePhysicalState ss = SourceVehicle.CurrentState;
            VehiclePhysicalState st = TargetVehicle.CurrentState;

            Vec3 pSource = ss.Position + ss.Orientation.Rotate(SourceLocalOffset);
            Vec3 pTarget = st.Position + st.Orientation.Rotate(TargetLocalOffset);
            Vec3 delta = pTarget - pSource;
            double dist = delta.Length;

            if (dist <= CurrentRestLengthMeters || dist <= MathUtil.Epsilon)
                return false;

            Vec3 dirSourceToTarget = delta / dist;
            double stretch = dist - CurrentRestLengthMeters;

            // Relative velocity along tether: positive when target moves away from source (increases stretch)
            double relVelAlong = Vec3.Dot(st.LinearVelocity - ss.LinearVelocity, dirSourceToTarget);
            double rawForce = SpringStiffnessNPerM * stretch + DampingNSecPerM * relVelAlong;
            LastComputedRawForceNewton = rawForce;

            if (rawForce > BreakForceNewton)
            {
                IsBroken = true;
                IsActive = false;
                return false;
            }

            if (rawForce <= 0.0)
                return false;

            double tension = System.Math.Min(rawForce, MaxTensionNewton);
            if (tension <= 0.0)
                return false;

            LastAppliedTensionNewton = tension;
            Vec3 forceOnSource = dirSourceToTarget * tension;
            Vec3 forceOnTarget = -forceOnSource;

            _cachedSourceCmd = new PointForceCommand(pSource, forceOnSource);
            _cachedTargetCmd = new PointForceCommand(pTarget, forceOnTarget);
            _cachedHasForce = true;
            return true;
        }

        private sealed class TetherEndForceSource : IExternalForceSource
        {
            private readonly VehicleToVehicleTetherSource _owner;
            private readonly bool _isSourceEnd;

            public TetherEndForceSource(VehicleToVehicleTetherSource owner, bool isSourceEnd)
            {
                _owner = owner;
                _isSourceEnd = isSourceEnd;
            }

            public string SourceId => _isSourceEnd ? $"{_owner.TetherId}_src" : $"{_owner.TetherId}_tgt";
            public bool IsActive => _owner.IsActive && !_owner.IsBroken;

            public bool TryComputeForce(in VehiclePhysicalState state, double fixedDt, out PointForceCommand command)
            {
                if (_owner.TryEvaluateStep(fixedDt))
                {
                    command = _isSourceEnd ? _owner._cachedSourceCmd : _owner._cachedTargetCmd;
                    return true;
                }

                command = default;
                return false;
            }
        }
    }
}
