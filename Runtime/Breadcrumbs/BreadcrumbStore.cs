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
        internal const string LogCategory = "log";
        internal const string ErrorCategory = "error";

        private static readonly object createGate = new object();
        private static volatile BreadcrumbBuffer buffer;
        private static volatile bool enabled;
        private static volatile bool captureLogs = true;
        private static volatile bool captureReports = true;
        private static volatile int minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
        private static volatile Func<BugSplatBreadcrumb, bool> beforeAdd;

        // Goes up each time capture is configured or stopped. An entry carries the value it started under, and the
        // buffer rejects it if that has changed by the time it is written, for example after a wait in BeforeAdd.
        private static volatile int epoch;

        [ThreadStatic]
        private static bool writing;

        public static Func<BugSplatBreadcrumb, bool> BeforeAdd
        {
            get => beforeAdd;
            set => beforeAdd = value;
        }

        public static bool Enabled => enabled;

        public static BreadcrumbBuffer Buffer => buffer;

        // The file a client's native sink keeps up to date with the buffer, or null when there is none.
        public static string FilePath => buffer?.FilePath;

        public static void Configure(bool breadcrumbs, bool logs, BugSplatBreadcrumbLevel minimumLog, bool reports)
        {
            lock (createGate)
            {
                enabled = breadcrumbs;
                captureLogs = logs;
                minimumLogLevel = (int)minimumLog;
                captureReports = reports;
                AdvanceEpoch();
            }
        }

        public static void Disable()
        {
            lock (createGate)
            {
                enabled = false;
                AdvanceEpoch();
            }
        }

        // Waits for a write in progress. Once this returns, nothing that started under the earlier settings is written.
        private static void AdvanceEpoch()
        {
            var next = epoch + 1;
            epoch = next;
            buffer?.SetEpoch(next);
        }

        public static BreadcrumbBuffer EnsureBuffer()
        {
            return EnsureBuffer(null);
        }

        // started is the value of epoch a breadcrumb began under. If capture has been configured or stopped since, no
        // buffer is created for it, so one that was waiting in BeforeAdd allocates nothing after capture stops.
        private static BreadcrumbBuffer EnsureBuffer(int? started)
        {
            var current = buffer;
            if (current != null)
            {
                return current;
            }

            lock (createGate)
            {
                if (buffer == null && (!started.HasValue || started.Value == epoch))
                {
                    try
                    {
                        var created = new BreadcrumbBuffer(Bsb1.DefaultLanes, SessionClock.StartUs, SessionClock.SessionId, SdkInfo.Name, SdkInfo.Version, SessionClock.NowUs);
                        created.SetEpoch(epoch);
                        buffer = created;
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
            // Read before the switch: if capture stops in between, the entry carries the earlier value and is rejected.
            var started = epoch;
            if (!enabled || writing)
            {
                return;
            }

            if (beforeAdd != null && !Filter(ref message, ref category, level, ref data))
            {
                return;
            }

            Write((byte)level, category, message, data, started);
        }

        public static void AddLogMessage(string message, LogType type)
        {
            var started = epoch;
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
            if (beforeAdd != null && !Filter(ref message, ref category, level, ref data))
            {
                return;
            }

            Write((byte)level, category, message, data, started);
        }

        private static bool Filter(ref string message, ref string category, BugSplatBreadcrumbLevel level,
            ref IReadOnlyDictionary<string, string> data)
        {
            var filter = beforeAdd;
            if (filter == null)
            {
                return true;
            }

            var entry = new BugSplatBreadcrumb { Message = message, Category = category, Level = level, Data = data };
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
        // CaptureLogMessages and a BeforeAdd that checks for category "log" must be able to leave out. Text logged with
        // LogType.Exception can start with anything, so the part before the colon is kept only if it reads as the name
        // of an exception type.
        public static void AddReport(string logMessage)
        {
            // Checked here too, so that nothing is parsed or allocated while either is off.
            if (!enabled || !captureReports)
            {
                return;
            }

            var text = logMessage ?? string.Empty;
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            AddReport(IsExceptionTypeName(text, colon) ? text.Substring(0, colon) : "Error", null);
        }

        // The characters of a type name, ending in "Exception" as exception types do by convention.
        private static bool IsExceptionTypeName(string text, int length)
        {
            const string suffix = "Exception";
            if (length < suffix.Length || string.CompareOrdinal(text, length - suffix.Length, suffix, 0, suffix.Length) != 0)
            {
                return false;
            }

            for (var i = 0; i < length; i++)
            {
                var c = text[i];
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '.' && c != '+' && c != '`')
                {
                    return false;
                }
            }

            return true;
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

        private static void Write(byte level, string category, string message, IReadOnlyDictionary<string, string> data, int started)
        {
            var target = EnsureBuffer(started);
            if (target == null)
            {
                return;
            }

            writing = true;
            try
            {
                target.Add(0, level, category, message ?? string.Empty, data, true, started);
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
                epoch = epoch + 1;
                captureLogs = true;
                captureReports = true;
                minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
                beforeAdd = null;
            }
        }
    }
}
