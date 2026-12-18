using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Native;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.RuntimeTests.Reporter.Fakes;
using NUnit.Framework;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public class BugSplatBreadcrumbsTests
    {
        const int NativeEntryRoom = 512 - 40;

        BugSplatOptions options;
        FakeNativeRings rings;
        INativeRings originalRings;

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
            originalRings = NativeRings.Rings;
            rings = new FakeNativeRings();
            StartFakeNative();
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BreadcrumbStore.ResetForTests();
            NativeRings.ResetForTests(originalRings);
            UnityEngine.Object.DestroyImmediate(options);
        }

        FakeNativeRings.Entry Single() => rings.Entries.Single();

        string[] Messages() => rings.Entries.Select(e => e.Message).ToArray();

        // A client created in the editor finds no native library and turns the rings off, so tests put the fake back.
        void StartFakeNative()
        {
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);
        }

        BugSplat CreateWithNative()
        {
            var sut = BugSplat.CreateFromOptions(options);
            StartFakeNative();
            return sut;
        }

        BugSplatOptions Defaults()
        {
            var defaults = ScriptableObject.CreateInstance<BugSplatOptions>();
            defaults.Database = "database";
            defaults.Application = "application";
            defaults.Version = "version";
            defaults.CaptureUnobservedTaskExceptions = false;
            return defaults;
        }

        // Breadcrumbs, log messages and report breadcrumbs added now must reach neither the native SDK nor the client.
        void ShouldCaptureAndAttachNothing(BugSplat sut)
        {
            StartFakeNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            var filtered = 0;
            BugSplatBreadcrumbs.BeforeAdd = _ =>
            {
                filtered++;
                return true;
            };

            Assert.DoesNotThrow(() => BugSplatBreadcrumbs.Add("Ignored"));
            Assert.DoesNotThrow(() => BugSplatBreadcrumbs.Add("Ignored", "ui", BugSplatBreadcrumbLevel.Error, new Dictionary<string, string> { { "a", "b" } }));
            BreadcrumbStore.AddLogMessage("Ignored too", LogType.Error);
            BreadcrumbStore.AddReport("InvalidOperationException", "ignored as well");

            Assert.AreEqual(0, filtered);
            Assert.IsEmpty(rings.Entries);
            Assert.False(sut.NativeSettings.Breadcrumbs, "the native SDK is told to keep none");
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNull(sut.BreadcrumbsFilePath);
        }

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

        [Test]
        public void FromOptions_ByDefault_ShouldCaptureAndAttachNothing()
        {
            BreadcrumbStore.ResetForTests();
            var defaults = Defaults();
            try
            {
                ShouldCaptureAndAttachNothing(BugSplat.Initialize(defaults));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }
        }

        [Test]
        public void BuiltInCode_ShouldCaptureAndAttachNothing()
        {
            BreadcrumbStore.ResetForTests();

            ShouldCaptureAndAttachNothing(new BugSplat("database", "application", "version", false, false));
        }

        [Test]
        public void BuiltInCode_AfterAClientWithBreadcrumbs_ShouldNotExposeThem()
        {
            var other = BugSplat.CreateFromOptions(options);
            var sut = new BugSplat("database", "application", "version", false, false);
            StartFakeNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            BugSplatBreadcrumbs.Add("From the other client");

            Assert.False(sut.NativeSettings.Breadcrumbs);
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNotNull(other.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CaptureBreadcrumbsOff_ShouldKeepNothingAndAttachNothing()
        {
            BreadcrumbStore.ResetForTests();
            options.CaptureBreadcrumbs = false;

            ShouldCaptureAndAttachNothing(BugSplat.CreateFromOptions(options));
        }

        [Test]
        public void CreateFromOptions_WithBreadcrumbsOff_ShouldLeaveAnotherClientsOn()
        {
            var other = BugSplat.CreateFromOptions(options);
            options.CaptureBreadcrumbs = false;
            var sut = BugSplat.CreateFromOptions(options);
            StartFakeNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };

            BugSplatBreadcrumbs.Add("Still captured");

            Assert.AreEqual("Still captured", Single().Message);
            Assert.IsNotNull(other.GetBreadcrumbsSnapshot());
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientHasBreadcrumbs_ShouldKeepItsSettings()
        {
            options.MinimumLogLevel = BugSplatBreadcrumbLevel.Error;
            options.BreadcrumbsForReports = false;
            BugSplat.Initialize(options);

            options.MinimumLogLevel = BugSplatBreadcrumbLevel.Debug;
            options.BreadcrumbsForReports = true;
            var other = BugSplat.CreateFromOptions(options);
            StartFakeNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            BreadcrumbStore.AddLogMessage("Left out by the initialized client", LogType.Warning);
            BreadcrumbStore.AddReport("Exception: left out too");
            BugSplatBreadcrumbs.Add("Kept");

            CollectionAssert.AreEqual(new[] { "Kept" }, Messages());
            Assert.IsNotNull(other.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void CreateFromOptions_WhileTheInitializedClientHasBreadcrumbsOff_ShouldLeaveThemOff()
        {
            BreadcrumbStore.ResetForTests();
            options.CaptureBreadcrumbs = false;
            BugSplat.Initialize(options);

            options.CaptureBreadcrumbs = true;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("breadcrumbs stay off for this client"));
            var other = BugSplat.CreateFromOptions(options);
            StartFakeNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            BugSplatBreadcrumbs.Add("Ignored");

            Assert.IsEmpty(rings.Entries);
            Assert.False(other.NativeSettings.Breadcrumbs);
            Assert.IsNull(other.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void Initialize_WithBreadcrumbsOff_ShouldStopAnEarlierClientsCapture()
        {
            var earlier = CreateWithNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            BugSplatBreadcrumbs.Add("Before");
            options.CaptureBreadcrumbs = false;
            BugSplat.Initialize(options);
            StartFakeNative();

            BugSplatBreadcrumbs.Add("After");

            CollectionAssert.AreEqual(new[] { "Before" }, Messages());
            Assert.IsNull(earlier.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void Initialize_ThatThrows_ShouldLeaveBreadcrumbsOff()
        {
            BreadcrumbStore.ResetForTests();
            options.Database = "";

            Assert.Throws<ArgumentException>(() => BugSplat.Initialize(options));
            StartFakeNative();
            BugSplatBreadcrumbs.Add("Ignored");

            Assert.False(BreadcrumbStore.Enabled);
            Assert.IsEmpty(rings.Entries);
        }

        [Test]
        public void Add_HeldInBeforeAddWhileCaptureStops_ShouldNotBeWritten()
        {
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                if (entry.Message == "Held")
                {
                    held.Set();
                    release.Wait(5000);
                }

                return true;
            };

            BugSplatBreadcrumbs.Add("Before");
            var worker = Task.Run(() => BugSplatBreadcrumbs.Add("Held"));
            Assert.True(held.Wait(5000));

            // As Shutdown does.
            BreadcrumbStore.Disable();
            release.Set();
            Assert.True(worker.Wait(5000));

            CollectionAssert.AreEqual(new[] { "Before" }, Messages());
        }

        [Test]
        public void Shutdown_ShouldStopCapture()
        {
            BugSplat.Initialize(options);
            StartFakeNative();
            BugSplatBreadcrumbs.Add("Before");
            BugSplat.Shutdown();
            BugSplatBreadcrumbs.Add("After");

            CollectionAssert.AreEqual(new[] { "Before" }, Messages());
        }

        [Test]
        public void Add_ShouldUseTheDefaultCategoryAndInfoLevel()
        {
            BugSplatBreadcrumbs.Add("Opened inventory");

            var entry = Single();
            Assert.False(entry.IsLogLine);
            Assert.AreEqual("default", entry.Category);
            Assert.AreEqual((int)BugSplatBreadcrumbLevel.Info, entry.Level);
            Assert.AreEqual("Opened inventory", entry.Message);
            Assert.AreEqual("", entry.Data);
        }

        [Test]
        public void Add_ShouldHandTheNativeSdkCategoryLevelAndDataAsJson()
        {
            BugSplatBreadcrumbs.Add("Purchase started", "store", BugSplatBreadcrumbLevel.Warning,
                new Dictionary<string, string> { { "sku", "gems_100" }, { "note", "a \"quoted\"\nline ✓" } });

            var entry = Single();
            Assert.AreEqual("store", entry.Category);
            Assert.AreEqual((int)BugSplatBreadcrumbLevel.Warning, entry.Level);
            Assert.AreEqual("{\"sku\":\"gems_100\",\"note\":\"a \\\"quoted\\\"\\nline ✓\"}", entry.Data);
        }

        [Test]
        public void Add_WithNonAsciiText_ShouldEncodeUtf8()
        {
            BugSplatBreadcrumbs.Add("Gegenstände ✓ 😀", "ü");

            Assert.AreEqual("Gegenstände ✓ 😀", Single().Message);
            Assert.AreEqual("ü", Single().Category);
        }

        [Test]
        public void Add_WithALongMessage_ShouldPassMoreThanFitsSoTheNativeSdkCutsAndFlagsIt()
        {
            BugSplatBreadcrumbs.Add(new string('é', 1000));

            var entry = Single();
            Assert.Greater(entry.MessageBytes, NativeEntryRoom);
            Assert.LessOrEqual(entry.MessageBytes, NativeRings.MessageBytes);
            Assert.AreEqual(0, entry.MessageBytes % 2, "cut inside a character");
            Assert.True(entry.Message.All(c => c == 'é'));
        }

        [Test]
        public void Add_WithACategoryLongerThan64Bytes_ShouldCutItAtACharacterBoundary()
        {
            BugSplatBreadcrumbs.Add("message", new string('ü', 40));

            Assert.AreEqual(new string('ü', 32), Single().Category);
        }

        [Test]
        public void Add_WithDataTooLargeForAnyEntry_ShouldPassItWholeForTheNativeSdkToDropAndFlag()
        {
            var blob = new string('x', 2000) + "\u00e9\n";
            BugSplatBreadcrumbs.Add("Big", "default", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "blob", blob } });

            Assert.AreEqual("{\"blob\":\"" + new string('x', 2000) + "\u00e9\\n\"}", Single().Data);
        }

        [Test]
        public void Add_WithDataTooLargeForAnyEntry_ShouldStillPassSmallDataAfterwards()
        {
            BugSplatBreadcrumbs.Add("Big", "default", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "blob", new string('x', 5000) } });
            BugSplatBreadcrumbs.Add("Small", "default", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "sku", "gems_100" } });

            Assert.AreEqual("{\"sku\":\"gems_100\"}", rings.Entries[1].Data);
        }

        [Test]
        public void Add_WhenBreadcrumbsAreOff_ShouldDoNothing()
        {
            BreadcrumbStore.Configure(false, true, BugSplatBreadcrumbLevel.Warning, true);

            BugSplatBreadcrumbs.Add("Ignored");

            Assert.IsEmpty(rings.Entries);
        }

        [Test]
        public void BeforeAdd_ShouldChangeOrDropBreadcrumbsAndSwallowItsOwnExceptions()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                if (entry.Message == "drop") return false;
                if (entry.Message == "throw") throw new InvalidOperationException();
                entry.Message = entry.Message.ToUpperInvariant();
                entry.Category = "changed";
                entry.Data = null;
                return true;
            };

            BugSplatBreadcrumbs.Add("drop");
            BugSplatBreadcrumbs.Add("throw");
            BugSplatBreadcrumbs.Add("keep", "store", BugSplatBreadcrumbLevel.Info, new Dictionary<string, string> { { "a", "b" } });

            var entry = Single();
            Assert.AreEqual("KEEP", entry.Message);
            Assert.AreEqual("changed", entry.Category);
            Assert.AreEqual("", entry.Data);
        }

        [Test]
        public void BeforeAdd_ShouldSeeLogMessagesAndBeAbleToRedactOrDropThem()
        {
            var seen = new List<(string, string)>();
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                seen.Add((entry.Message, entry.Category));
                if (entry.Category != "log")
                {
                    return true;
                }

                entry.Message = entry.Message.Replace("fred@example.com", "<email>");
                return !entry.Message.Contains("password");
            };

            BreadcrumbStore.AddLogMessage("password is hunter2", LogType.Warning);
            BreadcrumbStore.AddLogMessage("Sign in failed for fred@example.com", LogType.Error);
            BugSplatBreadcrumbs.Add("Saved");

            CollectionAssert.AreEqual(new[] { ("password is hunter2", "log"), ("Sign in failed for fred@example.com", "log"), ("Saved", "default") }, seen);
            CollectionAssert.AreEqual(new[] { "Sign in failed for <email>", "Saved" }, Messages());
        }

        [Test]
        public void BeforeAdd_ThatThrowsForALogMessage_ShouldDropOnlyThatMessage()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry => entry.Category == "log" ? throw new InvalidOperationException("filter bug") : true;

            BreadcrumbStore.AddLogMessage("A warning", LogType.Warning);
            BugSplatBreadcrumbs.Add("Opened map");

            CollectionAssert.AreEqual(new[] { "Opened map" }, Messages());
        }

        [Test]
        public void BeforeAdd_ShouldDropWhatItLogsItself()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                BreadcrumbStore.AddLogMessage("logged by the filter", LogType.Error);
                return true;
            };

            BugSplatBreadcrumbs.Add("Saved");

            CollectionAssert.AreEqual(new[] { "Saved" }, rings.Entries.Select(e => e.Message).ToArray());
        }

        [Test]
        public void AddLogMessage_ShouldKeepWarningsAndAboveInTheUnityCategory()
        {
            BreadcrumbStore.AddLogMessage("info", LogType.Log);
            BreadcrumbStore.AddLogMessage("warning", LogType.Warning);
            BreadcrumbStore.AddLogMessage("error", LogType.Error);
            BreadcrumbStore.AddLogMessage("assert", LogType.Assert);
            BreadcrumbStore.AddLogMessage("exception", LogType.Exception);

            CollectionAssert.AreEqual(new[] { "warning", "error", "assert", "exception" }, rings.Entries.Select(e => e.Message).ToArray());
            Assert.True(rings.Entries.All(e => e.IsLogLine && e.Category == "log"));
            CollectionAssert.AreEqual(new[] { 2, 3, 3, 3 }, rings.Entries.Select(e => e.Level).ToArray());
        }

        [Test]
        public void AddLogMessage_ShouldFollowTheSettings()
        {
            BreadcrumbStore.Configure(true, true, BugSplatBreadcrumbLevel.Debug, true);
            BreadcrumbStore.AddLogMessage("info", LogType.Log);
            BreadcrumbStore.Configure(true, false, BugSplatBreadcrumbLevel.Debug, true);
            BreadcrumbStore.AddLogMessage("not captured", LogType.Error);

            Assert.AreEqual("info", Single().Message);
        }

        [Test]
        public void AddLogMessage_WhenAFilterChangesTheCategory_ShouldPassTheNewOne()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                entry.Category = "audio";
                return true;
            };

            BreadcrumbStore.AddLogMessage("Clip missing", LogType.Warning);

            Assert.AreEqual("audio", Single().Category);
        }

        [Test]
        public void AddLogMessage_WhenAFilterSetsData_ShouldPassIt()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                entry.Data = new Dictionary<string, string> { { "clip", "boss_theme" } };
                return true;
            };

            BreadcrumbStore.AddLogMessage("Clip missing", LogType.Warning);

            var entry = Single();
            Assert.True(entry.IsLogLine);
            Assert.AreEqual("{\"clip\":\"boss_theme\"}", entry.Data);
        }

        [Test]
        public void AddLogMessage_WithoutAFilter_ShouldPassNoData()
        {
            BreadcrumbStore.AddLogMessage("Clip missing", LogType.Warning);

            Assert.AreEqual(string.Empty, Single().Data);
        }

        [Test]
        public void AddReport_ShouldAddAnErrorBreadcrumb()
        {
            BreadcrumbStore.AddReport("InvalidOperationException", "Save slot 2 is corrupt");

            var entry = Single();
            Assert.AreEqual("Exception reported: InvalidOperationException", entry.Message);
            Assert.AreEqual("error", entry.Category);
            Assert.AreEqual((int)BugSplatBreadcrumbLevel.Error, entry.Level);
            Assert.AreEqual("{\"message\":\"Save slot 2 is corrupt\"}", entry.Data);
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
                reportUploadGuardService = new FakeTrueReportUploadGuardService()
            };

            yield return sut.LogMessageReceived(logMessage, "at Foo()", LogType.Exception);

            var last = rings.Entries.Last();
            Assert.AreEqual(logMessage.StartsWith("Null") ? "Exception reported: NullReferenceException" : "Exception reported: Error", last.Message);
            Assert.AreEqual(string.Empty, last.Data);
        }

        [Test]
        public void Started_WhenTheLibraryLacksBreadcrumbs_ShouldTurnThemOffWithOneLine()
        {
            rings.Breadcrumbs = false;
            NativeRings.ResetForTests(rings);

            NativeRings.Started(true, true);
            BugSplatBreadcrumbs.Add("Ignored");
            BreadcrumbStore.AddLogMessage("Ignored", LogType.Error);

            LogAssert.Expect(LogType.Log, "BugSplat info: breadcrumbs are off because the native library in this player does not support them.");
            Assert.False(NativeRings.BreadcrumbsOn);
            Assert.IsEmpty(rings.Entries);
        }

        [Test]
        public void Started_WithoutNativeCrashReporting_ShouldTurnBreadcrumbsOff()
        {
            NativeRings.ResetForTests(rings);

            NativeRings.Started(false, true);
            BugSplatBreadcrumbs.Add("Ignored");

            Assert.False(NativeRings.BreadcrumbsOn);
            Assert.False(NativeRings.ReplayCapable);
            Assert.IsEmpty(rings.Entries);
        }

        [Test]
        public void ClientWithoutNativeCrashReporting_AfterNativeStarted_ShouldLeaveBreadcrumbsAndReplayOn()
        {
            var sut = new BugSplat("database", "application", "version", useNativeCrashReporting: false);

            BugSplatBreadcrumbs.Add("Still captured");

            Assert.False(sut.NativeCrashReportingEnabled);
            Assert.True(NativeRings.BreadcrumbsOn);
            Assert.True(NativeRings.ReplayCapable);
            Assert.AreEqual("Still captured", Single().Message);
        }

        [Test]
        public void Add_BeforeInitialize_ShouldBeIgnored()
        {
            BreadcrumbStore.ResetForTests();
            NativeRings.ResetForTests(rings);
            BugSplatBreadcrumbs.Add("Before BugSplat", "lifecycle");
            Assert.IsEmpty(rings.Entries);

            CreateWithNative();
            BugSplatBreadcrumbs.Add("After BugSplat", "lifecycle");

            CollectionAssert.AreEqual(new[] { "After BugSplat" }, Messages());
        }

        [Test]
        public void Add_WhenTheLibraryHasNoSuchFunction_ShouldTurnBreadcrumbsOffQuietly()
        {
            NativeRings.ResetForTests(rings);
            rings.Throw = new EntryPointNotFoundException("bugsplat_add_breadcrumb_ex");

            BugSplatBreadcrumbs.Add("First");
            rings.Throw = null;
            BugSplatBreadcrumbs.Add("Second");

            Assert.IsEmpty(rings.Entries);
        }

        [Test]
        public void Add_WithNoNativeLibrary_ShouldDoNothing()
        {
            NativeRings.ResetForTests(null);

            Assert.DoesNotThrow(() => BugSplatBreadcrumbs.Add("Editor"));
            Assert.DoesNotThrow(() => BreadcrumbStore.AddLogMessage("Editor", LogType.Error));
        }

        [Test]
        public void Settings_ShouldComeFromTheOptions()
        {
            options.SlowFrameThresholdMs = 10;
            options.MinimumLogLevel = BugSplatBreadcrumbLevel.Error;

            var settings = BreadcrumbSettings.From(options);

            Assert.True(settings.Enabled);
            Assert.AreEqual(BreadcrumbSettings.MinSlowFrameThresholdMs, settings.SlowFrameThresholdMs);
            Assert.AreEqual(BugSplatBreadcrumbLevel.Error, settings.MinimumLogLevel);
            Assert.False(new BreadcrumbSettings().Enabled);
        }

        [Test]
        public void CreateFromOptions_InTheEditor_ShouldLeaveBreadcrumbsOffAndTheirBufferEmpty()
        {
            NativeRings.ResetForTests(rings);
            var sut = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("Not kept");

            Assert.True(options.CaptureBreadcrumbs);
            Assert.False(NativeRings.BreadcrumbsOn);
            Assert.IsEmpty(rings.Entries);
            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNull(sut.BreadcrumbsFilePath);
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void BreadcrumbsBuffer_ShouldBeTheNativeLiveRegion()
        {
            var sut = CreateWithNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };

            Assert.AreEqual(rings.RegionPointer, sut.BreadcrumbsBuffer);
            Assert.AreEqual(3, sut.BreadcrumbsBufferSize);
            Assert.IsNull(sut.BreadcrumbsFilePath);
        }

        [Test]
        public void GetBreadcrumbsSnapshot_ShouldCopyTheNativeRegion()
        {
            var sut = CreateWithNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, sut.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void GetBreadcrumbsSnapshot_WhenNoBreadcrumbHasBeenAdded_ShouldBeNull()
        {
            var sut = CreateWithNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            rings.BreadcrumbsAreEmpty = true;

            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            Assert.AreEqual(rings.RegionPointer, sut.BreadcrumbsBuffer);
        }

        [Test]
        public void BreadcrumbMembers_WhenTheNativeLibraryPredatesThem_ShouldReturnNothing()
        {
            var sut = CreateWithNative();
            rings.BreadcrumbRegion = new byte[] { 1, 2, 3 };
            rings.ThrowFromRegions = new DllNotFoundException("bugsplat");

            Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
            Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
            Assert.IsNull(sut.GetBreadcrumbsSnapshot());
        }

        [Test]
        public void Utf8_EncodeTerminated_ShouldNeverSplitASurrogatePair()
        {
            Span<byte> buffer = stackalloc byte[6];

            var written = Utf8.EncodeTerminated("ab😀", buffer);

            Assert.AreEqual(2, written);
            Assert.AreEqual(0, buffer[2]);
            Assert.AreEqual("ab", Encoding.UTF8.GetString(buffer.Slice(0, written).ToArray()));
        }
    }
}
