using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace QuernVR
{
    [DefaultExecutionOrder(32000)]
    public sealed class StereoDriver : MonoBehaviour
    {
        private const string WorldScaleKey = "QuernVR.WorldScalePercent";
        private const int DefaultWorldScale = 100;
        private const int WorldScaleStep = 5;
        private const float ScreenDistance = 1.6f;

        private readonly StereoEye left = new StereoEye("Quern VR Left");
        private readonly StereoEye right = new StereoEye("Quern VR Right");
        private readonly RenderTarget deviceProbe = new RenderTarget("Quern VR Device Probe", 0);
        private readonly DesktopCapture desktop = new DesktopCapture();
        private readonly HudCapture hud = new HudCapture();
        private readonly TextureBlit blit = new TextureBlit();
        private readonly GameZoom zoom = new GameZoom();
        private bool virtualScreen, keepDesktop, fullRateHud, overlayFailed;
        private bool useGameOcclusion = true;
        private bool recenter = true;
        private bool screenAnchored;
        private bool runtimeOpen, failed, pacingChanged;
        private bool originalRunInBackground;
        private int originalVsync, originalFrameRate;
        private int lastStereoFrame = -1;
        private float lastStereoAt = float.NegativeInfinity;
        private Vector3 trackingOrigin;
        private Quaternion trackingYawInverse;
        private OverlayPose hudPose, screenPose;
        private IntPtr beginFrameEvent, renderEvent;
        private Camera sourceCamera, skippedDesktop;
        private bool reportedDesktopSkip;
        private string runtimeLog, lastMode;
        private uint resolutionPercent = 100;
        private int worldScalePercent;
        private float playerUnitsPerMetre = 1f;
        private bool compareOriginalScale;
        private float nextOpenAttempt;
        private bool zoomed;

        private IEnumerator Start()
        {
            try
            {
                Initialize();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                failed = true;
            }

            var endOfFrame = new WaitForEndOfFrame();
            while (!failed)
            {
                yield return endOfFrame;
                try
                {
                    RenderFrame();
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    failed = true;
                    StopRuntime();
                }
            }
        }

        private void Initialize()
        {
            if (GraphicsDeviceType.Direct3D11 != SystemInfo.graphicsDeviceType || IntPtr.Size != 8 ||
                Marshal.SizeOf(typeof(FrameData)) != 104 || Marshal.SizeOf(typeof(OverlayPose)) != 28)
                throw new InvalidOperationException("[Quern VR] Expected the x64 Direct3D 11 player and bridge ABI.");
            if (Native.QVR_AbiVersion() != Native.AbiVersion)
                throw new InvalidOperationException("[Quern VR] The managed and native plugins are from different builds.");

            string scaleArg = Environment.GetEnvironmentVariable("QUERNVR_RESOLUTION_PERCENT");
            if (uint.TryParse(scaleArg, out uint scale))
                resolutionPercent = (uint)Mathf.Clamp((int)Math.Min(scale, 150u), 25, 150);
            runtimeLog = Environment.GetEnvironmentVariable("QUERNVR_LOG") ??
                         Path.Combine(Environment.CurrentDirectory, "QuernVR.log");
            deviceProbe.Ensure(2, 2);
            beginFrameEvent = Native.QVR_BeginFrameEvent();
            renderEvent = Native.QVR_RenderEvent();
            worldScalePercent = ClampWorldScale(PlayerPrefs.GetInt(WorldScaleKey, DefaultWorldScale));
            Debug.Log("[Quern VR] F3 virtual screen, F6 recenter, Ctrl+[ / Ctrl+] world scale, " +
                      "Ctrl+\\ reset, Ctrl+F7 desktop render, Ctrl+F8 compare original scale, Ctrl+F9 HUD rate, " +
                      "Ctrl+F10 baked visibility.");
        }

        private void Update()
        {
            if (failed) return;
            if (Input.GetKeyDown(KeyCode.F3)) virtualScreen = !virtualScreen;
            if (Input.GetKeyDown(KeyCode.F6)) Recenter();
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
            if (Input.GetKeyDown(KeyCode.F7))
            {
                keepDesktop = !keepDesktop;
                Debug.Log("[Quern VR] Desktop gameplay render " + (keepDesktop ? "enabled." : "skipped."));
            }
            if (Input.GetKeyDown(KeyCode.F9))
            {
                fullRateHud = !fullRateHud;
                hud.Invalidate();
                Debug.Log("[Quern VR] HUD capture " + (fullRateHud ? "every stereo frame." : "up to 30 Hz."));
            }
            if (Input.GetKeyDown(KeyCode.F10))
            {
                useGameOcclusion = !useGameOcclusion;
                Debug.Log("[Quern VR] Baked visibility " + (useGameOcclusion ? "enabled where Quern uses it." : "disabled for VR eyes."));
            }
            if (!sourceCamera) return;
            if (Input.GetKeyDown(KeyCode.F8))
            {
                compareOriginalScale = !compareOriginalScale;
                ReportWorldScale();
            }
            else if (Input.GetKeyDown(KeyCode.Backslash)) SetWorldScale(DefaultWorldScale);
            else if (Input.GetKeyDown(KeyCode.LeftBracket)) SetWorldScale(worldScalePercent - WorldScaleStep);
            else if (Input.GetKeyDown(KeyCode.RightBracket)) SetWorldScale(worldScalePercent + WorldScaleStep);
        }

        private static int ClampWorldScale(int percent) => Mathf.Clamp(percent, 50, 200);

        private float UnitsPerMetre => compareOriginalScale ? 1f : playerUnitsPerMetre * 100f / worldScalePercent;

        private void SetWorldScale(int percent)
        {
            int scale = ClampWorldScale(percent);
            bool save = scale != worldScalePercent;
            if (!save && !compareOriginalScale) return;
            compareOriginalScale = false;
            worldScalePercent = scale;
            ReportWorldScale();
            if (!save) return;
            try
            {
                PlayerPrefs.SetInt(WorldScaleKey, scale);
                PlayerPrefs.Save();
            }
            catch (PlayerPrefsException error)
            {
                Debug.LogWarning("[Quern VR] World scale is applied for this session. Saving it failed: " + error.Message);
            }
        }

        private void ReportWorldScale()
        {
            if (compareOriginalScale)
                Debug.Log("[Quern VR] Original scale comparison (1.000 game units/metre).");
            else
                Debug.LogFormat("[Quern VR] World scale {0}% ({1:F3} game units/metre).", worldScalePercent, UnitsPerMetre);
        }

        private void RenderFrame()
        {
            RestoreDesktopCamera();
            if (!runtimeOpen)
            {
                float now = Time.realtimeSinceStartup;
                if (now < nextOpenAttempt) return;
                nextOpenAttempt = now + 5f;
                runtimeOpen = Native.QVR_Open(deviceProbe.Pointer, runtimeLog, resolutionPercent) == 1;
                if (!runtimeOpen) return;
                Recenter();
                hud.Invalidate();
            }

            int status = Native.QVR_Wait(out FrameData frame);
            if (status == 0) return;
            if (status < 0)
            {
                runtimeOpen = false;
                lastStereoAt = float.NegativeInfinity;
                RestorePacing();
                if (status == -2)
                {
                    Debug.LogError("[Quern VR] OpenXR image copy failed. See QuernVR.log for the native error.");
                    failed = true;
                }
                nextOpenAttempt = Time.realtimeSinceStartup + 5f;
                return;
            }

            try
            {
                if (beginFrameEvent != IntPtr.Zero) GL.IssuePluginEvent(beginFrameEvent, frame.Token);
                ApplyPacing();
                if (frame.CanRender == 0)
                {
                    lastStereoAt = float.NegativeInfinity;
                    return;
                }

                Camera camera = Camera.main;
                if (UseVirtualScreen(camera))
                {
                    lastStereoAt = float.NegativeInfinity;
                    ReportMode("Virtual screen");
                    hud.Invalidate();
                    if (!screenAnchored)
                    {
                        GetTrackingCenter(frame, out var origin, out var yaw);
                        screenPose = new OverlayPose(origin + yaw * (ScreenDistance * Vector3.forward), yaw);
                        screenAnchored = true;
                    }
                    IntPtr image = desktop.Capture(blit);
                    Native.QVR_QueueFrame(frame.Token, Time.frameCount, 0, image, IntPtr.Zero,
                                          IntPtr.Zero, 0, ref screenPose);
                }
                else
                {
                    screenAnchored = false;
                    ReportMode("Tracked stereo");
                    RenderStereo(frame, camera);
                }
            }
            finally
            {
                // Pair every successful xrWaitFrame with a render-thread callback.
                GL.IssuePluginEvent(renderEvent, frame.Token);
            }
        }

        private void LateUpdate()
        {
            if (pacingChanged) ApplyPacing();
            if (failed || !runtimeOpen) return;
            var camera = Camera.main;
            if (UseVirtualScreen(camera)) return;

            // Do the periodic canvas search before xrWaitFrame releases the stereo render.
            hud.RefreshCanvases(SceneManager.GetActiveScene());
            if (keepDesktop || Time.realtimeSinceStartup - lastStereoAt > 0.25f ||
                camera != sourceCamera || !camera.isActiveAndEnabled || camera.targetTexture) return;

            // Unity 5.6 renders the automatic desktop cameras after LateUpdate.
            // Restore the player's camera before the manual eye renders and next Update.
            skippedDesktop = camera;
            camera.enabled = false;
            if (reportedDesktopSkip) return;
            reportedDesktopSkip = true;
            Debug.Log("[Quern VR] Skipping the automatic desktop render in tracked gameplay.");
        }

        private void RestoreDesktopCamera()
        {
            if (skippedDesktop) skippedDesktop.enabled = true;
            skippedDesktop = null;
        }

        private bool UseVirtualScreen(Camera camera)
        {
            if (virtualScreen || !IsPlayerCamera(camera)) return true;
            var screens = ScreenManager.GetManager;
            return screens != null && screens.SomethingActive;
        }

        private static bool IsPlayerCamera(Camera camera)
        {
            if (!camera || camera.orthographic || camera.name != "Main Camera") return false;
            var holder = camera.transform.parent;
            return holder && holder.name == "CamHolder" && holder.parent && holder.parent.name == "PLAYER";
        }

        private void RenderStereo(FrameData frame, Camera camera)
        {
            int unityFrame = Time.frameCount;
            if (lastStereoFrame == unityFrame) return;
            if (sourceCamera != camera)
            {
                sourceCamera = camera;
                recenter = true;
                // The capsule and camera hierarchy are authored in player-local units.
                // Use the PLAYER root scale. CamHolder and the camera have their own visual scales.
                float rigScale = Mathf.Abs(camera.transform.parent.parent.lossyScale.y);
                playerUnitsPerMetre = rigScale > 0f && !float.IsInfinity(rigScale) ? rigScale : 1f;
                Debug.LogFormat("[Quern VR] Source camera '{0}' in '{1}', {2}.", camera.name,
                                camera.gameObject.scene.name, camera.actualRenderingPath);
                ReportWorldScale();
            }
            if (recenter) Center(frame);

            var trackingToGame = camera.transform.rotation * trackingYawInverse;
            var gameOrigin = camera.transform.position;
            float unitsPerMetre = UnitsPerMetre;
            float zoomScale = zoom.Scale(camera);
            bool zoomNow = zoomScale < 0.995f;
            if (zoomNow != zoomed)
            {
                zoomed = zoomNow;
                Debug.LogFormat("[Quern VR] Zoom {0} (frustum scale {1:F3}).", zoomed ? "active" : "released", zoomScale);
            }

            var leftView = new StereoView(frame.Left, gameOrigin, trackingOrigin, trackingToGame, unitsPerMetre, zoomScale);
            var rightView = new StereoView(frame.Right, gameOrigin, trackingOrigin, trackingToGame, unitsPerMetre, zoomScale);
            Matrix4x4? shared = null;
            if (StereoGeometry.TrySharedFrustum(leftView, rightView, camera.nearClipPlane, camera.farClipPlane,
                                                out Matrix4x4 common))
                shared = common;
            float lodFov = (leftView.VerticalFov + rightView.VerticalFov) * 0.5f;
            IntPtr overlay = CaptureHud(camera, out int revision);
            var cursor = FreeMouseCursor.Sample(camera);

            left.Render(camera, leftView, shared, lodFov, frame.Width, frame.Height, blit, useGameOcclusion, cursor);
            int rightFrame = Time.frameCount;
            right.Render(camera, rightView, shared, lodFov, frame.Width, frame.Height, blit, useGameOcclusion, cursor);
            if (unityFrame != rightFrame || rightFrame != Time.frameCount) return;

            Native.QVR_QueueFrame(frame.Token, unityFrame, rightFrame, left.Pointer, right.Pointer,
                                  overlay, revision, ref hudPose);
            lastStereoFrame = rightFrame;
            lastStereoAt = Time.realtimeSinceStartup;
        }

        private IntPtr CaptureHud(Camera camera, out int revision)
        {
            revision = 0;
            if (overlayFailed) return IntPtr.Zero;
            try
            {
                return hud.Capture(camera, SceneManager.GetActiveScene(), Screen.width, Screen.height,
                                   fullRateHud, blit, out revision);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Quern VR] HUD capture failed. F3 opens the desktop view.");
                Debug.LogException(error);
                overlayFailed = true;
                return IntPtr.Zero;
            }
        }

        internal void Recenter()
        {
            recenter = true;
            screenAnchored = false;
        }

        private static void GetTrackingCenter(FrameData frame, out Vector3 origin, out Quaternion yaw)
        {
            origin = (frame.Left.Position + frame.Right.Position) * 0.5f;
            var head = Quaternion.Slerp(frame.Left.Rotation, frame.Right.Rotation, 0.5f);
            var forward = Vector3.ProjectOnPlane(head * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude <= 0.0001f)
                forward = Vector3.Cross(head * Vector3.right, Vector3.up);
            yaw = Quaternion.LookRotation(forward, Vector3.up);
        }

        private void Center(FrameData frame)
        {
            GetTrackingCenter(frame, out trackingOrigin, out var yaw);
            trackingYawInverse = Quaternion.Inverse(yaw);
            hudPose = new OverlayPose(trackingOrigin + yaw * (ScreenDistance * Vector3.forward), yaw);
            recenter = false;
            Debug.Log("[Quern VR] Tracking recentered.");
        }

        private void ReportMode(string mode)
        {
            if (lastMode == mode) return;
            lastMode = mode;
            Debug.Log("[Quern VR] " + mode);
        }

        private void ApplyPacing()
        {
            if (!pacingChanged)
            {
                originalVsync = QualitySettings.vSyncCount;
                originalFrameRate = Application.targetFrameRate;
                originalRunInBackground = Application.runInBackground;
                Application.runInBackground = true;
                pacingChanged = true;
            }
            if (QualitySettings.vSyncCount != 0)
            {
                originalVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
            }
            if (Application.targetFrameRate != -1)
            {
                originalFrameRate = Application.targetFrameRate;
                Application.targetFrameRate = -1;
            }
        }

        private void RestorePacing()
        {
            if (!pacingChanged) return;
            QualitySettings.vSyncCount = originalVsync;
            Application.targetFrameRate = originalFrameRate;
            Application.runInBackground = originalRunInBackground;
            pacingChanged = false;
        }

        private void StopRuntime()
        {
            RestoreDesktopCamera();
            if (runtimeOpen)
            {
                Native.QVR_Stop();
                GL.IssuePluginEvent(renderEvent, -1);
                runtimeOpen = false;
            }
            RestorePacing();
        }

        private void OnDestroy()
        {
            StopRuntime();
            left.Dispose();
            right.Dispose();
            hud.Dispose();
            desktop.Dispose();
            blit.Dispose();
            deviceProbe.Dispose();
        }
    }
}
