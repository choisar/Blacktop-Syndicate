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
            bool allowExternalForceAttachments)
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
                allowExternalForceAttachments: false);

        /// <summary>
        /// Unified Shared Open World, Illegal Street Race, Vehicle-Action Heist & Police Pursuit profile.
        /// Preserves identical sub-limit steering stiffness and powertrain character while retaining forgiving post-peak & drift grip,
        /// yaw oversteer damping, relaxed everyday thermal/wear fatigue, and cinematic collision durability.
        /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        /// </summary>
        public static PhysicsProfile CreatePrototypeStreetAction() =>
            new PhysicsProfile(
                profileId: StreetActionId,
                lateralGripMultiplier: 1.14,
                longitudinalGripMultiplier: 1.06,
                postPeakGripRetention: 0.94,
                wheelspinLateralRetention: 0.45,
                yawStabilityAssistGain: 9000.0,
                enableThermalSimulation: true,
                thermalAccumulationScale: 0.25,
                enableWearSimulation: false,
                wearRateScale: 0.0,
                collisionDamageScale: 0.35,
                allowElectronicAssists: true,
                allowExternalForceAttachments: true);
    }
}
