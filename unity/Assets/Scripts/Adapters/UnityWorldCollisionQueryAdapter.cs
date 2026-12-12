using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using UnityEngine;

namespace Blacktop.Unity.Adapters
{
    /// <summary>
    /// Optional surface grip modifier placed on road, rumble-curb, or runoff colliders in Unity scenes.
    /// </summary>
    public sealed class UnitySurfaceGripTag : MonoBehaviour
    {
        [Range(0.2f, 1.5f)]
        public float surfaceFrictionScale = 1.0f;
    }

    /// <summary>
    /// Thin Unity 6 adapter implementing Blacktop.Core's IWorldCollisionQuery against static scene colliders (ARCH-01).
    /// Vehicle rigid-body motion remains 100% owned by Blacktop.Core.Physics.VehicleSimulation.
    /// </summary>
    public sealed class UnityWorldCollisionQueryAdapter : MonoBehaviour, IWorldCollisionQuery
    {
        private const int IgnoreRaycastLayer = 2;

        [Tooltip("Layer mask for static road, curb, and barrier colliders.")]
        public LayerMask worldLayerMask = ~(1 << IgnoreRaycastLayer);

        private readonly Collider[] _overlapBuffer = new Collider[16];
        private BoxCollider _chassisQueryProxy;

        private void Awake()
        {
            EnsureChassisQueryProxy();
        }

        private void EnsureChassisQueryProxy()
        {
            if (_chassisQueryProxy != null)
                return;

            GameObject proxyObj = new GameObject("__ChassisPenetrationQueryProxy");
            proxyObj.hideFlags = HideFlags.HideAndDontSave;
            proxyObj.layer = IgnoreRaycastLayer;
            proxyObj.transform.SetParent(transform, false);

            _chassisQueryProxy = proxyObj.AddComponent<BoxCollider>();
            _chassisQueryProxy.isTrigger = true;
        }

        public bool Raycast(in Ray3 ray, double maxDistance, out WorldRaycastHit hit)
        {
            if (UnityEngine.Physics.Raycast(
                ray.Origin.ToUnity(),
                ray.Direction.ToUnity(),
                out RaycastHit uHit,
                (float)maxDistance,
                worldLayerMask,
                QueryTriggerInteraction.Ignore))
            {
                double friction = 1.0;
                if (uHit.collider != null && uHit.collider.TryGetComponent(out UnitySurfaceGripTag tag))
                    friction = tag.surfaceFrictionScale;

                hit = new WorldRaycastHit(
                    isHit: true,
                    distance: uHit.distance,
                    point: uHit.point.ToCore(),
                    normal: uHit.normal.ToCore().Normalized(),
                    surfaceFrictionScale: friction);
                return true;
            }

            hit = WorldRaycastHit.None;
            return false;
        }

        public bool ResolveChassisPenetration(
            in Vec3 center,
            in Quat orientation,
            in Vec3 halfExtents,
            out Vec3 contactPoint,
            out Vec3 pushNormal,
            out double penetrationDepth)
        {
            EnsureChassisQueryProxy();

            Vector3 uCenter = center.ToUnity();
            Quaternion uRot = orientation.ToUnity();
            Vector3 uHalf = halfExtents.ToUnity();

            _chassisQueryProxy.transform.SetPositionAndRotation(uCenter, uRot);
            _chassisQueryProxy.center = Vector3.zero;
            _chassisQueryProxy.size = uHalf * 2.0f;

            int count = UnityEngine.Physics.OverlapBoxNonAlloc(
                uCenter,
                uHalf,
                _overlapBuffer,
                uRot,
                worldLayerMask,
                QueryTriggerInteraction.Ignore);

            contactPoint = center;
            pushNormal = Vec3.Up;
            penetrationDepth = 0.0;

            for (int i = 0; i < count; i++)
            {
                Collider other = _overlapBuffer[i];
                if (other == null || other == _chassisQueryProxy)
                    continue;

                if (UnityEngine.Physics.ComputePenetration(
                    _chassisQueryProxy,
                    uCenter,
                    uRot,
                    other,
                    other.transform.position,
                    other.transform.rotation,
                    out Vector3 dir,
                    out float dist))
                {
                    if (dist > penetrationDepth)
                    {
                        penetrationDepth = dist;
                        pushNormal = dir.ToCore().Normalized();
                        Vector3 closest = other.ClosestPoint(uCenter);
                        contactPoint = closest.ToCore();
                    }
                }
            }

            return penetrationDepth > 0.0;
        }
    }
}
