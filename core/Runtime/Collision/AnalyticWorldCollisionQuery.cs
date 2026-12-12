using System.Collections.Generic;
using Blacktop.Core.Math;

namespace Blacktop.Core.Collision
{
    /// <summary>
    /// Pure C# analytic test-track collision provider supporting flat tarmac, sloped ramps, friction patches (curbs/gravel),
    /// and corridor barrier walls for headless unit testing without Unity (ARCH-01).
    /// </summary>
    public sealed class AnalyticWorldCollisionQuery : IWorldCollisionQuery
    {
        public readonly struct RampSegment
        {
            public readonly double XMin;
            public readonly double XMax;
            public readonly double ZStart;
            public readonly double ZEnd;
            public readonly double StartHeight;
            public readonly double EndHeight;

            public RampSegment(double xMin, double xMax, double zStart, double zEnd, double startHeight, double endHeight)
            {
                XMin = xMin;
                XMax = xMax;
                ZStart = zStart;
                ZEnd = zEnd;
                StartHeight = startHeight;
                EndHeight = endHeight;
            }
        }

        public readonly struct FrictionPatch
        {
            public readonly double XMin;
            public readonly double XMax;
            public readonly double ZMin;
            public readonly double ZMax;
            public readonly double FrictionScale;

            public FrictionPatch(double xMin, double xMax, double zMin, double zMax, double frictionScale)
            {
                XMin = xMin;
                XMax = xMax;
                ZMin = zMin;
                ZMax = zMax;
                FrictionScale = frictionScale;
            }
        }

        private readonly double _baseGroundHeight;
        private readonly double _baseFrictionScale;
        private readonly List<RampSegment> _ramps = new List<RampSegment>();
        private readonly List<FrictionPatch> _patches = new List<FrictionPatch>();
        private double? _corridorHalfWidthX;

        public AnalyticWorldCollisionQuery(double baseGroundHeight = 0.0, double baseFrictionScale = 1.0)
        {
            _baseGroundHeight = baseGroundHeight;
            _baseFrictionScale = baseFrictionScale;
        }

        public void AddRamp(in RampSegment ramp) => _ramps.Add(ramp);
        public void AddFrictionPatch(in FrictionPatch patch) => _patches.Add(patch);
        public void SetCorridorHalfWidth(double halfWidthX) => _corridorHalfWidthX = halfWidthX;

        public double SampleHeightAndNormal(double x, double z, out Vec3 normal)
        {
            double height = _baseGroundHeight;
            normal = Vec3.Up;

            for (int i = 0; i < _ramps.Count; i++)
            {
                RampSegment r = _ramps[i];
                if (x >= r.XMin && x <= r.XMax && z >= r.ZStart && z <= r.ZEnd && r.ZEnd > r.ZStart)
                {
                    double t = (z - r.ZStart) / (r.ZEnd - r.ZStart);
                    double rampH = r.StartHeight + (r.EndHeight - r.StartHeight) * t;
                    if (rampH >= height)
                    {
                        height = rampH;
                        double slopeDz = (r.EndHeight - r.StartHeight) / (r.ZEnd - r.ZStart);
                        normal = new Vec3(0.0, 1.0, -slopeDz).Normalized();
                    }
                }
            }

            return height;
        }

        public double SampleFriction(double x, double z)
        {
            double friction = _baseFrictionScale;
            for (int i = 0; i < _patches.Count; i++)
            {
                FrictionPatch p = _patches[i];
                if (x >= p.XMin && x <= p.XMax && z >= p.ZMin && z <= p.ZMax)
                    friction = p.FrictionScale;
            }
            return friction;
        }

