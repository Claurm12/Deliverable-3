using UnityEngine;

namespace Delivery3
{
    public struct Shot
    {
        public float tick;
        public Vector3 origin;
        public Vector3 direction;
    }

    public static class LagCompensation
    {
        public static float DistanceToRay(Vector3 point, Vector3 origin, Vector3 direction)
        {
            float along = Vector3.Dot(point - origin, direction);
            if (along < 0f) return float.MaxValue;
            return Vector3.Distance(point, origin + direction * along);
        }

        public static bool Hits(Shot shot, SnapshotBuffer targetHistory, float radius)
        {
            if (targetHistory == null || targetHistory.Count == 0)
                return false;

            Vector3 then = targetHistory.At(shot.tick);
            return DistanceToRay(then, shot.origin, shot.direction) < radius;
        }
    }
}