#nullable enable
using System;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Gadgets
{
    /// <summary>
    /// Active winch cable force source implementing IExternalForceSource (PHYS-01).
    /// Continuously reels cable length down toward TargetRestLengthMeters at ReelSpeedMetersPerSec
    /// and applies tension force toward TargetAnchorWorld at LocalAttachmentOffset up to MaxPullForceNewton.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class WinchPullForceSource : IExternalForceSource
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultReelSpeedMetersPerSec = 4.5;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultMaxPullForceNewton = 18000.0;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultSpringStiffnessNPerM = 25000.0;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultDampingNSecPerM = 2200.0;

        private bool _hasInitializedCableLength;

        public string SourceId { get; }
        public bool IsActive { get; set; }
        public bool IsReeling { get; set; }
        public Vec3 TargetAnchorWorld { get; set; }
        public double TargetRestLengthMeters { get; set; }
        public double CurrentRestLengthMeters { get; private set; }
        public double ReelSpeedMetersPerSec { get; set; }
        public double MaxPullForceNewton { get; set; }
        public double SpringStiffnessNPerM { get; set; }
        public double DampingNSecPerM { get; set; }
        public Vec3 LocalAttachmentOffset { get; set; }
        public double LastAppliedPullForceNewton { get; private set; }

        public WinchPullForceSource(
            string sourceId,
            Vec3 targetAnchorWorld,
            double targetRestLengthMeters,
            double reelSpeedMetersPerSec = DefaultReelSpeedMetersPerSec,
            double maxPullForceNewton = DefaultMaxPullForceNewton,
            Vec3 localAttachmentOffset = default,
            double springStiffnessNPerM = DefaultSpringStiffnessNPerM,
            double dampingNSecPerM = DefaultDampingNSecPerM,
            double? initialCableLengthMeters = null,
            bool isActive = true)
        {
            if (string.IsNullOrWhiteSpace(sourceId))
                throw new ArgumentException("SourceId cannot be null or whitespace.", nameof(sourceId));
            if (targetRestLengthMeters < 0.0 || double.IsNaN(targetRestLengthMeters) || double.IsInfinity(targetRestLengthMeters))
                throw new ArgumentOutOfRangeException(nameof(targetRestLengthMeters), "TargetRestLengthMeters must be finite and non-negative.");
            if (reelSpeedMetersPerSec < 0.0 || double.IsNaN(reelSpeedMetersPerSec) || double.IsInfinity(reelSpeedMetersPerSec))
                throw new ArgumentOutOfRangeException(nameof(reelSpeedMetersPerSec), "ReelSpeedMetersPerSec must be finite and non-negative.");
            if (maxPullForceNewton < 0.0 || double.IsNaN(maxPullForceNewton))
                throw new ArgumentOutOfRangeException(nameof(maxPullForceNewton), "MaxPullForceNewton must be non-negative.");
            if (springStiffnessNPerM < 0.0 || double.IsNaN(springStiffnessNPerM) || double.IsInfinity(springStiffnessNPerM))
                throw new ArgumentOutOfRangeException(nameof(springStiffnessNPerM), "SpringStiffnessNPerM must be finite and non-negative.");
            if (dampingNSecPerM < 0.0 || double.IsNaN(dampingNSecPerM) || double.IsInfinity(dampingNSecPerM))
                throw new ArgumentOutOfRangeException(nameof(dampingNSecPerM), "DampingNSecPerM must be finite and non-negative.");

            SourceId = sourceId;
            TargetAnchorWorld = targetAnchorWorld;
            TargetRestLengthMeters = targetRestLengthMeters;
            ReelSpeedMetersPerSec = reelSpeedMetersPerSec;
            MaxPullForceNewton = maxPullForceNewton;
            LocalAttachmentOffset = localAttachmentOffset;
            SpringStiffnessNPerM = springStiffnessNPerM;
            DampingNSecPerM = dampingNSecPerM;
            IsActive = isActive;
            IsReeling = true;

            ResetCableLength(initialCableLengthMeters);
        }

        public WinchPullForceSource(
            MountedGadgetSpec spec,
            Vec3 targetAnchorWorld,
            double targetRestLengthMeters,
            double reelSpeedMetersPerSec = DefaultReelSpeedMetersPerSec,
            double springStiffnessNPerM = DefaultSpringStiffnessNPerM,
            double dampingNSecPerM = DefaultDampingNSecPerM,
            double? initialCableLengthMeters = null,
            bool isActive = true)
            : this(
                sourceId: (spec ?? throw new ArgumentNullException(nameof(spec))).GadgetId,
                targetAnchorWorld: targetAnchorWorld,
                targetRestLengthMeters: targetRestLengthMeters,
                reelSpeedMetersPerSec: reelSpeedMetersPerSec,
                maxPullForceNewton: spec.MaxTensionNewton > 0.0 ? spec.MaxTensionNewton : DefaultMaxPullForceNewton,
                localAttachmentOffset: spec.LocalMountOffset,
                springStiffnessNPerM: springStiffnessNPerM,
                dampingNSecPerM: dampingNSecPerM,
                initialCableLengthMeters: initialCableLengthMeters,
                isActive: isActive)
        {
        }

        public void ResetCableLength(double? initialCableLengthMeters = null)
        {
            LastAppliedPullForceNewton = 0.0;
            if (initialCableLengthMeters.HasValue)
            {
                if (initialCableLengthMeters.Value < 0.0 || double.IsNaN(initialCableLengthMeters.Value) || double.IsInfinity(initialCableLengthMeters.Value))
                    throw new ArgumentOutOfRangeException(nameof(initialCableLengthMeters), "Initial cable length must be finite and non-negative.");
                CurrentRestLengthMeters = initialCableLengthMeters.Value;
                _hasInitializedCableLength = true;
            }
            else
            {
                CurrentRestLengthMeters = TargetRestLengthMeters;
                _hasInitializedCableLength = false;
            }
        }

        public bool TryComputeForce(in VehiclePhysicalState state, double fixedDt, out PointForceCommand command)
        {
            command = default;
            LastAppliedPullForceNewton = 0.0;

            if (!IsActive)
                return false;

            Vec3 attachWorld = state.Position + state.Orientation.Rotate(LocalAttachmentOffset);
            Vec3 delta = TargetAnchorWorld - attachWorld;
            double distance = delta.Length;

            if (!_hasInitializedCableLength)
            {
                CurrentRestLengthMeters = System.Math.Max(TargetRestLengthMeters, distance);
                _hasInitializedCableLength = true;
            }

            if (IsReeling && fixedDt > 0.0)
            {
                CurrentRestLengthMeters = MathUtil.MoveTowards(
                    CurrentRestLengthMeters,
                    TargetRestLengthMeters,
                    ReelSpeedMetersPerSec * fixedDt);
            }

            if (distance <= CurrentRestLengthMeters || distance <= TargetRestLengthMeters || distance <= MathUtil.Epsilon)
                return false;

            Vec3 dir = delta / distance;
            double stretchMeters = distance - CurrentRestLengthMeters;
            double velocityAlongCable = Vec3.Dot(state.LinearVelocity, dir);
            double rawForce = SpringStiffnessNPerM * stretchMeters - DampingNSecPerM * velocityAlongCable;

            if (rawForce <= 0.0)
                return false;

            double clampedForce = MathUtil.Clamp(rawForce, 0.0, MaxPullForceNewton);
            if (clampedForce <= 0.0)
                return false;

            LastAppliedPullForceNewton = clampedForce;
            command = new PointForceCommand(attachWorld, dir * clampedForce);
            return true;
        }
    }
}
