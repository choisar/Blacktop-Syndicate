using System;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Presentation-only tire effects: pooled ribbon skidmarks (procedural meshes) and pooled tire smoke billboards.
    /// Driven purely by the simulation's wheel contact/slip state. No colliders, no ParticleSystem.
    /// </summary>
    public sealed class VehicleTrackVisualEffects : MonoBehaviour
    {
        private const int IgnoreRaycastLayer = 2;
        private const int WheelCount = 4;
        private const int QuadsPerWheel = 160;
        private const int SmokeCapacity = 80;

        private const float SkidSlipThreshold = 0.28f;
        private const float SmokeSlipThreshold = 0.38f;
        private const float SkidLift = 0.025f;
        private const float SkidHalfWidth = 0.11f;
        private const float SkidMinSegmentMeters = 0.28f;
        private const float SkidBreakDistanceMeters = 4.0f;
        private const float SmokeLifetime = 0.85f;

        public VehicleSimulationBridge bridge;
        public Camera effectsCamera;

        // ---- Skid ----
        private sealed class SkidWheel
        {
            public Mesh Mesh;
            public Vector3[] Vertices = new Vector3[QuadsPerWheel * 4];
            public Color[] Colors = new Color[QuadsPerWheel * 4];
            public int Head;
            public bool HasLastPoint;
            public bool HasLastEdge;
            public Vector3 LastPos;
            public Vector3 LastLeft;
            public Vector3 LastRight;
            public float LastAlpha;
            public bool Dirty;
        }

        private readonly SkidWheel[] _skid = new SkidWheel[WheelCount];
        private GameObject _root;
        private Material _skidMaterial;

        // ---- Smoke ----
        private struct SmokeParticle
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Age;
            public float Life;
            public float Size0;
            public float Alpha0;
            public bool Alive;
        }

        private readonly SmokeParticle[] _smoke = new SmokeParticle[SmokeCapacity];
        private readonly float[] _smokeSpawnAccumulator = new float[WheelCount];
        private int _smokeCursor;
        private Mesh _smokeMesh;
        private Vector3[] _smokeVertices;
        private Color[] _smokeColors;
        private Texture2D _smokeTexture;
        private Material _smokeMaterial;
        private Camera _cam;
        private VehicleSimulationBridge _subscribedBridge;

        private void Awake()
        {
            _root = new GameObject("BlacktopTrackVisualEffects");
            _root.layer = IgnoreRaycastLayer;

            Shader spriteShader = Shader.Find("Sprites/Default");
            _skidMaterial = new Material(spriteShader) { name = "SkidmarkMat", color = Color.white };
            _skidMaterial.renderQueue = 3000;

            for (int i = 0; i < WheelCount; i++)
            {
                SkidWheel w = new SkidWheel();
                w.Mesh = new Mesh { name = "Skidmarks_" + i };
                w.Mesh.MarkDynamic();
                int[] tris = new int[QuadsPerWheel * 6];
                for (int q = 0; q < QuadsPerWheel; q++)
                {
                    int v = q * 4, t = q * 6;
                    tris[t] = v; tris[t + 1] = v + 2; tris[t + 2] = v + 1;
                    tris[t + 3] = v + 1; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
                }
                w.Mesh.vertices = w.Vertices;
                w.Mesh.colors = w.Colors;
                w.Mesh.triangles = tris;
                w.Mesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));
                _skid[i] = w;

                GameObject go = new GameObject("Skid_" + i);
                go.layer = IgnoreRaycastLayer;
                go.transform.SetParent(_root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = w.Mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _skidMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            BuildSmoke(spriteShader);
        }

        private void BuildSmoke(Shader spriteShader)
        {
            const int size = 64;
            _smokeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "SmokeSoftRadial",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c, dy = (y - c) / c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            _smokeTexture.SetPixels32(px);
            _smokeTexture.Apply(false, true);

            _smokeMaterial = new Material(spriteShader) { name = "TireSmokeMat", mainTexture = _smokeTexture, color = Color.white };
            _smokeMaterial.renderQueue = 3100;

            _smokeVertices = new Vector3[SmokeCapacity * 4];
            _smokeColors = new Color[SmokeCapacity * 4];
            Vector2[] uvs = new Vector2[SmokeCapacity * 4];
            int[] tris = new int[SmokeCapacity * 6];
            for (int i = 0; i < SmokeCapacity; i++)
            {
                int v = i * 4, t = i * 6;
                uvs[v] = new Vector2(0, 0); uvs[v + 1] = new Vector2(1, 0);
                uvs[v + 2] = new Vector2(0, 1); uvs[v + 3] = new Vector2(1, 1);
                tris[t] = v; tris[t + 1] = v + 2; tris[t + 2] = v + 1;
                tris[t + 3] = v + 1; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            _smokeMesh = new Mesh { name = "TireSmokeBillboards" };
            _smokeMesh.MarkDynamic();
            _smokeMesh.vertices = _smokeVertices;
            _smokeMesh.colors = _smokeColors;
            _smokeMesh.uv = uvs;
            _smokeMesh.triangles = tris;
            _smokeMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));

            GameObject go = new GameObject("TireSmoke");
            go.layer = IgnoreRaycastLayer;
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _smokeMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _smokeMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private void OnEnable()
        {
            TrySubscribe();
        }

        private void OnDisable()
        {
            if (_subscribedBridge != null)
            {
                _subscribedBridge.OnVehicleReset -= ClearAll;
                _subscribedBridge = null;
            }
        }

        private void OnDestroy()
        {
            if (_root != null) Destroy(_root);
            for (int i = 0; i < WheelCount; i++)
                if (_skid[i] != null && _skid[i].Mesh != null) Destroy(_skid[i].Mesh);
            if (_smokeMesh != null) Destroy(_smokeMesh);
            if (_smokeTexture != null) Destroy(_smokeTexture);
            if (_skidMaterial != null) Destroy(_skidMaterial);
            if (_smokeMaterial != null) Destroy(_smokeMaterial);
        }

        private void TrySubscribe()
        {
            if (bridge != null && _subscribedBridge != bridge)
            {
                if (_subscribedBridge != null)
                    _subscribedBridge.OnVehicleReset -= ClearAll;
                bridge.OnVehicleReset += ClearAll;
                _subscribedBridge = bridge;
            }
        }

        /// <summary>Clears all skidmarks and smoke (called on vehicle reset).</summary>
        public void ClearAll()
        {
            for (int i = 0; i < WheelCount; i++)
            {
                SkidWheel w = _skid[i];
                if (w == null) continue;
                Array.Clear(w.Vertices, 0, w.Vertices.Length);
                Array.Clear(w.Colors, 0, w.Colors.Length);
                w.Head = 0;
                w.HasLastPoint = false;
                w.HasLastEdge = false;
                w.Dirty = true;
                _smokeSpawnAccumulator[i] = 0f;
            }
            for (int i = 0; i < SmokeCapacity; i++)
                _smoke[i].Alive = false;
        }

        private void LateUpdate()
        {
            TrySubscribe();
            if (bridge == null || bridge.Simulation == null)
                return;

            if (_cam == null)
            {
                _cam = effectsCamera != null ? effectsCamera : Camera.main;
            }

            float dt = Time.deltaTime;
            VehiclePhysicalState s = bridge.Simulation.CurrentState;

            for (int i = 0; i < WheelCount; i++)
            {
                WheelDynamicState w = GetWheel(in s, i);
                float slip = (float)w.TireSlipIntensityNormalized;
                UpdateSkid(i, in w, slip);
                UpdateSmokeSpawn(i, in w, slip, dt);
            }

            for (int i = 0; i < WheelCount; i++)
            {
                SkidWheel sw = _skid[i];
                if (sw.Dirty)
                {
                    sw.Mesh.vertices = sw.Vertices;
                    sw.Mesh.colors = sw.Colors;
                    sw.Mesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));
                    sw.Dirty = false;
                }
            }

            UpdateSmoke(dt);
        }

        private static WheelDynamicState GetWheel(in VehiclePhysicalState s, int index)
        {
            switch (index)
            {
                case 0: return s.FrontLeft;
                case 1: return s.FrontRight;
                case 2: return s.RearLeft;
                default: return s.RearRight;
            }
        }

        private void UpdateSkid(int index, in WheelDynamicState wheel, float slip)
        {
            SkidWheel sw = _skid[index];
            if (!wheel.IsGrounded || slip < SkidSlipThreshold)
            {
                sw.HasLastPoint = false;
                sw.HasLastEdge = false;
                return;
            }

            Vector3 n = wheel.ContactNormalWorld.ToUnity();
            if (n.sqrMagnitude < 0.5f) n = Vector3.up;
            Vector3 pos = wheel.ContactPointWorld.ToUnity() + n.normalized * SkidLift;
            float alpha = Mathf.Clamp01(0.20f + 0.65f * Mathf.InverseLerp(SkidSlipThreshold, 1f, slip));

            if (!sw.HasLastPoint)
            {
                sw.LastPos = pos;
                sw.LastAlpha = alpha;
                sw.HasLastPoint = true;
                sw.HasLastEdge = false;
                return;
            }

            Vector3 dir = pos - sw.LastPos;
            float dist = dir.magnitude;
            if (dist > SkidBreakDistanceMeters)
            {
                sw.LastPos = pos;
                sw.LastAlpha = alpha;
                sw.HasLastEdge = false;
                return;
            }
            if (dist < SkidMinSegmentMeters)
                return;

            dir /= dist;
            Vector3 side = Vector3.Cross(n, dir);
            if (side.sqrMagnitude < 1e-6f) return;
            side = side.normalized * SkidHalfWidth;

            Vector3 curL = pos - side, curR = pos + side;
            Vector3 prevL, prevR;
            if (sw.HasLastEdge)
            {
                prevL = sw.LastLeft; prevR = sw.LastRight;
            }
            else
            {
                prevL = sw.LastPos - side; prevR = sw.LastPos + side;
            }

            int v = sw.Head * 4;
            sw.Vertices[v] = prevL; sw.Vertices[v + 1] = prevR;
            sw.Vertices[v + 2] = curL; sw.Vertices[v + 3] = curR;
            Color c0 = new Color(0.03f, 0.03f, 0.03f, sw.LastAlpha);
            Color c1 = new Color(0.03f, 0.03f, 0.03f, alpha);
            sw.Colors[v] = c0; sw.Colors[v + 1] = c0;
            sw.Colors[v + 2] = c1; sw.Colors[v + 3] = c1;
            sw.Head = (sw.Head + 1) % QuadsPerWheel;

            sw.LastPos = pos;
            sw.LastLeft = curL;
            sw.LastRight = curR;
            sw.LastAlpha = alpha;
            sw.HasLastEdge = true;
            sw.Dirty = true;
        }

        private void UpdateSmokeSpawn(int index, in WheelDynamicState wheel, float slip, float dt)
        {
            if (!wheel.IsGrounded || slip <= SmokeSlipThreshold)
            {
                _smokeSpawnAccumulator[index] = 0f;
                return;
            }

            float rate = 14f + 42f * Mathf.InverseLerp(SmokeSlipThreshold, 1f, slip); // particles / second
            _smokeSpawnAccumulator[index] += rate * dt;
            Vector3 contact = wheel.ContactPointWorld.ToUnity();
            while (_smokeSpawnAccumulator[index] >= 1f)
            {
                _smokeSpawnAccumulator[index] -= 1f;
                ref SmokeParticle p = ref _smoke[_smokeCursor];
                _smokeCursor = (_smokeCursor + 1) % SmokeCapacity;
                p.Alive = true;
                p.Age = 0f;
                p.Life = SmokeLifetime * UnityEngine.Random.Range(0.85f, 1.1f);
                p.Position = contact + new Vector3(UnityEngine.Random.Range(-0.12f, 0.12f), 0.12f, UnityEngine.Random.Range(-0.12f, 0.12f));
                p.Velocity = new Vector3(UnityEngine.Random.Range(-0.35f, 0.35f), UnityEngine.Random.Range(0.7f, 1.3f), UnityEngine.Random.Range(-0.35f, 0.35f));
                p.Size0 = UnityEngine.Random.Range(0.35f, 0.55f);
                p.Alpha0 = 0.18f + 0.34f * slip;
            }
        }

        private void UpdateSmoke(float dt)
        {
            Vector3 right = Vector3.right, up = Vector3.up;
            if (_cam != null)
            {
                right = _cam.transform.right;
                up = _cam.transform.up;
            }

            for (int i = 0; i < SmokeCapacity; i++)
            {
                int v = i * 4;
                ref SmokeParticle p = ref _smoke[i];
                if (p.Alive)
                {
                    p.Age += dt;
                    if (p.Age >= p.Life) p.Alive = false;
                }

                if (!p.Alive)
                {
                    Vector3 z = Vector3.zero;
                    _smokeVertices[v] = z; _smokeVertices[v + 1] = z; _smokeVertices[v + 2] = z; _smokeVertices[v + 3] = z;
                    continue;
                }

                float t = p.Age / p.Life;
                p.Position += p.Velocity * dt;
                p.Velocity *= Mathf.Max(0f, 1f - 1.4f * dt);

                float half = p.Size0 * (1f + 3.2f * t) * 0.5f;
                float fadeIn = Mathf.Clamp01(t / 0.12f);
                float a = p.Alpha0 * fadeIn * (1f - t) * (1f - t);
                Color col = new Color(0.82f, 0.82f, 0.84f, a);

                Vector3 r = right * half, u = up * half;
                _smokeVertices[v] = p.Position - r - u;
                _smokeVertices[v + 1] = p.Position + r - u;
                _smokeVertices[v + 2] = p.Position - r + u;
                _smokeVertices[v + 3] = p.Position + r + u;
                _smokeColors[v] = col; _smokeColors[v + 1] = col; _smokeColors[v + 2] = col; _smokeColors[v + 3] = col;
            }

            _smokeMesh.vertices = _smokeVertices;
            _smokeMesh.colors = _smokeColors;
            _smokeMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));
        }
    }
}
