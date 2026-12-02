using System.Reflection;
using UnityEngine;

namespace QuernVR
{
    internal readonly struct StereoView
    {
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;
        internal readonly Vector4 Tangents;

        internal StereoView(EyeData eye, Vector3 gameOrigin, Vector3 trackingOrigin,
                            Quaternion trackingToGame, float unitsPerMetre, float zoom)
        {
            Position = gameOrigin + trackingToGame * ((eye.Position - trackingOrigin) * unitsPerMetre);
            Rotation = trackingToGame * eye.Rotation;
            Tangents = eye.Tangents * zoom;
        }

        internal Matrix4x4 Projection(float near, float far)
        {
            return StereoGeometry.Projection(Tangents, near, far);
        }

        internal Matrix4x4 WorldToCamera => StereoGeometry.WorldToCamera(Position, Rotation);

        internal float VerticalFov => (Mathf.Atan(Tangents.w) - Mathf.Atan(Tangents.z)) * Mathf.Rad2Deg;
    }

    internal static class StereoGeometry
    {
        internal static Matrix4x4 WorldToCamera(Vector3 position, Quaternion rotation)
        {
            return Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(position, rotation, Vector3.one).inverse;
        }

        internal static Matrix4x4 Projection(Vector4 tangents, float near, float far)
        {
            float width = tangents.y - tangents.x;
            float height = tangents.w - tangents.z;
            float depth = far - near;
            return new Matrix4x4
            {
                m00 = 2f / width,
                m02 = (tangents.y + tangents.x) / width,
                m11 = 2f / height,
                m12 = (tangents.w + tangents.z) / height,
                m22 = -(far + near) / depth,
                m23 = -(2f * far * near) / depth,
                m32 = -1f
            };
        }

        internal static bool TrySharedFrustum(StereoView left, StereoView right, float near, float far,
                                             out Matrix4x4 cullingMatrix)
        {
            cullingMatrix = default;
            var rotation = Quaternion.Slerp(left.Rotation, right.Rotation, 0.5f);
            var inverse = Quaternion.Inverse(rotation);
            var center = (left.Position + right.Position) * 0.5f;
            var leftOffset = inverse * (left.Position - center);
            var rightOffset = inverse * (right.Position - center);
            float halfWidth = 0, halfHeight = 0;
            float nearest = float.PositiveInfinity, farthest = far;

            for (int eye = 0; eye < 2; ++eye)
            {
                StereoView view = eye == 0 ? left : right;
                Vector3 offset = eye == 0 ? leftOffset : rightOffset;
                var localRotation = inverse * view.Rotation;
                for (int corner = 0; corner < 4; ++corner)
                {
                    float x = (corner & 1) == 0 ? view.Tangents.x : view.Tangents.y;
                    float y = (corner & 2) == 0 ? view.Tangents.z : view.Tangents.w;
                    var ray = localRotation * new Vector3(x, y, 1f);
                    if (ray.z <= 0.001f) return false;
                    halfWidth = Mathf.Max(halfWidth, Mathf.Abs(ray.x / ray.z));
                    halfHeight = Mathf.Max(halfHeight, Mathf.Abs(ray.y / ray.z));
                    nearest = Mathf.Min(nearest, offset.z + ray.z * near);
                    farthest = Mathf.Max(farthest, offset.z + ray.z * far);
                }
            }

            if (halfWidth < 0.001f || halfHeight < 0.001f) return false;
            halfWidth *= 1.04f;
            halfHeight *= 1.04f;
            float shift = Mathf.Max(0f, Mathf.Max(RequiredShift(leftOffset, halfWidth, halfHeight),
                                                 RequiredShift(rightOffset, halfWidth, halfHeight))) + 0.002f;
            float cullNear = Mathf.Min(near, (nearest + shift) * 0.5f);
            if (cullNear <= 0) return false;

            var origin = center - rotation * Vector3.forward * shift;
            var viewMatrix = WorldToCamera(origin, rotation);
            cullingMatrix = Projection(new Vector4(-halfWidth, halfWidth, -halfHeight, halfHeight),
                                       cullNear, farthest + shift + 1f) * viewMatrix;
            return true;
        }

        private static float RequiredShift(Vector3 offset, float halfWidth, float halfHeight)
        {
            return Mathf.Max(Mathf.Abs(offset.x) / halfWidth, Mathf.Abs(offset.y) / halfHeight) - offset.z;
        }
    }

    internal sealed class GameZoom
    {
        private static readonly FieldInfo Setting = typeof(PlayerControl).GetField("defaultFov",
            BindingFlags.NonPublic | BindingFlags.Static);
        private float baseFov;
        private float refreshAt;

        internal float Scale(Camera camera)
        {
            if (Time.unscaledTime >= refreshAt)
            {
                if (Setting?.GetValue(null) is float value) baseFov = value;
                refreshAt = Time.unscaledTime + 0.5f;
            }
            return ScaleForFov(baseFov, camera.fieldOfView);
        }

        internal static float ScaleForFov(float normalFov, float zoomFov)
        {
            if (!(normalFov > 1f && normalFov < 179f && zoomFov > 1f && zoomFov < normalFov))
                return 1f;
            const float halfDegrees = Mathf.Deg2Rad * 0.5f;
            return Mathf.Tan(zoomFov * halfDegrees) / Mathf.Tan(normalFov * halfDegrees);
        }
    }
}
