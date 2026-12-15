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
    /// Phase 2 Unity presentation &amp; interactive controller for tactical vehicle gadgets (PHYS-01):
    /// - Composes causal gadget mass &amp; CG offsets via GadgetLoadoutComposer according to SessionCapabilityFlags
    ///   and syncs Rigidbody mass/CoM via UnityPhysxVehicleController.
    /// - Fires/releases Harpoon Tether [G] and Front Winch [H] onto AI Rigidbodies or static anchor pylons
    ///   using real Unity PhysX SpringJoints.
    /// - Renders 16-segment tension-colored catenary cables and target lock highlight marker without ParticleSystem.
    /// </summary>
    public sealed class VehicleGadgetController : MonoBehaviour
    {
        private const int IgnoreRaycastLayer = 2;
        private const int CableSegments = 16;
        private const int SmokeQuadCapacity = 64;
        private const float DefaultMaxAnchorRangeMeters = 75f;
        private const float AnchorAttachmentHeightOffset = 1.55f;
        private const float SmokeLifetimeSeconds = 1.15f;

        private const float HarpoonSpringNPerM = 4500f;
        private const float HarpoonDamperNSecPerM = 1500f;
        private const float HarpoonBreakForceN = 38000f;

        private const float WinchSpringNPerM = 18000f;
        private const float WinchDamperNSecPerM = 2200f;
        private const float WinchBreakForceN = 32000f;
        private const float WinchTargetRestLengthMetersConst = 3.5f;
        private const float WinchReelSpeedMetersPerSec = 5.5f;

        private struct SmokeQuadParticle
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Age;
            public float Life;
            public float Size0;
            public float Alpha0;
            public bool Alive;
        }

        [Header("References")]
        public VehicleSimulationBridge bridge;
        public Phase2WorldEntitiesController worldEntities;
        public Transform chassisVisualRoot;
        public GameObject harpoonMountVisual;
        public GameObject winchMountVisual;
        public GameObject bumperMountVisual;
        public List<Transform> tetherAnchors = new List<Transform>();

        [Header("Equipped Loadout")]
        public bool equipHarpoon = true;
        public bool equipWinch = true;
        public bool equipRammingBumper = false;
        public bool equipEmpEmitter = true;
        public bool equipSmokeDispenser = true;

        private readonly MountedGadgetSpec _harpoonSpec = PrototypeGadgetCatalog.CreatePrototypeHarpoonTether();
        private readonly MountedGadgetSpec _winchSpec = PrototypeGadgetCatalog.CreatePrototypeFrontWinch();
        private readonly MountedGadgetSpec _bumperSpec = PrototypeGadgetCatalog.CreatePrototypeRammingBumper();
        private readonly MountedGadgetSpec _empSpec = PrototypeGadgetCatalog.CreatePrototypeEmpEmitter();
        private readonly MountedGadgetSpec _smokeSpec = PrototypeGadgetCatalog.CreatePrototypeSmokeDispenser();

        private readonly EmpEmitterController _empController = new EmpEmitterController();
        private readonly SmokeDispenserController _smokeController = new SmokeDispenserController();

        private SpringJoint _harpoonJoint;
        private SpringJoint _winchJoint;
        private Rigidbody _harpoonTargetBody;
        private Rigidbody _winchTargetBody;
        private Transform _harpoonTargetTransform;
        private Transform _winchTargetTransform;
        private Vector3 _harpoonStaticAnchorWorld;
        private Vector3 _winchStaticAnchorWorld;
        private string _harpoonTargetLabel = string.Empty;
        private string _winchTargetLabel = string.Empty;
        private bool _harpoonIsV2V;
        private bool _winchIsV2V;
        private bool _harpoonWasLatched;
        private bool _winchWasLatched;
        private bool _harpoonBroken;

        private LineRenderer _harpoonLine;
        private LineRenderer _winchLine;
        private Material _harpoonLineMaterial;
        private Material _winchLineMaterial;
        private Transform _targetLockIndicator;
        private Material _targetLockMaterial;

        // Translucent EMP pulse ring (non-colliding, zero ParticleSystem)
        private GameObject _empRingObject;
        private Mesh _empRingMesh;
        private Material _empRingMaterial;
        private Vector3 _empOriginWorld;

        // Pooled rear-diffuser smoke billboard quads (zero ParticleSystem)
        private readonly SmokeQuadParticle[] _smokeQuads = new SmokeQuadParticle[SmokeQuadCapacity];
        private int _smokeCursor;
        private float _smokeSpawnAccum;
        private bool _smokeMeshHasLiveOrDirty;
        private GameObject _smokeRootObject;
        private Mesh _smokeMesh;
        private Texture2D _smokeTexture;
        private Material _smokeMaterial;
        private Vector3[] _smokeVertices;
        private Color[] _smokeColors;

        private bool _initialized;
        private bool _subscribed;
        private float _harpoonSnapNoticeTimer;
        private Transform _nearestInRangeAnchor;
        private float _nearestInRangeDistance = float.PositiveInfinity;

        public bool IsTacticalAllowed =>
            bridge != null &&
            bridge.Simulation != null &&
            bridge.Simulation.SessionCapabilities.AllowTacticalGadgets;

        public bool IsV2VTetherAttached =>
            (IsHarpoonActive && _harpoonIsV2V) ||
            (IsWinchActive && _winchIsV2V);

        public string ActiveV2VTargetLabel =>
            (IsHarpoonActive && _harpoonIsV2V)
                ? _harpoonTargetLabel
                : ((IsWinchActive && _winchIsV2V) ? _winchTargetLabel : string.Empty);

        public double EmpCooldownRemainingSeconds => _empController.CooldownRemainingSeconds;
        public double SmokeCooldownRemainingSeconds => _smokeController.CooldownRemainingSeconds;
        public bool IsSmokeActive => _smokeController.IsSmokeActive;
        public float HarpoonTensionNormalized { get; private set; }

        public bool IsHarpoonActive => _harpoonJoint != null && !_harpoonBroken;
        public bool IsHarpoonBroken => _harpoonBroken;
        public bool IsWinchActive => _winchJoint != null;

        public float HarpoonSnapNoticeTimer => _harpoonSnapNoticeTimer;
        public float NearestAnchorDistanceMeters => _nearestInRangeDistance;
        public bool HasTargetInRange => _nearestInRangeAnchor != null;
        public Transform NearestInRangeAnchor => _nearestInRangeAnchor;

        public double LastHarpoonRawForceNewton =>
            _harpoonJoint != null ? _harpoonJoint.currentForce.magnitude : 0.0;

        public double LastHarpoonTensionNewton =>
            _harpoonJoint != null ? _harpoonJoint.currentForce.magnitude : 0.0;

        public double HarpoonBreakForceNewton => _harpoonSpec.BreakForceNewton;

        public double HarpoonRestLengthMeters =>
            _harpoonJoint != null ? _harpoonJoint.maxDistance : 0.0;

        public double WinchCurrentRestLengthMeters =>
            _winchJoint != null ? _winchJoint.maxDistance : 0.0;

        public double WinchTargetRestLengthMeters =>
            IsWinchActive ? WinchTargetRestLengthMetersConst : 0.0;

        public double LastWinchPullForceNewton =>
            _winchJoint != null ? _winchJoint.currentForce.magnitude : 0.0;

        public LineRenderer HarpoonLineRenderer => _harpoonLine;
        public LineRenderer WinchLineRenderer => _winchLine;

        public string LastStatusMessage { get; private set; } = "Ready ([G] Harpoon, [H] Winch, [V] EMP, [B] Smoke, [X] Release)";

        public void InitializeLoadout()
        {
            if (bridge == null)
                bridge = GetComponent<VehicleSimulationBridge>();
            if (worldEntities == null)
                worldEntities = GetComponent<Phase2WorldEntitiesController>();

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
            ReleaseHarpoon();
            ReleaseWinch();

            if (_harpoonLineMaterial != null)
                Destroy(_harpoonLineMaterial);
            if (_winchLineMaterial != null)
                Destroy(_winchLineMaterial);
            if (_targetLockMaterial != null)
                Destroy(_targetLockMaterial);
            if (_empRingMesh != null)
                Destroy(_empRingMesh);
            if (_empRingMaterial != null)
                Destroy(_empRingMaterial);
            if (_empRingObject != null)
                Destroy(_empRingObject);
            if (_smokeMesh != null)
                Destroy(_smokeMesh);
            if (_smokeTexture != null)
                Destroy(_smokeTexture);
            if (_smokeMaterial != null)
                Destroy(_smokeMaterial);
            if (_smokeRootObject != null)
                Destroy(_smokeRootObject);
        }

        private void FixedUpdate()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            if (_winchJoint != null)
            {
                if (bridge.VehicleRigidbody != null)
                    bridge.VehicleRigidbody.WakeUp();
                if (_winchTargetBody != null)
                    _winchTargetBody.WakeUp();

                _winchJoint.maxDistance = Mathf.MoveTowards(
                    _winchJoint.maxDistance,
                    WinchTargetRestLengthMetersConst,
                    WinchReelSpeedMetersPerSec * Time.fixedDeltaTime);
            }
        }

        private void Update()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            if (!_initialized)
                InitializeLoadout();

            float dt = Time.deltaTime;
            _empController.Tick(dt);
            _smokeController.Tick(dt);

            if (_harpoonSnapNoticeTimer > 0f)
                _harpoonSnapNoticeTimer = Mathf.Max(0f, _harpoonSnapNoticeTimer - dt);

            if (_harpoonWasLatched && _harpoonIsV2V &&
                (_harpoonTargetTransform == null || !_harpoonTargetTransform.gameObject.activeInHierarchy || _harpoonTargetBody == null))
            {
                ReleaseHarpoon();
            }
            else if (_harpoonWasLatched && _harpoonJoint == null)
            {
                bool wasV2V = _harpoonIsV2V;
                string snappedLabel = _harpoonTargetLabel;
                _harpoonWasLatched = false;
                _harpoonBroken = true;
                _harpoonSnapNoticeTimer = 3.5f;
                ClearHarpoonTargetMetadata();
                LastStatusMessage = wasV2V && !string.IsNullOrEmpty(snappedLabel)
                    ? $"V2V TETHER SNAPPED on {snappedLabel}! (> {HarpoonBreakForceN:F0} N)"
                    : "HARPOON CABLE SNAPPED! (> 38,000 N)";
            }

            if (_winchWasLatched && _winchIsV2V &&
                (_winchTargetTransform == null || !_winchTargetTransform.gameObject.activeInHierarchy || _winchTargetBody == null))
            {
                ReleaseWinch();
            }
            else if (_winchWasLatched && _winchJoint == null)
            {
                _winchWasLatched = false;
                ClearWinchTargetMetadata();
                LastStatusMessage = "WINCH CABLE SNAPPED! (> 32,000 N)";
            }

            HarpoonTensionNormalized = IsHarpoonActive
                ? Mathf.Clamp01((float)(LastHarpoonTensionNewton / Math.Max(1.0, _harpoonSpec.BreakForceNewton)))
                : 0f;

            UpdateNearestAnchor();

            if (Input.GetKeyDown(KeyCode.G))
                FireOrReleaseHarpoon();
            if (Input.GetKeyDown(KeyCode.H))
                FireOrReleaseWinch();
            if (Input.GetKeyDown(KeyCode.V))
                TriggerEmpPulse();
            if (Input.GetKeyDown(KeyCode.B))
                TriggerSmokeScreen();
            if (Input.GetKeyDown(KeyCode.X))
                ReleaseAllCables();
        }

        private void LateUpdate()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            UpdateCableVisuals();
            UpdateTargetLockIndicator();
            UpdateEmpPulseVisual();
            UpdateSmokeScreenVisuals(Time.deltaTime);
        }

        public IReadOnlyList<MountedGadgetSpec> GetActiveMountedSpecsSnapshot()
        {
            List<MountedGadgetSpec> activeSpecs = new List<MountedGadgetSpec>(5);
            if (equipHarpoon)
                activeSpecs.Add(_harpoonSpec);
            if (equipWinch)
                activeSpecs.Add(_winchSpec);
            if (equipRammingBumper)
                activeSpecs.Add(_bumperSpec);
            if (equipEmpEmitter)
                activeSpecs.Add(_empSpec);
            if (equipSmokeDispenser)
                activeSpecs.Add(_smokeSpec);
            return activeSpecs;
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

        public void ToggleEquipEmpEmitter()
        {
            equipEmpEmitter = !equipEmpEmitter;
            RefreshLoadoutComposition();
        }

        public void ToggleEquipSmokeDispenser()
        {
            equipSmokeDispenser = !equipSmokeDispenser;
            RefreshLoadoutComposition();
        }

        public void RefreshLoadoutComposition()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            SessionCapabilityFlags caps = bridge.Simulation.SessionCapabilities;
            IReadOnlyList<MountedGadgetSpec> activeSpecs = GetActiveMountedSpecsSnapshot();

            VehicleSetup updated = GadgetLoadoutComposer.ApplyLoadoutToSetup(
                bridge.Simulation.Setup,
                activeSpecs,
                caps);

            bridge.ApplyLiveSetup(updated);
            bridge.PhysxVehicle?.SyncMassPropertiesFromSetup();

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

        public bool TriggerEmpPulse()
        {
            if (bridge == null || bridge.Simulation == null)
                return false;

            if (!IsTacticalAllowed)
            {
                LastStatusMessage = "EMP locked: COMPETITIVE mode disallows tactical gadgets.";
                return false;
            }

            if (!equipEmpEmitter)
            {
                LastStatusMessage = "EMP Emitter not equipped.";
                return false;
            }

            if (!_empController.TryTrigger(bridge.Simulation.SessionCapabilities, equipEmpEmitter))
            {
                LastStatusMessage = $"EMP recharging ({_empController.CooldownRemainingSeconds:F1} s).";
                return false;
            }

            EnsureVisualHelpers();
            Vector3 origin = GetAttachmentWorldPosition(_empSpec.LocalMountOffset);
            _empOriginWorld = origin;

            int affected = worldEntities != null
                ? worldEntities.ApplyEmpPulseAt(
                    origin,
                    (float)EmpEmitterController.DefaultEffectiveRadiusMeters,
                    EmpEmitterController.DefaultDisruptionDurationSeconds)
                : 0;

            UpdateEmpPulseVisual();
            LastStatusMessage = $"EMP Pulse discharged ({affected} target(s) disrupted for {EmpEmitterController.DefaultDisruptionDurationSeconds:F1} s).";
            return true;
        }

        public bool TriggerSmokeScreen()
        {
            if (bridge == null || bridge.Simulation == null)
                return false;

            if (!IsTacticalAllowed)
            {
                LastStatusMessage = "Smoke Screen locked: COMPETITIVE mode disallows tactical gadgets.";
                return false;
            }

            if (!equipSmokeDispenser)
            {
                LastStatusMessage = "Smoke Dispenser not equipped.";
                return false;
            }

            if (!_smokeController.TryTrigger(bridge.Simulation.SessionCapabilities, equipSmokeDispenser))
            {
                LastStatusMessage = $"Smoke Dispenser recharging ({_smokeController.CooldownRemainingSeconds:F1} s).";
                return false;
            }

            EnsureVisualHelpers();
            SpawnSmokeQuadBurst(6);
            UpdateSmokeScreenVisuals(0f);
            LastStatusMessage = $"Smoke Screen deployed ({SmokeDispenserController.DefaultSmokeDurationSeconds:F0} s).";
            return true;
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

            if (bridge.VehicleRigidbody == null)
            {
                LastStatusMessage = "Vehicle Rigidbody not ready.";
                return false;
            }

            Vector3 fromWorldPos = GetVehicleWorldPosition();
            Vector3 forwardWorld = GetVehicleWorldForward();
            if (worldEntities != null && worldEntities.TryFindNearestAiRigidbody(
                fromWorldPos,
                forwardWorld,
                DefaultMaxAnchorRangeMeters,
                out Rigidbody targetBody,
                out VehicleSimulation _,
                out Transform targetTransform,
                out string targetLabel) &&
                targetBody != null &&
                targetBody != bridge.VehicleRigidbody)
            {
                ReleaseHarpoon();

                Vector3 attachWorld = GetAttachmentWorldPosition(_harpoonSpec.LocalMountOffset);
                Vector3 targetWorld = targetBody.transform.position;
                float v2vDist = Vector3.Distance(attachWorld, targetWorld);
                float v2vRestLen = Mathf.Clamp(v2vDist * 0.92f, 5f, 55f);

                _harpoonJoint = CreateSpringJoint(
                    bridge.VehicleRigidbody,
                    _harpoonSpec.LocalMountOffset.ToUnity(),
                    targetBody,
                    Vector3.zero,
                    v2vRestLen,
                    HarpoonSpringNPerM,
                    HarpoonDamperNSecPerM,
                    HarpoonBreakForceN);

                _harpoonTargetBody = targetBody;
                _harpoonTargetTransform = targetTransform != null ? targetTransform : targetBody.transform;
                _harpoonStaticAnchorWorld = Vector3.zero;
                _harpoonTargetLabel = targetLabel ?? string.Empty;
                _harpoonIsV2V = true;
                _harpoonWasLatched = true;
                _harpoonBroken = false;
                _harpoonSnapNoticeTimer = 0f;
                LastStatusMessage = $"Harpoon V2V latched to {_harpoonTargetLabel} ({v2vDist:F1} m, rest {v2vRestLen:F1} m).";
                return true;
            }

            Transform anchor = FindBestAnchor(DefaultMaxAnchorRangeMeters);
            if (anchor == null)
            {
                LastStatusMessage = $"No target vehicle or anchor pylon within {DefaultMaxAnchorRangeMeters:F0} m.";
                return false;
            }

            ReleaseHarpoon();

            Vector3 staticAttachWorld = GetAttachmentWorldPosition(_harpoonSpec.LocalMountOffset);
            Vector3 anchorWorldPos = anchor.position + Vector3.up * AnchorAttachmentHeightOffset;
            float dist = Vector3.Distance(staticAttachWorld, anchorWorldPos);
            float restLen = Mathf.Clamp(dist * 0.92f, 6f, 55f);

            _harpoonJoint = CreateSpringJoint(
                bridge.VehicleRigidbody,
                _harpoonSpec.LocalMountOffset.ToUnity(),
                null,
                anchorWorldPos,
                restLen,
                HarpoonSpringNPerM,
                HarpoonDamperNSecPerM,
                HarpoonBreakForceN);

            _harpoonTargetBody = null;
            _harpoonTargetTransform = anchor;
            _harpoonStaticAnchorWorld = anchorWorldPos;
            _harpoonTargetLabel = anchor.name;
            _harpoonIsV2V = false;
            _harpoonWasLatched = true;
            _harpoonBroken = false;
            _harpoonSnapNoticeTimer = 0f;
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

            if (bridge.VehicleRigidbody == null)
            {
                LastStatusMessage = "Vehicle Rigidbody not ready.";
                return false;
            }

            Vector3 fromWorldPos = GetVehicleWorldPosition();
            Vector3 forwardWorld = GetVehicleWorldForward();
            if (worldEntities != null && worldEntities.TryFindNearestAiRigidbody(
                fromWorldPos,
                forwardWorld,
                DefaultMaxAnchorRangeMeters,
                out Rigidbody targetBody,
                out VehicleSimulation _,
                out Transform targetTransform,
                out string targetLabel) &&
                targetBody != null &&
                targetBody != bridge.VehicleRigidbody)
            {
                ReleaseWinch();

                Vector3 attachWorld = GetAttachmentWorldPosition(_winchSpec.LocalMountOffset);
                Vector3 targetWorld = targetBody.transform.position;
                float dist = Vector3.Distance(attachWorld, targetWorld);

                _winchJoint = CreateSpringJoint(
                    bridge.VehicleRigidbody,
                    _winchSpec.LocalMountOffset.ToUnity(),
                    targetBody,
                    Vector3.zero,
                    dist,
                    WinchSpringNPerM,
                    WinchDamperNSecPerM,
                    WinchBreakForceN);

                _winchTargetBody = targetBody;
                _winchTargetTransform = targetTransform != null ? targetTransform : targetBody.transform;
                _winchStaticAnchorWorld = Vector3.zero;
                _winchTargetLabel = targetLabel ?? string.Empty;
                _winchIsV2V = true;
                _winchWasLatched = true;
                LastStatusMessage = $"Winch V2V reeling toward {_winchTargetLabel} ({dist:F1} m -> {WinchTargetRestLengthMetersConst:F1} m).";
                return true;
            }

            Transform anchor = FindBestAnchor(DefaultMaxAnchorRangeMeters);
            if (anchor == null)
            {
                LastStatusMessage = $"No target vehicle or anchor pylon within {DefaultMaxAnchorRangeMeters:F0} m.";
                return false;
            }

            ReleaseWinch();

            Vector3 staticAttachWorld = GetAttachmentWorldPosition(_winchSpec.LocalMountOffset);
            Vector3 anchorWorldPos = anchor.position + Vector3.up * AnchorAttachmentHeightOffset;
            float staticDist = Vector3.Distance(staticAttachWorld, anchorWorldPos);

            _winchJoint = CreateSpringJoint(
                bridge.VehicleRigidbody,
                _winchSpec.LocalMountOffset.ToUnity(),
                null,
                anchorWorldPos,
                staticDist,
                WinchSpringNPerM,
                WinchDamperNSecPerM,
                WinchBreakForceN);

            _winchTargetBody = null;
            _winchTargetTransform = anchor;
            _winchStaticAnchorWorld = anchorWorldPos;
            _winchTargetLabel = anchor.name;
            _winchIsV2V = false;
            _winchWasLatched = true;
            LastStatusMessage = $"Winch reeling toward {anchor.name} ({staticDist:F1} m -> {WinchTargetRestLengthMetersConst:F1} m).";
            return true;
        }

        public void ReleaseHarpoon()
        {
            _harpoonWasLatched = false;
            DestroySpringJoint(ref _harpoonJoint);
            ClearHarpoonTargetMetadata();
            HarpoonTensionNormalized = 0f;
        }

        public void ReleaseWinch()
        {
            _winchWasLatched = false;
            DestroySpringJoint(ref _winchJoint);
            ClearWinchTargetMetadata();
        }

        public void ReleaseAllCables()
        {
            ReleaseHarpoon();
            ReleaseWinch();
            LastStatusMessage = "All tether/winch cables released.";
        }

        public void RepairHarpoon()
        {
            ReleaseHarpoon();
            _harpoonBroken = false;
            _harpoonSnapNoticeTimer = 0f;
            LastStatusMessage = "Harpoon launcher reloaded.";
        }

        private void ClearHarpoonTargetMetadata()
        {
            _harpoonTargetBody = null;
            _harpoonTargetTransform = null;
            _harpoonStaticAnchorWorld = Vector3.zero;
            _harpoonTargetLabel = string.Empty;
            _harpoonIsV2V = false;
        }

        private void ClearWinchTargetMetadata()
        {
            _winchTargetBody = null;
            _winchTargetTransform = null;
            _winchStaticAnchorWorld = Vector3.zero;
            _winchTargetLabel = string.Empty;
            _winchIsV2V = false;
        }

        private static SpringJoint CreateSpringJoint(
            Rigidbody ownerBody,
            Vector3 localAnchor,
            Rigidbody targetBody,
            Vector3 connectedAnchor,
            float maxDistance,
            float spring,
            float damper,
            float breakForce)
        {
            SpringJoint joint = ownerBody.gameObject.AddComponent<SpringJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = targetBody;
            joint.anchor = localAnchor;
            joint.connectedAnchor = connectedAnchor;
            joint.minDistance = 0f;
            joint.maxDistance = maxDistance;
            joint.spring = spring;
            joint.damper = damper;
            joint.breakForce = breakForce;
            if (targetBody != null)
            {
                joint.enableCollision = true;
                targetBody.WakeUp();
            }
            ownerBody.WakeUp();
            return joint;
        }

        private static void DestroySpringJoint(ref SpringJoint joint)
        {
            if (joint == null)
                return;

            joint.spring = 0f;
            joint.damper = 0f;
            joint.connectedBody = null;
            if (Application.isPlaying)
                Destroy(joint);
            else
                DestroyImmediate(joint);
            joint = null;
        }

        public Transform FindBestAnchor(float maxRangeMeters)
        {
            if (bridge == null || bridge.Simulation == null || tetherAnchors == null || tetherAnchors.Count == 0)
                return null;

            Vector3 carPos = GetVehicleWorldPosition();
            Vector3 carForward = GetVehicleWorldForward();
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
                _nearestInRangeDistance = Vector3.Distance(GetVehicleWorldPosition(), best.position);
            else
                _nearestInRangeDistance = float.PositiveInfinity;
        }

        private Vector3 GetVehicleWorldPosition()
        {
            if (bridge != null && bridge.VehicleRigidbody != null)
                return bridge.VehicleRigidbody.transform.position;
            if (bridge != null && bridge.Simulation != null)
                return bridge.Simulation.CurrentState.Position.ToUnity();
            return transform.position;
        }

        private Vector3 GetVehicleWorldForward()
        {
            if (bridge != null && bridge.VehicleRigidbody != null)
                return bridge.VehicleRigidbody.transform.forward;
            if (bridge != null && bridge.Simulation != null)
                return bridge.Simulation.CurrentState.Orientation.Forward.ToUnity();
            return transform.forward;
        }

        private Vector3 GetVehicleWorldRight()
        {
            if (bridge != null && bridge.VehicleRigidbody != null)
                return bridge.VehicleRigidbody.transform.right;
            if (bridge != null && bridge.Simulation != null)
                return bridge.Simulation.CurrentState.Orientation.Right.ToUnity();
            return transform.right;
        }

        private Vector3 GetAttachmentWorldPosition(Vec3 localOffset)
        {
            if (bridge != null && bridge.VehicleRigidbody != null)
                return bridge.VehicleRigidbody.transform.TransformPoint(localOffset.ToUnity());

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
                marker.layer = IgnoreRaycastLayer;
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

            if (_empRingObject == null)
            {
                _empRingMesh = BuildEmpAnnulusMesh(innerRadius: 0.84f, outerRadius: 1.0f, segments: 48);
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader == null)
                    spriteShader = Shader.Find("Universal Render Pipeline/Unlit");
                _empRingMaterial = new Material(spriteShader)
                {
                    name = "EmpPulseRingMat",
                    color = new Color(0.18f, 0.94f, 1.0f, 0.65f)
                };
                _empRingMaterial.renderQueue = 3050;

                _empRingObject = new GameObject("EmpPulseRingVisual");
                _empRingObject.layer = IgnoreRaycastLayer;
                _empRingObject.AddComponent<MeshFilter>().sharedMesh = _empRingMesh;
                MeshRenderer mr = _empRingObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _empRingMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                _empRingObject.SetActive(false);
            }

            if (_smokeRootObject == null)
            {
                BuildSmokeBillboardMesh();
            }
        }

        private void BuildSmokeBillboardMesh()
        {
            const int texSize = 64;
            _smokeTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false)
            {
                name = "GadgetSmokeRadial",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[texSize * texSize];
            float c = (texSize - 1) * 0.5f;
            for (int y = 0; y < texSize; y++)
            {
                for (int x = 0; x < texSize; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * texSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            _smokeTexture.SetPixels32(px);
            _smokeTexture.Apply(false, true);

            Shader spriteShader = Shader.Find("Sprites/Default");
            if (spriteShader == null)
                spriteShader = Shader.Find("Universal Render Pipeline/Unlit");
            _smokeMaterial = new Material(spriteShader)
            {
                name = "GadgetSmokeScreenMat",
                mainTexture = _smokeTexture,
                color = Color.white
            };
            _smokeMaterial.renderQueue = 3110;

            _smokeVertices = new Vector3[SmokeQuadCapacity * 4];
            _smokeColors = new Color[SmokeQuadCapacity * 4];
            Vector2[] uvs = new Vector2[SmokeQuadCapacity * 4];
            int[] tris = new int[SmokeQuadCapacity * 6];
            for (int i = 0; i < SmokeQuadCapacity; i++)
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

            _smokeMesh = new Mesh { name = "GadgetSmokeScreenQuads" };
            _smokeMesh.MarkDynamic();
            _smokeMesh.vertices = _smokeVertices;
            _smokeMesh.colors = _smokeColors;
            _smokeMesh.uv = uvs;
            _smokeMesh.triangles = tris;
            _smokeMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));

            _smokeRootObject = new GameObject("GadgetSmokeScreenVisual");
            _smokeRootObject.layer = IgnoreRaycastLayer;
            _smokeRootObject.AddComponent<MeshFilter>().sharedMesh = _smokeMesh;
            MeshRenderer mr = _smokeRootObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _smokeMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static Mesh BuildEmpAnnulusMesh(float innerRadius, float outerRadius, int segments)
        {
            int vertCount = segments * 2;
            Vector3[] verts = new Vector3[vertCount];
            Vector2[] uvs = new Vector2[vertCount];
            int[] tris = new int[segments * 12]; // double-sided ring

            for (int i = 0; i < segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                int v = i * 2;
                verts[v] = new Vector3(cos * innerRadius, 0f, sin * innerRadius);
                verts[v + 1] = new Vector3(cos * outerRadius, 0f, sin * outerRadius);
                uvs[v] = new Vector2(i / (float)segments, 0f);
                uvs[v + 1] = new Vector2(i / (float)segments, 1f);

                int next = ((i + 1) % segments) * 2;
                int t = i * 12;
                // Top face
                tris[t] = v;
                tris[t + 1] = v + 1;
                tris[t + 2] = next + 1;
                tris[t + 3] = v;
                tris[t + 4] = next + 1;
                tris[t + 5] = next;
                // Bottom face
                tris[t + 6] = v;
                tris[t + 7] = next + 1;
                tris[t + 8] = v + 1;
                tris[t + 9] = v;
                tris[t + 10] = next;
                tris[t + 11] = next + 1;
            }

            Mesh mesh = new Mesh { name = "EmpAnnulusMesh" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private (LineRenderer Line, Material Mat) CreateCableLine(string name, Color initialColor)
        {
            GameObject obj = new GameObject(name);
            obj.layer = IgnoreRaycastLayer;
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
            UpdateSingleCableVisual(
                _harpoonLine,
                _harpoonLineMaterial,
                IsHarpoonActive,
                _harpoonSpec.LocalMountOffset,
                _harpoonIsV2V,
                _harpoonTargetBody,
                _harpoonStaticAnchorWorld,
                LastHarpoonTensionNewton,
                _harpoonSpec.BreakForceNewton,
                isHarpoon: true);

            UpdateSingleCableVisual(
                _winchLine,
                _winchLineMaterial,
                IsWinchActive,
                _winchSpec.LocalMountOffset,
                _winchIsV2V,
                _winchTargetBody,
                _winchStaticAnchorWorld,
                LastWinchPullForceNewton,
                _winchSpec.MaxTensionNewton,
                isHarpoon: false);
        }

        private void UpdateSingleCableVisual(
            LineRenderer line,
            Material material,
            bool isActive,
            Vec3 localMountOffset,
            bool isV2V,
            Rigidbody targetBody,
            Vector3 staticAnchorWorld,
            double tensionNewton,
            double referenceForceNewton,
            bool isHarpoon)
        {
            if (line == null)
                return;

            if (!isActive || (isV2V && targetBody == null))
            {
                line.enabled = false;
                return;
            }

            Vector3 start = GetAttachmentWorldPosition(localMountOffset);
            Vector3 end = isV2V ? targetBody.transform.position : staticAnchorWorld;
            float ratio = Mathf.Clamp01((float)(tensionNewton / Math.Max(1.0, referenceForceNewton)));
            Color color = isHarpoon
                ? EvaluateHarpoonColor(ratio)
                : Color.Lerp(new Color(0.25f, 0.95f, 0.55f), new Color(1.0f, 0.78f, 0.18f), ratio);

            UpdateCatenaryLine(line, material, start, end, ratio, color);
        }

        private static Color EvaluateHarpoonColor(float ratio) =>
            ratio > 0.65f
                ? Color.Lerp(new Color(1f, 0.85f, 0.15f), new Color(1f, 0.22f, 0.14f), (ratio - 0.65f) / 0.35f)
                : Color.Lerp(new Color(0.18f, 0.92f, 1.0f), new Color(1f, 0.85f, 0.15f), ratio / 0.65f);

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

            Transform highlightTarget = null;
            if (IsHarpoonActive && _harpoonTargetTransform != null)
            {
                highlightTarget = _harpoonTargetTransform;
            }
            else if (IsWinchActive && _winchTargetTransform != null)
            {
                highlightTarget = _winchTargetTransform;
            }
            else if (worldEntities != null && bridge != null && bridge.Simulation != null)
            {
                if (worldEntities.TryFindNearestAiRigidbody(
                    GetVehicleWorldPosition(),
                    GetVehicleWorldForward(),
                    DefaultMaxAnchorRangeMeters,
                    out _,
                    out _,
                    out Transform aiTransform,
                    out _))
                {
                    highlightTarget = aiTransform;
                }
            }

            if (highlightTarget == null)
                highlightTarget = _nearestInRangeAnchor;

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

        private void UpdateEmpPulseVisual()
        {
            if (_empRingObject == null || _empRingMaterial == null)
                return;

            bool active = _empController.ActivePulseVisualSeconds > 0.0;
            if (_empRingObject.activeSelf != active)
                _empRingObject.SetActive(active);

            if (!active)
                return;

            float progress = 1f - Mathf.Clamp01((float)(_empController.ActivePulseVisualSeconds / 0.65));
            float radius = Mathf.Lerp(1.2f, (float)EmpEmitterController.DefaultEffectiveRadiusMeters, progress);
            _empRingObject.transform.position = new Vector3(_empOriginWorld.x, Mathf.Max(0.22f, _empOriginWorld.y), _empOriginWorld.z);
            _empRingObject.transform.localScale = new Vector3(radius, 1f, radius);
            _empRingMaterial.color = new Color(0.18f, 0.94f, 1.0f, (1f - progress) * 0.65f);
        }

        private void SpawnSmokeQuadBurst(int count)
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            Vector3 origin = GetAttachmentWorldPosition(_smokeSpec.LocalMountOffset);
            Vector3 rearDir = -GetVehicleWorldForward();
            Vector3 rightDir = GetVehicleWorldRight();

            for (int i = 0; i < count; i++)
            {
                ref SmokeQuadParticle p = ref _smokeQuads[_smokeCursor];
                _smokeCursor = (_smokeCursor + 1) % SmokeQuadCapacity;
                p.Alive = true;
                p.Age = 0f;
                p.Life = SmokeLifetimeSeconds * UnityEngine.Random.Range(0.85f, 1.20f);
                p.Position = origin + rearDir * UnityEngine.Random.Range(0.15f, 0.65f) + rightDir * UnityEngine.Random.Range(-0.55f, 0.55f) + Vector3.up * 0.28f;
                p.Velocity = rearDir * UnityEngine.Random.Range(2.0f, 4.5f) + rightDir * UnityEngine.Random.Range(-1.4f, 1.4f) + Vector3.up * UnityEngine.Random.Range(0.5f, 1.2f);
                p.Size0 = UnityEngine.Random.Range(1.2f, 1.8f);
                p.Alpha0 = UnityEngine.Random.Range(0.45f, 0.68f);
            }
            _smokeMeshHasLiveOrDirty = true;
        }

        private void UpdateSmokeScreenVisuals(float dt)
        {
            if (_smokeMesh == null || _smokeVertices == null || _smokeColors == null)
                return;

            if (_smokeController.IsSmokeActive && dt > 0f)
            {
                _smokeSpawnAccum += 26f * dt;
                int spawnCount = Mathf.FloorToInt(_smokeSpawnAccum);
                if (spawnCount > 0)
                {
                    _smokeSpawnAccum -= spawnCount;
                    SpawnSmokeQuadBurst(Mathf.Min(spawnCount, 6));
                }
            }
            else if (!_smokeController.IsSmokeActive)
            {
                _smokeSpawnAccum = 0f;
            }

            if (!_smokeMeshHasLiveOrDirty)
                return;

            Camera cam = Camera.main;
            Vector3 right = cam != null ? cam.transform.right : Vector3.right;
            Vector3 up = cam != null ? cam.transform.up : Vector3.up;
            bool anyAlive = false;

            for (int i = 0; i < SmokeQuadCapacity; i++)
            {
                int v = i * 4;
                ref SmokeQuadParticle p = ref _smokeQuads[i];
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
                    continue;
                }

                anyAlive = true;
                float t = Mathf.Clamp01(p.Age / p.Life);
                p.Position += p.Velocity * dt;
                p.Velocity *= Mathf.Max(0f, 1f - 1.6f * dt);

                float half = p.Size0 * (1f + 3.2f * t) * 0.5f;
                float fadeIn = Mathf.Clamp01(t / 0.12f);
                float alpha = p.Alpha0 * fadeIn * (1f - t) * (1f - t);
                Color col = new Color(0.84f, 0.86f, 0.90f, alpha);

                Vector3 r = right * half;
                Vector3 u = up * half;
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
            _smokeMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 400f, 4000f));
            _smokeMeshHasLiveOrDirty = anyAlive;
        }

        private void ClearSmokeVisuals()
        {
            for (int i = 0; i < SmokeQuadCapacity; i++)
                _smokeQuads[i].Alive = false;
            _smokeSpawnAccum = 0f;
            if (_smokeMesh != null)
            {
                _smokeMeshHasLiveOrDirty = true;
                UpdateSmokeScreenVisuals(0f);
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
            _empController.Reset();
            _smokeController.Reset();
            ClearSmokeVisuals();
            UpdateEmpPulseVisual();
            ReleaseAllCables();
            RepairHarpoon();
            RefreshLoadoutComposition();
        }
    }
}
