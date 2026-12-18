using System;
using System.Collections.Generic;
using BugSplatUnity.Runtime.Breadcrumbs;

namespace BugSplatUnity
{
    /// <summary>
    /// How important an event or log message is.
    /// </summary>
    public enum BugSplatBreadcrumbLevel : byte
    {
        Debug = 0,
        Info = 1,
        Warning = 2,
        Error = 3,
        Fatal = 4
    }

    /// <summary>
    /// An event or captured log message on its way into the buffer, as BeforeAdd sees it.
    /// </summary>
    public sealed class BugSplatBreadcrumb
    {
        public string Message { get; set; }
        public string Category { get; set; }
        public BugSplatBreadcrumbLevel Level { get; internal set; }
        public IReadOnlyDictionary<string, string> Data { get; set; }

        /// <summary>
        /// True for a message captured from Unity's log, false for an event.
        /// </summary>
        public bool IsLogLine { get; internal set; }
    }

    /// <summary>
    /// Experimental: the breadcrumbs API and file format may change. Breadcrumbs are a timeline of the moments
    /// before a crash. Each entry is either an event, recorded by BugSplat or by your code ("Level loaded",
    /// "Purchase started"), or a warning or error copied from Unity's log. BugSplat keeps the most recent ones in
    /// memory, log messages apart so log spam can never push events out, and attaches them to reports as
    /// breadcrumbs.bsb.
    /// Breadcrumbs are off by default: turn them on with CaptureBreadcrumbs on BugSplatOptions. Every call is safe
    /// from any thread, works with replay off, and does nothing while breadcrumbs are off, which includes the time
    /// before BugSplat initializes.
    /// </summary>
    public static class BugSplatBreadcrumbs
    {
        internal const string DefaultCategory = "default";

        /// <summary>
        /// Called with each event and captured log message before it is kept, on the thread that added or logged
        /// it, which for log messages can be any thread. IsLogLine says which it is. Return false to drop it; a filter
        /// that throws drops it too. It may change Message, Category and Data. Setting it costs one small allocation
        /// per entry; leave it null otherwise.
        /// </summary>
        public static Func<BugSplatBreadcrumb, bool> BeforeAdd
        {
            get => BreadcrumbStore.BeforeAdd;
            set => BreadcrumbStore.BeforeAdd = value;
        }

        /// <summary>
        /// Add an Info event in the default category. Does nothing while breadcrumbs are off.
        /// </summary>
        public static void Add(string message)
        {
            BreadcrumbStore.AddBreadcrumb(message, DefaultCategory, BugSplatBreadcrumbLevel.Info, null);
        }

        /// <summary>
        /// Add an event. Use a short, stable message; an event that repeats the previous one exactly is
        /// counted on that entry instead of taking a new one. Category is a short tag such as "navigation", "ui"
        /// or "network". Data holds a few extra values, stored as a JSON object of strings. Does nothing while
        /// breadcrumbs are off.
        /// </summary>
        public static void Add(string message, string category, BugSplatBreadcrumbLevel level = BugSplatBreadcrumbLevel.Info,
            IReadOnlyDictionary<string, string> data = null)
        {
            BreadcrumbStore.AddBreadcrumb(message, category, level, data);
        }
    }
}
