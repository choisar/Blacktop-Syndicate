#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Math;

namespace Blacktop.Core.World
{
    /// <summary>Closed-loop traffic lane described by a polyline on the XZ plane.</summary>
    public sealed class TrafficLane
    {
        private readonly Vec3[] _points;
        private readonly double[] _cumulative;

        public string LaneId { get; }
        public double SpeedLimitMps { get; }
        public double LengthMeters { get; }

        public TrafficLane(string laneId, IReadOnlyList<Vec3> loopPoints, double speedLimitMps)
        {
            if (string.IsNullOrWhiteSpace(laneId))
                throw new ArgumentException("LaneId must be non-empty.", nameof(laneId));
            if (loopPoints == null || loopPoints.Count < 2)
                throw new ArgumentException("A lane needs at least 2 points.", nameof(loopPoints));
            if (speedLimitMps <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(speedLimitMps));

            LaneId = laneId;
            SpeedLimitMps = speedLimitMps;
            _points = new Vec3[loopPoints.Count];
            for (int i = 0; i < loopPoints.Count; i++)
                _points[i] = loopPoints[i];

            _cumulative = new double[_points.Length + 1];
            for (int i = 0; i < _points.Length; i++)
            {
                Vec3 a = _points[i];
                Vec3 b = _points[(i + 1) % _points.Length];
                _cumulative[i + 1] = _cumulative[i] + (b - a).Length;
            }
            LengthMeters = _cumulative[_points.Length];
            if (LengthMeters <= 1e-6)
                throw new ArgumentException("Lane has zero length.", nameof(loopPoints));
        }

        public double WrapArc(double arcMeters)
        {
            double m = arcMeters % LengthMeters;
            return m < 0.0 ? m + LengthMeters : m;
        }

        public Vec3 PositionAt(double arcMeters, out Vec3 forward)
        {
            double s = WrapArc(arcMeters);
            for (int i = 0; i < _points.Length; i++)
            {
                if (s <= _cumulative[i + 1] || i == _points.Length - 1)
                {
                    Vec3 a = _points[i];
                    Vec3 b = _points[(i + 1) % _points.Length];
                    double segLen = _cumulative[i + 1] - _cumulative[i];
                    double t = segLen > 1e-9 ? (s - _cumulative[i]) / segLen : 0.0;
                    Vec3 d = b - a;
                    forward = d.LengthSquared > 1e-12 ? d.Normalized() : new Vec3(0.0, 0.0, 1.0);
                    return a + d * MathUtil.Clamp01(t);
                }
            }
            forward = new Vec3(0.0, 0.0, 1.0);
            return _points[0];
        }

        /// <summary>Arc length of the lane point closest to <paramref name="worldPosition"/> (XZ plane), for lane following (U-05).</summary>
        public double ProjectArc(in Vec3 worldPosition)
        {
            double bestArc = 0.0;
            double bestDistSq = double.PositiveInfinity;
            for (int i = 0; i < _points.Length; i++)
            {
                Vec3 a = _points[i];
                Vec3 b = _points[(i + 1) % _points.Length];
                double dx = b.X - a.X, dz = b.Z - a.Z;
                double segLenSq = dx * dx + dz * dz;
                double t = segLenSq > 1e-12
                    ? MathUtil.Clamp01(((worldPosition.X - a.X) * dx + (worldPosition.Z - a.Z) * dz) / segLenSq)
                    : 0.0;
                double px = a.X + dx * t - worldPosition.X;
                double pz = a.Z + dz * t - worldPosition.Z;
                double distSq = px * px + pz * pz;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestArc = _cumulative[i] + System.Math.Sqrt(segLenSq) * t;
                }
            }
            return WrapArc(bestArc);
        }

