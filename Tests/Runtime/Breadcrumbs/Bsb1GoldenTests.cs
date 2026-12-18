using BugSplatUnity.Runtime.Breadcrumbs;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public class Bsb1GoldenTests
    {
        [Serializable]
        class Expected
        {
            public bool valid;
            public string sdk;
            public string sdkVersion;
            public long sessionStartUs;
            public string sessionId;
            public int invalidSlots;
            public int skippedLanes;
            public ExpectedEntry[] entries;
        }

        [Serializable]
        class ExpectedEntry
        {
            public uint seq;
            public long timeUs;
            public long lastTimeUs;
            public uint repeat;
            public string level;
            public string category;
            public string message;
            public bool truncated;
        }

        const long T0 = 1796650000000000L;
        const long Ms = 1000L;
        const byte Debug = 0, Info = 1, Warning = 2, Error = 3, Fatal = 4;

        static readonly Guid SessionId = Guid.Parse("00010203-0405-0607-0809-0a0b0c0d0e0f");

        static readonly string Directory = Path.Combine(PackageRoot(), "Tests", "Runtime", "Breadcrumbs", "Golden~");

        // A package installed from Git or a registry lives under Library/PackageCache, not Packages/.
        static string PackageRoot()
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Bsb1).Assembly);
            if (package != null)
            {
                return package.resolvedPath;
            }
