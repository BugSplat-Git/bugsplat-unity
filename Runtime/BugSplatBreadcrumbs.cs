using System;
using System.Collections.Generic;
using BugSplatUnity.Runtime.Breadcrumbs;

namespace BugSplatUnity
{
    /// <summary>
    /// How important a breadcrumb is.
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
    /// A breadcrumb on its way into the buffer, as BeforeAdd sees it.
    /// </summary>
    public sealed class BugSplatBreadcrumb
    {
        public string Message { get; set; }
        public string Category { get; set; }
        public BugSplatBreadcrumbLevel Level { get; internal set; }
        public IReadOnlyDictionary<string, string> Data { get; set; }
    }

    /// <summary>
    /// Breadcrumbs are short markers of what happened before a crash or error ("Level loaded", "Purchase
    /// started"). BugSplat keeps the most recent ones in memory, with the warnings and errors from Unity's log
    /// kept apart so log spam can never push them out, and attaches them to reports as bugsplat-breadcrumbs.bsb.
    /// Every call is safe from any thread, works before BugSplat initializes, and works with session replay off.
    /// </summary>
    public static class BugSplatBreadcrumbs
    {
        internal const string DefaultCategory = "default";

        /// <summary>
        /// Called with each breadcrumb before it is kept, on the thread that added it. Return false to drop it.
        /// It may change the breadcrumb's Message, Category and Data. Setting it costs one small allocation per
        /// breadcrumb; leave it null otherwise. Log lines are not passed through it.
        /// </summary>
        public static Func<BugSplatBreadcrumb, bool> BeforeAdd
        {
            get => BreadcrumbStore.BeforeAdd;
            set => BreadcrumbStore.BeforeAdd = value;
        }

        /// <summary>
        /// Add an Info breadcrumb in the default category.
        /// </summary>
        public static void Add(string message)
        {
            BreadcrumbStore.AddBreadcrumb(message, DefaultCategory, BugSplatBreadcrumbLevel.Info, null);
        }

        /// <summary>
        /// Add a breadcrumb. Use a short, stable message; a breadcrumb that repeats the previous one exactly is
        /// counted on that entry instead of taking a new one. Category is a short tag such as "navigation", "ui"
        /// or "network". Data holds a few extra values, stored as a JSON object of strings.
        /// </summary>
        public static void Add(string message, string category, BugSplatBreadcrumbLevel level = BugSplatBreadcrumbLevel.Info,
            IReadOnlyDictionary<string, string> data = null)
        {
            BreadcrumbStore.AddBreadcrumb(message, category, level, data);
        }
    }
}
