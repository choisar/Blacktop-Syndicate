#nullable enable
using System;
using Blacktop.Core.Math;

namespace Blacktop.Core.Gadgets
{
    public enum TacticalGadgetKind
    {
        HarpoonTether = 0,
        Winch = 1,
        RammingBumper = 2,
        EmpEmitter = 3,
        SmokeDispenser = 4
    }

    /// <summary>
    /// Physical hardware specification for a mounted tactical vehicle gadget (PHYS-01).
    /// Mounted gadgets impose causal mass and center-of-gravity penalties on the vehicle chassis.
    /// [Prototype / Non-Final — exact gadget specs remain DEFERRED under PHYS-MODEL]
    /// </summary>
    public sealed class MountedGadgetSpec
    {
        public string GadgetId { get; }
        public string DisplayName { get; }
        public TacticalGadgetKind Kind { get; }
        public double MassKg { get; }
        public Vec3 LocalMountOffset { get; }
        public double MaxTensionNewton { get; }
        public double BreakForceNewton { get; }

        public MountedGadgetSpec(
            string gadgetId,
            string displayName,
            TacticalGadgetKind kind,
            double massKg,
            Vec3 localMountOffset,
            double maxTensionNewton = 0.0,
            double breakForceNewton = 0.0)
        {
            if (string.IsNullOrWhiteSpace(gadgetId))
                throw new ArgumentException("GadgetId cannot be null or whitespace.", nameof(gadgetId));
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("DisplayName cannot be null or whitespace.", nameof(displayName));
            if (massKg < 0.0 || double.IsNaN(massKg) || double.IsInfinity(massKg))
                throw new ArgumentOutOfRangeException(nameof(massKg), "MassKg must be finite and non-negative.");
            if (maxTensionNewton < 0.0 || double.IsNaN(maxTensionNewton))
                throw new ArgumentOutOfRangeException(nameof(maxTensionNewton), "MaxTensionNewton must be non-negative.");
            if (breakForceNewton < 0.0 || double.IsNaN(breakForceNewton))
                throw new ArgumentOutOfRangeException(nameof(breakForceNewton), "BreakForceNewton must be non-negative.");

            GadgetId = gadgetId;
            DisplayName = displayName;
            Kind = kind;
            MassKg = massKg;
            LocalMountOffset = localMountOffset;
            MaxTensionNewton = maxTensionNewton;
            BreakForceNewton = breakForceNewton;
        }
    }

    /// <summary>
    /// Prototype Phase 2 tactical gadget hardware catalog.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class PrototypeGadgetCatalog
    {
        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public static MountedGadgetSpec CreatePrototypeHarpoonTether() =>
            new MountedGadgetSpec(
                gadgetId: "proto_harpoon_launcher",
                displayName: "Roof-Rack Pneumatic Harpoon Tether",
                kind: TacticalGadgetKind.HarpoonTether,
                massKg: 38.0,
                localMountOffset: new Vec3(0.0, 0.58, 0.25),
                maxTensionNewton: 24000.0,
                breakForceNewton: 38000.0);

        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public static MountedGadgetSpec CreatePrototypeFrontWinch() =>
            new MountedGadgetSpec(
                gadgetId: "proto_front_winch",
                displayName: "Heavy-Duty Chassis Front Winch",
                kind: TacticalGadgetKind.Winch,
                massKg: 42.0,
                localMountOffset: new Vec3(0.0, -0.05, 2.18),
                maxTensionNewton: 18000.0,
                breakForceNewton: 32000.0);

        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public static MountedGadgetSpec CreatePrototypeRammingBumper() =>
            new MountedGadgetSpec(
                gadgetId: "proto_ramming_bumper",
                displayName: "Reinforced Steel Ramming Bumper",
                kind: TacticalGadgetKind.RammingBumper,
                massKg: 75.0,
                localMountOffset: new Vec3(0.0, -0.08, 2.26));

        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public static MountedGadgetSpec CreatePrototypeEmpEmitter() =>
            new MountedGadgetSpec(
                gadgetId: "proto_emp_emitter",
                displayName: "Trunk Capacitor EMP Emitter",
                kind: TacticalGadgetKind.EmpEmitter,
                massKg: 28.0,
                localMountOffset: new Vec3(0.0, 0.12, -1.75));

        // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
        public static MountedGadgetSpec CreatePrototypeSmokeDispenser() =>
            new MountedGadgetSpec(
                gadgetId: "proto_smoke_dispenser",
                displayName: "Rear-Diffuser Smoke Dispenser",
                kind: TacticalGadgetKind.SmokeDispenser,
                massKg: 18.0,
                localMountOffset: new Vec3(0.0, -0.14, -2.15));
    }
}
