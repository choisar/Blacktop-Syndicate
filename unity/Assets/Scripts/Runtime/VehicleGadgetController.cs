using System;
using System.Collections.Generic;
using Blacktop.Core.Gadgets;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Phase 2 Unity presentation & interactive controller for tactical vehicle gadgets (PHYS-01):
    /// - Composes causal gadget mass & CG offsets via GadgetLoadoutComposer according to SessionCapabilityFlags.
    /// - Fires/releases Harpoon Tether [G] and Front Winch [H] onto scene anchor pylons via IExternalForceSource.
    /// - Renders 16-segment tension-colored catenary cables and target lock highlight marker without ParticleSystem.
    /// </summary>
    public sealed class VehicleGadgetController : MonoBehaviour
    {
        private const int CableSegments = 16;
        private const float DefaultMaxAnchorRangeMeters = 75f;
        private const float AnchorAttachmentHeightOffset = 1.55f;

        [Header("References")]
        public VehicleSimulationBridge bridge;
        public Transform chassisVisualRoot;
        public GameObject harpoonMountVisual;
        public GameObject winchMountVisual;
        public GameObject bumperMountVisual;
        public List<Transform> tetherAnchors = new List<Transform>();

        [Header("Equipped Loadout")]
        public bool equipHarpoon = true;
        public bool equipWinch = true;
        public bool equipRammingBumper = false;

        private readonly MountedGadgetSpec _harpoonSpec = PrototypeGadgetCatalog.CreatePrototypeHarpoonTether();
        private readonly MountedGadgetSpec _winchSpec = PrototypeGadgetCatalog.CreatePrototypeFrontWinch();
        private readonly MountedGadgetSpec _bumperSpec = PrototypeGadgetCatalog.CreatePrototypeRammingBumper();

        private HarpoonTetherForceSource _harpoonSource;
        private WinchPullForceSource _winchSource;
        private Transform _harpoonAnchorTransform;
        private Transform _winchAnchorTransform;

        private LineRenderer _harpoonLine;
        private LineRenderer _winchLine;
        private Material _harpoonLineMaterial;
        private Material _winchLineMaterial;
        private Transform _targetLockIndicator;
        private Material _targetLockMaterial;

        private bool _initialized;
        private bool _subscribed;
        private bool _wasHarpoonBrokenLastFrame;
        private float _harpoonSnapNoticeTimer;
        private Transform _nearestInRangeAnchor;
        private float _nearestInRangeDistance = float.PositiveInfinity;

        public bool IsTacticalAllowed =>
            bridge != null &&
            bridge.Simulation != null &&
            bridge.Simulation.SessionCapabilities.AllowTacticalGadgets;

        public bool IsHarpoonActive => _harpoonSource != null && _harpoonSource.IsActive && !_harpoonSource.IsBroken;
        public bool IsHarpoonBroken => _harpoonSource != null && _harpoonSource.IsBroken;
        public bool IsWinchActive => _winchSource != null && _winchSource.IsActive;
        public float HarpoonSnapNoticeTimer => _harpoonSnapNoticeTimer;
        public float NearestAnchorDistanceMeters => _nearestInRangeDistance;
        public bool HasTargetInRange => _nearestInRangeAnchor != null;
        public Transform NearestInRangeAnchor => _nearestInRangeAnchor;

        public double LastHarpoonRawForceNewton => _harpoonSource != null ? _harpoonSource.LastComputedRawForceNewton : 0.0;
        public double LastHarpoonTensionNewton => _harpoonSource != null ? _harpoonSource.LastAppliedTensionNewton : 0.0;
        public double HarpoonBreakForceNewton => _harpoonSpec.BreakForceNewton;
        public double HarpoonRestLengthMeters => _harpoonSource != null ? _harpoonSource.TetherRestLengthMeters : 0.0;

        public double WinchCurrentRestLengthMeters => _winchSource != null ? _winchSource.CurrentRestLengthMeters : 0.0;
        public double WinchTargetRestLengthMeters => _winchSource != null ? _winchSource.TargetRestLengthMeters : 0.0;
        public double LastWinchPullForceNewton => _winchSource != null ? _winchSource.LastAppliedPullForceNewton : 0.0;

        public LineRenderer HarpoonLineRenderer => _harpoonLine;
        public LineRenderer WinchLineRenderer => _winchLine;

        public string LastStatusMessage { get; private set; } = "Ready ([G] Harpoon, [H] Winch, [X] Release)";

        public void InitializeLoadout()
        {
            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();

            EnsureVisualHelpers();
            SubscribeBridgeEvents();
            RefreshLoadoutComposition();
            _initialized = true;
        }

        private void Start()
        {
            if (!_initialized)
                InitializeLoadout();
        }

        private void OnDestroy()
        {
            UnsubscribeBridgeEvents();
            UnregisterForceSources();

            if (_harpoonLineMaterial != null)
                Destroy(_harpoonLineMaterial);
            if (_winchLineMaterial != null)
                Destroy(_winchLineMaterial);
            if (_targetLockMaterial != null)
                Destroy(_targetLockMaterial);
        }

        private void Update()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            if (!_initialized)
                InitializeLoadout();

            if (_harpoonSnapNoticeTimer > 0f)
                _harpoonSnapNoticeTimer = Mathf.Max(0f, _harpoonSnapNoticeTimer - Time.deltaTime);

            if (_harpoonSource != null && _harpoonSource.IsBroken && !_wasHarpoonBrokenLastFrame)
            {
                _wasHarpoonBrokenLastFrame = true;
                _harpoonSnapNoticeTimer = 3.5f;
                LastStatusMessage = "HARPOON CABLE SNAPPED! (> 38,000 N)";
            }

            UpdateNearestAnchor();

            if (Input.GetKeyDown(KeyCode.G))
                FireOrReleaseHarpoon();
            if (Input.GetKeyDown(KeyCode.H))
                FireOrReleaseWinch();
            if (Input.GetKeyDown(KeyCode.X))
                ReleaseAllCables();
        }

        private void LateUpdate()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            UpdateCableVisuals();
            UpdateTargetLockIndicator();
        }

        public void ToggleEquipHarpoon()
        {
            equipHarpoon = !equipHarpoon;
            if (!equipHarpoon)
                ReleaseHarpoon();
            RefreshLoadoutComposition();
        }

        public void ToggleEquipWinch()
        {
            equipWinch = !equipWinch;
            if (!equipWinch)
                ReleaseWinch();
            RefreshLoadoutComposition();
        }

        public void ToggleEquipRammingBumper()
        {
            equipRammingBumper = !equipRammingBumper;
            RefreshLoadoutComposition();
        }

        public void RefreshLoadoutComposition()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            SessionCapabilityFlags caps = bridge.Simulation.SessionCapabilities;
            List<MountedGadgetSpec> activeSpecs = new List<MountedGadgetSpec>(3);
            if (equipHarpoon)
                activeSpecs.Add(_harpoonSpec);
            if (equipWinch)
                activeSpecs.Add(_winchSpec);
            if (equipRammingBumper)
                activeSpecs.Add(_bumperSpec);

            VehicleSetup updated = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                bridge.Simulation.Setup,
                activeSpecs,
                caps);

            bridge.ApplyLiveSetup(updated);

            bool allowed = caps.AllowTacticalGadgets;
            if (!allowed)
                ReleaseAllCables();

            if (harpoonMountVisual != null)
                harpoonMountVisual.SetActive(allowed && equipHarpoon);
            if (winchMountVisual != null)
                winchMountVisual.SetActive(allowed && equipWinch);
            if (bumperMountVisual != null)
                bumperMountVisual.SetActive(allowed && equipRammingBumper);
        }

        public bool FireOrReleaseHarpoon()
        {
            if (bridge == null || bridge.Simulation == null)
                return false;

            if (!IsTacticalAllowed)
            {
                LastStatusMessage = "Harpoon locked: COMPETITIVE mode disallows tactical gadgets.";
                return false;
            }

            if (!equipHarpoon)
            {
                LastStatusMessage = "Harpoon not equipped (enable in [F6] Gadgets).";
                return false;
            }

            if (IsHarpoonActive)
            {
                ReleaseHarpoon();
                LastStatusMessage = "Harpoon released.";
                return true;
            }

            Transform anchor = FindBestAnchor(DefaultMaxAnchorRangeMeters);
            if (anchor == null)
            {
                LastStatusMessage = $"No anchor pylon within {DefaultMaxAnchorRangeMeters:F0} m.";
                return false;
            }

            Vector3 attachWorld = GetAttachmentWorldPosition(_harpoonSpec.LocalMountOffset);
            Vector3 anchorWorld = anchor.position + Vector3.up * AnchorAttachmentHeightOffset;
            float dist = Vector3.Distance(attachWorld, anchorWorld);
            double restLen = Mathf.Clamp(dist * 0.92f, 6f, 55f);

            if (_harpoonSource == null)
            {
                _harpoonSource = new HarpoonTetherForceSource(
                    _harpoonSpec,
                    anchorWorld.ToCore(),
                    restLen,
                    isActive: true);
            }
            else
            {
                _harpoonSource.Reset(reactivate: true);
                _harpoonSource.AnchorPointWorld = anchorWorld.ToCore();
                _harpoonSource.TetherRestLengthMeters = restLen;
            }

            _harpoonAnchorTransform = anchor;
            _wasHarpoonBrokenLastFrame = false;
            _harpoonSnapNoticeTimer = 0f;
            bridge.Simulation.RegisterExternalForceSource(_harpoonSource);
            LastStatusMessage = $"Harpoon latched to {anchor.name} ({dist:F1} m, rest {restLen:F1} m).";
            return true;
        }

        public bool FireOrReleaseWinch()
        {
            if (bridge == null || bridge.Simulation == null)
                return false;

            if (!IsTacticalAllowed)
            {
                LastStatusMessage = "Winch locked: COMPETITIVE mode disallows tactical gadgets.";
                return false;
            }

            if (!equipWinch)
            {
                LastStatusMessage = "Front Winch not equipped (enable in [F6] Gadgets).";
                return false;
            }

            if (IsWinchActive)
            {
                ReleaseWinch();
                LastStatusMessage = "Winch disengaged.";
                return true;
            }

            Transform anchor = FindBestAnchor(DefaultMaxAnchorRangeMeters);
            if (anchor == null)
            {
                LastStatusMessage = $"No anchor pylon within {DefaultMaxAnchorRangeMeters:F0} m.";
                return false;
            }

            Vector3 attachWorld = GetAttachmentWorldPosition(_winchSpec.LocalMountOffset);
            Vector3 anchorWorld = anchor.position + Vector3.up * AnchorAttachmentHeightOffset;
            float dist = Vector3.Distance(attachWorld, anchorWorld);

            if (_winchSource == null)
            {
                _winchSource = new WinchPullForceSource(
                    _winchSpec,
                    anchorWorld.ToCore(),
                    targetRestLengthMeters: 3.5,
                    reelSpeedMetersPerSec: 5.5,
                    initialCableLengthMeters: dist,
                    isActive: true);
            }
            else
            {
                _winchSource.TargetAnchorWorld = anchorWorld.ToCore();
                _winchSource.TargetRestLengthMeters = 3.5;
                _winchSource.ReelSpeedMetersPerSec = 5.5;
                _winchSource.ResetCableLength(dist);
                _winchSource.IsReeling = true;
                _winchSource.IsActive = true;
            }

            _winchAnchorTransform = anchor;
            bridge.Simulation.RegisterExternalForceSource(_winchSource);
            LastStatusMessage = $"Winch reeling toward {anchor.name} ({dist:F1} m -> 3.5 m).";
            return true;
        }

        public void ReleaseHarpoon()
        {
            if (_harpoonSource != null)
            {
                _harpoonSource.IsActive = false;
                if (bridge != null && bridge.Simulation != null)
                    bridge.Simulation.UnregisterExternalForceSource(_harpoonSource);
            }
            _harpoonAnchorTransform = null;
        }

        public void ReleaseWinch()
        {
            if (_winchSource != null)
            {
                _winchSource.IsActive = false;
                if (bridge != null && bridge.Simulation != null)
                    bridge.Simulation.UnregisterExternalForceSource(_winchSource);
            }
            _winchAnchorTransform = null;
        }

        public void ReleaseAllCables()
        {
            ReleaseHarpoon();
            ReleaseWinch();
            LastStatusMessage = "All tether/winch cables released.";
        }

        public void RepairHarpoon()
        {
            if (_harpoonSource != null)
                _harpoonSource.Reset(reactivate: false);
            _wasHarpoonBrokenLastFrame = false;
            _harpoonSnapNoticeTimer = 0f;
            _harpoonAnchorTransform = null;
            LastStatusMessage = "Harpoon launcher reloaded.";
        }

        public Transform FindBestAnchor(float maxRangeMeters)
        {
            if (bridge == null || bridge.Simulation == null || tetherAnchors == null || tetherAnchors.Count == 0)
                return null;

            VehiclePhysicalState state = bridge.Simulation.CurrentState;
            Vector3 carPos = state.Position.ToUnity();
            Vector3 carForward = state.Orientation.Forward.ToUnity();
            carForward.y = 0f;
            if (carForward.sqrMagnitude > 1e-4f)
                carForward.Normalize();
            else
                carForward = Vector3.forward;

            Transform bestForward = null;
            float bestForwardDist = float.PositiveInfinity;
            Transform bestAny = null;
            float bestAnyDist = float.PositiveInfinity;

            for (int i = 0; i < tetherAnchors.Count; i++)
            {
                Transform anchor = tetherAnchors[i];
                if (anchor == null)
                    continue;

                Vector3 delta = anchor.position - carPos;
                float dist = delta.magnitude;
                if (dist > maxRangeMeters)
                    continue;

                if (dist < bestAnyDist)
                {
                    bestAnyDist = dist;
                    bestAny = anchor;
                }

                Vector3 flatDir = new Vector3(delta.x, 0f, delta.z);
                if (flatDir.sqrMagnitude > 1e-4f && Vector3.Dot(carForward, flatDir.normalized) > 0.15f)
                {
                    if (dist < bestForwardDist)
                    {
                        bestForwardDist = dist;
                        bestForward = anchor;
                    }
                }
            }

            return bestForward != null ? bestForward : bestAny;
        }

        private void UpdateNearestAnchor()
        {
            Transform best = FindBestAnchor(DefaultMaxAnchorRangeMeters);
            _nearestInRangeAnchor = best;
            if (best != null && bridge != null && bridge.Simulation != null)
                _nearestInRangeDistance = Vector3.Distance(bridge.Simulation.CurrentState.Position.ToUnity(), best.position);
            else
                _nearestInRangeDistance = float.PositiveInfinity;
        }

        private Vector3 GetAttachmentWorldPosition(Vec3 localOffset)
        {
            if (bridge != null && bridge.Simulation != null)
            {
                VehiclePhysicalState s = bridge.Simulation.CurrentState;
                Vec3 world = s.Position + s.Orientation.Rotate(localOffset);
                return world.ToUnity();
            }

            if (chassisVisualRoot != null)
                return chassisVisualRoot.TransformPoint(localOffset.ToUnity());

            return transform.position;
        }

        private void EnsureVisualHelpers()
        {
            if (_harpoonLine == null)
            {
                (_harpoonLine, _harpoonLineMaterial) = CreateCableLine("HarpoonCableLine", new Color(0.20f, 0.92f, 1.0f));
            }
            if (_winchLine == null)
            {
                (_winchLine, _winchLineMaterial) = CreateCableLine("WinchCableLine", new Color(0.25f, 0.95f, 0.55f));
            }

            if (_targetLockIndicator == null)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = "AnchorTargetLockIndicator";
                marker.layer = 2; // IgnoreRaycastLayer
                Collider col = marker.GetComponent<Collider>();
                if (col != null)
                    Destroy(col);
                marker.transform.SetParent(transform, false);
                marker.transform.localScale = new Vector3(0.55f, 0.55f, 0.55f);

                _targetLockMaterial = CreateUnlitMaterial(new Color(0.15f, 0.95f, 1.0f));
                Renderer rend = marker.GetComponent<Renderer>();
                if (rend != null)
                    rend.sharedMaterial = _targetLockMaterial;

                marker.SetActive(false);
                _targetLockIndicator = marker.transform;
            }
        }

        private (LineRenderer Line, Material Mat) CreateCableLine(string name, Color initialColor)
        {
            GameObject obj = new GameObject(name);
            obj.layer = 2; // IgnoreRaycastLayer
            obj.transform.SetParent(transform, false);

            LineRenderer lr = obj.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = CableSegments;
            lr.startWidth = 0.06f;
            lr.endWidth = 0.04f;
            lr.numCapVertices = 3;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Material mat = CreateUnlitMaterial(initialColor);
            lr.sharedMaterial = mat;
            lr.startColor = initialColor;
            lr.endColor = initialColor;
            lr.enabled = false;
            return (lr, mat);
        }

        private static Material CreateUnlitMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                shader = Shader.Find("Standard");

            Material mat = new Material(shader) { color = color };
            return mat;
        }

        private void UpdateCableVisuals()
        {
            if (_harpoonLine != null)
            {
                if (IsHarpoonActive && _harpoonAnchorTransform != null)
                {
                    Vector3 start = GetAttachmentWorldPosition(_harpoonSpec.LocalMountOffset);
                    Vector3 end = _harpoonAnchorTransform.position + Vector3.up * AnchorAttachmentHeightOffset;
                    float ratio = Mathf.Clamp01((float)(_harpoonSource.LastAppliedTensionNewton / System.Math.Max(1.0, _harpoonSpec.BreakForceNewton)));
                    Color c = ratio > 0.65f
                        ? Color.Lerp(new Color(1f, 0.85f, 0.15f), new Color(1f, 0.22f, 0.14f), (ratio - 0.65f) / 0.35f)
                        : Color.Lerp(new Color(0.18f, 0.92f, 1.0f), new Color(1f, 0.85f, 0.15f), ratio / 0.65f);
                    UpdateCatenaryLine(_harpoonLine, _harpoonLineMaterial, start, end, ratio, c);
                }
                else
                {
                    _harpoonLine.enabled = false;
                }
            }

            if (_winchLine != null)
            {
                if (IsWinchActive && _winchAnchorTransform != null)
                {
                    Vector3 start = GetAttachmentWorldPosition(_winchSpec.LocalMountOffset);
                    Vector3 end = _winchAnchorTransform.position + Vector3.up * AnchorAttachmentHeightOffset;
                    float ratio = Mathf.Clamp01((float)(_winchSource.LastAppliedPullForceNewton / System.Math.Max(1.0, _winchSpec.MaxTensionNewton)));
                    Color c = Color.Lerp(new Color(0.25f, 0.95f, 0.55f), new Color(1.0f, 0.78f, 0.18f), ratio);
                    UpdateCatenaryLine(_winchLine, _winchLineMaterial, start, end, ratio, c);
                }
                else
                {
                    _winchLine.enabled = false;
                }
            }
        }

        private static void UpdateCatenaryLine(LineRenderer lr, Material mat, Vector3 start, Vector3 end, float tensionRatio01, Color color)
        {
            lr.enabled = true;
            lr.startColor = color;
            lr.endColor = color;
            if (mat != null)
                mat.color = color;

            float dist = Vector3.Distance(start, end);
            float maxSag = (1f - Mathf.Clamp01(tensionRatio01)) * Mathf.Clamp(dist * 0.05f, 0.08f, 1.35f);

            for (int i = 0; i < CableSegments; i++)
            {
                float t = i / (float)(CableSegments - 1);
                Vector3 p = Vector3.Lerp(start, end, t);
                float sagWeight = 4f * t * (1f - t);
                p.y -= maxSag * sagWeight;
                lr.SetPosition(i, p);
            }
        }

        private void UpdateTargetLockIndicator()
        {
            if (_targetLockIndicator == null)
                return;

            Transform highlightTarget = IsHarpoonActive
                ? _harpoonAnchorTransform
                : (IsWinchActive ? _winchAnchorTransform : _nearestInRangeAnchor);

            bool shouldShow = IsTacticalAllowed && highlightTarget != null;
            if (_targetLockIndicator.gameObject.activeSelf != shouldShow)
                _targetLockIndicator.gameObject.SetActive(shouldShow);

            if (!shouldShow)
                return;

            float bob = Mathf.Sin(Time.time * 4.5f) * 0.16f;
            _targetLockIndicator.position = highlightTarget.position + Vector3.up * (3.25f + bob);
            _targetLockIndicator.rotation = Quaternion.Euler(45f, Time.time * 95f, 45f);

            if (_targetLockMaterial != null)
            {
                _targetLockMaterial.color = (IsHarpoonActive || IsWinchActive)
                    ? new Color(1.0f, 0.80f, 0.15f)
                    : new Color(0.18f, 0.94f, 1.0f);
            }
        }

        private void SubscribeBridgeEvents()
        {
            if (_subscribed || bridge == null)
                return;

            bridge.OnProfileSwitched += HandleBridgeStateChanged;
            bridge.OnSetupReset += HandleBridgeStateChanged;
            bridge.OnVehicleReset += HandleVehicleReset;
            _subscribed = true;
        }

        private void UnsubscribeBridgeEvents()
        {
            if (!_subscribed || bridge == null)
                return;

            bridge.OnProfileSwitched -= HandleBridgeStateChanged;
            bridge.OnSetupReset -= HandleBridgeStateChanged;
            bridge.OnVehicleReset -= HandleVehicleReset;
            _subscribed = false;
        }

        private void HandleBridgeStateChanged()
        {
            RefreshLoadoutComposition();
        }

        private void HandleVehicleReset()
        {
            ReleaseAllCables();
            RepairHarpoon();
            RefreshLoadoutComposition();
        }

        private void UnregisterForceSources()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            if (_harpoonSource != null)
                bridge.Simulation.UnregisterExternalForceSource(_harpoonSource);
            if (_winchSource != null)
                bridge.Simulation.UnregisterExternalForceSource(_winchSource);
        }
    }
}
