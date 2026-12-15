#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Gadgets
{
    /// <summary>
    /// Composes tactical gadget hardware onto VehicleSetup according to SessionCapabilityFlags (PHYS-01).
    /// Tactical gadgets remain unmounted when capabilities disallow them, and otherwise impose causal
    /// total mass and mass-weighted local center-of-gravity penalties consumed by RigidBody6Dof.
    /// </summary>
    public static class GadgetLoadoutComposer
    {
        public static VehicleSetup ApplyLoadoutToSetup(
            VehicleSetup baseSetup,
            IReadOnlyList<MountedGadgetSpec>? gadgets,
            SessionCapabilityFlags capabilities)
        {
            if (baseSetup == null)
                throw new ArgumentNullException(nameof(baseSetup));

            VehicleSetup composed = baseSetup.Clone();

            if (!capabilities.AllowTacticalGadgets || gadgets == null || gadgets.Count == 0)
            {
                composed.AdditionalMountedMassKg = 0.0;
                composed.AdditionalMassLocalOffset = Vec3.Zero;
                return composed;
            }

            double totalMassKg = 0.0;
            Vec3 weightedOffsetSum = Vec3.Zero;

            for (int i = 0; i < gadgets.Count; i++)
            {
                MountedGadgetSpec? gadget = gadgets[i];
                if (gadget == null)
                    continue;

                double massKg = System.Math.Max(0.0, gadget.MassKg);
                totalMassKg += massKg;
                weightedOffsetSum += gadget.LocalMountOffset * massKg;
            }

            if (totalMassKg <= 0.0)
            {
                composed.AdditionalMountedMassKg = 0.0;
                composed.AdditionalMassLocalOffset = Vec3.Zero;
                return composed;
            }

            composed.AdditionalMountedMassKg = totalMassKg;
            composed.AdditionalMassLocalOffset = weightedOffsetSum / totalMassKg;
            return composed;
        }
    }
}
