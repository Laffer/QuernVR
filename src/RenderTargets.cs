using System;
using UnityEngine;

namespace QuernVR
{
    internal sealed class StereoEye
    {
        private readonly RenderTarget target;
        private readonly RenderTarget submission;
        private Camera camera;
        private Skybox skybox;
        internal IntPtr Pointer => submission.Pointer;

        internal StereoEye(string name)
        {
            target = new RenderTarget(name, 24);
            submission = new RenderTarget(name + " Submission", 0);
        }

        internal void Render(Camera source, StereoView view, Matrix4x4? sharedCulling,
                             float lodFov, int width, int height, TextureBlit blit, bool useGameOcclusion,
                             FreeMouseCursor cursor)
        {
            if (!camera)
            {
                var host = new GameObject(target.Name);
                UnityEngine.Object.DontDestroyOnLoad(host);
                camera = host.AddComponent<Camera>();
                skybox = host.AddComponent<Skybox>();
            }

            target.Ensure(width, height);
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.targetTexture = target.Texture;
            try
            {
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.allowMSAA = false;
                camera.useOcclusionCulling = useGameOcclusion && source.useOcclusionCulling;
                camera.layerCullSpherical = true;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.aspect = (float)width / height;
                camera.fieldOfView = lodFov;
                camera.transform.SetPositionAndRotation(view.Position, view.Rotation);
                camera.worldToCameraMatrix = view.WorldToCamera;
                camera.projectionMatrix = view.Projection(camera.nearClipPlane, camera.farClipPlane);
                camera.cullingMatrix = sharedCulling ?? camera.projectionMatrix * camera.worldToCameraMatrix;
                var sourceSkybox = source.GetComponent<Skybox>();
                skybox.material = sourceSkybox && sourceSkybox.enabled ? sourceSkybox.material : null;
                skybox.enabled = skybox.material;
                camera.Render();
                cursor.Draw(camera, target.Texture);
            }
            finally
            {
                camera.targetTexture = null;
            }
            blit.Flip(target.Texture, submission);
        }

        internal void Dispose()
        {
            if (camera) UnityEngine.Object.Destroy(camera.gameObject);
            target.Dispose();
            submission.Dispose();
        }
    }

    internal sealed class RenderTarget
    {
        private readonly int depth;
        internal string Name { get; }
        internal RenderTexture Texture { get; private set; }
        internal IntPtr Pointer { get; private set; }

        internal RenderTarget(string name, int depth)
        {
            Name = name;
            this.depth = depth;
        }

        internal void Ensure(int width, int height)
        {
            if (Texture && Texture.width == width && Texture.height == height && Texture.IsCreated()) return;
            Dispose();
            Texture = new RenderTexture(width, height, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = Name
            };
            if (!Texture.Create()) throw new InvalidOperationException("Could not allocate " + Name);
            Pointer = Texture.GetNativeTexturePtr();
            if (Pointer == IntPtr.Zero) throw new InvalidOperationException("No native texture for " + Name);
        }

        internal void Dispose()
        {
            if (Texture)
            {
                Texture.Release();
                UnityEngine.Object.Destroy(Texture);
            }
            Texture = null;
            Pointer = IntPtr.Zero;
        }
    }

    internal sealed class TextureBlit
    {
        private Material material;

        internal void Flip(Texture source, RenderTarget destination)
        {
            if (!material)
            {
                var shader = Shader.Find("Hidden/BlitCopy");
                if (!shader || !shader.isSupported)
                    throw new InvalidOperationException("Unity's built-in BlitCopy shader is unavailable.");
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }

            int width = source.width, height = source.height;
            destination.Ensure(width, height);
            var previous = RenderTexture.active;
            bool srgbWrite = GL.sRGBWrite;
            Graphics.SetRenderTarget(destination.Texture);
            GL.PushMatrix();
            try
            {
                GL.sRGBWrite = destination.Texture.sRGB && QualitySettings.activeColorSpace == ColorSpace.Linear;
                GL.LoadPixelMatrix(0f, width, height, 0f);
                // Unity's textures have the opposite row order from OpenXR's D3D11 images.
                Graphics.DrawTexture(new Rect(0, 0, width, height), source,
                                     new Rect(0f, 1f, 1f, -1f), 0, 0, 0, 0, material);
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = previous;
                GL.sRGBWrite = srgbWrite;
            }
        }

        internal void Dispose()
        {
            if (material) UnityEngine.Object.Destroy(material);
        }
    }

    internal sealed class DesktopCapture
    {
        private readonly RenderTarget screen = new RenderTarget("Quern VR Screen", 0);
        private Texture2D texture;
        private float nextCapture;

        internal IntPtr Capture(TextureBlit blit)
        {
            int width = Screen.width, height = Screen.height;
            if (width <= 0 || height <= 0) return IntPtr.Zero;
            if (!texture || texture.width != width || texture.height != height)
            {
                Dispose();
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            }
            else if (screen.Pointer != IntPtr.Zero && Time.realtimeSinceStartup < nextCapture)
            {
                return screen.Pointer;
            }

            // Unity 5.6 has no GPU screenshot API. Read the final backbuffer, including overlay canvases.
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = null;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
            }
            finally
            {
                RenderTexture.active = previous;
            }
            blit.Flip(texture, screen);
            nextCapture = Time.realtimeSinceStartup + 1f / 30f;
            return screen.Pointer;
        }

        internal void Dispose()
        {
            if (texture) UnityEngine.Object.Destroy(texture);
            texture = null;
            screen.Dispose();
        }
    }
}
