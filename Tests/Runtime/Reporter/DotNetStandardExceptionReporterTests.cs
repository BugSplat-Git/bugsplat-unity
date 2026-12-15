using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
using BugSplatUnity.RuntimeTests.Reporter.Fakes;
using NUnit.Framework;
using System;
using System.Collections;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Reporter
{
    class DotNetStandardExceptionReporterTests
    {
        const int UnityLegacyCrashTypeId = 12;
        const int UnityCrashTypeId = 24;


        [UnityTest]
        public IEnumerator LogMessageReceived_WhenReportUploadGuardServiceReturnsFalse_ShouldNotCallPost()
        {
            var logMessage = "logMessage";
            var stackTrace = "stackTrace";
            var clientSettings = new WebGLClientSettingsRepository
            {
                PostExceptionsInEditor = false
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage());
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeFalseReportUploadGuardService()
            };

            yield return sut.LogMessageReceived(logMessage, stackTrace, LogType.Exception);

            Assert.IsEmpty(fakeExceptionClient.Calls);
        }

        [UnityTest]
        public IEnumerator LogMessageReceived_WhenReportUploadGuardServiceReturnsTrue_ShouldCallPostWithStackTraceAndOptions()
        {
            var logMessage = "logMessage";
            var stackTrace = "stackTrace";
            var clientSettings = new WebGLClientSettingsRepository
            {
                ShouldPostException = (ex) => true
            };
            var response = new HttpResponseMessage()
            {
                Content = new StringContent("{}")
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(response);

            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            yield return sut.LogMessageReceived(logMessage, stackTrace, LogType.Exception);

            Assert.IsNotEmpty(fakeExceptionClient.Calls);
            Assert.NotNull(fakeExceptionClient.Calls[0].Options);
            Assert.AreEqual(UnityLegacyCrashTypeId, fakeExceptionClient.Calls[0].Options.CrashTypeId);
            StringAssert.AreEqualIgnoringCase($"{logMessage}\n{stackTrace}", fakeExceptionClient.Calls[0].StackTrace);
        }

        [UnityTest]
        public IEnumerator Post_WhenReportUploadGuardServiceReturnsFalse_ShouldNotCallPost()
        {
            var exception = new Exception("BugSplat rocks!");
            var clientSettings = new WebGLClientSettingsRepository
            {
                ShouldPostException = (ex) => false
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage());
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeFalseReportUploadGuardService()
            };

            yield return sut.Post(exception);

            Assert.IsEmpty(fakeExceptionClient.Calls);
        }


        [UnityTest]
        public IEnumerator Post_WithoutOptions_ShouldCallPostWithExceptionAndDefaultedOptions()
        {
            var exception = new Exception("BugSplat rocks!");
            var clientSettings = new WebGLClientSettingsRepository
            {
                Description = "BugSplat rocks!",
                Email = "fred@bugsplat.com",
                Key = "key",
                Notes = "notes",
                User = "fred",
                ShouldPostException = (ex) => true
            };
            var httpResponseMessage = new HttpResponseMessage
            {
                Content = new StringContent("{}")
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(httpResponseMessage);
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            var completed = new Task<bool>(() => true);
            yield return sut.Post(exception, callback: (_) => completed.Start());
            yield return completed.AsCoroutine();

            Assert.IsNotEmpty(fakeExceptionClient.Calls);
            Assert.AreEqual(exception.ToString(), fakeExceptionClient.Calls[0].StackTrace);
            Assert.AreEqual(clientSettings.Description, fakeExceptionClient.Calls[0].Options.Description);
            Assert.AreEqual(clientSettings.Email, fakeExceptionClient.Calls[0].Options.Email);
            Assert.AreEqual(clientSettings.Key, fakeExceptionClient.Calls[0].Options.Key);
            Assert.AreEqual(clientSettings.Notes, fakeExceptionClient.Calls[0].Options.Notes);
            Assert.AreEqual(clientSettings.User, fakeExceptionClient.Calls[0].Options.User);
            Assert.AreEqual(UnityCrashTypeId, fakeExceptionClient.Calls[0].Options.CrashTypeId);
        }

        [UnityTest]
        public IEnumerator Post_WithOptions_ShouldCallPostWithExceptionAndOverriddenOptions()
        {
            var exception = new Exception("BugSplat rocks!");
            var clientSettings = new WebGLClientSettingsRepository
            {
                Description = "BugSplat rocks!",
                Email = "fred@bugsplat.com",
                Key = "key",
                Notes = "notes",
                User = "fred",
                ShouldPostException = (ex) => true
            };
            var options = new ReportPostOptions
            {
                Description = "new description",
                Email = "barney@bugsplat.com",
                Key = "new key",
                Notes = "new notes",
                User = "barney"
            };
            var httpResponseMessage = new HttpResponseMessage
            {
                Content = new StringContent("{}")
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(httpResponseMessage);
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            var completed = new Task<bool>(() => true);
            yield return sut.Post(exception, options, (_) => completed.Start());
            yield return completed.AsCoroutine();

            Assert.IsNotEmpty(fakeExceptionClient.Calls);
            Assert.AreEqual(exception.ToString(), fakeExceptionClient.Calls[0].StackTrace);
            Assert.AreEqual(options.Description, fakeExceptionClient.Calls[0].Options.Description);
            Assert.AreEqual(options.Email, fakeExceptionClient.Calls[0].Options.Email);
            Assert.AreEqual(options.Key, fakeExceptionClient.Calls[0].Options.Key);
            Assert.AreEqual(options.Notes, fakeExceptionClient.Calls[0].Options.Notes);
            Assert.AreEqual(options.User, fakeExceptionClient.Calls[0].Options.User);
            Assert.AreEqual(UnityCrashTypeId, fakeExceptionClient.Calls[0].Options.CrashTypeId);
        }

        [UnityTest]
        public IEnumerator Post_WithCallback_ShouldInvokeCallback()
        {
            var exception = new Exception("BugSplat rocks!");
            var clientSettings = new WebGLClientSettingsRepository
            {
                ShouldPostException = (ex) => true
            };
            var httpResponseMessage = new HttpResponseMessage
            {
                Content = new StringContent("{}")
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(httpResponseMessage);
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            var invoked = false;
            var completed = new Task<bool>(() => invoked = true);
            yield return sut.Post(exception, callback: (_) => completed.Start());
            yield return completed.AsCoroutine();

            Assert.IsTrue(invoked);
        }

        [UnityTest]
        public IEnumerator Post_WhenCaptureScreenshotsAndBatchMode_ShouldPostWithoutScreenshot()
        {
            var exception = new Exception("BugSplat rocks!");
            var clientSettings = new WebGLClientSettingsRepository
            {
                CaptureScreenshots = true,
                ShouldPostException = (ex) => true
            };
            var httpResponseMessage = new HttpResponseMessage
            {
                Content = new StringContent("{}")
            };
            var fakeExceptionClient = new FakeDotNetExceptionClient(httpResponseMessage);
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                isBatchMode = () => true
            };

            var completed = new Task<bool>(() => true);
            yield return sut.Post(exception, callback: (_) => completed.Start());
            yield return completed.AsCoroutine();

            Assert.IsNotEmpty(fakeExceptionClient.Calls);
            Assert.IsEmpty(fakeExceptionClient.Calls[0].Options.AdditionalFormDataParams);
        }

        // With no network, BugSplatDotNetStandard throws HttpRequestException. The callback gets
        // the reason, and getting it means the reporter read the faulted Task's exception, which
        // marks the Task observed: an unobserved one would be reported by BugSplat's own
        // UnobservedTaskException handler, and fail again, in a loop.
        [UnityTest]
        public IEnumerator Post_WhenTheRequestCantBeSent_ShouldPassTheReasonOnAndObserveTheTask()
        {
            // The reporter logs the failure as an error, which would otherwise fail the test.
            LogAssert.ignoreFailingMessages = true;

            var clientSettings = new WebGLClientSettingsRepository
            {
                ShouldPostException = (ex) => true
            };
            var failingClient = new FakeFailingDotNetExceptionClient(
                new HttpRequestException("An error occurred while sending the request"));
            var sut = new DotNetStandardExceptionReporter(clientSettings, failingClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            ExceptionReporterPostResult result = null;
            yield return sut.Post(new Exception("BugSplat rocks!"), callback: r => result = r);

            Assert.IsNotNull(result);
            Assert.IsFalse(result.Uploaded);
            StringAssert.Contains("An error occurred while sending the request", result.Message);
        }

        [UnityTest]
        public IEnumerator LogMessageReceived_WhenReportsWereSuppressed_ShouldAttachTheSuppressedCount()
        {
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService { SuppressedCount = 3 }
            };

            yield return sut.LogMessageReceived("logMessage", "stackTrace", LogType.Exception);

            Assert.AreEqual("3", fakeExceptionClient.Calls[0].Options.AdditionalAttributes[ShouldPostExceptionImpl.SuppressedReportsAttribute]);
        }

        [UnityTest]
        public IEnumerator Post_WhenReportsWereSuppressed_ShouldAttachTheSuppressedCount()
        {
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService { SuppressedCount = 5 }
            };

            ExceptionReporterPostResult result = null;
            yield return sut.Post(new Exception("BugSplat rocks!"), callback: r => result = r);

            Assert.IsNotNull(result);
            Assert.AreEqual("5", fakeExceptionClient.Calls[0].Options.AdditionalAttributes[ShouldPostExceptionImpl.SuppressedReportsAttribute]);
        }

        [UnityTest]
        public IEnumerator Post_ShouldPostACopyOfTheCallersOptions()
        {
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };
            var options = new ReportPostOptions { User = "fred" };

            yield return sut.Post(new Exception("BugSplat rocks!"), options);

            Assert.AreNotSame(options, fakeExceptionClient.Calls[0].Options);
            Assert.AreEqual("fred", fakeExceptionClient.Calls[0].Options.User);
            Assert.IsEmpty(options.AdditionalAttachments);
        }

        [UnityTest]
        public IEnumerator Post_WhenNothingWasSuppressed_ShouldNotAttachASuppressedCount()
        {
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            ExceptionReporterPostResult result = null;
            yield return sut.Post(new Exception("BugSplat rocks!"), callback: r => result = r);

            Assert.IsNotNull(result);
            Assert.IsFalse(fakeExceptionClient.Calls[0].Options.AdditionalAttributes.ContainsKey(ShouldPostExceptionImpl.SuppressedReportsAttribute));
        }
    }
}
