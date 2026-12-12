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

        private Vector3 _currentVelocity;

        private void LateUpdate()
        {
            if (target == null)
                return;

            Vector3 forwardDir = target.forward;
            if (bridge != null && bridge.Simulation != null)
            {
                Vector3 vel = bridge.Simulation.CurrentState.LinearVelocity.ToUnity();
                vel.y = 0f;
                if (vel.sqrMagnitude > 9.0f)
                    forwardDir = Vector3.Slerp(target.forward, vel.normalized, 0.55f);
            }

            Quaternion yawBasis = Quaternion.LookRotation(new Vector3(forwardDir.x, 0f, forwardDir.z).normalized, Vector3.up);
            Vector3 desiredPos = target.position + yawBasis * followOffset;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref _currentVelocity, 0.08f);

            Vector3 lookTarget = target.position + target.TransformDirection(lookOffset);
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                Quaternion.LookRotation(lookTarget - transform.position, Vector3.up),
                14f * Time.deltaTime);
        }
    }

    /// <summary>
    /// Self-bootstrapping procedural test track and visual 4-wheel RWD coupe rig for immediate Unity 6 Play-mode verification.
    /// Zero external binary mesh dependencies or fragile scene GUID wiring required.
    /// </summary>
    public sealed class PrototypeTrackBootstrap : MonoBehaviour
    {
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

        private void Awake()
        {
            BuildEnvironmentAndVehicle();
        }

        public void BuildEnvironmentAndVehicle()
        {
            if (_built)
                return;
            _built = true;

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

            Material asphaltMat = CreateColoredMaterial("AsphaltMat", new Color(0.18f, 0.19f, 0.21f));
            Material apronMat = CreateColoredMaterial("RunoffApronMat", new Color(0.24f, 0.30f, 0.22f));
            Material curbRedMat = CreateColoredMaterial("CurbRedMat", new Color(0.78f, 0.16f, 0.14f));
            Material curbWhiteMat = CreateColoredMaterial("CurbWhiteMat", new Color(0.90f, 0.90f, 0.90f));
            Material wallMat = CreateColoredMaterial("BarrierMat", new Color(0.55f, 0.57f, 0.60f));
            Material markerMat = CreateColoredMaterial("BrakeMarkerMat", new Color(0.95f, 0.72f, 0.12f));

            // Base outer runoff ground (600m x 700m, lower grip 0.65)
            GameObject runoff = CreateBox(
                "RunoffGround",
                trackRoot.transform,
                new Vector3(0f, -0.25f, 0f),
                new Vector3(520f, 0.5f, 680f),
                Quaternion.identity,
                apronMat,
                withCollider: true);
            runoff.AddComponent<UnitySurfaceGripTag>().surfaceFrictionScale = 0.65f;

            // High-grip asphalt oval/circuit loop: West straight (X=0), North sweeper, East back-straight (X=160), South hairpin
            CreateAsphaltSegment("MainDragStraight_West", trackRoot.transform, new Vector3(0f, -0.22f, 0f), new Vector3(22f, 0.5f, 440f), 0f, asphaltMat);
            CreateAsphaltSegment("BackStraight_East", trackRoot.transform, new Vector3(160f, -0.22f, 0f), new Vector3(22f, 0.5f, 440f), 0f, asphaltMat);
            CreateAsphaltSegment("NorthHighSpeedSweeper", trackRoot.transform, new Vector3(80f, -0.22f, 230f), new Vector3(182f, 0.5f, 32f), 0f, asphaltMat);
            CreateAsphaltSegment("NorthEntryDiagonal_W", trackRoot.transform, new Vector3(24f, -0.22f, 214f), new Vector3(52f, 0.5f, 24f), 32f, asphaltMat);
            CreateAsphaltSegment("NorthExitDiagonal_E", trackRoot.transform, new Vector3(136f, -0.22f, 214f), new Vector3(52f, 0.5f, 24f), -32f, asphaltMat);
            CreateAsphaltSegment("SouthTechnicalLink", trackRoot.transform, new Vector3(80f, -0.22f, -230f), new Vector3(182f, 0.5f, 28f), 0f, asphaltMat);

            // Gentle elevation crest & descent on East back-straight for suspension travel & pitch weight-transfer testing
            CreateBox("EastCrestRampUp", trackRoot.transform, new Vector3(160f, 0.35f, 45f), new Vector3(20f, 0.5f, 40f), Quaternion.Euler(-3.5f, 0f, 0f), asphaltMat, true);
            CreateBox("EastCrestPlateau", trackRoot.transform, new Vector3(160f, 0.96f, 0f), new Vector3(20f, 1.8f, 52f), Quaternion.identity, asphaltMat, true);
            CreateBox("EastCrestRampDown", trackRoot.transform, new Vector3(160f, 0.35f, -45f), new Vector3(20f, 0.5f, 40f), Quaternion.Euler(3.5f, 0f, 0f), asphaltMat, true);

            // Apex rumble curbs along main straight braking zone & corner entries
            for (int i = 0; i < 16; i++)
            {
                Material m = (i % 2 == 0) ? curbRedMat : curbWhiteMat;
                GameObject curb = CreateBox(
                    $"ApexCurb_{i}",
                    trackRoot.transform,
                    new Vector3(11.6f, 0.04f, 150f + i * 3.0f),
                    new Vector3(1.4f, 0.08f, 3.0f),
                    Quaternion.identity,
                    m,
                    withCollider: true);
                curb.AddComponent<UnitySurfaceGripTag>().surfaceFrictionScale = 0.88f;
            }

            // Distance & braking markers every 50m along the 400m main straight
            for (int z = -150; z <= 150; z += 50)
            {
                CreateBox($"MarkerL_{z}", trackRoot.transform, new Vector3(-12.5f, 1.1f, z), new Vector3(0.5f, 2.2f, 0.5f), Quaternion.identity, markerMat, false);
                CreateBox($"MarkerR_{z}", trackRoot.transform, new Vector3(12.5f, 1.1f, z), new Vector3(0.5f, 2.2f, 0.5f), Quaternion.identity, markerMat, false);
            }

            // Outer perimeter safety walls
            CreateBox("PerimeterWall_West", trackRoot.transform, new Vector3(-90f, 0.9f, 0f), new Vector3(1.5f, 1.8f, 620f), Quaternion.identity, wallMat, true);
            CreateBox("PerimeterWall_East", trackRoot.transform, new Vector3(250f, 0.9f, 0f), new Vector3(1.5f, 1.8f, 620f), Quaternion.identity, wallMat, true);
            CreateBox("PerimeterWall_North", trackRoot.transform, new Vector3(80f, 0.9f, 310f), new Vector3(340f, 1.8f, 1.5f), Quaternion.identity, wallMat, true);
            CreateBox("PerimeterWall_South", trackRoot.transform, new Vector3(80f, 0.9f, -310f), new Vector3(340f, 1.8f, 1.5f), Quaternion.identity, wallMat, true);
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
        }

        private VehicleSimulationBridge BuildPrototypeVehicleRig()
        {
            GameObject vehicleControllerObj = new GameObject("PrototypeCoupe_RS30T");
            vehicleControllerObj.transform.SetParent(transform, false);

            UnityWorldCollisionQueryAdapter worldAdapter = vehicleControllerObj.AddComponent<UnityWorldCollisionQueryAdapter>();
            VehicleSimulationBridge bridge = vehicleControllerObj.AddComponent<VehicleSimulationBridge>();
            TelemetryDebugHudAndExporter hud = vehicleControllerObj.AddComponent<TelemetryDebugHudAndExporter>();
            hud.bridge = bridge;

            Material bodyMat = CreateColoredMaterial("CoupeBodyMat", new Color(0.10f, 0.36f, 0.82f));
            Material cabinMat = CreateColoredMaterial("CoupeCabinMat", new Color(0.08f, 0.09f, 0.11f));
            Material accentMat = CreateColoredMaterial("CoupeAccentMat", new Color(0.16f, 0.16f, 0.18f));
            Material tireMat = CreateColoredMaterial("TireRubberMat", new Color(0.12f, 0.12f, 0.13f));
            Material rimMat = CreateColoredMaterial("WheelRimMat", new Color(0.82f, 0.84f, 0.88f));
            Material brakeLightMat = CreateColoredMaterial("BrakeLightMat", new Color(0.35f, 0.04f, 0.04f));

            // Chassis visual root (placed on IgnoreRaycast layer with no colliders so suspension rays never self-intersect)
            GameObject chassisRoot = new GameObject("ChassisVisual");
            chassisRoot.layer = IgnoreRaycastLayer;
            chassisRoot.transform.SetParent(vehicleControllerObj.transform, false);

            CreateBox("LowerBody", chassisRoot.transform, new Vector3(0f, 0.08f, 0f), new Vector3(1.82f, 0.56f, 4.44f), Quaternion.identity, bodyMat, false);
            CreateBox("CabinGreenhouse", chassisRoot.transform, new Vector3(0f, 0.54f, -0.18f), new Vector3(1.48f, 0.46f, 2.05f), Quaternion.identity, cabinMat, false);
            CreateBox("FrontSplitter", chassisRoot.transform, new Vector3(0f, -0.16f, 2.18f), new Vector3(1.84f, 0.08f, 0.24f), Quaternion.identity, accentMat, false);
            CreateBox("RearSpoilerDeck", chassisRoot.transform, new Vector3(0f, 0.54f, -2.06f), new Vector3(1.68f, 0.06f, 0.30f), Quaternion.identity, accentMat, false);
            GameObject tailBar = CreateBox("TailBrakeLightBar", chassisRoot.transform, new Vector3(0f, 0.22f, -2.23f), new Vector3(1.56f, 0.10f, 0.05f), Quaternion.identity, brakeLightMat, false);

            bridge.chassisVisualRoot = chassisRoot.transform;
            bridge.brakeLightRenderer = tailBar.GetComponent<Renderer>();
            bridge.wheelFrontLeft = BuildWheelVisual("Wheel_FL", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelFrontRight = BuildWheelVisual("Wheel_FR", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelRearLeft = BuildWheelVisual("Wheel_RL", vehicleControllerObj.transform, tireMat, rimMat);
            bridge.wheelRearRight = BuildWheelVisual("Wheel_RR", vehicleControllerObj.transform, tireMat, rimMat);

            bridge.Initialize(worldAdapter);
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

            PrototypeChaseCamera chase = cam.GetComponent<PrototypeChaseCamera>();
            if (chase == null)
                chase = cam.gameObject.AddComponent<PrototypeChaseCamera>();

            chase.target = bridge.chassisVisualRoot;
            chase.bridge = bridge;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 1500f;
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
    }
}
