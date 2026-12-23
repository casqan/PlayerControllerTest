using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>A world-space hit shape (Sphere: Extents.x radius; Capsule: x radius, y half segment along local Y; Box: half size).</summary>
    public struct WorldHitShape
    {
        public HitShapeKind Kind;
        public Vector3 Center;
        public Vector3 Extents;
        public Quaternion Rotation;

        public static WorldHitShape Lerp(in WorldHitShape a, in WorldHitShape b, float u) => new WorldHitShape
        {
            Kind = a.Kind,
            Center = Vector3.Lerp(a.Center, b.Center, u),
            Extents = Vector3.Lerp(a.Extents, b.Extents, u),
            Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, u),
        };
    }

    /// <summary>Pure math for swept melee shapes against a vertical body capsule (no Unity physics, deterministic).</summary>
    public static class HitSweepMath
    {
        /// <summary>Squared distance between segments p0-p1 and q0-q1.</summary>
        public static float SegSegDistSq(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
        {
            Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            const float eps = 1e-9f;
            float s, t;
            if (a <= eps && e <= eps) return Vector3.Dot(r, r);
            if (a <= eps)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= eps)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }

            Vector3 diff = (p0 + d1 * s) - (q0 + d2 * t);
            return Vector3.Dot(diff, diff);
        }

        /// <summary>Distance from a point to an axis-aligned box centred at the origin.</summary>
        private static float PointBoxDist(Vector3 p, Vector3 half)
        {
            float dx = Mathf.Max(Mathf.Abs(p.x) - half.x, 0f);
            float dy = Mathf.Max(Mathf.Abs(p.y) - half.y, 0f);
            float dz = Mathf.Max(Mathf.Abs(p.z) - half.z, 0f);
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>Minimum distance between segment b0-b1 and an oriented box (convex in t: fixed ternary search).</summary>
        public static float SegBoxDist(Vector3 b0, Vector3 b1, Vector3 center, Quaternion rot, Vector3 half)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            Vector3 l0 = inv * (b0 - center), l1 = inv * (b1 - center);
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 24; i++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                if (PointBoxDist(Vector3.Lerp(l0, l1, m1), half) < PointBoxDist(Vector3.Lerp(l0, l1, m2), half)) hi = m2;
                else lo = m1;
            }

            float best = PointBoxDist(Vector3.Lerp(l0, l1, (lo + hi) * 0.5f), half);
            return Mathf.Min(best, Mathf.Min(PointBoxDist(l0, half), PointBoxDist(l1, half)));
        }

        private static void CapsuleEnds(in WorldHitShape s, out Vector3 p0, out Vector3 p1)
        {
            Vector3 axis = s.Rotation * new Vector3(0f, s.Extents.y, 0f);
            p0 = s.Center - axis;
            p1 = s.Center + axis;
        }

        private static bool BoxAt(in WorldHitShape s, Vector3 b0, Vector3 b1, float bodyRadius) =>
            SegBoxDist(b0, b1, s.Center, s.Rotation, s.Extents) <= bodyRadius;

        /// <summary>
        /// Does the shape moving linearly (and rotating in place by the caller's sub-stepping) from A to B touch the
        /// body capsule (segment b0-b1, radius R)? Spheres and capsule tips sweep analytically; boxes are sampled.
        /// </summary>
        public static bool StepTouches(in WorldHitShape a, in WorldHitShape b, Vector3 b0, Vector3 b1, float bodyRadius)
        {
            switch (a.Kind)
            {
                case HitShapeKind.Sphere:
                {
                    float rr = a.Extents.x + bodyRadius;
                    return SegSegDistSq(a.Center, b.Center, b0, b1) <= rr * rr;
                }
                case HitShapeKind.Capsule:
                {
                    float rr = Mathf.Max(a.Extents.x, b.Extents.x) + bodyRadius;
                    float rr2 = rr * rr;
                    CapsuleEnds(in a, out Vector3 a0, out Vector3 a1);
                    CapsuleEnds(in b, out Vector3 c0, out Vector3 c1);
                    return SegSegDistSq(a0, a1, b0, b1) <= rr2 || SegSegDistSq(c0, c1, b0, b1) <= rr2 ||
                           SegSegDistSq(a0, c0, b0, b1) <= rr2 || SegSegDistSq(a1, c1, b0, b1) <= rr2 ||
                           SegSegDistSq(a.Center, b.Center, b0, b1) <= rr2;
                }
                default:
                {
                    float minHalf = Mathf.Max(0.1f, Mathf.Min(a.Extents.x, Mathf.Min(a.Extents.y, a.Extents.z)));
                    float travel = Vector3.Distance(a.Center, b.Center);
                    int m = Mathf.Clamp(Mathf.CeilToInt(travel / minHalf), 1, 8);
                    for (int i = 0; i <= m; i++)
                    {
                        WorldHitShape s = WorldHitShape.Lerp(in a, in b, i / (float)m);
                        if (BoxAt(in s, b0, b1, bodyRadius)) return true;
                    }

                    return false;
                }
            }
        }
    }
}
