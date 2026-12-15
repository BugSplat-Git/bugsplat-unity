using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Replay;
using System;
using System.Collections;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using BugSplatUnity.Runtime.Util;
using System.Collections.Generic;

#if UNITY_STANDALONE_WIN
using System.Runtime.InteropServices;
#endif

namespace BugSplatUnity.Runtime.Reporter
{
    internal class DotNetStandardExceptionReporter : IExceptionReporter
    {
        private IClientSettingsRepository clientSettings;
        private IDotNetStandardExceptionClient exceptionClient;

        internal IReportUploadGuardService reportUploadGuardService;

        internal Func<byte[]> replaySnapshot;

        public DotNetStandardExceptionReporter(
            IClientSettingsRepository clientSettings,
            IDotNetStandardExceptionClient exceptionClient
        )
        {
            this.clientSettings = clientSettings;
            this.exceptionClient = exceptionClient;
            reportUploadGuardService = new ReportUploadGuardService(clientSettings);
        }

        public IEnumerator LogMessageReceived(string logMessage, string stackTrace, LogType type, Action<ExceptionReporterPostResult> callback = null)
        {
            if (!reportUploadGuardService.ShouldPostLogMessage(type, logMessage, stackTrace, out var suppressedCount))
            {
                callback?.Invoke(new ExceptionReporterPostResult()
                {
                    Uploaded = false,
                    Exception = stackTrace,
                    Message = "BugSplat upload skipped due to ShouldPostLogMessage check.",
                });
                yield break;
            }

            var options = new ReportPostOptions();
            options.SetNullOrEmptyValues(clientSettings);
            options.SetSuppressedReportCount(suppressedCount);
            options.CrashTypeId = (int)BugSplatDotNetStandard.BugSplat.ExceptionTypeId.UnityLegacy;
            stackTrace = $"{logMessage}\n{stackTrace}";

            yield return Post(stackTrace, options, callback);
        }

        public IEnumerator Post(Exception exception, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            var stackTrace = exception.ToString();

            if (!reportUploadGuardService.ShouldPostException(exception, out var suppressedCount))
            {
                callback?.Invoke(new ExceptionReporterPostResult()
                {
                    Uploaded = false,
                    Exception = stackTrace,
                    Message = "BugSplat upload skipped due to ShouldPostException check.",
                });
                yield break;
            }

            options = options ?? new ReportPostOptions();
            options.SetSuppressedReportCount(suppressedCount);

            yield return Post(stackTrace, options, callback);
        }

