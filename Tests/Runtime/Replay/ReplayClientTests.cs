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
    public class ReplayClientTests
    {
        BugSplatOptions options;
        string directory;
        BugSplat.ReplaySupportCheck originalCheck;
        Func<BugSplatOptions, IReplaySink> originalSink;

        static bool Supported(out string reason)
        {
            reason = null;
            return true;
        }

        [SetUp]
        public void SetUp()
        {
            BugSplat.Shutdown();
            options = ScriptableObject.CreateInstance<BugSplatOptions>();
            options.Database = "database";
            options.Application = "application";
            options.Version = "version";
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-replay-tests", Guid.NewGuid().ToString("N"));
            originalCheck = BugSplat.IsReplaySupported;
            BugSplat.IsReplaySupported = Supported;
            originalSink = BugSplat.CreateNativeReplaySink;
            BugSplat.ReplayDirectoryOverride = directory;
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BugSplat.IsReplaySupported = originalCheck;
            BugSplat.CreateNativeReplaySink = originalSink;
            BugSplat.ReplayDirectoryOverride = null;
            UnityEngine.Object.DestroyImmediate(options);

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CreateFromOptions_ByDefault_ShouldLeaveReplayOff()
        {
            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(options.CaptureReplay);
            Assert.False(sut.ReplayEnabled);
            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(0, sut.ReplayBufferSize);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.IsNull(sut.GetReplaySnapshot());
            Assert.DoesNotThrow(() => sut.PauseReplay());
        }

        [Test]
        public void Constructor_ShouldLeaveReplayOff()
        {
            var sut = new BugSplat("database", "application", "version", false, false);

            Assert.False(sut.ReplayEnabled);
            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.IsNull(sut.GetReplaySnapshot());
        }

        [Test]
        public void CreateFromOptions_WhenUnsupported_ShouldLeaveReplayOff()
        {
            BugSplat.IsReplaySupported = (out string reason) =>
            {
                reason = "a test said so";
                return false;
            };
            options.CaptureReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(sut.ReplayEnabled);
        }

        [Test]
        public void CreateFromOptions_WithoutANativeReporter_ShouldKeepTheRingInMemoryOnly()
        {
            BugSplat.CreateNativeReplaySink = _ => null;
            options.CaptureReplay = true;
            options.ReplayFrameCount = 5;
            options.ReplaySlotCapacityKB = 8;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.True(sut.ReplayEnabled);
            Assert.AreNotEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(4096 + 5 * 8 * 1024, sut.ReplayBufferSize);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.AreEqual(5u, Bsr1Reader.Read(sut.GetReplaySnapshot()).SlotCount);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void CreateFromOptions_WithAFileReadingNativeReporter_ShouldReplaceThePreviousRunsFileBeforeReturning()
        {
            BugSplat.CreateNativeReplaySink = _ => ReplayCapture.CreateFileSink(directory);
            var path = Path.Combine(directory, "replay.bsr");
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            options.CaptureReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.AreEqual(Path.GetFullPath(path), sut.ReplayFilePath);
            var result = Bsr1Reader.Read(File.ReadAllBytes(path));
            Assert.True(result.IsReplay);
            Assert.IsEmpty(result.Frames);
            Assert.AreEqual(sut.ReplayBufferSize, new FileInfo(path).Length);

            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            Assert.AreEqual(1, Bsr1Reader.Read(File.ReadAllBytes(path)).Frames.Count);
            CollectionAssert.AreEqual(new[] { "replay.bsr" }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
        }

        [Test]
        public void CreateFromOptions_WhenReplayMemoryCannotBeAllocated_ShouldStillReportWithReplayOff()
        {
            var original = BugSplat.AllocateReplay;
            BugSplat.AllocateReplay = _ => throw new OutOfMemoryException("no memory left");
            options.CaptureReplay = true;
            try
            {
                LogAssert.Expect(LogType.Warning, "BugSplat warning: replay is off because its memory could not be allocated: no memory left");
                var sut = BugSplat.CreateFromOptions(options);

                Assert.False(sut.ReplayEnabled);
                Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
                Assert.IsNull(sut.ReplayFilePath);
                Assert.IsNull(sut.GetReplaySnapshot());
            }
            finally
            {
                BugSplat.AllocateReplay = original;
            }
        }

        [Test]
        public void CreateFromOptions_WhenTheNativeSinkCannotBeCreated_ShouldStillReportWithReplayInMemory()
        {
            BugSplat.CreateNativeReplaySink = _ => throw new ArgumentException("Illegal characters in path.");
            options.CaptureReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.True(sut.ReplayEnabled);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.True(Bsr1Reader.Read(sut.GetReplaySnapshot()).IsReplay);
        }

        [Test]
        public void DetachSink_ShouldStopLaterFramesReachingTheFile()
        {
            BugSplat.CreateNativeReplaySink = _ => ReplayCapture.CreateFileSink(directory);
            options.CaptureReplay = true;
            var sut = BugSplat.CreateFromOptions(options);
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            var before = File.ReadAllBytes(sut.ReplayFilePath);

            sut.replay.DetachSink();
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 2 }, 4, 2, SessionClock.NowUs());

            CollectionAssert.AreEqual(before, File.ReadAllBytes(sut.ReplayFilePath));
            Assert.AreEqual(2, Bsr1Reader.Read(sut.GetReplaySnapshot()).Frames.Count);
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
            options.CaptureReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            Assert.AreEqual((sut.ReplayBuffer, sut.ReplayBufferSize), registered);
            Assert.IsNull(sut.ReplayFilePath);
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

            var sink = new ReplayFileSink(Path.Combine(directory, "replay.bsr"));

            Assert.AreEqual(kept ? sink : null, BugSplat.FitNativeReplaySink(sink, limit, otherAttachments));
        }

        [TestCase(true, 23, true)]
        [TestCase(true, 24, false)]
        [TestCase(false, 40, true)]
        public void FitNativeReplaySink_WithTheWindowsReportersLimit_ShouldKeepTheFileOnlyWhenThereIsRoom(bool reporterOn, int otherAttachments, bool kept)
        {
            if (!kept)
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("at most 24 attachments"));
            }

            var sink = new ReplayFileSink(Path.Combine(directory, "replay.bsr"));

            var limit = BugSplat.NativeAttachmentLimit(reporterOn);

            Assert.AreEqual(reporterOn ? 24 : (int?)null, limit);
            Assert.AreEqual(kept ? sink : null, BugSplat.FitNativeReplaySink(sink, limit, otherAttachments));
        }

        [TestCase(null, "persistent", "temporary", false, "persistent")]
        [TestCase(null, "persistent", "temporary", true, "temporary")]
        [TestCase(null, "", "temporary", false, "temporary")]
        [TestCase(null, "persistent", "", true, "persistent")]
        [TestCase("override", "persistent", "temporary", true, "override")]
        [TestCase("", "", "", false, null)]
        public void FileSinkDirectory_ShouldPreferTheOverrideThenTheWritableDefault(string directoryOverride, string persistent, string temporary, bool temporaryFirst, string expected)
        {
            Assert.AreEqual(expected, ReplayCapture.FileSinkDirectory(directoryOverride, persistent, temporary, temporaryFirst));
        }

        [Test]
        public void AlternateRunPath_ShouldLeaveTheLastRunsFileAlone()
        {
            var first = Path.Combine(directory, "BugSplatReplayA", "replay.bsr");
            var second = Path.Combine(directory, "BugSplatReplayB", "replay.bsr");

            Assert.AreEqual(first, ReplayCapture.ChooseAlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));
            Assert.AreEqual(second, ReplayCapture.ChooseAlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));

            // File times are not consulted: a clock set back between runs must not pick the last run's file.
            Directory.CreateDirectory(Path.GetDirectoryName(first));
            Directory.CreateDirectory(Path.GetDirectoryName(second));
            File.WriteAllBytes(first, new byte[] { 1 });
            File.WriteAllBytes(second, new byte[] { 2 });
            File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddMinutes(1));
            File.SetLastWriteTimeUtc(second, DateTime.UtcNow.AddMinutes(-1));
            Assert.AreEqual(first, ReplayCapture.ChooseAlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));
            Assert.AreEqual(second, ReplayCapture.ChooseAlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));
        }

        [Test]
        public void AlternateRunPath_WithoutARecordOfTheLastRun_ShouldAvoidTheOnlyExistingFile()
        {
            var first = Path.Combine(directory, "BugSplatReplayA", "replay.bsr");
            var second = Path.Combine(directory, "BugSplatReplayB", "replay.bsr");
            Directory.CreateDirectory(Path.GetDirectoryName(first));
            File.WriteAllBytes(first, new byte[] { 1 });

            Assert.AreEqual(second, ReplayCapture.ChooseAlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));
        }

        [Test]
        public void AlternateRunPath_ShouldKeepOneFileForTheWholeProcess()
        {
            var path = ReplayCapture.AlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName);

            Assert.AreEqual(path, ReplayCapture.AlternateRunPath(directory, "BugSplatReplay", Bsr1.FileName));
        }

        [Test]
        public void FitNativeReplaySink_ShouldNotCountAMemorySinkAgainstTheFileLimit()
        {
            var sink = new ReplayMemorySink((name, data, size) => true);

            Assert.AreSame(sink, BugSplat.FitNativeReplaySink(sink, 24, 24));
        }

        [Test]
        public void DeleteLeftoverFiles_ShouldKeepTheReplayFileUntilTheClientWritingItStops()
        {
            BugSplat.CreateNativeReplaySink = _ => ReplayCapture.CreateFileSink(directory);
            options.CaptureReplay = true;
            var path = BugSplat.Initialize(options).ReplayFilePath;

            BugSplat.DeleteLeftoverFiles(Array.Empty<string>());
            Assert.True(File.Exists(path), "in use");

            BugSplat.Shutdown();
            BugSplat.DeleteLeftoverFiles(Array.Empty<string>());
            Assert.False(File.Exists(path), "left over");
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientWritesTheReplayFile_ShouldLeaveItAlone()
        {
            BugSplat.CreateNativeReplaySink = _ => ReplayCapture.CreateFileSink(directory);
            options.CaptureReplay = true;
            options.ReplayFrameCount = 3;
            options.ReplaySlotCapacityKB = 8;
            var initialized = BugSplat.Initialize(options);
            initialized.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());

            options.ReplaySlotCapacityKB = 16;
            var other = BugSplat.CreateFromOptions(options);
            initialized.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 2 }, 4, 2, SessionClock.NowUs());

            Assert.IsNull(other.ReplayFilePath);
            Assert.True(other.ReplayEnabled, "its replay stays in memory");
            var onDisk = File.ReadAllBytes(initialized.ReplayFilePath);
            Assert.AreEqual(initialized.ReplayBufferSize, onDisk.Length);
            CollectionAssert.AreEqual(new[] { 1, 2 }, Bsr1Reader.Read(onDisk).Frames.Select(f => (int)f.Payload[2]).ToArray());
        }

        [Test]
        public void PauseAndResume_ShouldToggleReplayPaused()
        {
            options.CaptureReplay = true;
            var sut = BugSplat.CreateFromOptions(options);

            sut.PauseReplay();
            Assert.True(sut.ReplayPaused);

            sut.ResumeReplay();
            Assert.False(sut.ReplayPaused);
        }

        [UnityTest]
        public IEnumerator Post_WithReplay_ShouldAttachOneBlobFromMemoryAtTopLevel()
        {
            options.CaptureReplay = true;
            options.ReplayFrameCount = 3;
            var bugSplat = BugSplat.CreateFromOptions(options);
            bugSplat.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            bugSplat.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 2 }, 4, 2, SessionClock.NowUs());

            var clientSettings = new WebGLClientSettingsRepository();
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(clientSettings, fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                replaySnapshot = bugSplat.GetReplaySnapshot
            };

            string[] attached = null;
            FileInfo replayFile = null;
            Bsr1ReadResult replay = null;
            fakeExceptionClient.OnPost = options =>
            {
                var files = options.AdditionalAttachments.Where(f => f.Name.StartsWith("replay")).ToArray();
                attached = files.Select(f => f.Name).ToArray();
                replayFile = files[0];
                replay = Bsr1Reader.Read(File.ReadAllBytes(files[0].FullName));
            };

            var callerOptions = new ReportPostOptions();
            yield return sut.Post(new Exception("BugSplat rocks!"), callerOptions);

            CollectionAssert.AreEqual(new[] { "replay.bsr" }, attached);
            CollectionAssert.AreEqual(new[] { 1, 2 }, replay.Frames.Select(f => (int)f.Payload[2]).ToArray());
            Assert.AreEqual(1u, replay.Flags);
            replayFile.Refresh();
            Assert.False(replayFile.Directory.Exists, "the copy is deleted after the post");
            CollectionAssert.DoesNotContain(callerOptions.AdditionalAttachments, replayFile, "the caller's options are left alone");
        }
    }
}
