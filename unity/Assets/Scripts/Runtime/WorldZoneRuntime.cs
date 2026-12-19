using System.Collections.Generic;
using System.Globalization;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Math;
using Blacktop.Core.World;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// U-04 (T3-1): seamless district runtime for the player vehicle.
    /// - Feeds the player position to the core <see cref="WorldZoneTracker"/> every physics step.
    /// - In Free Roam only, a zone transition that changes the bound profile calls
    ///   <see cref="VehicleSimulationBridge.SwitchToZoneProfile"/> (circuit block = COMPETITIVE, other districts and the
    ///   open-world fallback = STREET_ACTION). Game modes keep the profile they set themselves (illegal street race and
    ///   heist run on the ring with STREET_ACTION). A manual Tab toggle holds until the next zone change.
    /// - Draws a minimap (zones, player, waypoint) and a waypoint readout; N cycles the waypoint through district centres.
    /// </summary>
    public sealed class WorldZoneRuntime : MonoBehaviour
    {
        public VehicleSimulationBridge bridge;
        public GameSessionFlowController flowController;
        public bool showMinimap = true;

        private readonly WorldZoneLayout _layout = WorldZoneLayout.CreateRingCircuitPrototypeDistrict();
        private WorldZoneTracker _tracker;
        private readonly List<(string Name, Vector3 Position)> _waypoints = new List<(string, Vector3)>();
        private int _waypointIndex = -1;
        private Texture2D _white;
        private GUIStyle _label;

        public WorldZoneLayout Layout => _layout;
        public string CurrentZoneId => _tracker != null ? _tracker.CurrentZoneId : string.Empty;
        public string LastTransitionNote { get; private set; } = string.Empty;
        public int ProfileSwitchCount { get; private set; }
        public string ActiveWaypointName => _waypointIndex >= 0 ? _waypoints[_waypointIndex].Name : string.Empty;

        private void Awake()
        {
            _tracker = new WorldZoneTracker(_layout);
            for (int i = 0; i < _layout.Zones.Count; i++)
            {
                WorldZoneDefinition z = _layout.Zones[i];
                _waypoints.Add((ZoneDisplayName(z), new Vector3((float)(0.5 * (z.MinX + z.MaxX)), 0f, (float)(0.5 * (z.MinZ + z.MaxZ)))));
            }
        }

        /// <summary>Forgets the current zone so the next position initializes silently (used after teleports / respawns).</summary>
        public void ResetTracking() => _tracker = new WorldZoneTracker(_layout);

        private bool IsFreeRoamActive =>
            flowController == null ||
            (flowController.ActiveMode == PlayableGameMode.FreeRoam && flowController.CurrentPhase == GameFlowPhase.ActiveRun);

        private void FixedUpdate()
        {
            if (bridge == null || bridge.Simulation == null || _tracker == null)
                return;

            Vec3 pos = bridge.Simulation.CurrentState.Position;
            ZoneTransition? t = _tracker.Update(in pos);
            if (!t.HasValue)
                return;

            ZoneTransition tr = t.Value;
            LastTransitionNote = $"{Label(tr.FromZoneId)} -> {Label(tr.ToZoneId)}";
            if (IsFreeRoamActive && tr.RequiresProfileSwitch && bridge.SwitchToZoneProfile(tr.ToProfileId, tr.ToCapabilities))
            {
                ProfileSwitchCount++;
                LastTransitionNote += $" ({tr.ToProfileId})";
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.N))
                CycleWaypoint();
        }

        public void CycleWaypoint()
        {
            _waypointIndex = _waypointIndex + 1 >= _waypoints.Count ? -1 : _waypointIndex + 1;
        }

        private string Label(string zoneId)
        {
            if (string.IsNullOrEmpty(zoneId))
                return "Open Road";
            WorldZoneDefinition z = _layout.FindZone(zoneId);
            return z != null ? ZoneDisplayName(z) : zoneId;
        }

        private static string ZoneDisplayName(WorldZoneDefinition z)
        {
            switch (z.Kind)
            {
                case WorldZoneKind.UrbanGrid: return "Urban Grid";
                case WorldZoneKind.HighwayInterchange: return "Highway";
                case WorldZoneKind.PortContainerYard: return "Port Yard";
                case WorldZoneKind.OfficialCircuit: return "Ring Circuit";
                default: return z.ZoneId;
            }
        }

        private static Color ZoneColor(WorldZoneKind kind)
        {
            switch (kind)
            {
                case WorldZoneKind.UrbanGrid: return new Color(0.35f, 0.45f, 0.70f, 0.85f);
                case WorldZoneKind.HighwayInterchange: return new Color(0.55f, 0.55f, 0.60f, 0.85f);
                case WorldZoneKind.PortContainerYard: return new Color(0.70f, 0.52f, 0.25f, 0.85f);
                case WorldZoneKind.OfficialCircuit: return new Color(0.25f, 0.65f, 0.45f, 0.85f);
                default: return new Color(0.4f, 0.4f, 0.4f, 0.85f);
            }
        }

        private void OnGUI()
        {
            if (!showMinimap || bridge == null || bridge.Simulation == null)
                return;
            if (_white == null)
            {
                _white = new Texture2D(1, 1);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
            }
            if (_label == null)
                _label = new GUIStyle(GUI.skin.label) { fontSize = 11, normal = { textColor = Color.white } };

            // World extents shown: X -400..1100, Z -700..700 -> 210 x 196 px box in the bottom-right corner.
            const float worldMinX = -400f, worldMaxX = 1100f, worldMinZ = -700f, worldMaxZ = 700f;
            const float mapW = 210f, mapH = 196f;
            Rect map = new Rect(Screen.width - mapW - 12f, Screen.height - mapH - 52f, mapW, mapH);

            Color prev = GUI.color;
            GUI.color = new Color(0.05f, 0.06f, 0.08f, 0.78f);
            GUI.DrawTexture(new Rect(map.x - 4f, map.y - 18f, map.width + 8f, map.height + 60f), _white);

            Vector2 ToMap(double x, double z) => new Vector2(
                map.x + (float)((x - worldMinX) / (worldMaxX - worldMinX)) * map.width,
                map.y + (1f - (float)((z - worldMinZ) / (worldMaxZ - worldMinZ))) * map.height);

            for (int i = 0; i < _layout.Zones.Count; i++)
            {
                WorldZoneDefinition z = _layout.Zones[i];
                Vector2 a = ToMap(z.MinX, z.MaxZ);
                Vector2 b = ToMap(z.MaxX, z.MinZ);
                GUI.color = ZoneColor(z.Kind);
                GUI.DrawTexture(new Rect(a.x, a.y, b.x - a.x, b.y - a.y), _white);
            }

            Vec3 p = bridge.Simulation.CurrentState.Position;
            Vector2 pm = ToMap(p.X, p.Z);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(pm.x - 3f, pm.y - 3f, 6f, 6f), _white);

            string wpLine = "Waypoint [N]: off";
            if (_waypointIndex >= 0)
            {
                Vector3 wp = _waypoints[_waypointIndex].Position;
                Vector2 wm = ToMap(wp.x, wp.z);
                GUI.color = new Color(1f, 0.85f, 0.15f);
                GUI.DrawTexture(new Rect(wm.x - 4f, wm.y - 4f, 8f, 8f), _white);
                float dist = Vector2.Distance(new Vector2((float)p.X, (float)p.Z), new Vector2(wp.x, wp.z));
                wpLine = string.Format(CultureInfo.InvariantCulture, "Waypoint [N]: {0}  {1:F0} m", _waypoints[_waypointIndex].Name, dist);
            }

            GUI.color = prev;
            GUI.Label(new Rect(map.x, map.y - 17f, map.width, 16f),
                $"{Label(CurrentZoneId)}  |  {bridge.Simulation.ActiveProfile.ProfileId}", _label);
            GUI.Label(new Rect(map.x, map.yMax + 2f, map.width, 16f), wpLine, _label);
            if (!string.IsNullOrEmpty(LastTransitionNote))
                GUI.Label(new Rect(map.x, map.yMax + 18f, map.width, 16f), LastTransitionNote, _label);
        }

        private void OnDestroy()
        {
            if (_white != null)
                Destroy(_white);
        }
    }
}
