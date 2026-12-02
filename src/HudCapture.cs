using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace QuernVR
{
    internal sealed class HudCapture
    {
        private const double RefreshInterval = 1.0 / 30;
        private const float ItemFadeSeconds = 0.3f;
        private static readonly FieldInfo ItemSelectionActive = typeof(OnHand).GetField("selectActive",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly RenderTarget target = new RenderTarget("Quern VR HUD", 24);
        private readonly RenderTarget submission = new RenderTarget("Quern VR HUD Submission", 0);
        private readonly List<CanvasBinding> bindings = new List<CanvasBinding>();
        private Canvas[] canvases = new Canvas[0];
        private readonly List<Canvas> visible = new List<Canvas>();
        private readonly List<int> captured = new List<int>();
        private Camera camera;
        private Camera itemCamera;
        private float itemVisibleUntil;
        private bool capturedItems;
        private float nextScan;
        private Scene lastScene;
        private int previousWidth, previousHeight;
        private double nextCapture;
        private int revision;

        private readonly struct CanvasBinding
        {
            private readonly Canvas canvas;
            private readonly RenderMode mode;
            private readonly Camera worldCamera;
            private readonly float planeDistance;

            internal CanvasBinding(Canvas canvas)
            {
                this.canvas = canvas;
                mode = canvas.renderMode;
                worldCamera = canvas.worldCamera;
                planeDistance = canvas.planeDistance;
            }

            internal void Restore()
            {
                if (!canvas) return;
                canvas.worldCamera = worldCamera;
                canvas.planeDistance = planeDistance;
                canvas.renderMode = mode;
            }
        }

        internal void RefreshCanvases(Scene scene)
        {
            float now = Time.unscaledTime;
            if (scene == lastScene && now < nextScan) return;

            if (scene != lastScene)
            {
                Invalidate();
                itemCamera = null;
            }
            canvases = Resources.FindObjectsOfTypeAll<Canvas>();
            if (!itemCamera)
            {
                var itemView = GameObject.Find("/MENU_ITEMS/INHAND/Inhand_Camera");
                if (itemView) itemCamera = itemView.GetComponent<Camera>();
            }
            nextScan = now + 0.5f;
            lastScene = scene;
        }

        internal IntPtr Capture(Camera gameCamera, Scene scene, int width, int height,
                                bool fullRate, TextureBlit blit, out int generation)
        {
            generation = 0;
            if (scene != lastScene) return IntPtr.Zero;

            visible.Clear();
            foreach (var canvas in canvases)
            {
                if (!canvas || !canvas.isActiveAndEnabled || !canvas.isRootCanvas || !canvas.gameObject.scene.IsValid() ||
                    canvas.targetDisplay != 0 || canvas.renderMode == RenderMode.WorldSpace ||
                    (canvas.renderMode == RenderMode.ScreenSpaceCamera &&
                     canvas.worldCamera && canvas.worldCamera != gameCamera)) continue;
                visible.Add(canvas);
            }
            bool showItems = ItemsVisible();
            if (visible.Count == 0 && !showItems)
            {
                Invalidate();
                return IntPtr.Zero;
            }

            double now = Time.realtimeSinceStartup;
            if (!fullRate && now < nextCapture && width == previousWidth && height == previousHeight &&
                submission.Texture && submission.Texture.IsCreated() && showItems == capturedItems && SameCanvases())
            {
                generation = revision;
                return submission.Pointer;
            }

            CreateCamera();
            target.Ensure(width, height);
            camera.targetTexture = target.Texture;
            try
            {
                foreach (var canvas in visible)
                {
                    bindings.Add(new CanvasBinding(canvas));
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 1f;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                }

                Canvas.ForceUpdateCanvases();
                // The selector is a separate orthographic scene under the desktop canvases.
                if (showItems) RenderItems();
                camera.clearFlags = showItems ? CameraClearFlags.Depth : CameraClearFlags.SolidColor;
                camera.Render();
                blit.Flip(target.Texture, submission);
                captured.Clear();
                foreach (var canvas in visible)
                    if (canvas) captured.Add(canvas.GetInstanceID());
                previousWidth = width;
                previousHeight = height;
                capturedItems = showItems;
                nextCapture = now + RefreshInterval;
                generation = revision = revision == int.MaxValue ? 1 : revision + 1;
                return submission.Pointer;
            }
            finally
            {
                // Input and the desktop camera see the game's canvas bindings between captures.
                for (int i = bindings.Count - 1; i >= 0; --i) bindings[i].Restore();
                bindings.Clear();
                if (camera) camera.targetTexture = null;
            }
        }

        internal void Invalidate()
        {
            captured.Clear();
            nextCapture = 0;
            itemVisibleUntil = float.NegativeInfinity;
        }

        private bool ItemsVisible()
        {
            if (!itemCamera || !itemCamera.isActiveAndEnabled || itemCamera.targetTexture) return false;
            float now = Time.time;
            var hand = OnHand.GetInstance;
            if (hand != null && ItemSelectionActive?.GetValue(hand) is bool active && active)
                itemVisibleUntil = now + ItemFadeSeconds;
            return now < itemVisibleUntil;
        }

        private void RenderItems()
        {
            var previous = RenderTexture.active;
            var clear = itemCamera.clearFlags;
            try
            {
                // The stock pass clears depth over the desktop. Initialize our transparent target first.
                Graphics.SetRenderTarget(target.Texture);
                GL.Clear(true, true, Color.clear);
                itemCamera.targetTexture = target.Texture;
                itemCamera.clearFlags = CameraClearFlags.Depth;
                itemCamera.Render();
            }
            finally
            {
                itemCamera.targetTexture = null;
                itemCamera.clearFlags = clear;
                RenderTexture.active = previous;
            }
        }

        private bool SameCanvases()
        {
            if (visible.Count != captured.Count) return false;
            for (int i = 0; i < visible.Count; ++i)
                if (visible[i].GetInstanceID() != captured[i]) return false;
            return true;
        }

        private void CreateCamera()
        {
            if (camera) return;
            var host = new GameObject("Quern VR HUD Camera");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.transform.position = new Vector3(0, -2048, 0);
            camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.orthographic = true;
            camera.orthographicSize = 2f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 2f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
        }

        internal void Dispose()
        {
            if (camera) UnityEngine.Object.Destroy(camera.gameObject);
            target.Dispose();
            submission.Dispose();
        }
    }
}
