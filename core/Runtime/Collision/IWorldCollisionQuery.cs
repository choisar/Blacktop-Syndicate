using Blacktop.Core.Math;

namespace Blacktop.Core.Collision
{
    public readonly struct WorldRaycastHit
    {
        public readonly bool IsHit;
        public readonly double Distance;
        public readonly Vec3 Point;
        public readonly Vec3 Normal;
        public readonly double SurfaceFrictionScale;

        public WorldRaycastHit(
            bool isHit,
            double distance,
            in Vec3 point,
            in Vec3 normal,
            double surfaceFrictionScale)
        {
            IsHit = isHit;
            Distance = distance;
            Point = point;
            Normal = normal;
            SurfaceFrictionScale = surfaceFrictionScale;
        }

        public static readonly WorldRaycastHit None = new WorldRaycastHit(false, 0.0, Vec3.Zero, Vec3.Up, 1.0);
    }

    /// <summary>
    /// Engine-agnostic port for static world terrain, road surface normals, and barrier collisions (ARCH-01).
    /// Implemented by UnityWorldCollisionQueryAdapter in Unity 6 and AnalyticWorldCollisionQuery in headless tests.
    /// </summary>
    public interface IWorldCollisionQuery
    {
        bool Raycast(in Ray3 ray, double maxDistance, out WorldRaycastHit hit);

        bool ResolveChassisPenetration(
            in Vec3 center,
            in Quat orientation,
            in Vec3 halfExtents,
            out Vec3 contactPoint,
            out Vec3 pushNormal,
            out double penetrationDepth);
    }
}
