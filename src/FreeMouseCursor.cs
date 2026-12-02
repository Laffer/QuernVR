using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace QuernVR
{
    internal readonly struct FreeMouseCursor
    {
        private static readonly FieldInfo HandImages = typeof(CrossImage).GetField("handImages",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CurrentHand = typeof(CrossImage).GetField("currentCursor",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly Texture image;
        private readonly Vector3 position;
        private readonly float screenFraction;

        private FreeMouseCursor(Texture image, Vector3 position, float screenFraction)
        {
            this.image = image;
            this.position = position;
            this.screenFraction = screenFraction;
        }

        internal static FreeMouseCursor Sample(Camera source)
        {
            if (!ItemPickup.IsFreeMouse() || Screen.height <= 0) return default;

            var cross = CrossImage.GetInstance;
            if (cross == null ||
                !(HandImages?.GetValue(cross) is Dictionary<CrossImage.HandType, Texture> images) ||
                !(CurrentHand?.GetValue(cross) is CrossImage.HandType hand) ||
                !images.TryGetValue(hand, out var image) || !image)
                return default;

            // Use the same ray and collision mask as Quern's mouse interactions.
            Ray ray = ItemPickup.GetPlayerRay();
            float range = ItemPickup.GetDistance();
            Vector3 point = Physics.Raycast(ray, out var hit, range, ItemPickup.GetLayerMask())
                ? hit.point : ray.GetPoint(range);

            float size = 80f / Mathf.Min(Screen.height, 1080);
            return new FreeMouseCursor(image, point, size / Mathf.Abs(source.projectionMatrix.m11));
        }

        internal void Draw(Camera eye, RenderTexture target)
        {
            if (!image) return;
            Vector3 center = eye.WorldToViewportPoint(position);
            if (center.z <= 0f) return;

            float size = screenFraction * Mathf.Abs(eye.projectionMatrix.m11) * target.height;
            var rect = new Rect(center.x * target.width - size * 0.5f,
                                (1f - center.y) * target.height - size * 0.5f, size, size);
            if (rect.xMax <= 0 || rect.xMin >= target.width || rect.yMax <= 0 || rect.yMin >= target.height)
                return;

            var previous = RenderTexture.active;
            bool srgbWrite = GL.sRGBWrite;
            Graphics.SetRenderTarget(target);
            GL.PushMatrix();
            try
            {
                GL.sRGBWrite = target.sRGB && QualitySettings.activeColorSpace == ColorSpace.Linear;
                GL.LoadPixelMatrix(0f, target.width, target.height, 0f);
                Graphics.DrawTexture(rect, image);
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = previous;
                GL.sRGBWrite = srgbWrite;
            }
        }
    }
}
