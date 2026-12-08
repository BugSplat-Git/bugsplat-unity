using System;
using System.Collections.Generic;
using BugSplatUnity.Runtime.Native;
using UnityEngine;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    internal static class BreadcrumbStore
    {
        internal const string LogCategory = "unity";
        internal const string ErrorCategory = "error";

        private static volatile bool enabled = true;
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

        public static void AddBreadcrumb(string message, string category, BugSplatBreadcrumbLevel level, IReadOnlyDictionary<string, string> data)
        {
            if (!enabled)
            {
                return;
            }

            if (beforeAdd != null && !Filter(false, ref message, ref category, level, ref data))
            {
                return;
            }

            NativeRings.AddBreadcrumb(category, level, message, data);
        }

        public static void AddLogLine(string message, LogType type)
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
            if (beforeAdd != null)
            {
                IReadOnlyDictionary<string, string> data = null;
                if (!Filter(true, ref message, ref category, level, ref data))
                {
                    return;
                }
            }

            NativeRings.AddLogLine(category, level, message);
        }

        // A log line keeps no data, so data a filter sets on one is dropped.
        private static bool Filter(bool isLogLine, ref string message, ref string category, BugSplatBreadcrumbLevel level,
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

            var entry = new BugSplatBreadcrumb { Message = message, Category = category, Level = level, Data = data, IsLogLine = isLogLine };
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
            return true;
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

        // A Unity log message for an exception reads "Type: message".
        public static void AddReport(string logMessage)
        {
            if (!enabled || !captureReports || !NativeRings.BreadcrumbsOn)
            {
                return;
            }

            var text = logMessage ?? string.Empty;
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            var type = colon > 0 ? text.Substring(0, colon) : string.Empty;
            if (type.Length == 0 || type.IndexOf(' ') >= 0)
            {
                AddReport("Error", text);
                return;
            }

            AddReport(type, text.Substring(colon + 2));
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
            enabled = true;
            captureLogs = true;
            captureReports = true;
            minimumLogLevel = (int)BugSplatBreadcrumbLevel.Warning;
            beforeAdd = null;
        }
    }
}
