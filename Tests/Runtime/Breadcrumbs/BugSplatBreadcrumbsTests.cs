using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
using BugSplatUnity.RuntimeTests.Client.Fakes;
using BugSplatUnity.RuntimeTests.Replay;
using BugSplatUnity.RuntimeTests.Reporter.Fakes;
using NUnit.Framework;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public class BugSplatBreadcrumbsTests
    {
        BugSplatOptions options;
        string directory;
        Func<BugSplatOptions, IReplaySink> originalSink;
        BugSplat.ReplaySupportCheck originalReplayCheck;

        [SetUp]
        public void SetUp()
        {
            BugSplat.Shutdown();
            BreadcrumbStore.ResetForTests();
            options = ScriptableObject.CreateInstance<BugSplatOptions>();
            options.Database = "database";
            options.Application = "application";
            options.Version = "version";
            options.CaptureUnobservedTaskExceptions = false;
            options.CaptureBreadcrumbs = true;
            BreadcrumbSettings.From(options).Apply();
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-breadcrumb-tests", Guid.NewGuid().ToString("N"));
            originalSink = BugSplat.CreateNativeBreadcrumbSink;
            originalReplayCheck = BugSplat.IsReplaySupported;
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BugSplat.CreateNativeBreadcrumbSink = originalSink;
            BugSplat.IsReplaySupported = originalReplayCheck;
            BreadcrumbStore.ResetForTests();
            UnityEngine.Object.DestroyImmediate(options);
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        static Bsb1ReadResult Current() => Bsb1Reader.Read(BreadcrumbStore.Snapshot());

        [Test]
        public void Options_ShouldTurnBreadcrumbsAndReplayOffByDefault()
        {
            var defaults = ScriptableObject.CreateInstance<BugSplatOptions>();
            try
            {
                Assert.False(defaults.CaptureBreadcrumbs);
                Assert.False(defaults.CaptureReplay);

                // These apply once breadcrumbs are on.
                Assert.True(defaults.CaptureLogMessages);
                Assert.AreEqual(BugSplatBreadcrumbLevel.Warning, defaults.MinimumLogLevel);
                Assert.AreEqual(500, defaults.SlowFrameThresholdMs);
                Assert.True(defaults.BreadcrumbsForSceneChanges && defaults.BreadcrumbsForLifecycle && defaults.BreadcrumbsForLowMemory
                    && defaults.BreadcrumbsForScreenChanges && defaults.BreadcrumbsForSlowFrames && defaults.BreadcrumbsForReachability
                    && defaults.BreadcrumbsForReports);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }
        }

        [UnityTest]
        public IEnumerator FromOptions_ByDefault_ShouldCaptureAndAttachNothing()
        {
            BreadcrumbStore.ResetForTests();
            var defaults = ScriptableObject.CreateInstance<BugSplatOptions>();
            defaults.Database = "database";
            defaults.Application = "application";
            defaults.Version = "version";
            defaults.CaptureUnobservedTaskExceptions = false;
            var nativeSinks = 0;
            BugSplat.CreateNativeBreadcrumbSink = _ =>
            {
                nativeSinks++;
                return BugSplat.CreateBreadcrumbFileSink(directory);
            };
            try
            {
                var sut = BugSplat.Initialize(defaults);

                yield return ShouldCaptureAndAttachNothing(sut);

                Assert.IsEmpty(Resources.FindObjectsOfTypeAll<BreadcrumbRecorder>(), "no log, scene or lifecycle callback is hooked");
                Assert.AreEqual(0, nativeSinks);
                Assert.False(Directory.Exists(directory));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }
        }

        [UnityTest]
        public IEnumerator BuiltInCode_ShouldCaptureAndAttachNothing()
        {
            BreadcrumbStore.ResetForTests();

            yield return ShouldCaptureAndAttachNothing(new BugSplat("database", "application", "version", false, false));

            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<BreadcrumbRecorder>());
        }

        [UnityTest]
        public IEnumerator BuiltInCode_AfterAClientWithBreadcrumbs_ShouldNotAttachThem()
        {
            var other = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("From the other client");
            var sut = new BugSplat("database", "application", "version", false, false);

            yield return ShouldAttachNothing(sut);

            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNotNull(other.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CreateFromOptions_WithBreadcrumbsOff_ShouldLeaveAnotherClientsOn()
        {
            var other = BugSplat.CreateFromOptions(options);
            options.CaptureBreadcrumbs = false;
            var sut = BugSplat.CreateFromOptions(options);

            BugSplatBreadcrumbs.Add("Still captured");

            Assert.AreEqual("Still captured", Bsb1Reader.Read(other.GetBreadcrumbsSnapshot()).WithoutLogMessages.Single().Message);
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientHasBreadcrumbs_ShouldKeepItsSettingsAndFile()
        {
            BugSplat.CreateNativeBreadcrumbSink = _ => BugSplat.CreateBreadcrumbFileSink(directory);
            options.MinimumLogLevel = BugSplatBreadcrumbLevel.Error;
            options.BreadcrumbsForReports = false;
            var initialized = BugSplat.Initialize(options);

            options.MinimumLogLevel = BugSplatBreadcrumbLevel.Debug;
            options.BreadcrumbsForReports = true;
            var other = BugSplat.CreateFromOptions(options);
            BreadcrumbStore.AddLogMessage("Left out by the initialized client", LogType.Warning);
            BreadcrumbStore.AddReport("Exception: left out too");
            BugSplatBreadcrumbs.Add("Kept");

            var messages = Bsb1Reader.Read(ReadShared(initialized.BreadcrumbsFilePath)).Entries.Select(e => e.Message).ToArray();
            CollectionAssert.Contains(messages, "Kept");
            CollectionAssert.DoesNotContain(messages, "Left out by the initialized client");
            CollectionAssert.DoesNotContain(messages, "Exception reported: Exception");
            Assert.IsNull(other.BreadcrumbsFilePath);
            Assert.IsNotNull(other.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientHasBreadcrumbsOff_ShouldLeaveThemOff()
        {
            BreadcrumbStore.ResetForTests();
            BugSplat.CreateNativeBreadcrumbSink = _ => BugSplat.CreateBreadcrumbFileSink(directory);
            options.CaptureBreadcrumbs = false;
            BugSplat.Initialize(options);

            options.CaptureBreadcrumbs = true;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("breadcrumbs stay off for this client"));
            var other = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("Ignored");

            Assert.IsNull(other.GetBreadcrumbsSnapshot());
            Assert.IsNull(other.BreadcrumbsFilePath);
            Assert.IsNull(BreadcrumbStore.Buffer);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void Initialize_WithBreadcrumbsOff_ShouldStopAnEarlierClientsCaptureAndNativeAttachment([Values] bool memorySink)
        {
            string unregistered = null;
            BugSplat.CreateNativeBreadcrumbSink = _ => memorySink
                ? new ReplayMemorySink((name, data, size) => true, Bsb1.FileName, name => unregistered = name)
                : BugSplat.CreateBreadcrumbFileSink(directory);
            var earlier = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("Before");
            var file = earlier.BreadcrumbsFilePath;
            Assert.AreEqual(!memorySink, File.Exists(file));
            options.CaptureBreadcrumbs = false;
            BugSplat.Initialize(options);

            BugSplatBreadcrumbs.Add("After");

            Assert.False(File.Exists(file), "the file it wrote is deleted");
            Assert.AreEqual(memorySink ? Bsb1.FileName : null, unregistered);
            Assert.IsNull(earlier.BreadcrumbsFilePath, "native crash reports no longer attach the file");
            Assert.IsNull(earlier.GetBreadcrumbsSnapshot());
            CollectionAssert.AreEqual(new[] { "Before" }, Bsb1Reader.Read(BreadcrumbStore.Buffer.Snapshot()).WithoutLogMessages.Select(e => e.Message).ToArray());
        }

        [Test]
        public void Shutdown_ShouldStopCapture()
        {
            BugSplat.Initialize(options);
            BugSplatBreadcrumbs.Add("Before");
            BugSplat.Shutdown();
            BugSplatBreadcrumbs.Add("After");

            var messages = Bsb1Reader.Read(BreadcrumbStore.Buffer.Snapshot()).WithoutLogMessages.Select(e => e.Message).ToArray();

            CollectionAssert.Contains(messages, "Before");
            CollectionAssert.DoesNotContain(messages, "After");
        }

        [Test]
        public void Shutdown_ShouldStopAnEarlierClientsNativeAttachment([Values] bool memorySink)
        {
            string unregistered = null;
            var created = 0;
            // Only the first client gets a sink, as when the initialized client has no native crash reporter.
            BugSplat.CreateNativeBreadcrumbSink = _ => created++ > 0
                ? null
                : memorySink
                    ? new ReplayMemorySink((name, data, size) => true, Bsb1.FileName, name => unregistered = name)
                    : BugSplat.CreateBreadcrumbFileSink(directory);
            var earlier = BugSplat.CreateFromOptions(options);
            var initialized = BugSplat.Initialize(options);
            Assert.AreEqual(!memorySink, earlier.BreadcrumbsFilePath != null);
            Assert.IsNull(initialized.BreadcrumbsFilePath);

            BugSplat.Shutdown();

            Assert.AreEqual(memorySink ? Bsb1.FileName : null, unregistered);
            Assert.IsNull(earlier.BreadcrumbsFilePath, "native crash reports no longer attach the file");
        }

        [Test]
        public void CreateFromOptions_AfterAnotherClient_ShouldTakeOverItsNativeSink([Values] bool memorySink)
        {
            var registered = 0;
            var unregistered = 0;
            BugSplat.CreateNativeBreadcrumbSink = _ => memorySink
                ? new ReplayMemorySink((name, data, size) => { registered++; return true; }, Bsb1.FileName, name => unregistered++)
                : BugSplat.CreateBreadcrumbFileSink(directory);
            var earlier = BugSplat.CreateFromOptions(options);
            var sut = BugSplat.CreateFromOptions(options);

            // The earlier client has no sink left to stop, so this leaves the later client's attached.
            earlier.StopNativeBreadcrumbs();
            BugSplatBreadcrumbs.Add("After the earlier client stopped");

            Assert.IsNull(earlier.BreadcrumbsFilePath);
            if (memorySink)
            {
                Assert.AreEqual(2, registered);
                Assert.AreEqual(0, unregistered);
            }
            else
            {
                var messages = Bsb1Reader.Read(ReadShared(sut.BreadcrumbsFilePath)).Entries.Select(e => e.Message).ToArray();
                CollectionAssert.Contains(messages, "After the earlier client stopped");
            }
        }

        [Test]
        public void CreateFromOptions_AfterAClientWithAnotherFile_ShouldDeleteTheFileNoLongerKeptUpToDate()
        {
            var other = directory + "-other";
            var created = 0;
            BugSplat.CreateNativeBreadcrumbSink = _ => BugSplat.CreateBreadcrumbFileSink(created++ == 0 ? other : directory);
            try
            {
                var earlier = BugSplat.CreateFromOptions(options);
                var stale = earlier.BreadcrumbsFilePath;
                Assert.True(File.Exists(stale));

                var sut = BugSplat.CreateFromOptions(options);

                Assert.False(File.Exists(stale));
                Assert.IsNull(earlier.BreadcrumbsFilePath);
                Assert.True(File.Exists(sut.BreadcrumbsFilePath));
            }
            finally
            {
                if (Directory.Exists(other))
                {
                    Directory.Delete(other, true);
                }
            }
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientHasAMemorySink_ShouldNotRegisterAnother()
        {
            var registered = 0;
            BugSplat.CreateNativeBreadcrumbSink = _ => new ReplayMemorySink((name, data, size) => { registered++; return true; }, Bsb1.FileName, name => { });
            BugSplat.Initialize(options);

            BugSplat.CreateFromOptions(options);

            Assert.AreEqual(1, registered);
        }

        static IEnumerator ShouldCaptureAndAttachNothing(BugSplat sut)
        {
            var filtered = 0;
            BugSplatBreadcrumbs.BeforeAdd = _ =>
            {
                filtered++;
                return true;
            };

            Assert.DoesNotThrow(() => BugSplatBreadcrumbs.Add("Ignored"));
            Assert.DoesNotThrow(() => BugSplatBreadcrumbs.Add("Ignored", "ui", BugSplatBreadcrumbLevel.Error, new Dictionary<string, string> { { "a", "b" } }));
            Debug.LogWarning("Ignored log line");
            yield return null;
            yield return ShouldAttachNothing(sut);

            Assert.AreEqual(0, filtered);
            Assert.IsNull(BreadcrumbStore.Buffer, "no buffer is allocated");
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNull(sut.BreadcrumbsFilePath);
        }

        static IEnumerator ShouldAttachNothing(BugSplat sut)
        {
#if UNITY_WEBGL
            var webClient = new FakeUnityWebClient(new FakeUnityWebRequest());
            sut.webGLExceptionClient.UnityWebClient = webClient;
            ((WebGLReporter)sut.exceptionReporter).reportUploadGuardService = new FakeTrueReportUploadGuardService();

            yield return sut.Post(new Exception("boom"));

            Assert.IsNull(webClient.File);
#else
            var fakeFeedbackClient = new FakeDotNetFeedbackClient(new HttpResponseMessage(HttpStatusCode.OK));
            sut.feedbackClient = fakeFeedbackClient;
            IReportPostOptions feedback = null;
            fakeFeedbackClient.OnPost = o => feedback = o;
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            IReportPostOptions exception = null;
            fakeExceptionClient.OnPost = o => exception = o;
            var reporter = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                breadcrumbsSnapshot = ((DotNetStandardExceptionReporter)sut.exceptionReporter).breadcrumbsSnapshot
            };

            yield return sut.PostFeedback("The map is wrong", "", new ReportPostOptions());
            yield return reporter.Post(new Exception("boom"));

            Assert.IsEmpty(feedback.AdditionalAttachments);
            Assert.IsEmpty(exception.AdditionalAttachments);
#endif
        }

        [Test]
        public void Add_ShouldUseTheDefaultCategoryAndInfoLevel()
        {
            BugSplatBreadcrumbs.Add("Opened inventory");

            var entry = Current().Entries.Single();
            Assert.AreEqual("default", entry.Category);
            Assert.AreEqual("info", entry.Level);
            Assert.AreEqual("Opened inventory", entry.Message);
        }

        [Test]
        public void Add_BeforeInitialize_ShouldBeIgnored()
        {
            BreadcrumbStore.ResetForTests();
            BugSplatBreadcrumbs.Add("Before BugSplat", "lifecycle");
            Assert.IsNull(BreadcrumbStore.Buffer);

            var sut = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("After BugSplat", "lifecycle");

            CollectionAssert.AreEqual(new[] { "After BugSplat" },
                Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Select(e => e.Message).ToArray());
        }

        [Test]
        public void Initialize_ThatThrows_ShouldLeaveBreadcrumbsOff()
        {
            BreadcrumbStore.ResetForTests();
            options.Database = "";

            Assert.Throws<ArgumentException>(() => BugSplat.Initialize(options));
            BugSplatBreadcrumbs.Add("Ignored");

            Assert.IsNull(BreadcrumbStore.Buffer);
        }

        [Test]
        public void Add_ShouldStampWithTheClockReplayUses()
        {
            BugSplat.IsReplaySupported = (out string reason) =>
            {
                reason = null;
                return true;
            };
            options.CaptureReplay = true;
            options.ReplayFrameCount = 2;
            var sut = BugSplat.CreateFromOptions(options);

            BugSplatBreadcrumbs.Add("Before the frame");
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());
            BugSplatBreadcrumbs.Add("After the frame");

            var breadcrumbs = Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot());
            var replayBlob = sut.GetReplaySnapshot();
            var frame = Bsr1Reader.Read(replayBlob).Frames.Single();
            Assert.AreEqual(BitConverter.ToInt64(replayBlob, 56), breadcrumbs.SessionStartUs);
            Assert.AreEqual(BitConverter.ToString(replayBlob, 96, 16).Replace("-", "").ToLowerInvariant(), breadcrumbs.SessionId);
            Assert.AreEqual(SessionClock.StartUs, breadcrumbs.SessionStartUs);
            Assert.LessOrEqual(breadcrumbs.Entries[0].TimeUs, frame.CaptureTimeUs);
            Assert.LessOrEqual(frame.CaptureTimeUs, breadcrumbs.Entries[1].TimeUs);
            Assert.Less(Math.Abs(breadcrumbs.Entries[1].TimeUs - Bsr1.ToUnixMicroseconds(DateTime.UtcNow)), 60_000_000L);
        }

        [Test]
        public void Add_FromManyThreads_ShouldKeepEveryEntryValid()
        {
            Task.WaitAll(Enumerable.Range(0, 4).Select(t => Task.Run(() =>
            {
                for (var i = 0; i < 1000; i++)
                {
                    BugSplatBreadcrumbs.Add($"Worker {t} step {i}", "default", BugSplatBreadcrumbLevel.Debug);
                }
            })).ToArray());

            var result = Current();
            Assert.AreEqual(0, result.InvalidSlots);
            Assert.AreEqual(256, result.Entries.Count);
        }

        [Test]
        public void BeforeAdd_ShouldDropOrChangeBreadcrumbs()
        {
            BugSplatBreadcrumbs.BeforeAdd = breadcrumb =>
            {
                if (breadcrumb.Category == "secret")
                {
                    return false;
                }

                breadcrumb.Message = breadcrumb.Message.ToUpperInvariant();
                breadcrumb.Data = new Dictionary<string, string> { { "filtered", "true" } };
                return true;
            };

            BugSplatBreadcrumbs.Add("Signed in", "secret");
            BugSplatBreadcrumbs.Add("Opened map", "ui", BugSplatBreadcrumbLevel.Info, new Dictionary<string, string> { { "user", "fred" } });

            var entry = Current().Entries.Single();
            Assert.AreEqual("OPENED MAP", entry.Message);
            Assert.AreEqual("{\"filtered\":\"true\"}", entry.Data);
        }

        [Test]
        public void BeforeAdd_ThatThrows_ShouldDropTheBreadcrumb()
        {
            BugSplatBreadcrumbs.BeforeAdd = breadcrumb => throw new InvalidOperationException("filter bug");

            BugSplatBreadcrumbs.Add("Opened map");

            Assert.IsEmpty(Current().Entries);
        }

        [Test]
        public void BeforeAdd_ShouldSeeLogMessagesAndBeAbleToRedactOrDropThem()
        {
            var seen = new List<(string, BugSplatBreadcrumbLevel, string)>();
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                seen.Add((entry.Message, entry.Level, entry.Category));
                if (entry.Message.Contains("password"))
                {
                    return false;
                }

                entry.Message = entry.Message.Replace("fred@example.com", "[email]");
                return true;
            };

            BugSplatBreadcrumbs.Add("Signed in as fred@example.com", "auth");
            BreadcrumbStore.AddLogMessage("Login failed for fred@example.com", LogType.Warning);
            BreadcrumbStore.AddLogMessage("Retrying with password hunter2", LogType.Error);

            CollectionAssert.AreEqual(new[]
            {
                ("Signed in as fred@example.com", BugSplatBreadcrumbLevel.Info, "auth"),
                ("Login failed for fred@example.com", BugSplatBreadcrumbLevel.Warning, "log"),
                ("Retrying with password hunter2", BugSplatBreadcrumbLevel.Error, "log")
            }, seen);
            var result = Current();
            Assert.AreEqual("Signed in as [email]", result.WithoutLogMessages.Single().Message);
            Assert.AreEqual("Login failed for [email]", result.LogMessages.Single().Message);
        }

        [Test]
        public void BeforeAdd_ThatThrowsForALogMessage_ShouldDropOnlyThatMessage()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry => entry.Category == "log" ? throw new InvalidOperationException("filter bug") : true;

            BreadcrumbStore.AddLogMessage("A warning", LogType.Warning);
            BugSplatBreadcrumbs.Add("Opened map");

            Assert.IsEmpty(Current().LogMessages);
            Assert.AreEqual("Opened map", Current().WithoutLogMessages.Single().Message);
        }

        [Test]
        public void BeforeAdd_ThatLogs_ShouldNotFilterItsOwnLogMessage()
        {
            var calls = 0;
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                calls++;
                BreadcrumbStore.AddLogMessage("Logged from the filter", LogType.Warning);
                return true;
            };

            BreadcrumbStore.AddLogMessage("A warning", LogType.Warning);

            Assert.AreEqual(1, calls);
            Assert.AreEqual("A warning", Current().LogMessages.Single().Message);
        }

        [UnityTest]
        public IEnumerator BeforeAdd_ShouldRunOnTheThreadThatLogged()
        {
            BugSplat.CreateFromOptions(options);
            var mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            var filterThread = -1;
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                if (entry.Category == "log" && entry.Message == "Warning from a worker")
                {
                    filterThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                }

                return true;
            };
            BreadcrumbRecorder recorder = null;
            var host = new GameObject("BreadcrumbRecorderTest");
            try
            {
                recorder = BreadcrumbRecorder.Attach(host, BreadcrumbSettings.From(options));
                var worker = Task.Run(() =>
                {
                    Debug.LogWarning("Warning from a worker");
                    return System.Threading.Thread.CurrentThread.ManagedThreadId;
                });
                yield return new WaitUntil(() => worker.IsCompleted);

                Assert.AreEqual(worker.Result, filterThread);
                Assert.AreNotEqual(mainThread, filterThread);
                Assert.That(Current().LogMessages.Select(e => e.Message), Has.Member("Warning from a worker"));
            }
            finally
            {
                recorder?.Detach();
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CaptureBreadcrumbsOff_ShouldKeepNothingAndAttachNothing()
        {
            options.CaptureBreadcrumbs = false;
            var sut = BugSplat.CreateFromOptions(options);

            BugSplatBreadcrumbs.Add("Ignored");
            BreadcrumbStore.AddLogMessage("Ignored too", LogType.Error);

            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
        }

        [Test]
        public void LogMessages_ShouldBeFilteredByTheMinimumLevel()
        {
            BreadcrumbStore.AddLogMessage("Plain log", LogType.Log);
            BreadcrumbStore.AddLogMessage("A warning", LogType.Warning);
            BreadcrumbStore.AddLogMessage("An error", LogType.Error);
            BreadcrumbStore.AddLogMessage("NullReferenceException: boom", LogType.Exception);
            BreadcrumbStore.AddLogMessage("Assertion failed", LogType.Assert);

            var logs = Current().LogMessages.ToArray();
            CollectionAssert.AreEqual(new[] { "A warning", "An error", "NullReferenceException: boom", "Assertion failed" }, logs.Select(e => e.Message).ToArray());
            CollectionAssert.AreEqual(new[] { "warning", "error", "error", "error" }, logs.Select(e => e.Level).ToArray());
            Assert.True(logs.All(e => e.Category == "log"));
        }

        [Test]
        public void LogMessages_WhenCaptureLogMessagesIsOff_ShouldNotBeKept()
        {
            options.CaptureLogMessages = false;
            BugSplat.CreateFromOptions(options);

            BreadcrumbStore.AddLogMessage("A warning", LogType.Warning);

            Assert.IsEmpty(Current().LogMessages);
        }

        [UnityTest]
        public IEnumerator AWarningEveryFrame_ShouldBecomeOneEntryWithARepeatCount()
        {
            BugSplat.Initialize(options);
            BugSplatBreadcrumbs.Add("Level started", "navigation");

            for (var frame = 0; frame < 30; frame++)
            {
                Debug.LogWarning("Texture \"sword_d\" has no mipmaps");
                yield return null;
            }

            var result = Current();
            var warning = result.LogMessages.Single(e => e.Message.Contains("sword_d"));
            Assert.AreEqual(30u, warning.Repeat);
            Assert.Greater(warning.LastTimeUs, warning.TimeUs);
            Assert.AreEqual("Level started", result.WithoutLogMessages.Single(e => e.Category == "navigation").Message);
        }

        [UnityTest]
        public IEnumerator PostException_ShouldAttachBreadcrumbsWithTheReportAsTheLatestEntry()
        {
            BugSplatBreadcrumbs.Add("Opened inventory", "ui");
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                breadcrumbsSnapshot = BreadcrumbStore.Snapshot
            };

            string[] attached = null;
            FileInfo breadcrumbsFile = null;
            Bsb1ReadResult breadcrumbs = null;
            fakeExceptionClient.OnPost = postOptions =>
            {
                attached = postOptions.AdditionalAttachments.Select(f => f.Name).Where(n => n == Bsb1.FileName || n == Bsr1.FileName).ToArray();
                breadcrumbsFile = postOptions.AdditionalAttachments.Single(f => f.Name == Bsb1.FileName);
                breadcrumbs = Bsb1Reader.Read(File.ReadAllBytes(breadcrumbsFile.FullName));
            };

            var callerOptions = new ReportPostOptions();
            yield return sut.Post(new InvalidOperationException("Inventory is empty"), callerOptions);

            CollectionAssert.AreEqual(new[] { "breadcrumbs.bsb" }, attached);
            var last = breadcrumbs.WithoutLogMessages.Last();
            Assert.AreEqual("Opened inventory", breadcrumbs.WithoutLogMessages.First().Message);
            Assert.AreEqual("Exception reported: InvalidOperationException", last.Message);
            Assert.AreEqual("error", last.Category);
            Assert.AreEqual("error", last.Level);
            Assert.AreEqual("{\"message\":\"Inventory is empty\"}", last.Data);
            Assert.False(breadcrumbsFile.Directory.Exists, "the copy is deleted after the post");
            CollectionAssert.DoesNotContain(callerOptions.AdditionalAttachments, breadcrumbsFile, "the caller's options are left alone");
        }

        [UnityTest]
        public IEnumerator LogMessageReceived_ShouldAddTheReportBreadcrumbWithoutTheLogText(
            [Values("NullReferenceException: the password is fred", "the password is fred", "the password: fred",
                "fred@example.com: login failed", "fred: login failed", "fred's Exception: login failed")] string logMessage)
        {
            BugSplatBreadcrumbs.BeforeAdd = entry => entry.Category != "log";
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                breadcrumbsSnapshot = BreadcrumbStore.Snapshot
            };

            yield return sut.LogMessageReceived(logMessage, "at Foo()", LogType.Exception);

            var last = Current().WithoutLogMessages.Last();
            Assert.AreEqual(logMessage.StartsWith("Null") ? "Exception reported: NullReferenceException" : "Exception reported: Error", last.Message);
            Assert.That(last.Data, Is.Null.Or.Empty);
        }

        [UnityTest]
        public IEnumerator PostException_WithReportBreadcrumbsOff_ShouldStillAttachTheOthers()
        {
            options.BreadcrumbsForReports = false;
            BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("Opened inventory", "ui");
            var fakeExceptionClient = new FakeDotNetExceptionClient(new HttpResponseMessage { Content = new StringContent("{}") });
            var sut = new DotNetStandardExceptionReporter(new WebGLClientSettingsRepository(), fakeExceptionClient)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService(),
                breadcrumbsSnapshot = BreadcrumbStore.Snapshot
            };
            Bsb1ReadResult breadcrumbs = null;
            fakeExceptionClient.OnPost = postOptions =>
                breadcrumbs = Bsb1Reader.Read(File.ReadAllBytes(postOptions.AdditionalAttachments.Single(f => f.Name == Bsb1.FileName).FullName));

            yield return sut.Post(new Exception("boom"));

            Assert.AreEqual("Opened inventory", breadcrumbs.WithoutLogMessages.Single().Message);
        }

        [UnityTest]
        public IEnumerator PostFeedback_ShouldAttachBreadcrumbsAndLeaveTheCallersOptionsAsTheyWere()
        {
            BugSplatBreadcrumbs.Add("Opened settings", "ui");
            var fakeFeedbackClient = new FakeDotNetFeedbackClient(new HttpResponseMessage(HttpStatusCode.OK));
            var sut = BugSplat.CreateFromOptions(options);
            sut.feedbackClient = fakeFeedbackClient;
            var postOptions = new ReportPostOptions { User = "fred" };
            postOptions.AdditionalAttributes["level"] = "3";
            string[] attached = null;
            Bsb1ReadResult breadcrumbs = null;
            IReportPostOptions posted = null;
            fakeFeedbackClient.OnPost = o =>
            {
                posted = o;
                attached = o.AdditionalAttachments.Select(f => f.Name).ToArray();
                breadcrumbs = Bsb1Reader.Read(File.ReadAllBytes(o.AdditionalAttachments[0].FullName));
            };

            var done = false;
            yield return sut.PostFeedback("The map is wrong", "", postOptions, _ => done = true);
            while (!done)
            {
                yield return null;
            }

            CollectionAssert.AreEqual(new[] { "breadcrumbs.bsb" }, attached);
            Assert.AreEqual("Opened settings", breadcrumbs.WithoutLogMessages.Single().Message);
            Assert.IsEmpty(postOptions.AdditionalAttachments);
            Assert.AreNotSame(postOptions, posted);
            Assert.AreEqual("fred", posted.User);
            Assert.AreEqual("3", posted.AdditionalAttributes["level"]);
        }

        [UnityTest]
        public IEnumerator WebGLException_ShouldSendBreadcrumbsAsAFile()
        {
            BugSplatBreadcrumbs.Add("Opened map", "ui");
            var webClient = new FakeUnityWebClient(new FakeUnityWebRequest());
            var client = new WebGLExceptionClient("database", "application", "version") { UnityWebClient = webClient, BreadcrumbsSnapshot = BreadcrumbStore.Snapshot };
            var sut = new WebGLReporter(new WebGLClientSettingsRepository(), client)
            {
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            yield return sut.Post(new ArgumentException("bad map"));

            Assert.AreEqual("breadcrumbs.bsb", webClient.FileName);
            var breadcrumbs = Bsb1Reader.Read(webClient.File);
            CollectionAssert.AreEqual(new[] { "Opened map", "Exception reported: ArgumentException" }, breadcrumbs.WithoutLogMessages.Select(e => e.Message).ToArray());
        }

        [Test]
        public void CreateFromOptions_WithAFileReadingNativeReporter_ShouldReplaceThePreviousRunsFile()
        {
            BugSplat.CreateNativeBreadcrumbSink = _ => BugSplat.CreateBreadcrumbFileSink(directory);
            var path = Path.Combine(directory, Bsb1.FileName);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });

            var sut = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("After BugSplat");

            Assert.AreEqual(Path.GetFullPath(path), sut.BreadcrumbsFilePath);
            var onDisk = Bsb1Reader.Read(ReadShared(path));
            CollectionAssert.AreEqual(new[] { "After BugSplat" }, onDisk.Entries.Select(e => e.Message).ToArray());
            Assert.AreEqual(sut.BreadcrumbsBufferSize, ReadShared(path).Length);
        }

        [Test]
        public void CreateFromOptions_WithReplayOff_ShouldStillAttachBreadcrumbsNatively()
        {
            var registered = (IntPtr.Zero, 0);
            BugSplat.CreateNativeBreadcrumbSink = _ => new ReplayMemorySink((name, data, size) =>
            {
                registered = (data, size);
                return true;
            }, Bsb1.FileName);

            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(sut.ReplayEnabled);
            Assert.AreEqual((sut.BreadcrumbsBuffer, sut.BreadcrumbsBufferSize), registered);
            Assert.IsNull(sut.BreadcrumbsFilePath);
        }

        [Test]
        public void StopNativeBreadcrumbs_WithAMemorySink_ShouldUnregisterTheMemory()
        {
            string removed = null;
            BugSplat.CreateNativeBreadcrumbSink = _ => new ReplayMemorySink((name, data, size) => true, Bsb1.FileName, name => removed = name);
            var sut = BugSplat.CreateFromOptions(options);

            sut.StopNativeBreadcrumbs();

            Assert.AreEqual(Bsb1.FileName, removed);
        }

        [TestCase(true, 23, true)]
        [TestCase(true, 24, false)]
        [TestCase(false, 40, true)]
        public void FitNativeSink_ShouldNeedOneFreeAttachmentForTheBreadcrumbsFile(bool reporterOn, int otherAttachments, bool kept)
        {
            if (!kept)
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("so breadcrumbs is attached to C# exception reports only"));
            }

            var sink = BugSplat.CreateBreadcrumbFileSink(directory);

            Assert.AreEqual(kept ? sink : null, BugSplat.FitNativeSink(sink, BugSplat.NativeAttachmentLimit(reporterOn), otherAttachments, "breadcrumbs"));
        }

        [TestCase("", false, "save.dat")]
        [TestCase("breadcrumbs.bsb", false, "breadcrumbs.bsb,save.dat")]
        [TestCase("replay.bsr", false, "replay.bsr,save.dat")]
        [TestCase("", true, "save.dat")]
        public void DeleteLeftoverFiles_ShouldDeleteOnlyFilesNoClientUses(string attached, bool storeOn, string left)
        {
            BugSplat.BreadcrumbsDirectoryOverride = directory;
            BugSplat.ReplayDirectoryOverride = directory;
            BreadcrumbStore.ResetForTests();
            new BreadcrumbSettings { Enabled = storeOn }.Apply();
            var nativeAttachments = new[] { Path.GetFullPath(Path.Combine(directory, attached)) };
            try
            {
                Assert.DoesNotThrow(() => BugSplat.DeleteLeftoverFiles(nativeAttachments), "with no files");
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, Bsb1.FileName), "BSCRUMBS from an earlier run");
                File.WriteAllText(Path.Combine(directory, Bsr1.FileName), "BSREPLAY from an earlier run");
                File.WriteAllText(Path.Combine(directory, "save.dat"), "the game's");

                BugSplat.DeleteLeftoverFiles(nativeAttachments);

                CollectionAssert.AreEquivalent(left.Split(','), Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
            }
            finally
            {
                BugSplat.BreadcrumbsDirectoryOverride = null;
                BugSplat.ReplayDirectoryOverride = null;
            }
        }

        [Test]
        public void DeleteLeftoverFiles_ShouldKeepTheBreadcrumbsFileUntilTheClientWritingItStops()
        {
            BugSplat.CreateNativeBreadcrumbSink = _ => BugSplat.CreateBreadcrumbFileSink(directory);
            BugSplat.BreadcrumbsDirectoryOverride = directory;
            try
            {
                var path = BugSplat.Initialize(options).BreadcrumbsFilePath;

                BugSplat.DeleteLeftoverFiles(Array.Empty<string>());
                Assert.True(File.Exists(path), "in use");

                BugSplat.Shutdown();
                BugSplat.DeleteLeftoverFiles(Array.Empty<string>());
                Assert.False(File.Exists(path), "left over");
            }
            finally
            {
                BugSplat.BreadcrumbsDirectoryOverride = null;
            }
        }

        [Test]
        public void DeleteLeftoverFiles_ShouldKeepAGamesOwnFilesWithTheSameNames()
        {
            BugSplat.BreadcrumbsDirectoryOverride = directory;
            BugSplat.ReplayDirectoryOverride = directory;
            BreadcrumbStore.ResetForTests();
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, Bsb1.FileName), "the game's");
                File.WriteAllText(Path.Combine(directory, Bsr1.FileName), "BSR");

                BugSplat.DeleteLeftoverFiles(Array.Empty<string>());

                CollectionAssert.AreEquivalent(new[] { Bsb1.FileName, Bsr1.FileName }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
            }
            finally
            {
                BugSplat.BreadcrumbsDirectoryOverride = null;
                BugSplat.ReplayDirectoryOverride = null;
            }
        }

        [Test]
        public void CreateBreadcrumbFileSink_ShouldUseTheDirectoryOverride()
        {
            BugSplat.BreadcrumbsDirectoryOverride = directory;
            try
            {
                Assert.AreEqual(Path.GetFullPath(Path.Combine(directory, Bsb1.FileName)), BugSplat.CreateBreadcrumbFileSink().AttachmentPath);
            }
            finally
            {
                BugSplat.BreadcrumbsDirectoryOverride = null;
            }
        }

        [Test]
        public void SlowFrames_ShouldBeReportedAtMostOnceEvery5Seconds()
        {
            var host = new GameObject("BreadcrumbRecorderTest");
            try
            {
                var sut = BreadcrumbRecorder.Attach(host, new BreadcrumbSettings { LogMessages = false });
                sut.CheckFrameTime(100.000);
                sut.CheckFrameTime(100.016);
                sut.CheckFrameTime(100.716);
                sut.CheckFrameTime(101.500);
                sut.CheckFrameTime(110.000);

                var slow = Current().WithoutLogMessages.Where(e => e.Message == "Slow frame").ToArray();
                CollectionAssert.AreEqual(new[] { "{\"ms\":\"700\"}", "{\"ms\":\"8500\"}" }, slow.Select(e => e.Data).ToArray());
                Assert.True(slow.All(e => e.Category == "performance" && e.Level == "warning"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void Reachability_ShouldBeReportedWhenItChanges()
        {
            var host = new GameObject("BreadcrumbRecorderTest");
            try
            {
                var sut = BreadcrumbRecorder.Attach(host, new BreadcrumbSettings { LogMessages = false });
                var start = Application.internetReachability;
                var other = start == NetworkReachability.NotReachable ? NetworkReachability.ReachableViaLocalAreaNetwork : NetworkReachability.NotReachable;
                sut.CheckReachability(start);
                sut.CheckReachability(other);
                sut.CheckReachability(other);

                var entry = Current().WithoutLogMessages.Single();
                Assert.AreEqual("Reachability changed", entry.Message);
                Assert.AreEqual("network", entry.Category);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        static byte[] ReadShared(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var memory = new MemoryStream())
            {
                file.CopyTo(memory);
                return memory.ToArray();
            }
        }
    }
}
