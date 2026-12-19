using System;
using System.Runtime.InteropServices;
using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Util;
using UnityEngine;

namespace BugSplatUnity.Runtime.Client
{
    // BugSplat.dll's breadcrumb and replay calls, behind an interface so tests can run without the DLL.
    internal interface IWindowsRecorderApi
    {
        bool SetBreadcrumbs(bool enabled, uint slots);
        bool AddBreadcrumb(string category, int level, string message, string dataJson);
        bool ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight);
        bool ReplayAddFrame(IntPtr jpeg, int size, uint width, uint height, long captureTimeUs);
        void ReplayEnd();
        long SessionClockUs();
    }

    // Creates the sinks that hand breadcrumbs and frames to BugSplat.dll, which keeps its own copy in memory and
    // attaches it to native crash and hang reports.
    internal sealed class WindowsRecorder
    {
        internal const string ExportsMissingMessage =
            "BugSplat: this BugSplat.dll can't record breadcrumbs or replay (it needs bugsplat-windows 9.11.0 or newer), " +
            "so native crash and hang reports are sent without them. On Xbox, update the BugSplat Xbox package.";

        private readonly IWindowsRecorderApi api;
        private bool? available;

        public WindowsRecorder(IWindowsRecorderApi api)
        {
            this.api = api;
        }

        public IReplaySink CreateBreadcrumbSink()
        {
            return Available() ? new WindowsBreadcrumbSink(api) : null;
        }

        public IReplaySink CreateReplaySink()
        {
            return Available() ? new WindowsReplaySink(api) : null;
        }

        // Windows players load the BugSplat.dll this package ships. An Xbox player loads the one in the BugSplat Xbox
        // package, which can be older. All the recorder exports arrived in the same release, and the clock is the one
        // that can be called before BugSplat_Init, so it is asked once for all of them.
        private bool Available()
        {
            if (!available.HasValue)
            {
                try
                {
                    api.SessionClockUs();
                    available = true;
                }
                catch (EntryPointNotFoundException)
                {
                    available = false;
                    Debug.LogWarning(ExportsMissingMessage);
                }
                catch (DllNotFoundException)
                {
                    // Starting the native crash reporter logs this one.
                    available = false;
                }
            }

            return available.Value;
        }
    }

    internal sealed class WindowsBreadcrumbSink : INativeMemorySink
    {
        private readonly IWindowsRecorderApi api;

        public WindowsBreadcrumbSink(IWindowsRecorderApi api)
        {
            this.api = api;
        }

        public string AttachmentPath => null;

        public void Attach(IntPtr blob, int size)
        {
            if (!api.SetBreadcrumbs(true, (uint)Bsb1.DefaultLanes[0].SlotCount))
            {
                throw new InvalidOperationException("BugSplat.dll could not turn breadcrumbs on");
            }
        }

        // Called for every breadcrumb, in order, under the buffer's lock. BugSplat.dll stamps it with its own clock
        // and counts repeats itself.
        public void Add(byte level, string category, string message, string dataJson)
        {
            api.AddBreadcrumb(category, level, message ?? string.Empty, dataJson);
        }

        public void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset)
        {
        }

        public void Detach()
        {
            api.SetBreadcrumbs(false, 0);
        }
    }

    internal sealed class WindowsReplaySink : INativeMemorySink
    {
        private readonly IWindowsRecorderApi api;

        public WindowsReplaySink(IWindowsRecorderApi api)
        {
            this.api = api;
        }

        public string AttachmentPath => null;

        // The sizes come from the ring's header (see Bsr1.BuildHeader), so both recordings keep the same frames.
        public void Attach(IntPtr blob, int size)
        {
            if (!api.ReplayBegin(
                    (uint)Marshal.ReadInt32(blob, 16),
                    (uint)Marshal.ReadInt32(blob, 20),
                    (uint)Marshal.ReadInt32(blob, 44),
                    (ushort)Marshal.ReadInt16(blob, 48),
                    (ushort)Marshal.ReadInt16(blob, 50)))
            {
                throw new InvalidOperationException("BugSplat.dll could not start a replay recording");
            }
        }

        // Called under the ring's lock once the frame is in its slot. Its directory entry has the JPEG's length, the
        // dimensions and the capture time (see ReplayRing.Write).
        public void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset)
        {
            // BugSplat.dll times breadcrumbs and frames on its own clock, so the frame's age is taken off that clock.
            var ageUs = SessionClock.NowUs() - Marshal.ReadInt64(blob, entryOffset + 16);
            api.ReplayAddFrame(
                blob + slotOffset,
                Marshal.ReadInt32(blob, entryOffset + 4),
                (ushort)Marshal.ReadInt16(blob, entryOffset + 12),
                (ushort)Marshal.ReadInt16(blob, entryOffset + 14),
                api.SessionClockUs() - ageUs);
        }

        public void Detach()
        {
            api.ReplayEnd();
        }
    }

#if (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
    internal sealed class WindowsRecorderDll : IWindowsRecorderApi
    {
        private const string BugSplatDll = "BugSplat";

        public bool SetBreadcrumbs(bool enabled, uint slots) => BugSplat_SetBreadcrumbs(enabled ? 1 : 0, slots) == 1;

        public bool AddBreadcrumb(string category, int level, string message, string dataJson) =>
            BugSplat_AddBreadcrumbEx(category, level, message, dataJson) == 1;

        public bool ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight) =>
            BugSplat_ReplayBegin(slotCount, slotCapacity, intervalMs, maxWidth, maxHeight) == 1;

        public bool ReplayAddFrame(IntPtr jpeg, int size, uint width, uint height, long captureTimeUs) =>
            BugSplat_ReplayAddFrame(jpeg, (UIntPtr)(uint)size, width, height, captureTimeUs) == 1;

        public void ReplayEnd() => BugSplat_ReplayEnd();

        public long SessionClockUs() => BugSplat_SessionClockUs();

        // Exported since bugsplat-windows 9.11.0.
        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_SetBreadcrumbs(int enabled, uint slots);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_AddBreadcrumbEx(string category, int level, string message, string dataJson);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_ReplayAddFrame(IntPtr jpeg, UIntPtr size, uint width, uint height, long captureTimeUs);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_ReplayEnd();

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern long BugSplat_SessionClockUs();
    }
#endif
}
