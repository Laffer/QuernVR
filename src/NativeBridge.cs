using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace QuernVR
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct EyeData
    {
        private float px, py, pz;
        private float qx, qy, qz, qw;
        private float left, right, up, down;

        // OpenXR looks down -Z. Unity transforms look down +Z.
        internal Vector3 Position => new Vector3(px, py, -pz);
        internal Quaternion Rotation => new Quaternion(-qx, -qy, qz, qw);
        internal Vector4 Tangents => new Vector4(Mathf.Tan(left), Mathf.Tan(right),
                                                  Mathf.Tan(down), Mathf.Tan(up));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameData
    {
        internal int Token, CanRender, Width, Height;
        internal EyeData Left, Right;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OverlayPose
    {
        private float qx, qy, qz, qw;
        private float px, py, pz;

        internal OverlayPose(Vector3 position, Quaternion rotation)
        {
            px = position.x;
            py = position.y;
            pz = -position.z;
            qx = -rotation.x;
            qy = -rotation.y;
            qz = rotation.z;
            qw = rotation.w;
        }
    }

    internal static class Native
    {
        private const string Bridge = "QuernVRNative.dll";
        internal const int AbiVersion = 3;

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int QVR_AbiVersion();

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int QVR_Open(IntPtr resource, string logPath, uint scale);

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int QVR_Wait(out FrameData frame);

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void QVR_QueueFrame(int token, int firstFrame, int secondFrame,
                                                   IntPtr left, IntPtr right, IntPtr hud,
                                                   int hudRevision, ref OverlayPose pose);

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr QVR_BeginFrameEvent();

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr QVR_RenderEvent();

        [DllImport(Bridge, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void QVR_Stop();
    }
}
