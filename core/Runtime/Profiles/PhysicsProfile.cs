using System;

namespace Blacktop.Core.Profiles
{
    /// <summary>
    /// Mode-injected parameter set for the single causal vehicle physics core (PHYS-01).
    /// The physics solver reads only continuous multipliers and subsystem flags—never branching on ProfileId or game mode.
    /// [Prototype / Non-Final — exact production multipliers remain DEFERRED under PHYS-MODEL]
    /// </summary>
    public sealed class PhysicsProfile
    {
        public string ProfileId { get; }
        public double LateralGripMultiplier { get; }
        public double LongitudinalGripMultiplier { get; }
        public double PostPeakGripRetention { get; }
        public double WheelspinLateralRetention { get; }
        public double YawStabilityAssistGain { get; }
        public bool EnableThermalSimulation { get; }
        public double ThermalAccumulationScale { get; }
        public bool EnableWearSimulation { get; }
        public double WearRateScale { get; }
        public double CollisionDamageScale { get; }
        public bool AllowElectronicAssists { get; }
        public bool AllowExternalForceAttachments { get; }
        public double YawStabilityDeadzoneDeg { get; }
        public double OptimalSlipSteerLimitGain { get; }
        public double SelfAligningCountersteerGain { get; }
        public double ArcadeLateralGripBlend { get; }
        public double FlightStabilizationGain { get; }
        public double FlightAngularDamping { get; }
        public double HandbrakeDriftDecaySeconds { get; }
        public double AfterFlightSlipperySeconds { get; }

        public PhysicsProfile(
            string profileId,
            double lateralGripMultiplier,
            double longitudinalGripMultiplier,
            double postPeakGripRetention,
            double wheelspinLateralRetention,
            double yawStabilityAssistGain,
            bool enableThermalSimulation,
            double thermalAccumulationScale,
            bool enableWearSimulation,
            double wearRateScale,
            double collisionDamageScale,
            bool allowElectronicAssists,
            bool allowExternalForceAttachments,
            double yawStabilityDeadzoneDeg = 0.0,
            double optimalSlipSteerLimitGain = 0.0,
            double selfAligningCountersteerGain = 0.0,
            double arcadeLateralGripBlend = 0.0,
            double flightStabilizationGain = 0.0,
            double flightAngularDamping = 0.0,
            double handbrakeDriftDecaySeconds = 0.0,
            double afterFlightSlipperySeconds = 0.0)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                throw new ArgumentException("ProfileId cannot be null or whitespace.", nameof(profileId));

