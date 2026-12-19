using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BugSplatUnity.Runtime.Util
{
    /// <summary>
    /// The OS and architecture a report came from, worded like BugSplat's native SDKs:
    /// <c>Windows 11 10.0.26200 x64</c>, <c>Android 13 (TE1A.220922.031) arm64-v8a</c>.
    /// </summary>
    internal static class ReportEnvironment
    {
        private static string current;

        // Null until a BugSplat instance exists. Reports are posted from worker threads, which can't read SystemInfo.
        public static string Current => current;

        public static void Capture()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            current = DescribeBrowser(SystemInfo.deviceModel, SystemInfo.operatingSystem);
#else
            current = Describe(SystemInfo.operatingSystem, RuntimeInformation.ProcessArchitecture);
#endif
        }

        public static string Describe(string operatingSystem, Architecture architecture)
        {
            var os = NormalizeOperatingSystem(operatingSystem);
            return os.Length == 0 ? null : $"{os} {ArchitectureName(architecture, os.StartsWith("Android"))}";
        }

        public static string DescribeBrowser(string browser, string operatingSystem)
        {
            // "Chrome 142.0.0.0" to "Chrome 142"
            var name = Regex.Match(browser ?? string.Empty, @"^\s*(\D+ \d+)").Groups[1].Value;
            // No OS version: browsers report a frozen one, such as macOS 10.15.7 and Windows 10
            var os = Regex.Match(operatingSystem ?? string.Empty, @"^\D*").Value.Trim();
            os = os.StartsWith("Unknown OS") ? string.Empty : os.Replace("MacOS", "macOS").Replace("iPhoneOS", "iOS");
            var environment = $"{name} {os}".Trim();
            return environment.Length == 0 ? null : environment;
        }

        private static string NormalizeOperatingSystem(string operatingSystem)
        {
            var os = operatingSystem ?? string.Empty;
            // "Android OS 13 / API-33 (TE1A.220922.031/9012097)" to "Android 13 (TE1A.220922.031)"
            os = Regex.Replace(os, @"^Android OS (\S+) / API-\d+ \(([^/)]+)[^)]*\)", "Android $1 ($2)");
            // "Windows 11  (10.0.26200) 64bit" to "Windows 11 10.0.26200"
            os = Regex.Replace(os, @"^(Windows .*?)\s*\((\d[\d.]*)\)", "$1 $2");
            os = Regex.Replace(os, @"^Mac OS X\b", "macOS");
            os = Regex.Replace(os, @"\s*\b(64|32)bit\b", string.Empty);
            return Regex.Replace(os, @"\s+", " ").Trim();
        }

        private static string ArchitectureName(Architecture architecture, bool android)
        {
            switch (architecture)
            {
                case Architecture.X64: return android ? "x86_64" : "x64";
                case Architecture.X86: return "x86";
                case Architecture.Arm64: return android ? "arm64-v8a" : "arm64";
                case Architecture.Arm: return android ? "armeabi-v7a" : "arm";
                default: return architecture.ToString().ToLowerInvariant();
            }
        }
    }
}
