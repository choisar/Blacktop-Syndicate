using Blacktop.Core.Math;
using UnityEngine;

namespace Blacktop.Unity.Adapters
{
    internal static class UnityMathConversions
    {
        public static Vector3 ToUnity(this in Vec3 v) =>
            new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        public static Vec3 ToCore(this Vector3 v) =>
            new Vec3(v.x, v.y, v.z);

        public static Quaternion ToUnity(this in Quat q) =>
            new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

        public static Quat ToCore(this Quaternion q) =>
            new Quat(q.x, q.y, q.z, q.w).Normalized();
    }
}
