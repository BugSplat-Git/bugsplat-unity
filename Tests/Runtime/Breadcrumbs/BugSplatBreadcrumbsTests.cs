using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Native;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public class BugSplatBreadcrumbsTests
    {
        const int NativeEntryRoom = 512 - 40;

        FakeNativeRings rings;
        INativeRings originalRings;

        [SetUp]
        public void SetUp()
        {
            BugSplat.Shutdown();
            BreadcrumbStore.ResetForTests();
            originalRings = NativeRings.Rings;
            rings = new FakeNativeRings();
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BreadcrumbStore.ResetForTests();
            NativeRings.ResetForTests(originalRings);
        }

        FakeNativeRings.Entry Single() => rings.Entries.Single();

        BugSplat CreateWithNative()
        {
            var sut = new BugSplat("database", "application", "version");
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);
            return sut;
        }

        [Test]
        public void Options_ShouldTurnBreadcrumbsOnAndReplayOffByDefault()
        {
            var options = ScriptableObject.CreateInstance<BugSplatOptions>();
            try
            {
                Assert.True(options.CaptureBreadcrumbs);
                Assert.True(options.CaptureLogMessages);
                Assert.AreEqual(BugSplatBreadcrumbLevel.Warning, options.MinimumLogLevel);
                Assert.AreEqual(500, options.SlowFrameThresholdMs);
                Assert.True(options.BreadcrumbsForSceneChanges && options.BreadcrumbsForLifecycle && options.BreadcrumbsForLowMemory
                    && options.BreadcrumbsForScreenChanges && options.BreadcrumbsForSlowFrames && options.BreadcrumbsForReachability
                    && options.BreadcrumbsForReports);
                Assert.False(options.CaptureReplay);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(options);
            }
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
        public void BeforeAdd_ShouldSeeLogLinesMarkedAsLogLines()
        {
            var seen = new List<(string, bool)>();
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                seen.Add((entry.Message, entry.IsLogLine));
                return !entry.Message.Contains("password");
            };

            BreadcrumbStore.AddLogLine("password is hunter2", LogType.Warning);
            BreadcrumbStore.AddLogLine("Disk almost full", LogType.Error);
            BugSplatBreadcrumbs.Add("Saved");

            CollectionAssert.AreEqual(new[] { ("password is hunter2", true), ("Disk almost full", true), ("Saved", false) }, seen);
            CollectionAssert.AreEqual(new[] { "Disk almost full", "Saved" }, rings.Entries.Select(e => e.Message).ToArray());
        }

        [Test]
        public void BeforeAdd_ShouldDropWhatItLogsItself()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                BreadcrumbStore.AddLogLine("logged by the filter", LogType.Error);
                return true;
            };

            BugSplatBreadcrumbs.Add("Saved");

            CollectionAssert.AreEqual(new[] { "Saved" }, rings.Entries.Select(e => e.Message).ToArray());
        }

        [Test]
        public void AddLogLine_ShouldKeepWarningsAndAboveInTheUnityCategory()
        {
            BreadcrumbStore.AddLogLine("info", LogType.Log);
            BreadcrumbStore.AddLogLine("warning", LogType.Warning);
            BreadcrumbStore.AddLogLine("error", LogType.Error);
            BreadcrumbStore.AddLogLine("assert", LogType.Assert);
            BreadcrumbStore.AddLogLine("exception", LogType.Exception);

            CollectionAssert.AreEqual(new[] { "warning", "error", "assert", "exception" }, rings.Entries.Select(e => e.Message).ToArray());
            Assert.True(rings.Entries.All(e => e.IsLogLine && e.Category == "unity"));
            CollectionAssert.AreEqual(new[] { 2, 3, 3, 3 }, rings.Entries.Select(e => e.Level).ToArray());
        }

        [Test]
        public void AddLogLine_ShouldFollowTheSettings()
        {
            BreadcrumbStore.Configure(true, true, BugSplatBreadcrumbLevel.Debug, true);
            BreadcrumbStore.AddLogLine("info", LogType.Log);
            BreadcrumbStore.Configure(true, false, BugSplatBreadcrumbLevel.Debug, true);
            BreadcrumbStore.AddLogLine("not captured", LogType.Error);

            Assert.AreEqual("info", Single().Message);
        }

        [Test]
        public void AddLogLine_WhenAFilterChangesTheCategory_ShouldPassTheNewOne()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                entry.Category = "audio";
                return true;
            };

            BreadcrumbStore.AddLogLine("Clip missing", LogType.Warning);

            Assert.AreEqual("audio", Single().Category);
        }

        [Test]
        public void AddLogLine_WhenAFilterSetsData_ShouldPassIt()
        {
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                entry.Data = new Dictionary<string, string> { { "clip", "boss_theme" } };
                return true;
            };

            BreadcrumbStore.AddLogLine("Clip missing", LogType.Warning);

            var entry = Single();
            Assert.True(entry.IsLogLine);
            Assert.AreEqual("{\"clip\":\"boss_theme\"}", entry.Data);
        }

        [Test]
        public void AddLogLine_WithoutAFilter_ShouldPassNoData()
        {
            BreadcrumbStore.AddLogLine("Clip missing", LogType.Warning);

            Assert.AreEqual(string.Empty, Single().Data);
        }

        [Test]
        public void AddReport_ShouldAddAnErrorBreadcrumb()
        {
            BreadcrumbStore.AddReport("InvalidOperationException: Save slot 2 is corrupt");

            var entry = Single();
            Assert.AreEqual("Exception reported: InvalidOperationException", entry.Message);
            Assert.AreEqual("error", entry.Category);
            Assert.AreEqual((int)BugSplatBreadcrumbLevel.Error, entry.Level);
            Assert.AreEqual("{\"message\":\"Save slot 2 is corrupt\"}", entry.Data);
        }

        [Test]
        public void Started_WhenTheLibraryLacksBreadcrumbs_ShouldTurnThemOffWithOneLine()
        {
            rings.Breadcrumbs = false;
            NativeRings.ResetForTests(rings);

            NativeRings.Started(true, true);
            BugSplatBreadcrumbs.Add("Ignored");
            BreadcrumbStore.AddLogLine("Ignored", LogType.Error);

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
        public void Add_BeforeNativeStarts_ShouldBeHandedOver()
        {
            NativeRings.ResetForTests(rings);

            BugSplatBreadcrumbs.Add("Before BugSplat");

            Assert.AreEqual("Before BugSplat", Single().Message);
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
            Assert.DoesNotThrow(() => BreadcrumbStore.AddLogLine("Editor", LogType.Error));
        }

        [Test]
        public void Settings_ShouldComeFromTheOptions()
        {
            var options = ScriptableObject.CreateInstance<BugSplatOptions>();
            try
            {
                options.CaptureBreadcrumbs = false;
                options.SlowFrameThresholdMs = 10;
                options.MinimumLogLevel = BugSplatBreadcrumbLevel.Error;

                var settings = BreadcrumbSettings.From(options);

                Assert.False(settings.Enabled);
                Assert.AreEqual(BreadcrumbSettings.MinSlowFrameThresholdMs, settings.SlowFrameThresholdMs);
                Assert.AreEqual(BugSplatBreadcrumbLevel.Error, settings.MinimumLogLevel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(options);
            }
        }

        [Test]
        public void CreateFromOptions_InTheEditor_ShouldLeaveBreadcrumbsOffAndTheirBufferEmpty()
        {
            var options = ScriptableObject.CreateInstance<BugSplatOptions>();
            try
            {
                options.Database = "database";
                options.Application = "application";
                options.Version = "version";

                var sut = BugSplat.CreateFromOptions(options);
                BugSplatBreadcrumbs.Add("Not kept");

                Assert.False(NativeRings.BreadcrumbsOn);
                Assert.IsEmpty(rings.Entries);
                Assert.AreEqual(IntPtr.Zero, sut.BreadcrumbsBuffer);
                Assert.AreEqual(0, sut.BreadcrumbsBufferSize);
                Assert.IsNull(sut.BreadcrumbsFilePath);
                Assert.IsNull(sut.GetBreadcrumbsSnapshot());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(options);
            }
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
