using System.Collections.Generic;
using Blacktop.Core.Physics;
using Blacktop.Core.World;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Smooth velocity-aware chase camera following the prototype vehicle chassis.
    /// </summary>
    public sealed class PrototypeChaseCamera : MonoBehaviour
    {
        public Transform target;
        public VehicleSimulationBridge bridge;
        public Vector3 followOffset = new Vector3(0f, 2.25f, -5.8f);
        public Vector3 lookOffset = new Vector3(0f, 0.85f, 2.4f);
        public float baseFov = 60f;
        public float maxSpeedFov = 74f;
        public float nitrousFovBonus = 4.5f;

        private Camera _camera;
        private Vector3 _currentVelocity;
        private float _smoothedFov;
        private float _smoothedLongLag;
        private float _smoothedLatLook;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _smoothedFov = baseFov;
        }

        private void LateUpdate()
        {
            if (target == null)
                return;

            if (_camera == null)
            {
                _camera = GetComponent<Camera>();
                _smoothedFov = baseFov;
            }

            Vector3 forwardDir = target.forward;
            float speedKph = 0f;
            float longG = 0f;
            float yawRateDeg = 0f;
            bool nitrousActive = false;

            if (bridge != null && bridge.Simulation != null)
            {
                VehiclePhysicalState s = bridge.Simulation.CurrentState;
                speedKph = (float)s.SpeedKph;
                longG = (float)s.LongitudinalG;
                yawRateDeg = (float)s.YawRateDegPerSec;
                nitrousActive = s.Powertrain.IsNitrousActive;

                Vector3 vel = s.LinearVelocity.ToUnity();
                vel.y = 0f;
                float fwdDot = Vector3.Dot(vel, target.forward);
                if (fwdDot > 2.5f && vel.sqrMagnitude > 6.25f)
                {
                    float blend = Mathf.InverseLerp(2.5f, 12f, fwdDot) * 0.50f;
                    forwardDir = Vector3.Slerp(target.forward, vel.normalized, blend);
                }
            }

            float targetLongLag = Mathf.Clamp(-longG * 0.65f - (nitrousActive ? 0.35f : 0f), -0.75f, 0.45f);
            _smoothedLongLag = Mathf.Lerp(_smoothedLongLag, targetLongLag, 6f * Time.deltaTime);

            float targetLatLook = Mathf.Clamp(yawRateDeg * 0.015f, -1.2f, 1.2f);
            _smoothedLatLook = Mathf.Lerp(_smoothedLatLook, targetLatLook, 5f * Time.deltaTime);

            Vector3 flatForward = new Vector3(forwardDir.x, 0f, forwardDir.z);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;

            Quaternion yawBasis = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
            Vector3 dynamicFollow = followOffset + new Vector3(0f, 0f, _smoothedLongLag);
            Vector3 desiredPos = target.position + yawBasis * dynamicFollow;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref _currentVelocity, 0.08f);

            Vector3 lookTarget = target.position + target.TransformDirection(lookOffset) + target.right * _smoothedLatLook;
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                Quaternion.LookRotation(lookTarget - transform.position, Vector3.up),
                14f * Time.deltaTime);

            if (_camera != null)
            {
                float targetFov = Mathf.Lerp(baseFov, maxSpeedFov, Mathf.Clamp01(speedKph / 240f))
                    + (nitrousActive ? nitrousFovBonus : 0f);
                _smoothedFov = Mathf.Lerp(_smoothedFov, targetFov, 7f * Time.deltaTime);
                _camera.fieldOfView = _smoothedFov;
            }
        }
    }

    /// <summary>
    /// Self-bootstrapping procedural test track and visual 4-wheel RWD coupe rig for immediate Unity 6 Play-mode verification.
    /// Zero external binary mesh dependencies or fragile scene GUID wiring required.
    /// </summary>
    public sealed class PrototypeTrackBootstrap : MonoBehaviour
    {
        public const float RingRadiusMeters = 210f;
        public const float RingRoadWidthMeters = 26f;
        public const float OuterWallRadiusMeters = 225f;
        public const float InnerWallRadiusMeters = 191.5f;
        public const float JumpRampAngleDeg = 150f;

        private const int DefaultLayer = 0;
        private const int IgnoreRaycastLayer = 2;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureBootstrappedOnPlay()
        {
            if (FindFirstObjectByType<PrototypeTrackBootstrap>() != null)
                return;

            GameObject root = new GameObject("BlacktopPrototypeBootstrap");
            root.AddComponent<PrototypeTrackBootstrap>();
        }

#if UNITY_EDITOR
        [UnityEditor.MenuItem("Blacktop/Spawn Test Track In Current Scene")]
        private static void SpawnInEditorMenu()
        {
            if (FindFirstObjectByType<PrototypeTrackBootstrap>() != null)
                return;
            GameObject root = new GameObject("BlacktopPrototypeBootstrap");
            PrototypeTrackBootstrap b = root.AddComponent<PrototypeTrackBootstrap>();
            b.BuildEnvironmentAndVehicle();
        }
#endif

        private bool _built;
        private readonly List<Transform> _tetherAnchors = new List<Transform>();

        public IReadOnlyList<Transform> TetherAnchors => _tetherAnchors;

        private void Awake()
        {
            BuildEnvironmentAndVehicle();
        }

        public void BuildEnvironmentAndVehicle()
        {
            if (_built)
                return;
            _built = true;

            // 100 Hz fixed timestep for Unity PhysX vehicle stepping
            Time.fixedDeltaTime = 0.01f;

            EnsureLighting();
            BuildProvingGroundTrack();
            VehicleSimulationBridge bridge = BuildPrototypeVehicleRig();
            AttachChaseCamera(bridge);
        }

        private static void EnsureLighting()
        {
            if (FindFirstObjectByType<Light>() == null)
            {
                GameObject lightObj = new GameObject("Directional Light");
                Light light = lightObj.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                light.color = new Color(1.0f, 0.97f, 0.92f);
                lightObj.transform.rotation = Quaternion.Euler(46f, -32f, 0f);
            }
        }

        private void BuildProvingGroundTrack()
        {
            GameObject trackRoot = new GameObject("ProvingGroundTrack");
            trackRoot.transform.SetParent(transform, false);

            Material asphaltMat = CreateTiledAsphaltMaterial("AsphaltMat");
            Material apronMat = CreateTiledTurfMaterial("RunoffApronMat");
            Material curbRedMat = CreateColoredMaterial("CurbRedMat", new Color(0.78f, 0.16f, 0.14f));
            Material curbWhiteMat = CreateColoredMaterial("CurbWhiteMat", new Color(0.90f, 0.90f, 0.90f));
            Material wallMat = CreateColoredMaterial("BarrierMat", new Color(0.55f, 0.57f, 0.60f));
            Material markerMat = CreateColoredMaterial("BrakeMarkerMat", new Color(0.95f, 0.72f, 0.12f));
            Material gantryMat = CreateColoredMaterial("GantryMat", new Color(0.18f, 0.22f, 0.28f));
            Material rampMat = CreateColoredMaterial("JumpRampMat", new Color(0.96f, 0.42f, 0.10f));

            // Base outer runoff ground (1000m x 1000m, lower grip 0.65)
            // U-04: enlarged to cover the urban (north), highway (east) and port (south) districts around the ring.
            GameObject runoff = CreateBox(
                "RunoffGround",
                trackRoot.transform,
                new Vector3(300f, -0.25f, 0f),
                new Vector3(1800f, 0.5f, 1400f),
                Quaternion.identity,
                apronMat,
                withCollider: true);
            TagSurface(runoff, RoadSurfaceKind.Grass);
            runoff.GetComponent<Renderer>().material.mainTextureScale = new Vector2(137f, 106f);

            // 48-segment Circular Ring Circuit centered at (0, 0), Radius = 210m (clockwise from West (-210, 0) heading +Z)
            const int segments = 48;
            const float stepDeg = 360f / segments;
            float roadChord = 2f * RingRadiusMeters * Mathf.Sin(0.5f * stepDeg * Mathf.Deg2Rad) + 3.0f;
            float outerWallChord = 2f * OuterWallRadiusMeters * Mathf.Sin(0.5f * stepDeg * Mathf.Deg2Rad) + 2.0f;
            float innerWallChord = 2f * InnerWallRadiusMeters * Mathf.Sin(0.5f * stepDeg * Mathf.Deg2Rad) + 2.0f;
            float curbChord = 2f * 196.2f * Mathf.Sin(0.5f * stepDeg * Mathf.Deg2Rad) + 0.6f;

            for (int i = 0; i < segments; i++)
            {
                float thetaDeg = i * stepDeg;
                float rad = thetaDeg * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad);
                float sin = Mathf.Sin(rad);
                Vector3 dirOut = new Vector3(-cos, 0f, sin); // radial outward vector (Wait: x=-R*cos, z=R*sin => outward = (-cos, 0, sin))

                Vector3 roadPos = dirOut * RingRadiusMeters + new Vector3(0f, -0.22f, 0f);
                CreateAsphaltSegment($"RingRoad_{i}", trackRoot.transform, roadPos, new Vector3(RingRoadWidthMeters, 0.5f, roadChord), thetaDeg, asphaltMat);

                // Outer safety barrier wall (R = 225m, 4.5m tall). U-04: one segment is left open at the north / east /
                // south exits so the ring connects to the urban, highway and port districts.
                bool districtExit = IsDistrictExitSegment(i);
                Vector3 outerPos = dirOut * OuterWallRadiusMeters + new Vector3(0f, 2.0f, 0f);
                if (!districtExit)
                    CreateBox($"OuterBarrier_{i}", trackRoot.transform, outerPos, new Vector3(1.5f, 4.5f, outerWallChord), Quaternion.Euler(0f, thetaDeg, 0f), wallMat, true);

                // Inner safety barrier wall (R = 191.5m)
                Vector3 innerPos = dirOut * InnerWallRadiusMeters + new Vector3(0f, 0.9f, 0f);
                CreateBox($"InnerBarrier_{i}", trackRoot.transform, innerPos, new Vector3(1.4f, 2.0f, innerWallChord), Quaternion.Euler(0f, thetaDeg, 0f), wallMat, true);

                // Inner rumble curbs
                Material curbMat = (i % 2 == 0) ? curbRedMat : curbWhiteMat;
                Vector3 curbPos = dirOut * 196.2f + new Vector3(0f, 0.04f, 0f);
                GameObject curb = CreateBox($"InnerCurb_{i}", trackRoot.transform, curbPos, new Vector3(1.4f, 0.08f, curbChord), Quaternion.Euler(0f, thetaDeg, 0f), curbMat, true);
                curb.AddComponent<UnitySurfaceGripTag>().surfaceFrictionScale = 0.88f;

                // Optical-flow chevron markers along outer wall every 3rd segment
                if (i % 3 == 0 && !districtExit)
                {
                    Vector3 chevPos = dirOut * (OuterWallRadiusMeters - 1.0f) + new Vector3(0f, 1.35f, 0f);
                    CreateBox($"OuterChevron_{i}", trackRoot.transform, chevPos, new Vector3(0.35f, 1.1f, 3.6f), Quaternion.Euler(0f, thetaDeg, 0f), markerMat, false);
                }
            }

            // Start/Finish overhead gantry arch at theta = 0 deg (-210, 0)
            CreateBox("StartGantry_PillarL", trackRoot.transform, new Vector3(-RingRadiusMeters - 13.5f, 3.0f, 0f), new Vector3(0.6f, 6.0f, 0.6f), Quaternion.identity, gantryMat, false);
            CreateBox("StartGantry_PillarR", trackRoot.transform, new Vector3(-RingRadiusMeters + 13.5f, 3.0f, 0f), new Vector3(0.6f, 6.0f, 0.6f), Quaternion.identity, gantryMat, false);
            CreateBox("StartGantry_Crossbeam", trackRoot.transform, new Vector3(-RingRadiusMeters, 5.8f, 0f), new Vector3(28.0f, 1.1f, 0.9f), Quaternion.identity, markerMat, false);

            // Launch Jump Ramp at theta = 150 deg (angled 4 deg inward at R = 206m so tangent flight lands squarely back on the asphalt ring)
            float rampRad = JumpRampAngleDeg * Mathf.Deg2Rad;
            Vector3 rampRadial = new Vector3(-Mathf.Cos(rampRad), 0f, Mathf.Sin(rampRad));
            float rampYawDeg = JumpRampAngleDeg + 4.0f;
            float rampYawRad = rampYawDeg * Mathf.Deg2Rad;
            Vector3 rampTangent = new Vector3(Mathf.Sin(rampYawRad), 0f, Mathf.Cos(rampYawRad));
            const float rampLen = 14.0f;
            const float rampPitchDeg = 4.8f;
            float rampCenterY = rampLen * 0.5f * Mathf.Sin(rampPitchDeg * Mathf.Deg2Rad) - 0.27f;
            Vector3 rampPos = rampRadial * (RingRadiusMeters - 4.0f) + new Vector3(0f, rampCenterY, 0f);
            Quaternion rampRot = Quaternion.Euler(0f, rampYawDeg, 0f) * Quaternion.Euler(-rampPitchDeg, 0f, 0f);

            GameObject jumpRamp = CreateBox("LaunchJumpRamp", trackRoot.transform, rampPos, new Vector3(20.0f, 0.5f, rampLen), rampRot, rampMat, true);
            jumpRamp.AddComponent<UnitySurfaceGripTag>().surfaceFrictionScale = 1.0f;

            // Twin beacon pylons marking the launch ramp lip (non-colliding)
            Vector3 lipCenter = rampRadial * (RingRadiusMeters - 4.0f) + rampTangent * (rampLen * 0.45f) + new Vector3(0f, 2.2f, 0f);
            Vector3 rampSide = Vector3.Cross(Vector3.up, rampTangent).normalized;
            CreateBox("JumpBeacon_L", trackRoot.transform, lipCenter - rampSide * 10.8f, new Vector3(0.6f, 4.4f, 0.6f), Quaternion.Euler(0f, rampYawDeg, 0f), markerMat, false);
            CreateBox("JumpBeacon_R", trackRoot.transform, lipCenter + rampSide * 10.8f, new Vector3(0.6f, 4.4f, 0.6f), Quaternion.Euler(0f, rampYawDeg, 0f), markerMat, false);

            BuildTetherAnchorPylons(trackRoot.transform);
            BuildPrototypeDistricts(trackRoot.transform, asphaltMat, wallMat, markerMat);
        }

        // Ring segments are 7.5 deg apart starting at West (theta 0 = (-210, 0)); 12 = North, 24 = East, 36 = South.
        private static bool IsDistrictExitSegment(int i) => i == 12 || i == 24 || i == 36;

        /// <summary>Applies the core <see cref="SurfaceGripTable"/> value for <paramref name="kind"/> to a collider object (U-04).</summary>
        private static void TagSurface(GameObject go, RoadSurfaceKind kind)
        {
            UnitySurfaceGripTag tag = go.GetComponent<UnitySurfaceGripTag>();
            if (tag == null)
                tag = go.AddComponent<UnitySurfaceGripTag>();
            tag.surfaceFrictionScale = (float)SurfaceGripTable.Resolve(kind);
        }

        /// <summary>
        /// U-04: procedural blockout of the three districts from <see cref="WorldZoneLayout.CreateRingCircuitPrototypeDistrict"/>
        /// (urban grid north, highway interchange east, port container yard south) plus exit roads from the ring.
        /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED] placement, sizes and colours are blockout only.
        /// </summary>
        private static void BuildPrototypeDistricts(Transform trackRoot, Material asphaltMat, Material wallMat, Material markerMat)
        {
            const float h = (float)WorldZoneLayout.RingCircuitBlockHalfMeters; // 240
            GameObject districts = new GameObject("PrototypeDistricts");
            districts.transform.SetParent(trackRoot, false);
            Transform root = districts.transform;

            // Exit roads from the ring (r = 222 m) across the circuit block edge into each district.
            CreateAsphaltSegment("ExitRoad_North", root, new Vector3(0f, -0.22f, 240f), new Vector3(22f, 0.5f, 40f), 0f, asphaltMat);
            CreateAsphaltSegment("ExitRoad_East", root, new Vector3(240f, -0.22f, 0f), new Vector3(22f, 0.5f, 40f), 90f, asphaltMat);
            CreateAsphaltSegment("ExitRoad_South", root, new Vector3(0f, -0.22f, -240f), new Vector3(22f, 0.5f, 40f), 0f, asphaltMat);

            // --- Urban grid (north): asphalt slab with a 6 x 5 block grid, 30 m streets, central avenue on x = 0.
            Transform urban = new GameObject("District_Urban").transform;
            urban.SetParent(root, false);
            CreateAsphaltSegment("UrbanSlab", urban, new Vector3(0f, -0.23f, h + 200f), new Vector3(2f * h, 0.5f, 400f), 0f, asphaltMat);
            float[] urbanX = { -200f, -120f, -40f, 40f, 120f, 200f };
            float[] urbanZ = { 290f, 370f, 450f, 530f, 610f };
            for (int xi = 0; xi < urbanX.Length; xi++)
            {
                for (int zi = 0; zi < urbanZ.Length; zi++)
                {
                    float height = 12f + ((xi * 7 + zi * 13) % 6) * 9f;
                    float shade = 0.34f + ((xi + zi) % 4) * 0.07f;
                    Material bMat = CreateColoredMaterial($"UrbanBldgMat_{xi}_{zi}", new Color(shade, shade + 0.02f, shade + 0.06f));
                    CreateBox($"UrbanBlock_{xi}_{zi}", urban, new Vector3(urbanX[xi], height * 0.5f, urbanZ[zi]),
                        new Vector3(50f, height, 50f), Quaternion.identity, bMat, true);
                }
            }

            // --- Highway interchange (east): 800 m straight with guard rails, a north-south cross road at x = 640.
            Transform highway = new GameObject("District_Highway").transform;
            highway.SetParent(root, false);
            CreateAsphaltSegment("HighwayMain", highway, new Vector3(h + 400f, -0.22f, 0f), new Vector3(30f, 0.5f, 800f), 90f, asphaltMat);
            CreateAsphaltSegment("HighwayCross", highway, new Vector3(640f, -0.21f, 0f), new Vector3(24f, 0.5f, 2f * h - 20f), 0f, asphaltMat);
            CreateRail(highway, "RailN_A", 262f, 626f, 16.5f, wallMat);
            CreateRail(highway, "RailN_B", 654f, 1030f, 16.5f, wallMat);
            CreateRail(highway, "RailS_A", 262f, 626f, -16.5f, wallMat);
            CreateRail(highway, "RailS_B", 654f, 1030f, -16.5f, wallMat);
            CreateBox("HighwayEndBarrier", highway, new Vector3(1036f, 1.0f, 0f), new Vector3(1.5f, 2.0f, 34f), Quaternion.identity, markerMat, true);
            for (int i = 0; i < 9; i++)
            {
                float x = 300f + i * 90f;
                CreateBox($"HighwaySignPost_{i}", highway, new Vector3(x, 3.5f, 19.5f), new Vector3(0.5f, 7f, 0.5f), Quaternion.identity, wallMat, false);
            }

            // --- Port container yard (south): gravel/concrete slab (grip 0.82) with container stacks and a central lane.
            Transform port = new GameObject("District_Port").transform;
            port.SetParent(root, false);
            Material gravelMat = CreateColoredMaterial("PortGravelMat", new Color(0.46f, 0.44f, 0.40f));
            GameObject portSlab = CreateBox("PortSlab", port, new Vector3(0f, -0.23f, -h - 200f), new Vector3(2f * h, 0.5f, 400f), Quaternion.identity, gravelMat, true);
            TagSurface(portSlab, RoadSurfaceKind.PortConcreteGravel);
            Color[] containerColors =
            {
                new Color(0.72f, 0.20f, 0.14f), new Color(0.14f, 0.36f, 0.62f), new Color(0.82f, 0.58f, 0.12f),
                new Color(0.18f, 0.48f, 0.30f), new Color(0.56f, 0.56f, 0.58f)
            };
            float[] portX = { -190f, -130f, -70f, 70f, 130f, 190f };
            for (int xi = 0; xi < portX.Length; xi++)
            {
                for (int row = 0; row < 8; row++)
                {
                    float z = -290f - row * 42f;
                    int stack = 1 + (xi * 5 + row * 3) % 3;
                    Material cMat = CreateColoredMaterial($"ContainerMat_{xi}_{row}", containerColors[(xi + row) % containerColors.Length]);
                    CreateBox($"ContainerStack_{xi}_{row}", port, new Vector3(portX[xi], 1.3f * stack, z),
                        new Vector3(12.2f, 2.6f * stack, 2.6f * 4f), Quaternion.identity, cMat, true);
                }
            }
        }

        private static void CreateRail(Transform parent, string name, float fromX, float toX, float z, Material mat)
        {
            CreateBox(name, parent, new Vector3(0.5f * (fromX + toX), 0.55f, z), new Vector3(toX - fromX, 1.1f, 0.5f), Quaternion.identity, mat, true);
        }

        private void BuildTetherAnchorPylons(Transform trackRoot)
        {
            _tetherAnchors.Clear();
            Material pylonBaseMat = CreateColoredMaterial("AnchorPylonBaseMat", new Color(0.18f, 0.22f, 0.28f));
            Material pylonTipMat = CreateColoredMaterial("AnchorPylonTipMat", new Color(0.12f, 0.88f, 1.0f));

            const int ringAnchorCount = 16;
            for (int i = 0; i < ringAnchorCount; i++)
            {
                float thetaDeg = i * (360f / ringAnchorCount);
                float rad = thetaDeg * Mathf.Deg2Rad;
                Vector3 dirOut = new Vector3(-Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                Vector3 pos = dirOut * 194.2f;
                SpawnAnchorPylon($"AnchorPylon_Ring_{i:D2}", trackRoot, pos, pylonBaseMat, pylonTipMat);
            }

            // Two quick-access pylons ahead of Start/Finish for immediate Harpoon/Winch testing
            SpawnAnchorPylon("AnchorPylon_Start_In", trackRoot, new Vector3(-200.5f, 0f, 24f), pylonBaseMat, pylonTipMat);
            SpawnAnchorPylon("AnchorPylon_Start_Out", trackRoot, new Vector3(-220.5f, 0f, 44f), pylonBaseMat, pylonTipMat);
        }

        private void SpawnAnchorPylon(string name, Transform parent, Vector3 worldPos, Material baseMat, Material tipMat)
        {
            GameObject root = new GameObject(name);
            root.layer = IgnoreRaycastLayer;
            root.transform.SetParent(parent, false);
            root.transform.position = worldPos;

            CreateBox("BasePillar", root.transform, new Vector3(0f, 0.9f, 0f), new Vector3(0.42f, 1.8f, 0.42f), Quaternion.identity, baseMat, false);
            CreateBox("CyanBeaconTip", root.transform, new Vector3(0f, 2.05f, 0f), new Vector3(0.55f, 0.48f, 0.55f), Quaternion.identity, tipMat, false);
            _tetherAnchors.Add(root.transform);
        }

        private static void CreateAsphaltSegment(
            string name,
            Transform parent,
            Vector3 pos,
            Vector3 size,
            float yawDeg,
            Material mat)
        {
            GameObject seg = CreateBox(name, parent, pos, size, Quaternion.Euler(0f, yawDeg, 0f), mat, withCollider: true);
            seg.AddComponent<UnitySurfaceGripTag>().surfaceFrictionScale = 1.0f;
            float tilesAlongZ = Mathf.Max(1f, size.z / 18f);
            float tilesAlongX = Mathf.Max(1f, size.x / 22f);
            seg.GetComponent<Renderer>().material.mainTextureScale = new Vector2(tilesAlongX, tilesAlongZ);
        }

        private VehicleSimulationBridge BuildPrototypeVehicleRig()
        {
            GameObject vehicleControllerObj = new GameObject("PrototypeCoupe_RS30T");
            vehicleControllerObj.transform.SetParent(transform, false);

            UnityWorldCollisionQueryAdapter worldAdapter = vehicleControllerObj.AddComponent<UnityWorldCollisionQueryAdapter>();
            VehicleSimulationBridge bridge = vehicleControllerObj.AddComponent<VehicleSimulationBridge>();
            VehicleProceduralAudioController audioCtrl = vehicleControllerObj.AddComponent<VehicleProceduralAudioController>();
            audioCtrl.bridge = bridge;
            VehicleTrackVisualEffects vfx = vehicleControllerObj.AddComponent<VehicleTrackVisualEffects>();
            vfx.bridge = bridge;
            PrototypeTrackAutopilot autopilot = vehicleControllerObj.AddComponent<PrototypeTrackAutopilot>();
            autopilot.bridge = bridge;
            autopilot.autopilotEnabled = false;
            TelemetryDebugHudAndExporter hud = vehicleControllerObj.AddComponent<TelemetryDebugHudAndExporter>();
            hud.bridge = bridge;
            hud.audioController = audioCtrl;

            Material bodyMat = CreateColoredMaterial("CoupeBodyMat", new Color(0.10f, 0.36f, 0.82f));
            Material hoodMat = CreateColoredMaterial("CoupeHoodMat", new Color(0.08f, 0.30f, 0.72f));
            Material doorMat = CreateColoredMaterial("CoupeDoorMat", new Color(0.09f, 0.32f, 0.76f));
            Material cabinMat = CreateColoredMaterial("CoupeCabinMat", new Color(0.08f, 0.09f, 0.11f));
            Material accentMat = CreateColoredMaterial("CoupeAccentMat", new Color(0.16f, 0.16f, 0.18f));
            Material tireMat = CreateColoredMaterial("TireRubberMat", new Color(0.12f, 0.12f, 0.13f));
            Material rimMat = CreateColoredMaterial("WheelRimMat", new Color(0.82f, 0.84f, 0.88f));
            Material brakeLightMat = CreateColoredMaterial("BrakeLightMat", new Color(0.35f, 0.04f, 0.04f));

            // Chassis root on Default layer (0) so UnityPhysxVehicleController's BoxCollider collides with track walls and AI vehicles,
            // while decorative child meshes and wheels remain on IgnoreRaycastLayer (2).
            GameObject chassisRoot = new GameObject("ChassisVisual");
            chassisRoot.layer = DefaultLayer;
            chassisRoot.transform.SetParent(vehicleControllerObj.transform, false);

            // U-01: body meshes live under a scalable "BodyShell" child so roster presets can resize the look per spec
            // without touching the chassis BoxCollider (sized from VehicleSpec by UnityPhysxVehicleController).
            GameObject bodyShell = new GameObject("BodyShell");
            bodyShell.layer = IgnoreRaycastLayer;
            bodyShell.transform.SetParent(chassisRoot.transform, false);

            MeshFilter lowerBodyMf = CreateSubdividedBox("LowerBody", bodyShell.transform, new Vector3(0f, 0.08f, 0f), new Vector3(1.82f, 0.56f, 4.44f), 4, 3, 8, bodyMat);
            MeshFilter cabinMf = CreateSubdividedBox("CabinGreenhouse", bodyShell.transform, new Vector3(0f, 0.54f, -0.18f), new Vector3(1.48f, 0.46f, 2.05f), 3, 2, 4, cabinMat);
            CreateBox("FrontSplitter", bodyShell.transform, new Vector3(0f, -0.16f, 2.18f), new Vector3(1.84f, 0.08f, 0.24f), Quaternion.identity, accentMat, false);
            GameObject frontBumperPart = CreateBox("FrontBumperPart", bodyShell.transform, new Vector3(0f, -0.02f, 2.24f), new Vector3(1.82f, 0.22f, 0.16f), Quaternion.identity, accentMat, false);
            GameObject hoodPart = CreateBox("HoodPanelPart", bodyShell.transform, new Vector3(0f, 0.375f, 1.50f), new Vector3(1.42f, 0.05f, 1.24f), Quaternion.identity, hoodMat, false);
            GameObject spoilerPart = CreateBox("RearSpoilerPart", bodyShell.transform, new Vector3(0f, 0.54f, -2.06f), new Vector3(1.68f, 0.06f, 0.30f), Quaternion.identity, accentMat, false);
            GameObject leftDoorPart = CreateBox("LeftDoorPart", bodyShell.transform, new Vector3(-0.925f, 0.08f, 0.02f), new Vector3(0.06f, 0.44f, 1.32f), Quaternion.identity, doorMat, false);
            GameObject rightDoorPart = CreateBox("RightDoorPart", bodyShell.transform, new Vector3(0.925f, 0.08f, 0.02f), new Vector3(0.06f, 0.44f, 1.32f), Quaternion.identity, doorMat, false);
            GameObject tailBar = CreateBox("TailBrakeLightBar", bodyShell.transform, new Vector3(0f, 0.22f, -2.23f), new Vector3(1.56f, 0.10f, 0.05f), Quaternion.identity, brakeLightMat, false);
            Material nosFlameMat = CreateColoredMaterial("NitrousFlameMat", new Color(0.15f, 0.85f, 1.0f));
            GameObject nosFlameRoot = new GameObject("NitrousFlames");
            nosFlameRoot.layer = IgnoreRaycastLayer;
            nosFlameRoot.transform.SetParent(bodyShell.transform, false);
            CreateBox("NosFlame_L", nosFlameRoot.transform, new Vector3(-0.52f, -0.06f, -2.45f), new Vector3(0.14f, 0.14f, 0.52f), Quaternion.identity, nosFlameMat, false);
            CreateBox("NosFlame_R", nosFlameRoot.transform, new Vector3(0.52f, -0.06f, -2.45f), new Vector3(0.14f, 0.14f, 0.52f), Quaternion.identity, nosFlameMat, false);
            nosFlameRoot.SetActive(false);

            bridge.chassisVisualRoot = chassisRoot.transform;
            bridge.brakeLightRenderer = tailBar.GetComponent<Renderer>();
            bridge.nitrousFlameVisualRoot = nosFlameRoot;
            bridge.wheelFrontLeft = BuildWheelVisual("Wheel_FL", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelFrontRight = BuildWheelVisual("Wheel_FR", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelRearLeft = BuildWheelVisual("Wheel_RL", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelRearRight = BuildWheelVisual("Wheel_RR", vehicleControllerObj.transform, tireMat, rimMat);

            // Mounted Phase 2 Tactical Gadget hardware visuals (toggled by SessionCapabilities & loadout)
            Material gadgetSteelMat = CreateColoredMaterial("GadgetSteelMat", new Color(0.24f, 0.27f, 0.32f));
            Material gadgetCyanMat = CreateColoredMaterial("GadgetCyanMat", new Color(0.14f, 0.88f, 1.0f));
            GameObject mountedHarpoon = CreateBox("MountedHarpoonVisual", bodyShell.transform, new Vector3(0f, 0.84f, 0.10f), new Vector3(0.42f, 0.16f, 0.72f), Quaternion.identity, gadgetCyanMat, false);
            GameObject mountedWinch = CreateBox("MountedWinchVisual", bodyShell.transform, new Vector3(0f, -0.06f, 2.24f), new Vector3(0.56f, 0.22f, 0.26f), Quaternion.identity, gadgetSteelMat, false);
            GameObject mountedBumper = CreateBox("MountedBumperVisual", bodyShell.transform, new Vector3(0f, -0.10f, 2.34f), new Vector3(1.88f, 0.28f, 0.20f), Quaternion.identity, gadgetSteelMat, false);
            mountedBumper.SetActive(false);

            VehicleGadgetController gadgetCtrl = vehicleControllerObj.AddComponent<VehicleGadgetController>();
            gadgetCtrl.bridge = bridge;
            gadgetCtrl.chassisVisualRoot = chassisRoot.transform;
            gadgetCtrl.harpoonMountVisual = mountedHarpoon;
            gadgetCtrl.winchMountVisual = mountedWinch;
            gadgetCtrl.bumperMountVisual = mountedBumper;
            gadgetCtrl.tetherAnchors = new List<Transform>(_tetherAnchors);

            Phase2DomainSessionController domainCtrl = vehicleControllerObj.AddComponent<Phase2DomainSessionController>();
            domainCtrl.bridge = bridge;

            Phase2WorldEntitiesController worldEntities = vehicleControllerObj.AddComponent<Phase2WorldEntitiesController>();
            worldEntities.bridge = bridge;
            worldEntities.domainController = domainCtrl;

            gadgetCtrl.worldEntities = worldEntities;

            domainCtrl.worldEntities = worldEntities;
            domainCtrl.gadgetController = gadgetCtrl;

            audioCtrl.gadgetController = gadgetCtrl;
            audioCtrl.domainController = domainCtrl;

            Phase2HudOverlay phase2Hud = vehicleControllerObj.AddComponent<Phase2HudOverlay>();
            phase2Hud.bridge = bridge;
            phase2Hud.gadgetController = gadgetCtrl;
            phase2Hud.domainController = domainCtrl;

            VehicleDamageVisualController damageVisuals = vehicleControllerObj.AddComponent<VehicleDamageVisualController>();
            damageVisuals.Bind(
                () => bridge.Simulation,
                chassisRoot.transform,
                new[] { lowerBodyMf, cabinMf },
                frontBumperPart,
                hoodPart,
                spoilerPart,
                leftDoorPart,
                rightDoorPart,
                bridge.wheelFrontLeft,
                bridge.wheelFrontRight,
                bridge.wheelRearLeft,
                bridge.wheelRearRight);

            GameSessionFlowController flowCtrl = vehicleControllerObj.AddComponent<GameSessionFlowController>();
            flowCtrl.bridge = bridge;
            flowCtrl.domainController = domainCtrl;
            flowCtrl.worldEntities = worldEntities;
            flowCtrl.gadgetController = gadgetCtrl;
            flowCtrl.playerDamageVisuals = damageVisuals;
            flowCtrl.telemetryHud = hud;
            flowCtrl.phase2Hud = phase2Hud;
            phase2Hud.flowController = flowCtrl;

            VehicleRosterVisualPreset rosterVisuals = vehicleControllerObj.AddComponent<VehicleRosterVisualPreset>();
            rosterVisuals.bridge = bridge;
            rosterVisuals.bodyShell = bodyShell.transform;
            rosterVisuals.bodyPaint = bodyMat;
            rosterVisuals.hoodPaint = hoodMat;
            rosterVisuals.doorPaint = doorMat;

            WorldZoneRuntime zoneRuntime = vehicleControllerObj.AddComponent<WorldZoneRuntime>();
            zoneRuntime.bridge = bridge;
            zoneRuntime.flowController = flowCtrl;

            RosterDriveSmokeTest rosterSmoke = vehicleControllerObj.AddComponent<RosterDriveSmokeTest>();
            rosterSmoke.bridge = bridge;
            rosterSmoke.flowController = flowCtrl;
            rosterSmoke.domainController = domainCtrl;
            rosterSmoke.hudOverlay = phase2Hud;
            rosterSmoke.zoneRuntime = zoneRuntime;
            rosterSmoke.gadgetController = gadgetCtrl;
            rosterSmoke.worldEntities = worldEntities;

            bridge.Initialize(worldAdapter);
            gadgetCtrl.InitializeLoadout();
            domainCtrl.Initialize();
            return bridge;
        }

        private static Transform BuildWheelVisual(string name, Transform parent, Material tireMat, Material rimMat)
        {
            GameObject wheelRoot = new GameObject(name);
            wheelRoot.layer = IgnoreRaycastLayer;
            wheelRoot.transform.SetParent(parent, false);

            GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = "TireCylinder";
            cylinder.layer = IgnoreRaycastLayer;
            SafeDestroy(cylinder.GetComponent<Collider>());
            cylinder.transform.SetParent(wheelRoot.transform, false);
            cylinder.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            cylinder.transform.localScale = new Vector3(0.67f, 0.13f, 0.67f);
            cylinder.GetComponent<Renderer>().sharedMaterial = tireMat;

            // Spoke bar so wheel rolling rotation & lockup are clearly visible
            CreateBox("RimSpokeIndicator", wheelRoot.transform, Vector3.zero, new Vector3(0.28f, 0.46f, 0.08f), Quaternion.identity, rimMat, false);
            return wheelRoot.transform;
        }

        private static void AttachChaseCamera(VehicleSimulationBridge bridge)
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                GameObject camObj = new GameObject("Main Camera");
                camObj.tag = "MainCamera";
                cam = camObj.AddComponent<Camera>();
            }

            if (FindFirstObjectByType<AudioListener>() == null)
                cam.gameObject.AddComponent<AudioListener>();

            VehicleTrackVisualEffects vfx = bridge.GetComponent<VehicleTrackVisualEffects>();
            if (vfx != null)
                vfx.effectsCamera = cam;

            PrototypeChaseCamera chase = cam.GetComponent<PrototypeChaseCamera>();
            if (chase == null)
                chase = cam.gameObject.AddComponent<PrototypeChaseCamera>();

            chase.target = bridge.chassisVisualRoot;
            chase.bridge = bridge;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 1500f;
        }

        private static MeshFilter CreateSubdividedBox(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 size,
            int segX,
            int segY,
            int segZ,
            Material mat)
        {
            GameObject box = new GameObject(name);
            box.layer = IgnoreRaycastLayer;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPos;
            box.transform.localRotation = Quaternion.identity;
            box.transform.localScale = Vector3.one;

            MeshFilter mf = box.AddComponent<MeshFilter>();
            mf.sharedMesh = VehicleDamageVisualController.CreateSubdividedBoxMesh(size, segX, segY, segZ);

            MeshRenderer mr = box.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return mf;
        }

        private static GameObject CreateBox(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 scale,
            Quaternion localRot,
            Material mat,
            bool withCollider)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPos;
            box.transform.localRotation = localRot;
            box.transform.localScale = scale;
            box.GetComponent<Renderer>().sharedMaterial = mat;

            if (!withCollider)
            {
                box.layer = IgnoreRaycastLayer;
                SafeDestroy(box.GetComponent<Collider>());
            }

            return box;
        }

        private static void SafeDestroy(Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }

        private static Material CreateColoredMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            Material mat = new Material(shader) { name = name, color = color };
            return mat;
        }

        private static Material CreateTiledAsphaltMaterial(string name)
        {
            const int w = 256;
            const int h = 256;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "AsphaltRoadTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4
            };
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                bool dashOn = (y % 64) < 34;
                for (int x = 0; x < w; x++)
                {
                    uint hash = (uint)(x * 73856093 ^ y * 19349663) & 0xFFu;
                    byte grain = (byte)(42 + (hash % 18));
                    Color32 c = new Color32(grain, (byte)(grain + 2), (byte)(grain + 5), 255);

                    // Crisp white shoulder lines + dashed centerline for strong optical flow
                    if ((x >= 10 && x <= 14) || (x >= w - 15 && x <= w - 11))
                        c = new Color32(228, 232, 236, 255);
                    else if (dashOn && x >= (w / 2 - 3) && x <= (w / 2 + 2))
                        c = new Color32(235, 200, 65, 255);

                    px[y * w + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, false);

            Material mat = CreateColoredMaterial(name, Color.white);
            mat.mainTexture = tex;
            return mat;
        }

        private static Material CreateTiledTurfMaterial(string name)
        {
            const int s = 128;
            Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "RunoffTurfTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[s * s];
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    uint hash = (uint)(x * 83492791 ^ y * 297121507) & 0xFFu;
                    byte g = (byte)(72 + (hash % 20));
                    px[y * s + x] = new Color32((byte)(g - 18), g, (byte)(g - 24), 255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, false);

            Material mat = CreateColoredMaterial(name, Color.white);
            mat.mainTexture = tex;
            return mat;
        }
    }
}