#endif
            return Path.GetFullPath("Packages/com.bugsplat.sdk");
        }

        static readonly string[] Vectors =
        {
            "empty", "basic", "two-lanes", "wrapped", "repeat", "torn", "bad-crc", "bad-header-crc", "bad-lane-crc", "truncated",
            "long", "unknown-lane", "default-size", "stale-seq"
        };

        static byte[] Golden(string name) => File.ReadAllBytes(Path.Combine(Directory, name + ".bsb"));

        static BreadcrumbBuffer Make(string sdk, string version, params Bsb1Lane[] lanes)
        {
            return new BreadcrumbBuffer(lanes, T0, SessionId, sdk, version, () => 0);
        }

        static void Add(BreadcrumbBuffer b, int lane, long atMs, byte level, string category, string message, string data = null, bool collapse = true)
        {
            Assert.AreNotEqual(BreadcrumbWrite.Rejected, b.Add(lane, T0 + atMs * Ms, level, category, message, data, collapse));
        }

        static Bsb1Lane Crumbs(int count, int size) => new Bsb1Lane(Bsb1.KindBreadcrumbs, count, size);

        // Files written before the SDKs kept one lane have a second lane of kind 2.
        static Bsb1Lane SecondKind(int count, int size) => new Bsb1Lane(2, count, size);

        static BreadcrumbBuffer Basic()
        {
            var b = Make("unity", "5.2.0", Crumbs(16, 256));
            Add(b, 0, 1000, Info, "navigation", "Scene loaded", "{\"scene\":\"MainMenu\"}");
            Add(b, 0, 4200, Info, "", "Opened inventory");
            Add(b, 0, 5100, Warning, "log", "Texture \"sword_d\" has no mipmaps");
            Add(b, 0, 6300, Warning, "store", "Purchase failed ⚠ réseau", "{\"sku\":\"gems_100\",\"price\":4.99,\"retry\":true}");
            Add(b, 0, 7400, Error, "log", "NullReferenceException: Object reference not set");
            return b;
        }

        [Test]
        public void Writer_ShouldReproduceEmpty()
        {
            var b = Make("unity", "5.2.0", Crumbs(4, 128));

            CollectionAssert.AreEqual(Golden("empty"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceBasic()
        {
            CollectionAssert.AreEqual(Golden("basic"), Basic().Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceTwoLanes()
        {
            var b = Make("unity", "5.2.0", Crumbs(8, 256), SecondKind(8, 256));
            Add(b, 0, 1000, Info, "navigation", "Scene loaded", "{\"scene\":\"MainMenu\"}");
            Add(b, 0, 4200, Info, "", "Opened inventory");
            Add(b, 1, 5100, Warning, "unity", "Texture \"sword_d\" has no mipmaps");
            Add(b, 0, 6300, Warning, "store", "Purchase failed ⚠ réseau", "{\"sku\":\"gems_100\",\"price\":4.99,\"retry\":true}");
            Add(b, 1, 7400, Error, "unity", "NullReferenceException: Object reference not set");

            CollectionAssert.AreEqual(Golden("two-lanes"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceWrapped()
        {
            var b = Make("unreal", "1.11.0", Crumbs(4, 128));
            for (var i = 1; i <= 10; i++)
            {
                Add(b, 0, i * 1000, Info, "default", $"Checkpoint {i}");
            }

            CollectionAssert.AreEqual(Golden("wrapped"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceRepeat()
        {
            const string shaders = "{\"channel\":\"LogShaders\"}";
            var b = Make("unreal", "1.11.0", Crumbs(8, 128));
            Add(b, 0, 500, Info, "ui", "Clicked Retry");
            Add(b, 0, 900, Info, "ui", "Clicked Retry");
            Add(b, 0, 1000, Warning, "log", "Shader not found", shaders);
            for (var i = 1; i < 120; i++)
            {
                Add(b, 0, 1000 + i * 16, Warning, "log", "Shader not found", shaders);
            }

            Add(b, 0, 3000, Error, "log", "Shader not found", shaders);
            Add(b, 0, 3100, Warning, "log", "Shader not found", shaders, collapse: false);
            Add(b, 0, 3200, Warning, "log", "Shader not found", shaders, collapse: false);

            CollectionAssert.AreEqual(Golden("repeat"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceLong()
        {
            var b = Make("native", "10.0.0", Crumbs(4, 128));
            Add(b, 0, 1000, Info, "ab", string.Concat(Enumerable.Repeat("é", 100)), "{\"dropped\":true}");
            Add(b, 0, 2000, Info, "default", "Short message",
                "{\"note\":\"this data object is far too long to fit in what is left of a 128 byte slot\"}");
            Add(b, 0, 3000, Info, "a-category-name-that-is-much-longer-than-the-sixty-four-bytes-the-format-allows", "m");

            CollectionAssert.AreEqual(Golden("long"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceUnknownLane()
        {
            var b = Make("native", "10.0.0", Crumbs(4, 128), new Bsb1Lane(99, 4, 128));
            Add(b, 0, 1000, Info, "default", "Known lane");
            Add(b, 1, 1500, Info, "default", "Unknown lane kind");
            Add(b, 0, 2000, Fatal, "main", "Out of memory");

            CollectionAssert.AreEqual(Golden("unknown-lane"), b.Snapshot());
        }

        [Test]
        public void Writer_ShouldReproduceDefaultSize()
        {
            var b = Make("unity", "5.2.0", Crumbs(256, 512));
            Add(b, 0, 250, Info, "lifecycle", "Focus gained");
            Add(b, 0, 1250, Info, "navigation", "Scene loaded", "{\"scene\":\"Level1\"}");
            Add(b, 0, 2250, Debug, "log", "Debug line");
            Add(b, 0, 19000, Error, "error", "Exception reported: InvalidOperationException");

            var blob = b.Snapshot();

            Assert.AreEqual(131264, blob.Length);
            CollectionAssert.AreEqual(Golden("default-size"), blob);
        }

        [TestCaseSource(nameof(Vectors))]
        public void Reader_ShouldMatchTheGoldenVector(string name)
        {
            var json = File.ReadAllText(Path.Combine(Directory, name + ".json"));
            var expected = JsonUtility.FromJson<Expected>(json);
            var expectedData = Regex.Matches(json, "\"data\": (null|\\{)").Cast<Match>().Select(m => m.Groups[1].Value == "{").ToArray();

            var result = Bsb1Reader.Read(Golden(name));

            Assert.AreEqual(expected.valid, result.Valid);
            if (!expected.valid)
            {
                return;
            }

            Assert.AreEqual(expected.sdk, result.Sdk);
            Assert.AreEqual(expected.sdkVersion, result.SdkVersion);
            Assert.AreEqual(expected.sessionStartUs, result.SessionStartUs);
            Assert.AreEqual(expected.sessionId, result.SessionId);
            Assert.AreEqual(expected.invalidSlots, result.InvalidSlots);
            Assert.AreEqual(expected.skippedLanes, result.SkippedLanes);
            Assert.AreEqual(expected.entries.Length, result.Entries.Count);
            for (var i = 0; i < expected.entries.Length; i++)
            {
                var e = expected.entries[i];
                var a = result.Entries[i];
                Assert.AreEqual(e.seq, a.Seq, $"entry {i}");
                Assert.AreEqual(e.timeUs, a.TimeUs, $"entry {i}");
                Assert.AreEqual(e.lastTimeUs, a.LastTimeUs, $"entry {i}");
                Assert.AreEqual(e.repeat, a.Repeat, $"entry {i}");
                Assert.AreEqual(e.level, a.Level, $"entry {i}");
                Assert.AreEqual(e.category, a.Category, $"entry {i}");
                Assert.AreEqual(e.message, a.Message, $"entry {i}");
                Assert.AreEqual(e.truncated, a.Truncated, $"entry {i}");
                Assert.AreEqual(expectedData[i], a.Data != null, $"entry {i}");
            }
        }
    }
}