        /// <summary>Rectangular loop helper for prototype districts.</summary>
        public static TrafficLane CreateRectangleLoop(string laneId, double minX, double maxX, double minZ, double maxZ, double speedLimitMps) =>
            new TrafficLane(laneId, new[]
            {
                new Vec3(minX, 0.0, minZ),
                new Vec3(minX, 0.0, maxZ),
                new Vec3(maxX, 0.0, maxZ),
                new Vec3(maxX, 0.0, minZ)
            }, speedLimitMps);
    }

    /// <summary>
    /// U-05: civilian lanes that match the <see cref="WorldZoneLayout.CreateRingCircuitPrototypeDistrict"/> scene blockout
    /// (urban street loops between the building blocks, highway out-and-back loop, port central lane loop). None on the
    /// ring circuit. [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
    /// </summary>
    public static class PrototypeCivilianLanes
    {
        public static List<TrafficLane> CreateRingCircuitDistrictLanes() => new List<TrafficLane>
        {
            TrafficLane.CreateRectangleLoop("urban_east_loop", -80.0, 80.0, 330.0, 570.0, 11.0),
            TrafficLane.CreateRectangleLoop("urban_west_loop", -160.0, 0.0, 410.0, 570.0, 10.0),
            TrafficLane.CreateRectangleLoop("highway_loop", 320.0, 1000.0, -7.0, 7.0, 16.0),
            TrafficLane.CreateRectangleLoop("port_lane_loop", -30.0, 30.0, -600.0, -280.0, 8.0)
        };
    }

    /// <summary>One logical civilian vehicle slot; the engine layer binds a pooled PhysX vehicle to it.</summary>
    public sealed class CivilianTrafficSlot
    {
        public string VehicleId { get; }
        public int LaneIndex { get; internal set; }
        public double ArcMeters { get; internal set; }
        public double CruiseSpeedMps { get; internal set; }
        public int RecycleCount { get; internal set; }
        public Vec3 Position { get; internal set; }
        public Vec3 Forward { get; internal set; }

        internal CivilianTrafficSlot(string vehicleId)
        {
            VehicleId = vehicleId;
        }
    }

    public enum TrafficSlotEventKind
    {
        Spawned,
        Recycled
    }

    public readonly struct TrafficSlotEvent
    {
        public readonly TrafficSlotEventKind Kind;
        public readonly string VehicleId;
        public readonly Vec3 Position;
        public readonly Vec3 Forward;

        public TrafficSlotEvent(TrafficSlotEventKind kind, string vehicleId, Vec3 position, Vec3 forward)
        {
            Kind = kind;
            VehicleId = vehicleId;
            Position = position;
            Forward = forward;
        }
    }

    /// <summary>
    /// Deterministic civilian traffic planner (T3-2). Keeps a fixed pool of <c>ActorRole.CivilianNpc</c> slots on lanes,
    /// advances them along the lane at cruise speed, and recycles any slot farther than the despawn radius from the
    /// player to a lane point inside the spawn ring (never closer than the minimum spawn distance, so nothing pops in view).
    /// Seeded xorshift keeps results identical on .NET and Unity Mono/IL2CPP.
    /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
    /// </summary>
    public sealed class CivilianTrafficScheduler
    {
        public const int MinPrototypeCount = 6;
        public const int MaxPrototypeCount = 10;
        public const double DefaultDespawnRadiusMeters = 260.0;
        public const double DefaultMinSpawnDistanceMeters = 90.0;
        public const double DefaultMaxSpawnDistanceMeters = 220.0;

        private readonly TrafficLane[] _lanes;
        private readonly List<CivilianTrafficSlot> _slots = new List<CivilianTrafficSlot>();
        private readonly double _despawnRadius;
        private readonly double _minSpawnDistance;
        private readonly double _maxSpawnDistance;
        private ulong _rng;

        public IReadOnlyList<CivilianTrafficSlot> Slots => _slots;
        public int TargetCount { get; }

        public CivilianTrafficScheduler(
            IReadOnlyList<TrafficLane> lanes,
            int targetCount,
            ulong seed,
            double despawnRadiusMeters = DefaultDespawnRadiusMeters,
            double minSpawnDistanceMeters = DefaultMinSpawnDistanceMeters,
            double maxSpawnDistanceMeters = DefaultMaxSpawnDistanceMeters)
        {
            if (lanes == null || lanes.Count == 0)
                throw new ArgumentException("At least one lane is required.", nameof(lanes));
            if (targetCount < 0)
                throw new ArgumentOutOfRangeException(nameof(targetCount));
            if (!(minSpawnDistanceMeters < maxSpawnDistanceMeters && maxSpawnDistanceMeters < despawnRadiusMeters))
                throw new ArgumentException("Require minSpawn < maxSpawn < despawnRadius.");

            _lanes = new TrafficLane[lanes.Count];
            for (int i = 0; i < lanes.Count; i++)
                _lanes[i] = lanes[i] ?? throw new ArgumentException("Lane cannot be null.", nameof(lanes));

            TargetCount = targetCount;
            _rng = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
            _despawnRadius = despawnRadiusMeters;
            _minSpawnDistance = minSpawnDistanceMeters;
            _maxSpawnDistance = maxSpawnDistanceMeters;
        }

        /// <summary>
        /// Advances traffic by <paramref name="dt"/> and returns spawn/recycle events for the engine layer to apply.
        /// </summary>
        public IReadOnlyList<TrafficSlotEvent> Step(in Vec3 playerPosition, double dt)
        {
            List<TrafficSlotEvent> events = new List<TrafficSlotEvent>();

            while (_slots.Count < TargetCount)
            {
                CivilianTrafficSlot slot = new CivilianTrafficSlot($"civ_{_slots.Count:D2}");
                PlaceInSpawnRing(slot, playerPosition);
                _slots.Add(slot);
                events.Add(new TrafficSlotEvent(TrafficSlotEventKind.Spawned, slot.VehicleId, slot.Position, slot.Forward));
            }

            for (int i = 0; i < _slots.Count; i++)
            {
                CivilianTrafficSlot slot = _slots[i];
                TrafficLane lane = _lanes[slot.LaneIndex];
                slot.ArcMeters = lane.WrapArc(slot.ArcMeters + slot.CruiseSpeedMps * System.Math.Max(0.0, dt));
                slot.Position = lane.PositionAt(slot.ArcMeters, out Vec3 fwd);
                slot.Forward = fwd;

                if (FlatDistance(slot.Position, playerPosition) > _despawnRadius)
                {
                    PlaceInSpawnRing(slot, playerPosition);
                    slot.RecycleCount++;
                    events.Add(new TrafficSlotEvent(TrafficSlotEventKind.Recycled, slot.VehicleId, slot.Position, slot.Forward));
                }
            }

            return events;
        }

        private void PlaceInSpawnRing(CivilianTrafficSlot slot, in Vec3 playerPosition)
        {
            // Sample lane points; prefer one inside [minSpawn, maxSpawn]. Fallback: farthest point under despawn radius.
            const int attempts = 48;
            int bestLane = 0;
            double bestArc = 0.0;
            double bestScore = double.NegativeInfinity;

            for (int k = 0; k < attempts; k++)
            {
                int laneIndex = (int)(NextU64() % (ulong)_lanes.Length);
                TrafficLane lane = _lanes[laneIndex];
                double arc = NextUnit() * lane.LengthMeters;
                Vec3 p = lane.PositionAt(arc, out _);
                double d = FlatDistance(p, playerPosition);

                if (d >= _minSpawnDistance && d <= _maxSpawnDistance)
                {
                    bestLane = laneIndex;
                    bestArc = arc;
                    bestScore = double.PositiveInfinity;
                    break;
                }

                double score = d < _despawnRadius ? d : -d;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestLane = laneIndex;
                    bestArc = arc;
                }
            }

            TrafficLane chosen = _lanes[bestLane];
            slot.LaneIndex = bestLane;
            slot.ArcMeters = bestArc;
            slot.CruiseSpeedMps = chosen.SpeedLimitMps * (0.75 + 0.2 * NextUnit());
            slot.Position = chosen.PositionAt(bestArc, out Vec3 fwd);
            slot.Forward = fwd;
        }

        private static double FlatDistance(in Vec3 a, in Vec3 b)
        {
            double dx = a.X - b.X;
            double dz = a.Z - b.Z;
            return System.Math.Sqrt(dx * dx + dz * dz);
        }

        private ulong NextU64()
        {
            ulong x = _rng;
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            _rng = x;
            return x;
        }

        private double NextUnit() => (NextU64() >> 11) * (1.0 / 9007199254740992.0);
    }
}