            ProfileId = profileId;
            LateralGripMultiplier = lateralGripMultiplier;
            LongitudinalGripMultiplier = longitudinalGripMultiplier;
            PostPeakGripRetention = postPeakGripRetention;
            WheelspinLateralRetention = wheelspinLateralRetention;
            YawStabilityAssistGain = yawStabilityAssistGain;
            EnableThermalSimulation = enableThermalSimulation;
            ThermalAccumulationScale = thermalAccumulationScale;
            EnableWearSimulation = enableWearSimulation;
            WearRateScale = wearRateScale;
            CollisionDamageScale = collisionDamageScale;
            AllowElectronicAssists = allowElectronicAssists;
            AllowExternalForceAttachments = allowExternalForceAttachments;
            YawStabilityDeadzoneDeg = yawStabilityDeadzoneDeg;
            OptimalSlipSteerLimitGain = optimalSlipSteerLimitGain;
            SelfAligningCountersteerGain = selfAligningCountersteerGain;
            ArcadeLateralGripBlend = arcadeLateralGripBlend;
            FlightStabilizationGain = flightStabilizationGain;
            FlightAngularDamping = flightAngularDamping;
            HandbrakeDriftDecaySeconds = handbrakeDriftDecaySeconds;
            AfterFlightSlipperySeconds = afterFlightSlipperySeconds;
        }
    }

    /// <summary>
    /// Configurable session capability flags separating powertrain boosts (Nitrous) from tactical action gadgets (PHYS-01 / DIRECTION).
    /// </summary>
    public readonly struct SessionCapabilityFlags
    {
        public readonly bool AllowNitrous;
        public readonly bool AllowTacticalGadgets;

        public SessionCapabilityFlags(bool allowNitrous, bool allowTacticalGadgets)
        {
            AllowNitrous = allowNitrous;
            AllowTacticalGadgets = allowTacticalGadgets;
        }

        public static readonly SessionCapabilityFlags OfficialRaceDirection = new SessionCapabilityFlags(false, false);
        public static readonly SessionCapabilityFlags IllegalRaceDirection = new SessionCapabilityFlags(true, false);
        public static readonly SessionCapabilityFlags OpenWorldAndHeistDirection = new SessionCapabilityFlags(true, true);
    }

    /// <summary>
    /// Prototype 2-profile configurations (COMPETITIVE vs STREET_ACTION) per GDD v1.4 / AGENT_SPEC v1.4.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class PhysicsProfilePresets
    {
        public const string CompetitiveId = "COMPETITIVE";
        public const string StreetActionId = "STREET_ACTION";

        /// <summary>
        /// Isolated Official Race & Dedicated Test Track profile (F1 25-oriented strictness).
        /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        /// </summary>
        public static PhysicsProfile CreatePrototypeCompetitive() =>
            new PhysicsProfile(
                profileId: CompetitiveId,
                lateralGripMultiplier: 1.00,
                longitudinalGripMultiplier: 1.00,
                postPeakGripRetention: 0.72,
                wheelspinLateralRetention: 0.00,
                yawStabilityAssistGain: 0.00,
                enableThermalSimulation: true,
                thermalAccumulationScale: 1.00,
                enableWearSimulation: true,
                wearRateScale: 1.00,
                collisionDamageScale: 1.00,
                allowElectronicAssists: false,
                allowExternalForceAttachments: false,
                yawStabilityDeadzoneDeg: 0.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                optimalSlipSteerLimitGain: 0.78, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                selfAligningCountersteerGain: 0.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                arcadeLateralGripBlend: 0.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                flightStabilizationGain: 1.8, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                flightAngularDamping: 0.6, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                handbrakeDriftDecaySeconds: 0.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                afterFlightSlipperySeconds: 0.0); // [Prototype / Non-Final — PHYS-MODEL DEFERRED]

        /// <summary>
        /// Unified Shared Open World, Illegal Street Race, Vehicle-Action Heist & Police Pursuit profile.
        /// Preserves identical sub-limit steering stiffness and powertrain character while retaining forgiving post-peak & drift grip,
        /// yaw oversteer damping, relaxed everyday thermal/wear fatigue, and cinematic collision durability.
        /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        /// </summary>
        public static PhysicsProfile CreatePrototypeStreetAction() =>
            new PhysicsProfile(
                profileId: StreetActionId,
                lateralGripMultiplier: 1.18, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                longitudinalGripMultiplier: 1.10, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                postPeakGripRetention: 0.93, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                wheelspinLateralRetention: 0.48, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                yawStabilityAssistGain: 7200.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                enableThermalSimulation: true,
                thermalAccumulationScale: 0.25,
                enableWearSimulation: false,
                wearRateScale: 0.0,
                collisionDamageScale: 0.35,
                allowElectronicAssists: true,
                allowExternalForceAttachments: true,
                yawStabilityDeadzoneDeg: 5.5, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                optimalSlipSteerLimitGain: 0.88, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                selfAligningCountersteerGain: 0.58, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                arcadeLateralGripBlend: 0.22, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                flightStabilizationGain: 16.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                flightAngularDamping: 5.5, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                handbrakeDriftDecaySeconds: 1.15, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                afterFlightSlipperySeconds: 0.45); // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    }
}
