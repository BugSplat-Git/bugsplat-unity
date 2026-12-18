using System;
using System.Collections.Generic;
using BugSplatUnity.Runtime.Native;
using UnityEngine;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    // Process-wide, so BugSplatBreadcrumbs.Add needs no client. Off until a client created with
    // CaptureBreadcrumbs turns it on.
    internal static class BreadcrumbStore
    {
        internal const string LogCategory = "log";
        internal const string ErrorCategory = "error";

        private static volatile bool enabled;
        private static volatile bool captureLogs = true;
        private static volatile bool captureReports = true;
        private static volatile int minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
        private static volatile Func<BugSplatBreadcrumb, bool> beforeAdd;

        [ThreadStatic]
        private static bool filtering;

        public static Func<BugSplatBreadcrumb, bool> BeforeAdd
        {
            get => beforeAdd;
            set => beforeAdd = value;
        }

        public static bool Enabled => enabled;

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

        public static void AddBreadcrumb(string message, string category, BugSplatBreadcrumbLevel level, IReadOnlyDictionary<string, string> data)
        {
            if (!enabled)
            {
                return;
            }

            if (beforeAdd != null && !Filter(ref message, ref category, level, ref data))
            {
                return;
            }

            NativeRings.AddBreadcrumb(category, level, message, data);
        }

        public static void AddLogMessage(string message, LogType type)
        {
            if (!enabled || !captureLogs)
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

            NativeRings.AddLogLine(category, level, message, data);
        }

        private static bool Filter(ref string message, ref string category, BugSplatBreadcrumbLevel level,
            ref IReadOnlyDictionary<string, string> data)
        {
            var filter = beforeAdd;
            if (filter == null)
            {
                return true;
            }

            if (filtering)
            {
                return false;
            }

            var entry = new BugSplatBreadcrumb { Message = message, Category = category, Level = level, Data = data };
            filtering = true;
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
                filtering = false;
            }

            message = entry.Message;
            category = entry.Category;
            data = entry.Data;

            // The filter is the game's code and can take a while. An entry it held while capture stopped is not kept.
            return enabled;
        }

        public static void AddReport(string exceptionType, string message)
        {
            if (!enabled || !captureReports || !NativeRings.BreadcrumbsOn)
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
            if (!enabled || !captureReports || !NativeRings.BreadcrumbsOn)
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

        // Tests only.
        internal static void ResetForTests()
        {
            enabled = false;
            captureLogs = true;
            captureReports = true;
            minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
            beforeAdd = null;
        }
    }
}
