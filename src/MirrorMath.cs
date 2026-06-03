// MirrorMath.cs - pose mirroring.
//
// Two geometries, selectable in config:
//
//   Plane (true reflection across z = planeZ, normal = world Z):
//       pos  -> (x, y, 2*planeZ - z)
//       dir  -> (x, y, -z)
//       rot  -> LookRotation(reflect(forward), reflect(up))
//     A reflection is an improper transform (det = -1) and a rigid mesh can't be
//     turned into its own mirror image by rotation alone, so we rebuild the closest
//     *proper* rotation from the reflected forward/up. Combined with the handedness
//     flip + blade-angle sign flip done by the caller, this reads as a true mirror.
//
//   Point (180 degrees about vertical axis through (centerX, *, planeZ)):
//       pos  -> (2*centerX - x, y, 2*planeZ - z)
//       rot  -> Euler(0,180,0) * rot
//     A proper rotation; chirality preserved (no hand/blade flip needed).

using UnityEngine;

namespace BlackMirror
{
    public static class MirrorMath
    {
        // ---- Plane reflection (normal = world Z) ----

        public static Vector3 ReflectPos(Vector3 p, float planeZ)
            => new Vector3(p.x, p.y, 2f * planeZ - p.z);

        public static Vector3 ReflectDir(Vector3 d)
            => new Vector3(d.x, d.y, -d.z);

        public static Quaternion ReflectRot(Quaternion q)
        {
            Vector3 f = ReflectDir(q * Vector3.forward);
            Vector3 u = ReflectDir(q * Vector3.up);
            if (f.sqrMagnitude < 1e-8f) return q;
            return Quaternion.LookRotation(f.normalized, u.sqrMagnitude < 1e-8f ? Vector3.up : u.normalized);
        }

        // ---- Point reflection (180 about Y through centre) ----

        private static readonly Quaternion Yaw180 = Quaternion.Euler(0f, 180f, 0f);

        public static Vector3 PointPos(Vector3 p, float centerX, float planeZ)
            => new Vector3(2f * centerX - p.x, p.y, 2f * planeZ - p.z);

        public static Quaternion PointRot(Quaternion q) => Yaw180 * q;

        // ---- Mode-aware wrappers ----

        public static Vector3 MirrorPosition(Vector3 p)
        {
            var c = MirrorCfg.Config;
            return MirrorCfg.Mode == MirrorMode.Point
                ? PointPos(p, c.MirrorCenterX, c.MirrorPlaneZ)
                : ReflectPos(p, c.MirrorPlaneZ);
        }

        public static Quaternion MirrorRotation(Quaternion q)
        {
            return MirrorCfg.Mode == MirrorMode.Point ? PointRot(q) : ReflectRot(q);
        }

        // Blade angle is a signed left/right stick twist; a left-right reflection flips it.
        public static sbyte MirrorBladeAngle(sbyte angle)
        {
            if (MirrorCfg.Mode == MirrorMode.Plane)
            {
                int v = -angle;
                if (v > sbyte.MaxValue) v = sbyte.MaxValue;
                if (v < sbyte.MinValue) v = sbyte.MinValue;
                return (sbyte)v;
            }
            return angle;
        }

        // Plane mirror flips the held hand so the stick appears on the mirrored side.
        public static PlayerHandedness MirrorHandedness(PlayerHandedness h)
        {
            if (MirrorCfg.Mode == MirrorMode.Plane && MirrorCfg.Config.FlipHandednessInPlaneMode)
            {
                if (h == PlayerHandedness.Left) return PlayerHandedness.Right;
                if (h == PlayerHandedness.Right) return PlayerHandedness.Left;
            }
            return h;
        }
    }
}
