using System;
using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Domain.Police
{
    [Flags]
    public enum PoliceTactic
    {
        None = 0,
        Chase = 1 << 0,
        Roadblock = 1 << 1,
        SpikeStrip = 1 << 2,
        PitManeuver = 1 << 3
    }

    /// <summary>Police response package for one notoriety tier (T3-5, POLICE-01).</summary>
    public readonly struct PoliceResponseTier
    {
        public readonly int Tier;
        public readonly int MaxUnitsPerEncounter;
        public readonly double PursuitMaxSpeedKph;
        public readonly PoliceTactic AllowedTactics;

        public PoliceResponseTier(int tier, int maxUnitsPerEncounter, double pursuitMaxSpeedKph, PoliceTactic allowedTactics)
        {
            Tier = tier;
            MaxUnitsPerEncounter = maxUnitsPerEncounter;
            PursuitMaxSpeedKph = pursuitMaxSpeedKph;
            AllowedTactics = allowedTactics;
        }

        public bool Allows(PoliceTactic tactic) => (AllowedTactics & tactic) == tactic;
    }

    /// <summary>
    /// Maps street_notoriety to a 3-tier police response (unit cap, pursuit speed, tactic set).
    /// All thresholds and numbers are [Prototype / Non-Final — POLICE-EDGE DEFERRED].
    /// street_notoriety never feeds insurance (INS-02); this planner only reads it for police behaviour.
    /// </summary>
    public sealed class PoliceTacticsPlanner
    {
        public const double DefaultTier2Threshold = 40.0;
        public const double DefaultTier3Threshold = 100.0;

        private readonly double _tier2Threshold;
        private readonly double _tier3Threshold;
        private readonly PoliceResponseTier[] _tiers;

        public PoliceTacticsPlanner(
            double tier2Threshold = DefaultTier2Threshold,
            double tier3Threshold = DefaultTier3Threshold)
        {
            if (tier2Threshold <= 0.0 || tier3Threshold <= tier2Threshold)
                throw new ArgumentException("Require 0 < tier2Threshold < tier3Threshold.");

            _tier2Threshold = tier2Threshold;
            _tier3Threshold = tier3Threshold;
            _tiers = new[]
            {
                new PoliceResponseTier(1, 2, 165.0, PoliceTactic.Chase),
                new PoliceResponseTier(2, 4, 185.0, PoliceTactic.Chase | PoliceTactic.Roadblock | PoliceTactic.SpikeStrip),
                new PoliceResponseTier(3, 6, 205.0, PoliceTactic.Chase | PoliceTactic.Roadblock | PoliceTactic.SpikeStrip | PoliceTactic.PitManeuver)
            };
        }

        public int ResolveTier(double streetNotoriety)
        {
            if (streetNotoriety >= _tier3Threshold)
                return 3;
            if (streetNotoriety >= _tier2Threshold)
                return 2;
            return 1;
        }

        public PoliceResponseTier ResolveResponse(double streetNotoriety) => _tiers[ResolveTier(streetNotoriety) - 1];

        /// <summary>
        /// Total units committed to one encounter: the cap of the highest-tier target. The split across targets
        /// stays with <see cref="PursuitEncounterService.AllocatePoliceUnits"/> (POLICE-02).
        /// </summary>
        public PoliceResponseTier ResolveEncounterResponse(IReadOnlyList<PursuitTargetSnapshot> activeTargets)
        {
            if (activeTargets == null)
                throw new ArgumentNullException(nameof(activeTargets));

            double maxNotoriety = 0.0;
            for (int i = 0; i < activeTargets.Count; i++)
                maxNotoriety = System.Math.Max(maxNotoriety, activeTargets[i].StreetNotoriety);
            return ResolveResponse(maxNotoriety);
        }

        /// <summary>
        /// Lateral aim offset for a pursuing unit (feeds <c>AiVehicleDriverController.ComputePursuitInput</c>).
        /// Tier 3 alternates PIT units onto the target's rear quarters; other tiers aim at the centre line.
        /// </summary>
        public static double SelectPursuitLateralOffsetMeters(PoliceResponseTier response, int unitIndex)
        {
            if (!response.Allows(PoliceTactic.PitManeuver))
                return 0.0;
            // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
            const double pitRearQuarterOffset = 1.3;
            return (unitIndex % 2 == 0) ? pitRearQuarterOffset : -pitRearQuarterOffset;
        }
    }

    /// <summary>
    /// A deployed spike strip: a segment on the XZ plane. Tracks which wheels are currently over the strip so each
    /// pass punctures a tire exactly once, however many physics ticks the crossing takes.
    /// </summary>
    public sealed class SpikeStripInstance
    {
        // [Prototype / Non-Final — POLICE-EDGE DEFERRED]
        public const double DefaultHalfWidthMeters = 0.35;
        public const double DefaultPunctureSeverityPerPass = 0.6;

        private readonly Dictionary<string, int> _wheelsOverStripMask = new Dictionary<string, int>(StringComparer.Ordinal);

        public string StripId { get; }
        public Vec3 EndA { get; }
        public Vec3 EndB { get; }
        public double HalfWidthMeters { get; }
        public double PunctureSeverityPerPass { get; }
        public bool IsDeployed { get; set; } = true;

        public SpikeStripInstance(
            string stripId,
            Vec3 endA,
            Vec3 endB,
            double halfWidthMeters = DefaultHalfWidthMeters,
            double punctureSeverityPerPass = DefaultPunctureSeverityPerPass)
        {
            if (string.IsNullOrWhiteSpace(stripId))
                throw new ArgumentException("StripId must be non-empty.", nameof(stripId));
            if (halfWidthMeters <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(halfWidthMeters));
            StripId = stripId;
            EndA = endA;
            EndB = endB;
            HalfWidthMeters = halfWidthMeters;
            PunctureSeverityPerPass = punctureSeverityPerPass;
        }

        /// <summary>
        /// Checks grounded wheel contact points against the strip and applies one puncture per wheel per pass.
        /// Returns the wheels punctured on this call.
        /// </summary>
        public IReadOnlyList<WheelIndex> ResolveContacts(string vehicleId, VehicleSimulation simulation)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));
            VehiclePhysicalState s = simulation.CurrentState;
            return ResolveContacts(
                vehicleId,
                new[] { s.FrontLeft, s.FrontRight, s.RearLeft, s.RearRight },
                (wheel, severity) => simulation.ApplyWheelPuncture(wheel, severity));
        }

        /// <summary>Engine-agnostic overload: caller supplies wheel states and the puncture sink (e.g. Unity PhysX bridge).</summary>
        public IReadOnlyList<WheelIndex> ResolveContacts(
            string vehicleId,
            IReadOnlyList<WheelDynamicState> wheels,
            Action<WheelIndex, double> applyPuncture)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                throw new ArgumentException("VehicleId must be non-empty.", nameof(vehicleId));
            if (wheels == null || wheels.Count != 4)
                throw new ArgumentException("Exactly four wheel states are required.", nameof(wheels));
            if (applyPuncture == null)
                throw new ArgumentNullException(nameof(applyPuncture));

            List<WheelIndex> punctured = new List<WheelIndex>();
            _wheelsOverStripMask.TryGetValue(vehicleId, out int prevMask);
            int nextMask = 0;

            if (IsDeployed)
            {
                for (int i = 0; i < 4; i++)
                {
                    WheelDynamicState w = wheels[i];
                    if (!w.IsGrounded)
                        continue;
                    if (DistanceToSegmentXZ(w.ContactPointWorld) > HalfWidthMeters)
                        continue;

                    nextMask |= 1 << i;
                    if ((prevMask & (1 << i)) == 0)
                    {
                        applyPuncture((WheelIndex)i, PunctureSeverityPerPass);
                        punctured.Add((WheelIndex)i);
                    }
                }
            }

            _wheelsOverStripMask[vehicleId] = nextMask;
            return punctured;
        }

        private double DistanceToSegmentXZ(in Vec3 p)
        {
            double ax = EndA.X, az = EndA.Z;
            double bx = EndB.X, bz = EndB.Z;
            double dx = bx - ax, dz = bz - az;
            double len2 = dx * dx + dz * dz;
            double t = len2 > 1e-12 ? MathUtil.Clamp01(((p.X - ax) * dx + (p.Z - az) * dz) / len2) : 0.0;
            double cx = ax + dx * t - p.X;
            double cz = az + dz * t - p.Z;
            return System.Math.Sqrt(cx * cx + cz * cz);
        }
    }
}