        public bool Raycast(in Ray3 ray, double maxDistance, out WorldRaycastHit hit)
        {
            hit = WorldRaycastHit.None;
            if (maxDistance <= 0.0 || ray.Direction.LengthSquared <= MathUtil.Epsilon)
                return false;

            // Subdivide ray slightly when ramps exist; exact analytical intersection for flat plane when no ramps exist.
            if (_ramps.Count == 0)
            {
                if (System.Math.Abs(ray.Direction.Y) <= MathUtil.Epsilon)
                    return false;

                double t = (_baseGroundHeight - ray.Origin.Y) / ray.Direction.Y;
                if (t < 0.0 || t > maxDistance)
                    return false;

                Vec3 pt = ray.GetPoint(t);
                double mu = SampleFriction(pt.X, pt.Z);
                hit = new WorldRaycastHit(true, t, pt, Vec3.Up, mu);
                return true;
            }

            const int steps = 16;
            double prevT = 0.0;
            Vec3 prevPt = ray.Origin;
            double prevAbove = prevPt.Y - SampleHeightAndNormal(prevPt.X, prevPt.Z, out _);

            if (prevAbove <= 0.0)
            {
                Vec3 n0;
                double h0 = SampleHeightAndNormal(prevPt.X, prevPt.Z, out n0);
                Vec3 clampedPt = new Vec3(prevPt.X, h0, prevPt.Z);
                hit = new WorldRaycastHit(true, 0.0, clampedPt, n0, SampleFriction(clampedPt.X, clampedPt.Z));
                return true;
            }

            for (int i = 1; i <= steps; i++)
            {
                double currT = maxDistance * i / steps;
                Vec3 currPt = ray.GetPoint(currT);
                Vec3 currNormal;
                double terrainY = SampleHeightAndNormal(currPt.X, currPt.Z, out currNormal);
                double currAbove = currPt.Y - terrainY;

                if (currAbove <= 0.0)
                {
                    double frac = prevAbove / (prevAbove - currAbove + MathUtil.Epsilon);
                    double hitT = prevT + (currT - prevT) * MathUtil.Clamp01(frac);
                    Vec3 hitPt = ray.GetPoint(hitT);
                    Vec3 finalNormal;
                    double finalY = SampleHeightAndNormal(hitPt.X, hitPt.Z, out finalNormal);
                    Vec3 surfacePt = new Vec3(hitPt.X, finalY, hitPt.Z);
                    hit = new WorldRaycastHit(
                        true,
                        hitT,
                        surfacePt,
                        finalNormal,
                        SampleFriction(surfacePt.X, surfacePt.Z));
                    return true;
                }

                prevT = currT;
                prevAbove = currAbove;
            }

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
            contactPoint = center;
            pushNormal = Vec3.Up;
            penetrationDepth = 0.0;

            // Check OBB bottom clearance against terrain to prevent chassis belly tunneling
            Vec3 right = orientation.Right * halfExtents.X;
            Vec3 up = orientation.Up * halfExtents.Y;
            Vec3 fwd = orientation.Forward * halfExtents.Z;

            double deepestGroundPenetration = 0.0;
            Vec3 deepestGroundContact = center;
            Vec3 deepestGroundNormal = Vec3.Up;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vec3 corner = center + right * sx + up * sy + fwd * sz;
                        Vec3 terrainNormal;
                        double terrainY = SampleHeightAndNormal(corner.X, corner.Z, out terrainNormal);
                        double pen = terrainY - corner.Y;
                        if (pen > deepestGroundPenetration)
                        {
                            deepestGroundPenetration = pen;
                            deepestGroundContact = corner;
                            deepestGroundNormal = terrainNormal;
                        }

                        if (_corridorHalfWidthX.HasValue)
                        {
                            double limitX = _corridorHalfWidthX.Value;
                            if (corner.X > limitX)
                            {
                                double wallPen = corner.X - limitX;
                                if (wallPen > penetrationDepth)
                                {
                                    penetrationDepth = wallPen;
                                    contactPoint = corner;
                                    pushNormal = new Vec3(-1.0, 0.0, 0.0);
                                }
                            }
                            else if (corner.X < -limitX)
                            {
                                double wallPen = -limitX - corner.X;
                                if (wallPen > penetrationDepth)
                                {
                                    penetrationDepth = wallPen;
                                    contactPoint = corner;
                                    pushNormal = new Vec3(1.0, 0.0, 0.0);
                                }
                            }
                        }
                    }
                }
            }

            if (deepestGroundPenetration > penetrationDepth)
            {
                penetrationDepth = deepestGroundPenetration;
                contactPoint = deepestGroundContact;
                pushNormal = deepestGroundNormal;
            }

            return penetrationDepth > 0.0;
        }
    }
}
