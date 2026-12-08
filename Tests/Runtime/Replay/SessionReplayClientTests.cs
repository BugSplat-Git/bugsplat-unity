using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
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
        Func<BugSplatOptions, IReplaySink> originalSink;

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
            originalSink = BugSplat.CreateNativeReplaySink;
            BugSplat.SessionReplayDirectoryOverride = directory;
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.IsSessionReplaySupported = originalCheck;
            BugSplat.CreateNativeReplaySink = originalSink;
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
            Assert.AreEqual(IntPtr.Zero, sut.SessionReplayBuffer);
            Assert.AreEqual(0, sut.SessionReplayBufferSize);
            Assert.IsNull(sut.SessionReplayFilePath);
            Assert.IsNull(sut.GetSessionReplaySnapshot());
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
        public void CreateFromOptions_WithoutANativeReporter_ShouldKeepTheRingInMemoryOnly()
        {
            BugSplat.CreateNativeReplaySink = _ => null;
            options.CaptureSessionReplay = true;
            options.SessionReplayFrameCount = 5;
            options.SessionReplaySlotCapacityKB = 8;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.True(sut.SessionReplayEnabled);
            Assert.AreNotEqual(IntPtr.Zero, sut.SessionReplayBuffer);
            Assert.AreEqual(4096 + 5 * 8 * 1024, sut.SessionReplayBufferSize);
            Assert.IsNull(sut.SessionReplayFilePath);
            Assert.AreEqual(5u, Bsr1Reader.Read(sut.GetSessionReplaySnapshot()).SlotCount);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void CreateFromOptions_WithAFileReadingNativeReporter_ShouldReplaceThePreviousRunsFileBeforeReturning()
        {
            BugSplat.CreateNativeReplaySink = _ => SessionReplay.CreateFileSink(directory);
            var path = Path.Combine(directory, "bugsplat-replay.bsr");
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            options.CaptureSessionReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.AreEqual(Path.GetFullPath(path), sut.SessionReplayFilePath);
            var result = Bsr1Reader.Read(File.ReadAllBytes(path));
            Assert.True(result.IsReplay);
            Assert.IsEmpty(result.Frames);
            Assert.AreEqual(sut.SessionReplayBufferSize, new FileInfo(path).Length);

            sut.sessionReplay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            Assert.AreEqual(1, Bsr1Reader.Read(File.ReadAllBytes(path)).Frames.Count);
            CollectionAssert.AreEqual(new[] { "bugsplat-replay.bsr" }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
        }

        [Test]
        public void CreateFromOptions_WithAMemoryReadingNativeReporter_ShouldRegisterTheBufferAndWriteNothing()
        {
            var registered = (IntPtr.Zero, 0);
            BugSplat.CreateNativeReplaySink = _ => new ReplayMemorySink((name, data, size) =>
            {
                registered = (data, size);
                return true;
            });
            options.CaptureSessionReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.AreEqual((sut.SessionReplayBuffer, sut.SessionReplayBufferSize), registered);
            Assert.IsNull(sut.SessionReplayFilePath);
            Assert.False(Directory.Exists(directory));
        }

        [TestCase(null, 30, true)]
        [TestCase(24, 23, true)]
        [TestCase(24, 24, false)]
        public void FitNativeReplaySink_ShouldNeedOneFreeAttachmentForTheFile(int? limit, int otherAttachments, bool kept)
        {
            if (!kept)
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("at most 24 attachments"));
            }

            var sink = new ReplayFileSink(Path.Combine(directory, "bugsplat-replay.bsr"));

            Assert.AreEqual(kept ? sink : null, BugSplat.FitNativeReplaySink(sink, limit, otherAttachments));
        }

        [Test]
        public void FitNativeReplaySink_ShouldNotCountAMemorySinkAgainstTheFileLimit()
        {
            var sink = new ReplayMemorySink((name, data, size) => true);

            Assert.AreSame(sink, BugSplat.FitNativeReplaySink(sink, 24, 24));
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
        public IEnumerator Post_WithSessionReplay_ShouldAttachOneBlobFromMemoryAtTopLevel()
        {
            options.CaptureSessionReplay = true;
            options.SessionReplayFrameCount = 3;
            var bugSplat = BugSplat.CreateFromOptions(options);
            bugSplat.sessionReplay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            bugSplat.sessionReplay.Ring.Write(new byte[] { 0xFF, 0xD8, 2 }, 4, 2, SessionClock.NowUs());

            var clientSettings = new WebGLClientSettingsRepository();
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                sessionReplaySnapshot = bugSplat.GetSessionReplaySnapshot
            };

            string[] attached = null;
            Bsr1ReadResult replay = null;
            fakeExceptionClient.OnPost = options =>
            {
                var files = options.AdditionalAttachments.Where(f => f.Name.StartsWith("bugsplat-replay")).ToArray();
                attached = files.Select(f => f.Name).ToArray();
                replay = Bsr1Reader.Read(File.ReadAllBytes(files[0].FullName));
            };

            yield return sut.Post(new Exception("BugSplat rocks!"));

            CollectionAssert.AreEqual(new[] { "bugsplat-replay.bsr" }, attached);
            CollectionAssert.AreEqual(new[] { 1, 2 }, replay.Frames.Select(f => (int)f.Payload[2]).ToArray());
            Assert.AreEqual(1u, replay.Flags);
            Assert.False(fakeExceptionClient.Calls[0].Options.AdditionalAttachments[0].Directory.Exists, "the copy is deleted after the post");
        }
    }
}
