using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
using System;
using System.Collections;
using UnityEngine;

namespace BugSplatUnity.Runtime.Reporter
{
    internal class WebGLReporter : IExceptionReporter
    {
        private IClientSettingsRepository clientSettings;
        private IWebGlExceptionClient exceptionClient;

        internal IReportUploadGuardService reportUploadGuardService;

        public WebGLReporter(
            IClientSettingsRepository clientSettings,
            IWebGlExceptionClient exceptionClient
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

            BreadcrumbStore.AddReport(logMessage);

            var options = new ReportPostOptions
            {
                Description = clientSettings.Description,
                Email = clientSettings.Email,
                Key = clientSettings.Key,
                Notes = clientSettings.Notes,
                User = clientSettings.User,
                CrashTypeId = (int)BugSplatDotNetStandard.BugSplat.ExceptionTypeId.UnityLegacy
            };

            foreach (var attribute in clientSettings.Attributes)
            {
                options.AdditionalAttributes.TryAdd(attribute.Key, attribute.Value);
            }

            options.SetSuppressedReportCount(suppressedCount);
            stackTrace = $"{logMessage}\n{stackTrace}";

            yield return Post(stackTrace, options, callback);
        }

        public IEnumerator Post(Exception ex, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            var stackTrace = ex.ToString();

            if (!reportUploadGuardService.ShouldPostException(ex, out var suppressedCount))
            {
                callback?.Invoke(new ExceptionReporterPostResult()
                {
                    Uploaded = false,
                    Exception = stackTrace,
                    Message = "BugSplat upload skipped due to ShouldPostException check.",
                });
                yield break;
            }

            BreadcrumbStore.AddReport(ex.GetType().Name, ex.Message);

            options = options ?? new ReportPostOptions();
            options.SetNullOrEmptyValues(clientSettings);
            options.SetSuppressedReportCount(suppressedCount);
            options.CrashTypeId = (int)BugSplatDotNetStandard.BugSplat.ExceptionTypeId.Unity;

            yield return Post(stackTrace, options, callback);
        }

        private IEnumerator Post(string stackTrace, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            if (clientSettings.CaptureEditorLog)
            {
                // Not supported on WebGL, which reports C# exceptions only (README, Platform Support).
                Debug.Log($"BugSplat info: CaptureEditorLog is not implemented on this platform");
            }

            if (clientSettings.CapturePlayerLog)
            {
                // Not supported on WebGL, which reports C# exceptions only (README, Platform Support).
                Debug.Log($"BugSplat info: CapturePlayerLog is not implemented on this platform");
            }

            if (clientSettings.CaptureScreenshots)
            {
                // Not supported on WebGL, which reports C# exceptions only (README, Platform Support).
                Debug.Log("BugSplat info: CaptureScreenshots is not implemented on this platform");
            }

            yield return exceptionClient.Post(stackTrace, options, callback);
        }
    }
}
