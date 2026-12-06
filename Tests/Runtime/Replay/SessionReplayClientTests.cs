using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.RuntimeTests.Reporter.Fakes;
using NUnit.Framework;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net.Http;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public class SessionReplayClientTests
    {
        BugSplatOptions options;
        string directory;
        BugSplat.SessionReplaySupportCheck originalCheck;

        static bool Supported(out string reason)
        {
            reason = null;
            return true;
        }

        [SetUp]
        public void SetUp()
        {
            options = ScriptableObject.CreateInstance<BugSplatOptions>();
            options.Database = "database";
            options.Application = "application";
            options.Version = "version";
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-replay-tests", Guid.NewGuid().ToString("N"));
            originalCheck = BugSplat.IsSessionReplaySupported;
            BugSplat.IsSessionReplaySupported = Supported;
            BugSplat.SessionReplayDirectoryOverride = directory;
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.IsSessionReplaySupported = originalCheck;
            BugSplat.SessionReplayDirectoryOverride = null;
            UnityEngine.Object.DestroyImmediate(options);

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CreateFromOptions_ByDefault_ShouldLeaveSessionReplayOff()
        {
            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(options.CaptureSessionReplay);
            Assert.False(sut.SessionReplayEnabled);
            Assert.IsNull(sut.SessionReplayDirectory);
            Assert.IsEmpty(sut.GetSessionReplayFiles());
            Assert.IsEmpty(sut.GetSessionReplayFixedPaths());
            Assert.DoesNotThrow(() => sut.PauseSessionReplay());
        }

        [Test]
        public void CreateFromOptions_WhenUnsupported_ShouldLeaveSessionReplayOff()
        {
            BugSplat.IsSessionReplaySupported = (out string reason) =>
            {
                reason = "a test said so";
                return false;
            };
            options.CaptureSessionReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(sut.SessionReplayEnabled);
        }

        [Test]
        public void CreateFromOptions_WhenEnabled_ShouldUseTheOverrideDirectoryAndFrameCount()
        {
            options.CaptureSessionReplay = true;
            options.SessionReplayFrameCount = 5;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.True(sut.SessionReplayEnabled);
            Assert.AreEqual(Path.GetFullPath(directory), sut.SessionReplayDirectory);
            CollectionAssert.AreEqual(
                new[] { "bugsplat-replay.json", "bugsplat-replay-00.jpg", "bugsplat-replay-01.jpg", "bugsplat-replay-02.jpg", "bugsplat-replay-03.jpg", "bugsplat-replay-04.jpg" },
                sut.GetSessionReplayFixedPaths().Select(Path.GetFileName).ToArray());
        }

        [Test]
        public void CreateFromOptions_WhenEnabled_ShouldClearThePreviousRunsFilesBeforeReturning()
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "bugsplat-replay-00.jpg"), new byte[] { 1 });
            File.WriteAllText(Path.Combine(directory, "bugsplat-replay.json"), "{}");
            options.CaptureSessionReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.True(sut.sessionReplay.PreviousRunCleared);
            Assert.IsEmpty(Directory.GetFiles(directory));
        }

        [Test]
        public void PauseAndResume_ShouldToggleSessionReplayPaused()
        {
            options.CaptureSessionReplay = true;
            var sut = BugSplat.CreateFromOptions(options);

            sut.PauseSessionReplay();
            Assert.True(sut.SessionReplayPaused);

            sut.ResumeSessionReplay();
            Assert.False(sut.SessionReplayPaused);
        }

        [UnityTest]
        public IEnumerator Post_WithSessionReplay_ShouldAttachManifestAndFramesAtTopLevel()
        {
            options.CaptureSessionReplay = true;
            options.SessionReplayFrameCount = 3;
            var bugSplat = BugSplat.CreateFromOptions(options);
            bugSplat.sessionReplay.Ring.Reset();
            bugSplat.sessionReplay.Ring.Write(new byte[] { 1 }, 4, 2, DateTime.UtcNow);
            bugSplat.sessionReplay.Ring.Write(new byte[] { 2 }, 4, 2, DateTime.UtcNow);

            var clientSettings = new WebGLClientSettingsRepository();
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                copySessionReplayFiles = bugSplat.CopySessionReplayFiles
            };

            string[] attached = null;
            fakeExceptionClient.OnPost = options => attached = options.AdditionalAttachments
                .Where(f => f.Name.StartsWith("bugsplat-replay"))
                .Select(f => f.Exists ? f.Name : "missing:" + f.Name)
                .ToArray();

            yield return sut.Post(new Exception("BugSplat rocks!"));

            CollectionAssert.AreEqual(
                new[] { "bugsplat-replay.json", "bugsplat-replay-00.jpg", "bugsplat-replay-01.jpg" },
                attached);
            var copiedDirectory = fakeExceptionClient.Calls[0].Options.AdditionalAttachments[0].Directory;
            Assert.False(copiedDirectory.Exists, "the copies are deleted after the post");
            Assert.AreNotEqual(Path.GetFullPath(directory), copiedDirectory.FullName);
        }
    }
}
