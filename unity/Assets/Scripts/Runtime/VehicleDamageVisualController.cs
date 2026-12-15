// Conceptually adapted from JustInvoke/Randomation-Vehicle-Physics (MIT License, Copyright (c) Justin Couch).
// Re-implemented as a presentation-only Unity runtime damage visual controller for Blacktop Syndicate (ARCH-01).

using System;
using System.Collections.Generic;
using Blacktop.Core.Physics;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Marker component attached to PhysX-simulated detached vehicle debris clones.
    /// </summary>
    public sealed class VehicleDebrisMarker : MonoBehaviour {}

    /// <summary>
    /// Presentation-only vehicle damage visualizer:
    /// - RVP-style radial mesh crumpling around local impact coordinates (clamped to prevent inversion).
    /// - Visual part &amp; wheel detachment spawning real PhysX Rigidbody/BoxCollider debris clones on Default layer.
    /// - Pooled billboard quad hood smoke and wreck fire emitter (zero Unity particle emitter objects).
    /// </summary>
    public sealed class VehicleDamageVisualController : MonoBehaviour
    {
        private const int DefaultLayer = 0;
        private const int IgnoreRaycastLayer = 2;
        private const string SubdividedBoxMeshName = "SubdividedBox";
        private const float ImpactCrumpleRadiusMeters = 1.35f;
        private const float MaxVertexDisplacementMeters = 0.34f;
        private const float DebrisLifetimeSeconds = 12.0f;
        private const float WheelDebrisMassKg = 22f;
        private const float BodyPartDebrisMassKg = 12f;
        private const int SmokePoolCapacity = 64;

        private sealed class DeformableMeshEntry
        {
            public MeshFilter Filter;
            public Mesh WorkingMesh;
            public bool IsClonedMesh;
            public Vector3[] OriginalVertices;
            public Vector3[] OriginalNormals;
            public Vector3[] CurrentVertices;
        }

        private sealed class DebrisEntry
        {
            public GameObject Object;
            public float Age;
        }

        private struct HoodQuadParticle
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Age;
            public float Life;
            public float Size0;
            public float SizeGrowth;
            public Color BaseColor;
            public bool IsFlame;
            public bool Alive;
        }

        private Func<VehicleSimulation> _simProvider;
        private Transform _chassisRoot;

        private readonly List<DeformableMeshEntry> _deformableMeshes = new List<DeformableMeshEntry>();
        private readonly GameObject[] _detachableObjects = new GameObject[9];
        private readonly List<DebrisEntry> _activeDebris = new List<DebrisEntry>();

        // Hood smoke & fire billboard pool
        private readonly HoodQuadParticle[] _hoodParticles = new HoodQuadParticle[SmokePoolCapacity];
        private int _hoodCursor;
        private float _smokeSpawnAcc;
        private float _flameSpawnAcc;
        private GameObject _smokeRoot;
        private Mesh _smokeMesh;
        private Vector3[] _smokeVertices;
        private Color[] _smokeColors;
        private Texture2D _smokeTexture;
        private Material _smokeMaterial;
        private Camera _cam;
        private bool _smokePoolReady;

        private int _lastImpactCounter;
        private int _lastDetachCounter;
        private int _detachedAppliedMask;

        public int DeformedVertexApplyCount { get; private set; }
        public int DetachedVisualPartCount { get; private set; }

        private void Awake()
        {
            EnsureSmokePoolInitialized();
        }

        private void OnEnable()
        {
            if (_smokeRoot != null)
                _smokeRoot.SetActive(true);
        }

        private void OnDisable()
        {
            if (_smokeRoot != null)
                _smokeRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            ClearDebris();
            ReleaseDeformableMeshes(destroyAllWorkingMeshes: true);

            if (_smokeRoot != null)
            {
                SafeDestroy(_smokeRoot);
                _smokeRoot = null;
            }
            if (_smokeMesh != null)
            {
                SafeDestroy(_smokeMesh);
                _smokeMesh = null;
            }
            if (_smokeTexture != null)
            {
                SafeDestroy(_smokeTexture);
                _smokeTexture = null;
            }
            if (_smokeMaterial != null)
            {
                SafeDestroy(_smokeMaterial);
                _smokeMaterial = null;
            }
            _smokePoolReady = false;
        }

        public static Mesh CreateSubdividedBoxMesh(Vector3 size, int segX, int segY, int segZ)
        {
            int sx = Mathf.Max(1, segX);
            int sy = Mathf.Max(1, segY);
            int sz = Mathf.Max(1, segZ);

            float hx = size.x * 0.5f;
            float hy = size.y * 0.5f;
            float hz = size.z * 0.5f;

            int vertCount =
                2 * (sx + 1) * (sy + 1) +
                2 * (sz + 1) * (sy + 1) +
                2 * (sx + 1) * (sz + 1);
            int triCount =
                2 * sx * sy * 2 +
                2 * sz * sy * 2 +
                2 * sx * sz * 2;

            Vector3[] vertices = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            Vector2[] uvs = new Vector2[vertCount];
            int[] triangles = new int[triCount * 3];

            int vOffset = 0;
            int tOffset = 0;

            // +Z Front
            AddBoxFace(
                new Vector3(hx, -hy, hz),
                new Vector3(-size.x, 0f, 0f),
                new Vector3(0f, size.y, 0f),
                Vector3.forward,
                sx, sy,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            // -Z Back
            AddBoxFace(
                new Vector3(-hx, -hy, -hz),
                new Vector3(size.x, 0f, 0f),
                new Vector3(0f, size.y, 0f),
                Vector3.back,
                sx, sy,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            // +X Right
            AddBoxFace(
                new Vector3(hx, -hy, -hz),
                new Vector3(0f, 0f, size.z),
                new Vector3(0f, size.y, 0f),
                Vector3.right,
                sz, sy,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            // -X Left
            AddBoxFace(
                new Vector3(-hx, -hy, hz),
                new Vector3(0f, 0f, -size.z),
                new Vector3(0f, size.y, 0f),
                Vector3.left,
                sz, sy,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            // +Y Top
            AddBoxFace(
                new Vector3(-hx, hy, -hz),
                new Vector3(size.x, 0f, 0f),
                new Vector3(0f, 0f, size.z),
                Vector3.up,
                sx, sz,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            // -Y Bottom
            AddBoxFace(
                new Vector3(-hx, -hy, hz),
                new Vector3(size.x, 0f, 0f),
                new Vector3(0f, 0f, -size.z),
                Vector3.down,
                sx, sz,
                vertices, normals, uvs, triangles,
                ref vOffset, ref tOffset);

            Mesh mesh = new Mesh { name = SubdividedBoxMeshName };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Bind(
            Func<VehicleSimulation> simProvider,
            Transform chassisRoot,
            MeshFilter[] deformableBodyMeshes,
            GameObject frontBumper,
            GameObject hoodPanel,
            GameObject rearSpoiler,
            GameObject leftDoor,
            GameObject rightDoor,
            Transform wheelFL,
            Transform wheelFR,
            Transform wheelRL,
            Transform wheelRR)
        {
            EnsureSmokePoolInitialized();
            ReleaseDeformableMeshes(destroyAllWorkingMeshes: false);

            _simProvider = simProvider;
            _chassisRoot = chassisRoot;

            if (deformableBodyMeshes != null)
            {
                for (int i = 0; i < deformableBodyMeshes.Length; i++)
                {
                    MeshFilter mf = deformableBodyMeshes[i];
                    if (mf == null || mf.sharedMesh == null)
                        continue;

                    Mesh srcMesh = mf.sharedMesh;
                    bool isOwnedSubdivided = srcMesh.name == SubdividedBoxMeshName;
                    Mesh workMesh = isOwnedSubdivided ? srcMesh : Instantiate(srcMesh);
                    if (!isOwnedSubdivided)
                    {
                        workMesh.name = srcMesh.name + "_Deformable";
                        mf.sharedMesh = workMesh;
                    }
                    workMesh.MarkDynamic();

                    Vector3[] origVerts = workMesh.vertices;
                    Vector3[] origNorms = workMesh.normals;
                    if (origNorms == null || origNorms.Length != origVerts.Length)
                    {
                        workMesh.RecalculateNormals();
                        origNorms = workMesh.normals;
                    }

                    Vector3[] curVerts = new Vector3[origVerts.Length];
                    Array.Copy(origVerts, curVerts, origVerts.Length);

                    _deformableMeshes.Add(new DeformableMeshEntry
                    {
                        Filter = mf,
                        WorkingMesh = workMesh,
                        IsClonedMesh = !isOwnedSubdivided,
                        OriginalVertices = origVerts,
                        OriginalNormals = origNorms,
                        CurrentVertices = curVerts
                    });
                }
            }

            _detachableObjects[(int)DetachablePartKind.FrontBumper] = frontBumper;
            _detachableObjects[(int)DetachablePartKind.Hood] = hoodPanel;
            _detachableObjects[(int)DetachablePartKind.RearSpoiler] = rearSpoiler;
            _detachableObjects[(int)DetachablePartKind.LeftDoor] = leftDoor;
            _detachableObjects[(int)DetachablePartKind.RightDoor] = rightDoor;
            _detachableObjects[(int)DetachablePartKind.WheelFL] = wheelFL != null ? wheelFL.gameObject : null;
            _detachableObjects[(int)DetachablePartKind.WheelFR] = wheelFR != null ? wheelFR.gameObject : null;
            _detachableObjects[(int)DetachablePartKind.WheelRL] = wheelRL != null ? wheelRL.gameObject : null;
            _detachableObjects[(int)DetachablePartKind.WheelRR] = wheelRR != null ? wheelRR.gameObject : null;

            ResetDamageVisuals();
        }

        public void ResetDamageVisuals()
        {
            for (int i = 0; i < _deformableMeshes.Count; i++)
            {
                DeformableMeshEntry entry = _deformableMeshes[i];
                if (entry.WorkingMesh == null)
                    continue;

                Array.Copy(entry.OriginalVertices, entry.CurrentVertices, entry.OriginalVertices.Length);
                entry.WorkingMesh.vertices = entry.CurrentVertices;
                entry.WorkingMesh.normals = entry.OriginalNormals;
                entry.WorkingMesh.RecalculateBounds();
            }

            for (int i = 0; i < _detachableObjects.Length; i++)
            {
                if (_detachableObjects[i] != null && !_detachableObjects[i].activeSelf)
                    _detachableObjects[i].SetActive(true);
            }

            ClearDebris();
            ClearHoodSmokeQuads();

            VehicleSimulation sim = _simProvider != null ? _simProvider() : null;
            if (sim != null)
            {
                VehicleDamageSnapshot dmg = sim.DamageSnapshot;
                _lastImpactCounter = dmg.ImpactEventCounter;
                _lastDetachCounter = dmg.PartDetachmentEventCounter;
            }
            else
            {
                _lastImpactCounter = 0;
                _lastDetachCounter = 0;
            }

            _detachedAppliedMask = 0;
            DeformedVertexApplyCount = 0;
            DetachedVisualPartCount = 0;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            UpdateActiveDebris(dt);

            VehicleSimulation sim = _simProvider != null ? _simProvider() : null;
            if (sim == null)
            {
                UpdateHoodSmokeQuads(dt, 0f, false);
                return;
            }

            VehicleDamageSnapshot dmg = sim.DamageSnapshot;

            // Detect full simulation reset (counters dropped back to 0) so visuals auto-restore cleanly.
            if (dmg.ImpactEventCounter < _lastImpactCounter || dmg.PartDetachmentEventCounter < _lastDetachCounter)
            {
                ResetDamageVisuals();
            }

            if (dmg.ImpactEventCounter != _lastImpactCounter)
            {
                _lastImpactCounter = dmg.ImpactEventCounter;
                ApplyImpactDeformation(in dmg);
                DeformedVertexApplyCount++;
            }

            if (dmg.PartDetachmentEventCounter != _lastDetachCounter)
            {
                _lastDetachCounter = dmg.PartDetachmentEventCounter;
                ProcessPartDetachments(in dmg, sim);
            }

            UpdateHoodSmokeQuads(dt, (float)dmg.EngineDamage, dmg.IsWrecked);
        }

        private void ApplyImpactDeformation(in VehicleDamageSnapshot dmg)
        {
            Vector3 impactChassisLocal = dmg.LastImpactLocalPoint.ToUnity();
            Vector3 impactNormalLocal = dmg.LastImpactLocalNormal.ToUnity();
            Vector3 deformDirChassis = impactNormalLocal.sqrMagnitude > 1e-4f
                ? impactNormalLocal.normalized
                : (impactChassisLocal.sqrMagnitude > 1e-4f ? -impactChassisLocal.normalized : Vector3.back);

            float impulseFactor = Mathf.Clamp01(((float)dmg.LastImpactImpulseNewtonSec - 2200f) / 18000f);
            float baseDepth = Mathf.Lerp(0.08f, 0.30f, impulseFactor);

            for (int m = 0; m < _deformableMeshes.Count; m++)
            {
                DeformableMeshEntry entry = _deformableMeshes[m];
                if (entry.WorkingMesh == null || entry.Filter == null)
                    continue;

                Transform meshTransform = entry.Filter.transform;
                bool anyMoved = false;

                for (int i = 0; i < entry.CurrentVertices.Length; i++)
                {
                    Vector3 origChassisLocal = MeshLocalToChassisLocal(meshTransform, entry.OriginalVertices[i]);
                    Vector3 curChassisLocal = MeshLocalToChassisLocal(meshTransform, entry.CurrentVertices[i]);

                    float dist = Vector3.Distance(curChassisLocal, impactChassisLocal);
                    if (dist >= ImpactCrumpleRadiusMeters)
                        continue;

                    float falloff = 1f - (dist / ImpactCrumpleRadiusMeters);
                    float weight = falloff * falloff;

                    Vector3 crinkle = DeterministicCrinkle(origChassisLocal, dmg.ImpactEventCounter) * (0.045f * weight);
                    Vector3 delta = deformDirChassis * (baseDepth * weight) + crinkle;
                    Vector3 nextChassisLocal = curChassisLocal + delta;

                    Vector3 totalOffset = nextChassisLocal - origChassisLocal;
                    float offsetMag = totalOffset.magnitude;
                    if (offsetMag > MaxVertexDisplacementMeters)
                        nextChassisLocal = origChassisLocal + totalOffset * (MaxVertexDisplacementMeters / offsetMag);

                    entry.CurrentVertices[i] = ChassisLocalToMeshLocal(meshTransform, nextChassisLocal);
                    anyMoved = true;
                }

                if (anyMoved)
                    entry.WorkingMesh.vertices = entry.CurrentVertices;

                entry.WorkingMesh.RecalculateNormals();
                entry.WorkingMesh.RecalculateBounds();
            }
        }

        private void ProcessPartDetachments(in VehicleDamageSnapshot dmg, VehicleSimulation sim)
        {
            Vector3 vehicleVelocity = sim.CurrentState.LinearVelocity.ToUnity();
            Quaternion chassisRotation = _chassisRoot != null
                ? _chassisRoot.rotation
                : sim.CurrentState.Orientation.ToUnity();

            for (int i = 0; i < _detachableObjects.Length; i++)
            {
                int bit = 1 << i;
                if ((_detachedAppliedMask & bit) != 0)
                    continue;

                DetachablePartKind kind = (DetachablePartKind)i;
                if (!dmg.IsPartDetached(kind))
                    continue;

                _detachedAppliedMask |= bit;

                GameObject partObj = _detachableObjects[i];
                if (partObj == null)
                    continue;

                SpawnPartDebris(partObj, kind, vehicleVelocity, chassisRotation);
                partObj.SetActive(false);
                DetachedVisualPartCount++;
            }
        }

        private void SpawnPartDebris(
            GameObject sourcePart,
            DetachablePartKind kind,
            Vector3 vehicleVelocity,
            Quaternion chassisRotation)
        {
            Transform srcTf = sourcePart.transform;
            GameObject clone = Instantiate(sourcePart, srcTf.position, srcTf.rotation);
            clone.name = sourcePart.name + "_Debris";
            clone.transform.localScale = srcTf.lossyScale;
            PrepareDebrisHierarchyAndStripComponents(clone);
            clone.SetActive(true);

            BoxCollider debrisCollider = clone.GetComponent<BoxCollider>();
            if (debrisCollider == null)
                debrisCollider = clone.AddComponent<BoxCollider>();
            ConfigureDebrisBoxCollider(clone, debrisCollider);

            bool isWheel =
                kind == DetachablePartKind.WheelFL ||
                kind == DetachablePartKind.WheelFR ||
                kind == DetachablePartKind.WheelRL ||
                kind == DetachablePartKind.WheelRR;

            Rigidbody debrisRb = clone.GetComponent<Rigidbody>();
            if (debrisRb == null)
                debrisRb = clone.AddComponent<Rigidbody>();
            debrisRb.mass = isWheel ? WheelDebrisMassKg : BodyPartDebrisMassKg;
            debrisRb.linearDamping = 0.05f;
            debrisRb.angularDamping = 0.15f;
            debrisRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            debrisRb.interpolation = RigidbodyInterpolation.Interpolate;

            if (clone.GetComponent<VehicleDebrisMarker>() == null)
                clone.AddComponent<VehicleDebrisMarker>();

            IgnoreParentVehicleCollisions(debrisCollider);

            Rigidbody parentRb = _chassisRoot != null
                ? _chassisRoot.GetComponentInParent<Rigidbody>()
                : GetComponent<Rigidbody>();
            Vector3 parentVelocity = parentRb != null ? parentRb.linearVelocity : vehicleVelocity;

            Vector3 localOutward = GetLocalOutwardDirection(kind);
            Vector3 worldOutward = chassisRotation * localOutward;
            Vector3 jitter = new Vector3(
                UnityEngine.Random.Range(-1.1f, 1.1f),
                UnityEngine.Random.Range(0.4f, 1.8f),
                UnityEngine.Random.Range(-1.1f, 1.1f));

            Vector3 ejectVel =
                worldOutward * UnityEngine.Random.Range(2.8f, 5.4f) +
                Vector3.up * UnityEngine.Random.Range(2.8f, 5.2f) +
                jitter;
            Vector3 randomSpin = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(3.5f, 9.5f);

            debrisRb.linearVelocity = parentVelocity + ejectVel;
            debrisRb.angularVelocity = randomSpin;

            _activeDebris.Add(new DebrisEntry
            {
                Object = clone,
                Age = 0f
            });
        }

        private void UpdateActiveDebris(float dt)
        {
            for (int i = _activeDebris.Count - 1; i >= 0; i--)
            {
                DebrisEntry d = _activeDebris[i];
                if (d.Object == null)
                {
                    _activeDebris.RemoveAt(i);
                    continue;
                }

                d.Age += dt;
                if (d.Age >= DebrisLifetimeSeconds)
                {
                    SafeDestroy(d.Object);
                    _activeDebris.RemoveAt(i);
                }
            }
        }

        private void UpdateHoodSmokeQuads(float dt, float engineDamage01, bool isWrecked)
        {
            if (!_smokePoolReady)
                return;

            if (_cam == null)
                _cam = Camera.main;

            Vector3 hoodWorldPos = ResolveHoodWorldPosition();

            if (isWrecked)
            {
                _smokeSpawnAcc += 22f * dt;
                while (_smokeSpawnAcc >= 1f)
                {
                    _smokeSpawnAcc -= 1f;
                    float shade = UnityEngine.Random.Range(0.11f, 0.20f);
                    SpawnHoodQuad(
                        hoodWorldPos + RandomJitter(0.24f, 0.08f, 0.26f),
                        new Vector3(UnityEngine.Random.Range(-0.45f, 0.45f), UnityEngine.Random.Range(1.4f, 2.5f), UnityEngine.Random.Range(-0.45f, 0.45f)),
                        UnityEngine.Random.Range(0.85f, 1.35f),
                        UnityEngine.Random.Range(0.45f, 0.72f),
                        2.6f,
                        new Color(shade, shade, shade + 0.01f, 0.76f),
                        isFlame: false);
                }

                _flameSpawnAcc += 28f * dt;
                while (_flameSpawnAcc >= 1f)
                {
                    _flameSpawnAcc -= 1f;
                    Color flameCol = Color.Lerp(
                        new Color(1.0f, 0.36f, 0.04f, 0.92f),
                        new Color(1.0f, 0.76f, 0.14f, 0.95f),
                        UnityEngine.Random.value);
                    SpawnHoodQuad(
                        hoodWorldPos + RandomJitter(0.18f, 0.06f, 0.20f),
                        new Vector3(UnityEngine.Random.Range(-0.30f, 0.30f), UnityEngine.Random.Range(1.0f, 1.9f), UnityEngine.Random.Range(-0.30f, 0.30f)),
                        UnityEngine.Random.Range(0.22f, 0.42f),
                        UnityEngine.Random.Range(0.32f, 0.54f),
                        0.45f,
                        flameCol,
                        isFlame: true);
                }
            }
            else if (engineDamage01 >= 0.45f)
            {
                _flameSpawnAcc = 0f;
                bool heavySmoke = engineDamage01 >= 0.75f;
                float rate = heavySmoke
                    ? Mathf.Lerp(16f, 26f, Mathf.InverseLerp(0.75f, 1f, engineDamage01))
                    : Mathf.Lerp(9f, 16f, Mathf.InverseLerp(0.45f, 0.75f, engineDamage01));

                _smokeSpawnAcc += rate * dt;
                while (_smokeSpawnAcc >= 1f)
                {
                    _smokeSpawnAcc -= 1f;
                    float shade = heavySmoke
                        ? UnityEngine.Random.Range(0.18f, 0.30f)
                        : UnityEngine.Random.Range(0.76f, 0.90f);
                    float alpha = heavySmoke ? 0.65f : 0.44f;

                    SpawnHoodQuad(
                        hoodWorldPos + RandomJitter(0.20f, 0.06f, 0.22f),
                        new Vector3(UnityEngine.Random.Range(-0.35f, 0.35f), UnityEngine.Random.Range(1.1f, 2.0f), UnityEngine.Random.Range(-0.35f, 0.35f)),
                        UnityEngine.Random.Range(0.75f, 1.25f),
                        UnityEngine.Random.Range(0.34f, 0.56f),
                        2.4f,
                        new Color(shade, shade, shade + 0.02f, alpha),
                        isFlame: false);
                }
            }
            else
            {
                _smokeSpawnAcc = 0f;
                _flameSpawnAcc = 0f;
            }

            Vector3 camRight = _cam != null ? _cam.transform.right : Vector3.right;
            Vector3 camUp = _cam != null ? _cam.transform.up : Vector3.up;

            for (int i = 0; i < SmokePoolCapacity; i++)
            {
                int v = i * 4;
                ref HoodQuadParticle p = ref _hoodParticles[i];
                if (p.Alive)
                {
                    p.Age += dt;
                    if (p.Age >= p.Life)
                        p.Alive = false;
                }

                if (!p.Alive)
                {
                    Vector3 zero = Vector3.zero;
                    _smokeVertices[v] = zero;
                    _smokeVertices[v + 1] = zero;
                    _smokeVertices[v + 2] = zero;
                    _smokeVertices[v + 3] = zero;
                    _smokeColors[v] = Color.clear;
                    _smokeColors[v + 1] = Color.clear;
                    _smokeColors[v + 2] = Color.clear;
                    _smokeColors[v + 3] = Color.clear;
                    continue;
                }

                float t = p.Age / p.Life;
                p.Position += p.Velocity * dt;
                p.Velocity *= Mathf.Max(0f, 1f - 1.15f * dt);

                float halfSize = p.Size0 * (1f + p.SizeGrowth * t) * 0.5f;
                if (p.IsFlame)
                {
                    float flicker = 0.80f + 0.28f * Mathf.Sin((p.Age * 36f) + i * 1.7f);
                    halfSize *= flicker * (1f - 0.35f * t);
                }

                float fadeIn = Mathf.Clamp01(t / 0.14f);
                float fadeOut = (1f - t) * (1f - t);
                Color col = p.BaseColor;
                col.a *= fadeIn * fadeOut;

                Vector3 r = camRight * halfSize;
                Vector3 u = camUp * halfSize;
                _smokeVertices[v] = p.Position - r - u;
                _smokeVertices[v + 1] = p.Position + r - u;
                _smokeVertices[v + 2] = p.Position - r + u;
                _smokeVertices[v + 3] = p.Position + r + u;
                _smokeColors[v] = col;
                _smokeColors[v + 1] = col;
                _smokeColors[v + 2] = col;
                _smokeColors[v + 3] = col;
            }

            _smokeMesh.vertices = _smokeVertices;
            _smokeMesh.colors = _smokeColors;
            _smokeMesh.bounds = new Bounds(hoodWorldPos, new Vector3(4000f, 400f, 4000f));
        }

        private void SpawnHoodQuad(
            Vector3 worldPos,
            Vector3 velocity,
            float life,
            float size0,
            float sizeGrowth,
            Color baseColor,
            bool isFlame)
        {
            ref HoodQuadParticle p = ref _hoodParticles[_hoodCursor];
            _hoodCursor = (_hoodCursor + 1) % SmokePoolCapacity;

            p.Alive = true;
            p.Age = 0f;
            p.Life = life;
            p.Position = worldPos;
            p.Velocity = velocity;
            p.Size0 = size0;
            p.SizeGrowth = sizeGrowth;
            p.BaseColor = baseColor;
            p.IsFlame = isFlame;
        }

        private Vector3 ResolveHoodWorldPosition()
        {
            GameObject hoodObj = _detachableObjects[(int)DetachablePartKind.Hood];
            if (hoodObj != null)
                return hoodObj.transform.position + hoodObj.transform.up * 0.08f;

            if (_chassisRoot != null)
                return _chassisRoot.TransformPoint(new Vector3(0f, 0.42f, 1.48f));

            return transform.TransformPoint(new Vector3(0f, 0.42f, 1.48f));
        }

        private void EnsureSmokePoolInitialized()
        {
            if (_smokePoolReady)
                return;

            const int texSize = 64;
            _smokeTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false)
            {
                name = "DamageSmokeRadialTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] pixels = new Color32[texSize * texSize];
            float center = (texSize - 1) * 0.5f;
            for (int y = 0; y < texSize; y++)
            {
                for (int x = 0; x < texSize; x++)
                {
                    float dx = (x - center) / center;
                    float dy = (y - center) / center;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    pixels[y * texSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            _smokeTexture.SetPixels32(pixels);
            _smokeTexture.Apply(false, true);

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Standard");

            _smokeMaterial = new Material(shader)
            {
                name = "DamageHoodSmokeMat",
                mainTexture = _smokeTexture,
                color = Color.white
            };
            _smokeMaterial.renderQueue = 3150;

            _smokeVertices = new Vector3[SmokePoolCapacity * 4];
            _smokeColors = new Color[SmokePoolCapacity * 4];
            Vector2[] uvs = new Vector2[SmokePoolCapacity * 4];
            int[] tris = new int[SmokePoolCapacity * 6];

            for (int i = 0; i < SmokePoolCapacity; i++)
            {
                int v = i * 4;
                int t = i * 6;
                uvs[v] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(0f, 1f);
                uvs[v + 3] = new Vector2(1f, 1f);

                tris[t] = v;
                tris[t + 1] = v + 2;
                tris[t + 2] = v + 1;
                tris[t + 3] = v + 1;
                tris[t + 4] = v + 2;
                tris[t + 5] = v + 3;
            }

            _smokeMesh = new Mesh { name = "DamageHoodSmokeBillboards" };
            _smokeMesh.MarkDynamic();
            _smokeMesh.vertices = _smokeVertices;
            _smokeMesh.colors = _smokeColors;
            _smokeMesh.uv = uvs;
            _smokeMesh.triangles = tris;
            _smokeMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));

            _smokeRoot = new GameObject("VehicleDamageHoodSmokeAndFire");
            _smokeRoot.layer = IgnoreRaycastLayer;
            _smokeRoot.AddComponent<MeshFilter>().sharedMesh = _smokeMesh;
            MeshRenderer mr = _smokeRoot.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _smokeMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            _smokePoolReady = true;
        }

        private void ClearHoodSmokeQuads()
        {
            _smokeSpawnAcc = 0f;
            _flameSpawnAcc = 0f;
            for (int i = 0; i < SmokePoolCapacity; i++)
                _hoodParticles[i].Alive = false;

            if (_smokeMesh != null && _smokeVertices != null && _smokeColors != null)
            {
                Array.Clear(_smokeVertices, 0, _smokeVertices.Length);
                Array.Clear(_smokeColors, 0, _smokeColors.Length);
                _smokeMesh.vertices = _smokeVertices;
                _smokeMesh.colors = _smokeColors;
            }
        }

        private void ClearDebris()
        {
            for (int i = 0; i < _activeDebris.Count; i++)
            {
                if (_activeDebris[i].Object != null)
                    SafeDestroy(_activeDebris[i].Object);
            }
            _activeDebris.Clear();
        }

        private void ReleaseDeformableMeshes(bool destroyAllWorkingMeshes)
        {
            HashSet<Mesh> destroyed = null;
            for (int i = 0; i < _deformableMeshes.Count; i++)
            {
                DeformableMeshEntry entry = _deformableMeshes[i];
                if (entry.WorkingMesh != null && (destroyAllWorkingMeshes || entry.IsClonedMesh))
                {
                    if (destroyed == null)
                        destroyed = new HashSet<Mesh>();
                    if (destroyed.Add(entry.WorkingMesh))
                        SafeDestroy(entry.WorkingMesh);
                }
            }
            _deformableMeshes.Clear();
        }

        private Vector3 MeshLocalToChassisLocal(Transform meshTransform, Vector3 meshLocal)
        {
            if (_chassisRoot == null || meshTransform == _chassisRoot)
                return meshLocal;
            return _chassisRoot.InverseTransformPoint(meshTransform.TransformPoint(meshLocal));
        }

        private Vector3 ChassisLocalToMeshLocal(Transform meshTransform, Vector3 chassisLocal)
        {
            if (_chassisRoot == null || meshTransform == _chassisRoot)
                return chassisLocal;
            return meshTransform.InverseTransformPoint(_chassisRoot.TransformPoint(chassisLocal));
        }

        private static Vector3 DeterministicCrinkle(Vector3 origChassisLocal, int impactCounter)
        {
            int qx = Mathf.RoundToInt(origChassisLocal.x * 1000f);
            int qy = Mathf.RoundToInt(origChassisLocal.y * 1000f);
            int qz = Mathf.RoundToInt(origChassisLocal.z * 1000f);
            uint h = (uint)(qx * 73856093 ^ qy * 19349663 ^ qz * 83492791 ^ impactCounter * unchecked((int)2654435761u));
            float nx = ((h & 0xFFu) / 255f - 0.5f) * 2f;
            float ny = (((h >> 8) & 0xFFu) / 255f - 0.5f) * 2f;
            float nz = (((h >> 16) & 0xFFu) / 255f - 0.5f) * 2f;
            return new Vector3(nx, ny, nz);
        }

        private static Vector3 GetLocalOutwardDirection(DetachablePartKind kind)
        {
            switch (kind)
            {
                case DetachablePartKind.FrontBumper: return new Vector3(0f, 0.35f, 1.0f).normalized;
                case DetachablePartKind.Hood: return new Vector3(0f, 1.0f, 0.35f).normalized;
                case DetachablePartKind.RearSpoiler: return new Vector3(0f, 0.55f, -1.0f).normalized;
                case DetachablePartKind.LeftDoor: return new Vector3(-1.0f, 0.35f, 0f).normalized;
                case DetachablePartKind.RightDoor: return new Vector3(1.0f, 0.35f, 0f).normalized;
                case DetachablePartKind.WheelFL: return new Vector3(-1.0f, 0.4f, 0.35f).normalized;
                case DetachablePartKind.WheelFR: return new Vector3(1.0f, 0.4f, 0.35f).normalized;
                case DetachablePartKind.WheelRL: return new Vector3(-1.0f, 0.4f, -0.35f).normalized;
                case DetachablePartKind.WheelRR: return new Vector3(1.0f, 0.4f, -0.35f).normalized;
                default: return Vector3.up;
            }
        }

        private void IgnoreParentVehicleCollisions(Collider debrisCollider)
        {
            if (debrisCollider == null)
                return;

            if (_chassisRoot != null)
            {
                IgnoreColliders(_chassisRoot.GetComponentsInChildren<Collider>(true), debrisCollider);
                Rigidbody parentRb = _chassisRoot.GetComponentInParent<Rigidbody>();
                if (parentRb != null && parentRb.transform != _chassisRoot)
                    IgnoreColliders(parentRb.GetComponentsInChildren<Collider>(true), debrisCollider);
            }

            IgnoreColliders(GetComponents<Collider>(), debrisCollider);
        }

        private static void IgnoreColliders(Collider[] candidates, Collider debrisCollider)
        {
            if (candidates == null)
                return;

            for (int i = 0; i < candidates.Length; i++)
            {
                Collider col = candidates[i];
                if (col != null && col != debrisCollider && col.enabled && col.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(debrisCollider, col, true);
            }
        }

        private static void ConfigureDebrisBoxCollider(GameObject clone, BoxCollider boxCollider)
        {
            Transform rootTf = clone.transform;
            MeshFilter[] meshFilters = clone.GetComponentsInChildren<MeshFilter>(true);
            bool hasBounds = false;
            Bounds localBounds = default;

            for (int i = 0; i < meshFilters.Length; i++)
            {
                MeshFilter mf = meshFilters[i];
                if (mf == null || mf.sharedMesh == null)
                    continue;

                EncapsulateLocalBounds(rootTf, mf.transform, mf.sharedMesh.bounds, ref hasBounds, ref localBounds);
            }

            if (!hasBounds)
            {
                Renderer[] renderers = clone.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null)
                        continue;

                    EncapsulateLocalBounds(rootTf, r.transform, r.localBounds, ref hasBounds, ref localBounds);
                }
            }

            if (!hasBounds)
            {
                boxCollider.center = Vector3.zero;
                boxCollider.size = new Vector3(0.4f, 0.3f, 0.4f);
                return;
            }

            Vector3 lossy = rootTf.lossyScale;
            Vector3 minLocalSize = new Vector3(
                0.04f / Mathf.Max(Mathf.Abs(lossy.x), 0.001f),
                0.04f / Mathf.Max(Mathf.Abs(lossy.y), 0.001f),
                0.04f / Mathf.Max(Mathf.Abs(lossy.z), 0.001f));

            Vector3 size = localBounds.size;
            size.x = Mathf.Max(size.x, minLocalSize.x);
            size.y = Mathf.Max(size.y, minLocalSize.y);
            size.z = Mathf.Max(size.z, minLocalSize.z);

            boxCollider.center = localBounds.center;
            boxCollider.size = size;
        }

        private static void EncapsulateLocalBounds(
            Transform rootTf,
            Transform sourceTf,
            Bounds sourceLocalBounds,
            ref bool hasBounds,
            ref Bounds targetLocalBounds)
        {
            Vector3 c = sourceLocalBounds.center;
            Vector3 e = sourceLocalBounds.extents;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 cornerSource = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                        Vector3 cornerWorld = sourceTf.TransformPoint(cornerSource);
                        Vector3 cornerLocal = rootTf.InverseTransformPoint(cornerWorld);
                        if (!hasBounds)
                        {
                            targetLocalBounds = new Bounds(cornerLocal, Vector3.zero);
                            hasBounds = true;
                        }
                        else
                        {
                            targetLocalBounds.Encapsulate(cornerLocal);
                        }
                    }
                }
            }
        }

        private static void PrepareDebrisHierarchyAndStripComponents(GameObject root)
        {
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
                transforms[i].gameObject.layer = DefaultLayer;

            Joint[] joints = root.GetComponentsInChildren<Joint>(true);
            for (int i = 0; i < joints.Length; i++)
                SafeDestroy(joints[i]);

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
                SafeDestroy(colliders[i]);

            Rigidbody[] bodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++)
                SafeDestroy(bodies[i]);
        }

        private static Vector3 RandomJitter(float rx, float ry, float rz) =>
            new Vector3(
                UnityEngine.Random.Range(-rx, rx),
                UnityEngine.Random.Range(-ry, ry),
                UnityEngine.Random.Range(-rz, rz));

        private static void AddBoxFace(
            Vector3 origin,
            Vector3 rightVec,
            Vector3 upVec,
            Vector3 normal,
            int uSegs,
            int vSegs,
            Vector3[] vertices,
            Vector3[] normals,
            Vector2[] uvs,
            int[] triangles,
            ref int vOffset,
            ref int tOffset)
        {
            int baseVert = vOffset;
            int rowStride = uSegs + 1;

            for (int iv = 0; iv <= vSegs; iv++)
            {
                float v = (float)iv / vSegs;
                for (int iu = 0; iu <= uSegs; iu++)
                {
                    float u = (float)iu / uSegs;
                    vertices[vOffset] = origin + rightVec * u + upVec * v;
                    normals[vOffset] = normal;
                    uvs[vOffset] = new Vector2(u, v);
                    vOffset++;
                }
            }

            for (int iv = 0; iv < vSegs; iv++)
            {
                for (int iu = 0; iu < uSegs; iu++)
                {
                    int v00 = baseVert + iv * rowStride + iu;
                    int v10 = v00 + 1;
                    int v01 = v00 + rowStride;
                    int v11 = v01 + 1;

                    triangles[tOffset++] = v00;
                    triangles[tOffset++] = v01;
                    triangles[tOffset++] = v11;

                    triangles[tOffset++] = v00;
                    triangles[tOffset++] = v11;
                    triangles[tOffset++] = v10;
                }
            }
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }
    }
}
