using System;
using System.Collections.Generic;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Util;
using UnityEngine;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    // Process-wide, so BugSplatBreadcrumbs.Add needs no client. Off, with no buffer, until a client created with
    // CaptureBreadcrumbs turns it on.
    internal static class BreadcrumbStore
    {
        internal const int BreadcrumbLane = 0;
        internal const int LogLane = 1;
        internal const string LogCategory = "unity";
        internal const string ErrorCategory = "error";

        private static readonly object createGate = new object();
        private static volatile BreadcrumbBuffer buffer;
        private static volatile bool enabled;
        private static volatile bool captureLogs = true;
        private static volatile bool captureReports = true;
        private static volatile int minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
        private static volatile Func<BugSplatBreadcrumb, bool> beforeAdd;

        [ThreadStatic]
        private static bool writing;

        public static Func<BugSplatBreadcrumb, bool> BeforeAdd
        {
            get => beforeAdd;
            set => beforeAdd = value;
        }

        public static bool Enabled => enabled;

        public static BreadcrumbBuffer Buffer => buffer;

        public static void Configure(bool breadcrumbs, bool logs, BugSplatBreadcrumbLevel minimumLog, bool reports)
        {
            enabled = breadcrumbs;
            captureLogs = logs;
            minimumLogLevel = (int)minimumLog;
            captureReports = reports;
        }

        public static void Disable()
        {
            enabled = false;
        }

        public static BreadcrumbBuffer EnsureBuffer()
        {
            var current = buffer;
            if (current != null)
            {
                return current;
            }

            lock (createGate)
            {
                if (buffer == null)
                {
                    try
                    {
                        buffer = new BreadcrumbBuffer(Bsb1.DefaultLanes, SessionClock.StartUs, SessionClock.SessionId, SdkInfo.Name, SdkInfo.Version, SessionClock.NowUs);
                    }
                    catch (Exception)
                    {
                        enabled = false;
                    }
                }

                return buffer;
            }
        }

        public static void AddBreadcrumb(string message, string category, BugSplatBreadcrumbLevel level, IReadOnlyDictionary<string, string> data)
        {
            if (!enabled || writing)
            {
                return;
            }

            if (beforeAdd != null && !Filter(false, ref message, ref category, level, ref data))
            {
                return;
            }

            Write(BreadcrumbLane, (byte)level, category, message, data);
        }

        public static void AddLogLine(string message, LogType type)
        {
            if (!enabled || !captureLogs || writing)
            {
                return;
            }

            var level = LevelOf(type);
            if ((int)level < minimumLogLevel)
            {
                return;
            }

            var category = LogCategory;
            IReadOnlyDictionary<string, string> data = null;
            if (beforeAdd != null && !Filter(true, ref message, ref category, level, ref data))
            {
                return;
            }

            Write(LogLane, (byte)level, category, message, data);
        }

        private static bool Filter(bool isLogLine, ref string message, ref string category, BugSplatBreadcrumbLevel level,
            ref IReadOnlyDictionary<string, string> data)
        {
            var filter = beforeAdd;
            if (filter == null)
            {
                return true;
            }

            var entry = new BugSplatBreadcrumb { Message = message, Category = category, Level = level, Data = data, IsLogLine = isLogLine };
            writing = true;
            try
            {
                if (!filter(entry))
                {
                    return false;
                }
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                writing = false;
            }

            message = entry.Message;
            category = entry.Category;
            data = entry.Data;
            return true;
        }

        public static void AddReport(string exceptionType, string message)
        {
            if (!enabled || !captureReports)
            {
                return;
            }

            var data = string.IsNullOrEmpty(message) ? null : new Dictionary<string, string> { { "message", message } };
            AddBreadcrumb($"Exception reported: {exceptionType}", ErrorCategory, BugSplatBreadcrumbLevel.Error, data);
        }

        // A Unity log message for an exception reads "Type: message". Only the type is kept: the rest is log text, which
        // CaptureLogMessages and a BeforeAdd that checks IsLogLine must be able to leave out.
        public static void AddReport(string logMessage)
        {
            // Checked here too, so that nothing is parsed or allocated while either is off.
            if (!enabled || !captureReports)
            {
                return;
            }

            var text = logMessage ?? string.Empty;
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            var type = colon > 0 ? text.Substring(0, colon) : string.Empty;
            AddReport(type.Length == 0 || type.IndexOf(' ') >= 0 ? "Error" : type, null);
        }

        public static byte[] Snapshot()
        {
            return enabled ? buffer?.Snapshot() : null;
        }

        public static void AttachSink(IReplaySink sink)
        {
            var target = EnsureBuffer();
            if (target == null)
            {
                throw new InvalidOperationException("the breadcrumb buffer could not be allocated");
            }

            // A file sink opens in Attach, after SetSink has closed the previous sink, which may hold the same file.
            target.SetSink(sink);
        }

        // Waits for writes in progress, then stops mirroring breadcrumbs to the native file. The buffer keeps recording.
        public static void DetachSink()
        {
            buffer?.SetSink(null);
        }

        internal static BugSplatBreadcrumbLevel LevelOf(LogType type)
        {
            switch (type)
            {
                case LogType.Warning:
                    return BugSplatBreadcrumbLevel.Warning;
                case LogType.Error:
                case LogType.Assert:
                case LogType.Exception:
                    return BugSplatBreadcrumbLevel.Error;
                default:
                    return BugSplatBreadcrumbLevel.Info;
            }
        }

        private static void Write(int lane, byte level, string category, string message, IReadOnlyDictionary<string, string> data)
        {
            var target = EnsureBuffer();
            if (target == null)
            {
                return;
            }

            writing = true;
            try
            {
                target.Add(lane, level, category, message ?? string.Empty, data, true);
            }
            finally
            {
                writing = false;
            }
        }

        // Tests only: a fresh buffer, as if the process had just started.
        internal static void ResetForTests()
        {
            lock (createGate)
            {
                buffer = null;
                enabled = false;
                captureLogs = true;
                captureReports = true;
                minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
                beforeAdd = null;
            }
        }
    }
}
