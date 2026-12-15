#nullable enable
using System;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Gadgets
{
    /// <summary>
    /// Elastic tension-only harpoon tether force source implementing IExternalForceSource (PHYS-01).
    /// Applies spring + along-tether velocity damping at LocalAttachmentOffset when taut,
    /// clamps output tension at MaxTensionNewton, and permanently breaks if raw force exceeds BreakForceNewton.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class HarpoonTetherForceSource : IExternalForceSource
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultSpringStiffnessNPerM = 4500.0;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultDampingNSecPerM = 1500.0;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultMaxTensionNewton = 24000.0;
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public const double DefaultBreakForceNewton = 38000.0;

        public string SourceId { get; }
        public bool IsActive { get; set; }
        public Vec3 AnchorPointWorld { get; set; }
        public double TetherRestLengthMeters { get; set; }
        public double SpringStiffnessNPerM { get; set; }
        public double DampingNSecPerM { get; set; }
        public double MaxTensionNewton { get; set; }
        public double BreakForceNewton { get; set; }
        public Vec3 LocalAttachmentOffset { get; set; }
        public bool IsBroken { get; private set; }
        public double LastComputedRawForceNewton { get; private set; }
        public double LastAppliedTensionNewton { get; private set; }

        public HarpoonTetherForceSource(
            string sourceId,
            Vec3 anchorPointWorld,
            double tetherRestLengthMeters,
            double springStiffnessNPerM = DefaultSpringStiffnessNPerM,
            double dampingNSecPerM = DefaultDampingNSecPerM,
            double maxTensionNewton = DefaultMaxTensionNewton,
            double breakForceNewton = DefaultBreakForceNewton,
            Vec3 localAttachmentOffset = default,
            bool isActive = true)
        {
            if (string.IsNullOrWhiteSpace(sourceId))
                throw new ArgumentException("SourceId cannot be null or whitespace.", nameof(sourceId));
            if (tetherRestLengthMeters < 0.0 || double.IsNaN(tetherRestLengthMeters) || double.IsInfinity(tetherRestLengthMeters))
                throw new ArgumentOutOfRangeException(nameof(tetherRestLengthMeters), "TetherRestLengthMeters must be finite and non-negative.");
            if (springStiffnessNPerM < 0.0 || double.IsNaN(springStiffnessNPerM) || double.IsInfinity(springStiffnessNPerM))
                throw new ArgumentOutOfRangeException(nameof(springStiffnessNPerM), "SpringStiffnessNPerM must be finite and non-negative.");
            if (dampingNSecPerM < 0.0 || double.IsNaN(dampingNSecPerM) || double.IsInfinity(dampingNSecPerM))
                throw new ArgumentOutOfRangeException(nameof(dampingNSecPerM), "DampingNSecPerM must be finite and non-negative.");
            if (maxTensionNewton < 0.0 || double.IsNaN(maxTensionNewton))
                throw new ArgumentOutOfRangeException(nameof(maxTensionNewton), "MaxTensionNewton must be non-negative.");
            if (breakForceNewton < 0.0 || double.IsNaN(breakForceNewton))
                throw new ArgumentOutOfRangeException(nameof(breakForceNewton), "BreakForceNewton must be non-negative.");

            SourceId = sourceId;
            AnchorPointWorld = anchorPointWorld;
            TetherRestLengthMeters = tetherRestLengthMeters;
            SpringStiffnessNPerM = springStiffnessNPerM;
            DampingNSecPerM = dampingNSecPerM;
            MaxTensionNewton = maxTensionNewton;
            BreakForceNewton = breakForceNewton;
            LocalAttachmentOffset = localAttachmentOffset;
            IsActive = isActive;
            IsBroken = false;
        }

        public HarpoonTetherForceSource(
            MountedGadgetSpec spec,
            Vec3 anchorPointWorld,
            double tetherRestLengthMeters,
            double springStiffnessNPerM = DefaultSpringStiffnessNPerM,
            double dampingNSecPerM = DefaultDampingNSecPerM,
            bool isActive = true)
            : this(
                sourceId: (spec ?? throw new ArgumentNullException(nameof(spec))).GadgetId,
                anchorPointWorld: anchorPointWorld,
                tetherRestLengthMeters: tetherRestLengthMeters,
                springStiffnessNPerM: springStiffnessNPerM,
                dampingNSecPerM: dampingNSecPerM,
                maxTensionNewton: spec.MaxTensionNewton > 0.0 ? spec.MaxTensionNewton : DefaultMaxTensionNewton,
                breakForceNewton: spec.BreakForceNewton > 0.0 ? spec.BreakForceNewton : DefaultBreakForceNewton,
                localAttachmentOffset: spec.LocalMountOffset,
                isActive: isActive)
        {
        }

        public void Reset(bool reactivate = true)
        {
            IsBroken = false;
            IsActive = reactivate;
            LastComputedRawForceNewton = 0.0;
            LastAppliedTensionNewton = 0.0;
        }

        public bool TryComputeForce(in VehiclePhysicalState state, double fixedDt, out PointForceCommand command)
        {
            command = default;
            LastComputedRawForceNewton = 0.0;
            LastAppliedTensionNewton = 0.0;

            if (!IsActive || IsBroken)
                return false;

            Vec3 attachWorld = state.Position + state.Orientation.Rotate(LocalAttachmentOffset);
            Vec3 delta = AnchorPointWorld - attachWorld;
            double distance = delta.Length;

            if (distance <= TetherRestLengthMeters || distance <= MathUtil.Epsilon)
                return false;

            Vec3 dir = delta / distance;
            double stretchMeters = distance - TetherRestLengthMeters;

            // Positive velocityAlongTether means vehicle moves toward the anchor (reduces stretch rate);
            // negative velocityAlongTether means vehicle pulls away from the anchor (increases tension).
            double velocityAlongTether = Vec3.Dot(state.LinearVelocity, dir);
            double rawForce = SpringStiffnessNPerM * stretchMeters - DampingNSecPerM * velocityAlongTether;
            LastComputedRawForceNewton = rawForce;

            if (rawForce > BreakForceNewton)
            {
                IsBroken = true;
                IsActive = false;
                return false;
            }

            if (rawForce <= 0.0)
                return false;

            double clampedForce = System.Math.Min(rawForce, MaxTensionNewton);
            if (clampedForce <= 0.0)
                return false;

            LastAppliedTensionNewton = clampedForce;
            command = new PointForceCommand(attachWorld, dir * clampedForce);
            return true;
        }
    }
}
