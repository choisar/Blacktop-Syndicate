#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.World
{
    public enum WorldZoneKind
    {
        UrbanGrid,
        HighwayInterchange,
        PortContainerYard,
        OfficialCircuit
    }

    public enum RoadSurfaceKind
    {
        Asphalt,
        PortConcreteGravel,
        Grass
    }

    /// <summary>
    /// Surface grip multipliers fed to the wheel solver / PhysX friction (T3-1).
    /// [Prototype / Non-Final — WORLD-CONTENT / PHYS-MODEL DEFERRED]
    /// </summary>
    public static class SurfaceGripTable
    {
        public const double Asphalt = 1.0;
        public const double PortConcreteGravel = 0.82;
        public const double Grass = 0.65;

        public static double Resolve(RoadSurfaceKind surface)
        {
            switch (surface)
            {
                case RoadSurfaceKind.PortConcreteGravel:
                    return PortConcreteGravel;
                case RoadSurfaceKind.Grass:
                    return Grass;
                default:
                    return Asphalt;
            }
        }
    }

    /// <summary>Axis-aligned (XZ) world zone with its session and physics-profile binding (PHYS-01).</summary>
    public sealed class WorldZoneDefinition
    {
        public string ZoneId { get; }
        public WorldZoneKind Kind { get; }
        public double MinX { get; }
        public double MaxX { get; }
        public double MinZ { get; }
        public double MaxZ { get; }
        public RoadSurfaceKind DefaultSurface { get; }
        public SessionType SessionType { get; }
        public string PhysicsProfileId { get; }
        public SessionCapabilityFlags Capabilities { get; }

        public WorldZoneDefinition(
            string zoneId,
            WorldZoneKind kind,
            double minX,
            double maxX,
            double minZ,
            double maxZ,
            RoadSurfaceKind defaultSurface,
            SessionType sessionType,
            string physicsProfileId,
            SessionCapabilityFlags capabilities)
        {
            if (string.IsNullOrWhiteSpace(zoneId))
                throw new ArgumentException("ZoneId must be non-empty.", nameof(zoneId));
            if (maxX <= minX || maxZ <= minZ)
                throw new ArgumentException("Zone bounds must have positive extent.");
            if (string.IsNullOrWhiteSpace(physicsProfileId))
                throw new ArgumentException("Profile id must be non-empty.", nameof(physicsProfileId));

            ZoneId = zoneId;
            Kind = kind;
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            DefaultSurface = defaultSurface;
            SessionType = sessionType;
            PhysicsProfileId = physicsProfileId;
            Capabilities = capabilities;
        }

        public double DefaultGrip => SurfaceGripTable.Resolve(DefaultSurface);

        public bool Contains(in Vec3 worldPosition, double margin = 0.0) =>
            worldPosition.X >= MinX - margin && worldPosition.X <= MaxX + margin &&
            worldPosition.Z >= MinZ - margin && worldPosition.Z <= MaxZ + margin;
    }

    /// <summary>A set of non-overlapping zones plus the open-world fallback binding for positions outside all zones.</summary>
    public sealed class WorldZoneLayout
    {
        private readonly WorldZoneDefinition[] _zones;

        public IReadOnlyList<WorldZoneDefinition> Zones => _zones;
        public string FallbackProfileId { get; }
        public SessionCapabilityFlags FallbackCapabilities { get; }

        public WorldZoneLayout(
            IEnumerable<WorldZoneDefinition> zones,
            string fallbackProfileId,
            SessionCapabilityFlags fallbackCapabilities)
        {
            if (zones == null)
                throw new ArgumentNullException(nameof(zones));
            List<WorldZoneDefinition> list = new List<WorldZoneDefinition>(zones);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (WorldZoneDefinition z in list)
            {
                if (!ids.Add(z.ZoneId))
                    throw new ArgumentException($"Duplicate zone id '{z.ZoneId}'.");
            }
            _zones = list.ToArray();
            FallbackProfileId = fallbackProfileId;
            FallbackCapabilities = fallbackCapabilities;
        }

        public WorldZoneDefinition? FindZoneAt(in Vec3 worldPosition)
        {
            for (int i = 0; i < _zones.Length; i++)
            {
                if (_zones[i].Contains(worldPosition))
                    return _zones[i];
            }
            return null;
        }

        public WorldZoneDefinition? FindZone(string zoneId)
        {
            for (int i = 0; i < _zones.Length; i++)
            {
                if (string.Equals(_zones[i].ZoneId, zoneId, StringComparison.Ordinal))
                    return _zones[i];
            }
            return null;
        }

        /// <summary>
        /// Prototype 4-district layout (T3-1): a 2x2 grid of 400 m blocks around the origin.
        /// Note: the Phase 2 ring circuit (radius 210 m around the origin) overlaps all four blocks; the scene layout must
        /// move it into the circuit block or these bounds must be adjusted. [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        /// </summary>
        public static WorldZoneLayout CreatePrototypeDistrict()
        {
            SessionCapabilityFlags open = SessionCapabilityFlags.OpenWorldAndHeistDirection;
            string street = PhysicsProfilePresets.StreetActionId;
            return new WorldZoneLayout(
                new[]
                {
                    new WorldZoneDefinition("zone_urban", WorldZoneKind.UrbanGrid, -400.0, 0.0, 0.0, 400.0,
                        RoadSurfaceKind.Asphalt, SessionType.OpenWorld, street, open),
                    new WorldZoneDefinition("zone_highway", WorldZoneKind.HighwayInterchange, 0.0, 400.0, 0.0, 400.0,
                        RoadSurfaceKind.Asphalt, SessionType.OpenWorld, street, open),
                    new WorldZoneDefinition("zone_port", WorldZoneKind.PortContainerYard, -400.0, 0.0, -400.0, 0.0,
                        RoadSurfaceKind.PortConcreteGravel, SessionType.VehicleActionHeist, street, open),
                    new WorldZoneDefinition("zone_circuit", WorldZoneKind.OfficialCircuit, 0.0, 400.0, -400.0, 0.0,
                        RoadSurfaceKind.Asphalt, SessionType.OfficialRace, PhysicsProfilePresets.CompetitiveId,
                        SessionCapabilityFlags.OfficialRaceDirection)
                },
                street,
                open);
        }

        /// <summary>Half-size of the circuit block in <see cref="CreateRingCircuitPrototypeDistrict"/> (contains the 225 m outer wall).</summary>
        public const double RingCircuitBlockHalfMeters = 240.0;

        /// <summary>
        /// U-04 scene layout built around the Phase 2 ring circuit that stays centred on the origin (radius 210 m,
        /// outer wall 225 m), so race / heist / police code keeps its coordinates:
        /// circuit block X,Z in [-240, 240]; urban grid north (Z 240..640); highway interchange east (X 240..1040);
        /// port container yard south (Z -640..-240). Everything else falls back to STREET_ACTION open world.
        /// Bindings follow <see cref="CreatePrototypeDistrict"/> (only the circuit block is COMPETITIVE / OfficialRace).
        /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        /// </summary>
        public static WorldZoneLayout CreateRingCircuitPrototypeDistrict()
        {
            SessionCapabilityFlags open = SessionCapabilityFlags.OpenWorldAndHeistDirection;
            string street = PhysicsProfilePresets.StreetActionId;
            const double h = RingCircuitBlockHalfMeters;
            return new WorldZoneLayout(
                new[]
                {
                    new WorldZoneDefinition("zone_circuit", WorldZoneKind.OfficialCircuit, -h, h, -h, h,
                        RoadSurfaceKind.Asphalt, SessionType.OfficialRace, PhysicsProfilePresets.CompetitiveId,
                        SessionCapabilityFlags.OfficialRaceDirection),
                    new WorldZoneDefinition("zone_urban", WorldZoneKind.UrbanGrid, -h, h, h, h + 400.0,
                        RoadSurfaceKind.Asphalt, SessionType.OpenWorld, street, open),
                    new WorldZoneDefinition("zone_highway", WorldZoneKind.HighwayInterchange, h, h + 800.0, -h, h,
                        RoadSurfaceKind.Asphalt, SessionType.OpenWorld, street, open),
                    new WorldZoneDefinition("zone_port", WorldZoneKind.PortContainerYard, -h, h, -h - 400.0, -h,
                        RoadSurfaceKind.PortConcreteGravel, SessionType.VehicleActionHeist, street, open)
                },
                street,
                open);
        }
    }

    /// <summary>Emitted when a tracked vehicle changes zone (or leaves all zones).</summary>
    public readonly struct ZoneTransition
    {
        public readonly string FromZoneId;
        public readonly string ToZoneId;
        public readonly string FromProfileId;
        public readonly string ToProfileId;
        public readonly SessionCapabilityFlags ToCapabilities;
        public readonly double ToDefaultGrip;

        public ZoneTransition(string fromZoneId, string toZoneId, string fromProfileId, string toProfileId,
            SessionCapabilityFlags toCapabilities, double toDefaultGrip)
        {
            FromZoneId = fromZoneId;
            ToZoneId = toZoneId;
            FromProfileId = fromProfileId;
            ToProfileId = toProfileId;
            ToCapabilities = toCapabilities;
            ToDefaultGrip = toDefaultGrip;
        }

        public bool RequiresProfileSwitch => !string.Equals(FromProfileId, ToProfileId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Tracks one vehicle across <see cref="WorldZoneLayout"/> with boundary hysteresis so jitter on a border
    /// never produces repeated profile hot-swaps (PHYS-01: profile swap preserves physical continuity, but should be rare).
    /// </summary>
    public sealed class WorldZoneTracker
    {
        /// <summary>Empty id used for "outside every zone" (open-world fallback).</summary>
        public const string OpenWorldFallbackZoneId = "";

        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const double DefaultHysteresisMeters = 6.0;

        private readonly WorldZoneLayout _layout;
        private readonly double _hysteresisMeters;
        private WorldZoneDefinition? _current;
        private bool _initialized;

        public WorldZoneTracker(WorldZoneLayout layout, double hysteresisMeters = DefaultHysteresisMeters)
        {
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));
            if (hysteresisMeters < 0.0)
                throw new ArgumentOutOfRangeException(nameof(hysteresisMeters));
            _hysteresisMeters = hysteresisMeters;
        }

        public string CurrentZoneId => _current?.ZoneId ?? OpenWorldFallbackZoneId;
        public string CurrentProfileId => _current?.PhysicsProfileId ?? _layout.FallbackProfileId;
        public SessionCapabilityFlags CurrentCapabilities => _current?.Capabilities ?? _layout.FallbackCapabilities;
        public double CurrentDefaultGrip => _current?.DefaultGrip ?? SurfaceGripTable.Asphalt;

        /// <summary>
        /// Updates with the latest vehicle position. Returns a transition when the zone changed, otherwise null.
        /// The first call only initializes and never reports a transition.
        /// </summary>
        public ZoneTransition? Update(in Vec3 worldPosition)
        {
            if (!_initialized)
            {
                _current = _layout.FindZoneAt(worldPosition);
                _initialized = true;
                return null;
            }

            // Stay in the current zone until we are clearly outside it (bounds + hysteresis).
            if (_current != null && _current.Contains(worldPosition, _hysteresisMeters))
                return null;

            WorldZoneDefinition? next = _layout.FindZoneAt(worldPosition);
            if (_current == null && next != null && !next.Contains(worldPosition, -_hysteresisMeters))
                return null; // entering from open world: require clear entry past the border band
            if (ReferenceEquals(next, _current))
                return null;

            ZoneTransition transition = new ZoneTransition(
                CurrentZoneId,
                next?.ZoneId ?? OpenWorldFallbackZoneId,
                CurrentProfileId,
                next?.PhysicsProfileId ?? _layout.FallbackProfileId,
                next?.Capabilities ?? _layout.FallbackCapabilities,
                next?.DefaultGrip ?? SurfaceGripTable.Asphalt);
            _current = next;
            return transition;
        }
    }
}
