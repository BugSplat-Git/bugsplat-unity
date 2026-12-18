using System;
using System.IO;
using UnityEngine;

namespace BugSplatUnity.Runtime.Util
{
    /// <summary>
    /// Gives Path.GetTempPath() a folder the app can write on Android.
    ///
    /// The player reads the temp path from the TMPDIR, TMP or TEMP environment variable. An Android 11 app
    /// starts with none of them set, and the path falls back to /data/local/tmp, which an app cannot write.
    /// A managed report is written to a folder under the temp path before it uploads (by
    /// BugSplatDotNetStandard, which takes no folder of its own), so the post failed before anything was sent.
    ///
    /// TMPDIR belongs to the whole process: once it is set here, other code in the app that asks for a temp
    /// folder gets the new one too. So a temp path that works is left as it is, whoever set it.
    ///
    /// Called in IL2CPP players only, which read the variables on every call. Unity's Mono keeps the first
    /// temp path it returns, and the check below asks for it, so setting TMPDIR is not expected to change
    /// Path.GetTempPath() in a Mono player. No Mono player was run, so a Mono player is left as it was.
    /// </summary>
    internal static class AndroidTempDirectory
    {
        internal const string VariableName = "TMPDIR";

        /// <summary>
        /// Sets TMPDIR to temporaryCachePath when a folder cannot be created under the current temp path
        /// and can be created under temporaryCachePath, and says whether it did. Pass
        /// Application.temporaryCachePath, which only the main thread can read. A failure costs this fix
        /// only: it is logged and startup goes on.
        /// </summary>
        internal static bool EnsureWritable(
            string temporaryCachePath,
            Func<string> getTempPath = null,
            Func<string, bool> canCreateFolderIn = null,
            Action<string, string> setVariable = null)
        {
            try
            {
                canCreateFolderIn = canCreateFolderIn ?? CanCreateFolderIn;

                var tempPath = (getTempPath ?? Path.GetTempPath)();
                if (canCreateFolderIn(tempPath))
                {
                    return false;
                }

                if (!canCreateFolderIn(temporaryCachePath))
                {
                    Debug.LogWarning($"BugSplat warning: the app cannot write to its temp folder \"{tempPath}\" or to Application.temporaryCachePath \"{temporaryCachePath}\". Managed reports need a temp folder the app can write.");
                    return false;
                }

                (setVariable ?? Environment.SetEnvironmentVariable)(VariableName, temporaryCachePath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not set {VariableName} to \"{temporaryCachePath}\": {ex.Message}. Managed reports need a temp folder the app can write.");
                return false;
            }
        }

        /// <summary>Whether a folder can be created in directory and deleted again. Leaves nothing behind when it can.</summary>
        internal static bool CanCreateFolderIn(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }

            try
            {
                var probe = Path.Combine(directory, $"bugsplat-unity-{Guid.NewGuid():N}");
                Directory.CreateDirectory(probe);
                Directory.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