        private IEnumerator Post(string stackTrace, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            Debug.Log("About to post exception to BugSplat");

            var crashType = options?.CrashTypeId > 0 ? options.CrashTypeId : (int)BugSplatDotNetStandard.BugSplat.ExceptionTypeId.Unity;
            options = options ?? new ReportPostOptions();
            options.SetNullOrEmptyValues(clientSettings);
            options.CrashTypeId = crashType;

            var tempFiles = new List<FileInfo>();

            if (clientSettings.CaptureEditorLog)
            {
#if UNITY_EDITOR_WIN
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var editorLogFilePath = Path.Combine(localAppData, "Unity", "Editor", "Editor.log");
                var editorLogFileInfo = new FileInfo(editorLogFilePath);
                if (editorLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(editorLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {editorLogFileInfo.FullName}, skipping...");
                }
#elif UNITY_EDITOR_OSX
                var home = Environment.GetEnvironmentVariable("HOME");
                var editorLogFilePath = Path.Combine(home, "Library", "Logs", "Unity", "Editor.log");
                var editorLogFileInfo = new FileInfo(editorLogFilePath);
                if (editorLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(editorLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {editorLogFileInfo.FullName}, skipping...");
                }
#elif UNITY_EDITOR_LINUX
                var home = Environment.GetEnvironmentVariable("HOME");
                var editorLogFilePath = Path.Combine(home, ".config", "unity3d", "Editor.log");
                var editorLogFileInfo = new FileInfo(editorLogFilePath);
                if (editorLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(editorLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {editorLogFileInfo.FullName}, skipping...");
                }
#else
                Debug.Log($"BugSplat info: CaptureEditorLog is not implemented on this platform");
#endif
            }

            if (clientSettings.CapturePlayerLog)
            {
#if UNITY_STANDALONE_WIN
                var localLowId = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");
                var localLow = GetKnownFolderPath(localLowId);
                var playerLogFilePath = Path.Combine(localLow, Application.companyName, Application.productName, "Player.log");
                var playerLogFileInfo = new FileInfo(playerLogFilePath);
                if (playerLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(playerLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {playerLogFileInfo.FullName}, skipping...");
                }
#elif UNITY_STANDALONE_OSX
                var home = Environment.GetEnvironmentVariable("HOME");
                var playerLogFilePath = Path.Combine(home, "Library", "Logs", Application.companyName, Application.productName, "Player.log");
                var playerLogFileInfo = new FileInfo(playerLogFilePath);
                if (playerLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(playerLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {playerLogFileInfo.FullName}, skipping...");
                }
#elif UNITY_STANDALONE_LINUX
                var home = Environment.GetEnvironmentVariable("HOME");
                var playerLogFilePath = Path.Combine(home, ".config", "unity3d", Application.companyName, Application.productName, "Player.log");
                var playerLogFileInfo = new FileInfo(playerLogFilePath);
                if (playerLogFileInfo.Exists)
                {
                    try
                    {
                        AddLogTailAttachment(playerLogFileInfo, options, tempFiles);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                    }
                }
                else
                {
                    Debug.Log($"BugSplat info: Could not find {playerLogFileInfo.FullName}, skipping...");
                }
#else
                Debug.Log($"BugSplat info: CapturePlayerLog is not implemented on this platform");
#endif
            }

            if (clientSettings.CaptureScreenshots)
            {
                // Batch mode has no render loop, so WaitForEndOfFrame never resumes and the rest of
                // this coroutine, including the upload, would never run
                if (isBatchMode())
                {
                    Debug.Log("BugSplat info: CaptureScreenshots is not supported in batch mode, skipping...");
                }
                else
                {
                    // There isn't really a safe way to do this
                    // Serializing the image to disk potentially litters the file system
                    // Capturing the image in memory potentially risks a memory exception
                    yield return new WaitForEndOfFrame();
                    var bytes = CaptureInMemoryPngScreenshot();
                    if (bytes != null)
                    {
                        var param = new FormDataParam()
                        {
                            Name = "screenshot",
                            Content = new ByteArrayContent(bytes),
                            FileName = "screenshot.png"
                        };
                        options.AdditionalFormDataParams.Add(param);
                    }
                }
            }

            var snapshot = replaySnapshot;
            var replayDirectory = snapshot != null
                ? Path.Combine(Path.GetTempPath(), "bugsplat-unity", Guid.NewGuid().ToString("N"))
                : null;

            // The replay goes on a copy, so reports posted at the same time with one options instance each send their own.
            var postOptions = snapshot != null ? CopyOptions(options) : options;
            var task = Task.Run(
                async () =>
                {
                    try
                    {
                        if (snapshot != null)
                        {
                            AddReplayAttachment(snapshot, replayDirectory, postOptions);
                        }

                        var result = await exceptionClient.Post(stackTrace, postOptions);
                        var contents = await result.Content.ReadAsStringAsync();
                        return new KeyValuePair<System.Net.HttpStatusCode, string>(result.StatusCode, contents);
                    }
                    finally
                    {
                        // Here rather than after the wait below, which never resumes if the coroutine is stopped.
                        DeleteTempDirectory(replayDirectory);
                    }
                }
            );

            while (!task.IsCompleted)
            {
                yield return null;
            }

            DeleteTempFiles(tempFiles);

            try
            {
                var result = task.GetAwaiter().GetResult();
                var status = result.Key;
                var contents = result.Value;
                var uploaded = status == System.Net.HttpStatusCode.OK;
                var message = uploaded ? "Crash successfully uploaded to BugSplat!" : $"BugSplat upload failed with code {status}";
                var response = JsonUtility.FromJson<BugSplatResponse>(contents);
                Debug.Log($"BugSplat info: status {status}\n {contents}");
                callback?.Invoke(new ExceptionReporterPostResult()
                {
                    Uploaded = uploaded,
                    Exception = stackTrace,
                    Message = message,
                    Response = response
                });
            }
            catch (Exception ex)
            {
                Debug.LogError($"BugSplat error: {ex}");
                callback?.Invoke(new ExceptionReporterPostResult()
                {
                    Uploaded = false,
                    Exception = stackTrace,
                    Message = $"BugSplat upload failed with exception: {ex}",
                });
            }
        }

        // The upload client only zips files, so the in-memory ring is written out once, at send time.
        internal static FileInfo AddReplayAttachment(Func<byte[]> snapshot, string directory, IReportPostOptions options)
        {
            try
            {
                var blob = snapshot();
                if (blob == null)
                {
                    return null;
                }

                Directory.CreateDirectory(directory);
                var file = new FileInfo(Path.Combine(directory, Bsr1.FileName));
                File.WriteAllBytes(file.FullName, blob);
                options.AdditionalAttachments.Add(file);
                return file;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not attach {Bsr1.FileName}: {ex.Message}");
                return null;
            }
        }

        internal static ReportPostOptions CopyOptions(IReportPostOptions options)
        {
            var copy = new ReportPostOptions
            {
                Description = options.Description,
                Email = options.Email,
                Key = options.Key,
                Notes = options.Notes,
                User = options.User,
                CrashTypeId = options.CrashTypeId
            };
            copy.AdditionalAttachments.AddRange(options.AdditionalAttachments);
            copy.AdditionalFormDataParams.AddRange(options.AdditionalFormDataParams);
            foreach (var attribute in options.AdditionalAttributes)
            {
                copy.AdditionalAttributes[attribute.Key] = attribute.Value;
            }

            return copy;
        }

        private static void DeleteTempDirectory(string directory)
        {
            try
            {
                if (directory != null && Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not delete {directory}: {ex.Message}");
            }
        }

        internal void AddLogTailAttachment(FileInfo logFileInfo, IReportPostOptions options, List<FileInfo> tempFiles)
        {
            var tempFile = CopyLogTailToTempFile(logFileInfo, clientSettings.LogFileMaxSizeMB);

            if (tempFile == null)
            {
                return;
            }

            options.AdditionalAttachments.Add(tempFile);
            tempFiles.Add(tempFile);
        }

        // Copy to a temp file to avoid sharing exception
        internal FileInfo CopyLogTailToTempFile(FileInfo logFileInfo, int tailMaxSizeMB)
        {
            if (logFileInfo == null || !logFileInfo.Exists)
            {
                Debug.LogError($"Log file does not exist at {logFileInfo?.FullName}, skipping...");
                return null;
            }

            var maxBytesToCopy = (long)tailMaxSizeMB * 1024 * 1024;
            var tempDir = Path.GetTempPath();
            var tempFileInfo = new FileInfo(Path.Combine(tempDir, "bugsplat-unity", $"{Guid.NewGuid()}", logFileInfo.Name));

            Directory.CreateDirectory(tempFileInfo.Directory.FullName);

            try
            {
                using (var sourceStream = new FileStream(logFileInfo.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var destStream = new FileStream(tempFileInfo.FullName, FileMode.Create, FileAccess.Write))
                {
                    if (sourceStream.Length > maxBytesToCopy)
                    {
                        sourceStream.Seek(-maxBytesToCopy, SeekOrigin.End); // Start from the last 10MB
                    }

                    sourceStream.CopyTo(destStream);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"BugSplat error: Could not copy log tail to temp file {ex}");
                return null;
            }

            return tempFileInfo;
        }

        private void DeleteTempFiles(IEnumerable<FileInfo> tempFiles)
        {
            try
            {
                foreach (var tempFile in tempFiles)
                {
                    if (tempFile.Exists)
                    {
                        tempFile.Delete();
                        tempFile.Directory.Delete();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"BugSplat error: Could not delete temp files {ex}");
            }
        }

        internal Func<bool> isBatchMode = () => Application.isBatchMode;

        private byte[] CaptureInMemoryPngScreenshot()
        {
            try
            {
                var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                texture.Apply();
                var result = texture.EncodeToPNG();
                UnityEngine.Object.Destroy(texture);
                return result;
            }
            catch (Exception ex)
            {
                Debug.LogError($"BugSplat error: Could not create a screenshot {ex.Message}");
                return null;
            }
        }


#if UNITY_STANDALONE_WIN
        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr pszPath);

        private string GetKnownFolderPath(Guid knownFolderId)
        {
            IntPtr pszPath = IntPtr.Zero;
            try
            {
                int hr = SHGetKnownFolderPath(knownFolderId, 0, IntPtr.Zero, out pszPath);
                if (hr >= 0)
                    return Marshal.PtrToStringAuto(pszPath);
                throw Marshal.GetExceptionForHR(hr);
            }
            finally
            {
                if (pszPath != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(pszPath);
            }
        }
#endif
    }
}
