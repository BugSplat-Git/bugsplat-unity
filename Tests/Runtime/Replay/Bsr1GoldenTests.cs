using BugSplatUnity.Runtime.Replay;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public class Bsr1GoldenTests
    {
        [Serializable]
        class Expected
        {
            public bool valid;
            public ExpectedHeader header;
            public ExpectedFrame[] frames;
            public int invalidSlots;
        }

        [Serializable]
        class ExpectedHeader
        {
            public int slotCount;
            public int slotCapacity;
            public int intervalMs;
            public int maxWidth;
            public int maxHeight;
            public string sdk;
            public string sdkVersion;
            public long sessionStartMicros;
            public int totalSize;
        }

        [Serializable]
        class ExpectedFrame
        {
            public uint seq;
            public int slot;
            public int length;
            public int width;
            public int height;
            public long captureTimeMicros;
        }

        static readonly string Directory = Path.Combine(PackageRoot(), "Tests", "Runtime", "Replay", "Golden~");

        // A package installed from Git or a registry lives under Library/PackageCache, not Packages/.
        static string PackageRoot()
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Bsr1).Assembly);
            if (package != null)
            {
                return package.resolvedPath;
            }
#endif
            return Path.GetFullPath("Packages/com.bugsplat.sdk");
        }

        static readonly string[] Vectors =
        {
            "empty-ring", "partial-ring", "wrapped-ring", "torn-slot", "bad-slot-crc", "bad-header-crc",
            "truncated-mid-slot", "small-geometry-wrapped", "default-geometry-wrapped", "format-major-2", "stale-seq"
        };

        static (byte[] blob, Expected expected) Load(string name)
        {
            return (
                File.ReadAllBytes(Path.Combine(Directory, name + ".bsr")),
                JsonUtility.FromJson<Expected>(File.ReadAllText(Path.Combine(Directory, name + ".expected.json"))));
        }

        static DateTime FromMicros(long micros) => DateTime.UnixEpoch.AddTicks(micros * 10);

        [TestCaseSource(nameof(Vectors))]
        public void Reader_ShouldMatchTheGoldenVector(string name)
        {
            var (blob, expected) = Load(name);

            var result = Bsr1Reader.Read(blob);

            Assert.AreEqual(expected.valid, result.IsReplay);
            Assert.AreEqual(expected.invalidSlots, result.InvalidSlots);
            Assert.AreEqual(
                expected.frames.Select(f => $"{f.seq}/{f.slot}/{f.length}/{f.width}x{f.height}@{f.captureTimeMicros}").ToArray(),
                result.Frames.Select(f => $"{f.Seq}/{f.Slot}/{f.Payload.Length}/{f.Width}x{f.Height}@{f.CaptureTimeUs}").ToArray());
        }

        [TestCase("wrapped-ring")]
        [TestCase("small-geometry-wrapped")]
        [TestCase("default-geometry-wrapped")]
        public void Ring_WritingTheSameFrames_ShouldProduceTheGoldenBytes(string name)
        {
            var (golden, expected) = Load(name);
            var h = expected.header;
            var frames = Bsr1Reader.Read(golden).Frames;
            var uuid = golden.Skip(96).Take(16).ToArray();
            Array.Reverse(uuid, 0, 4);
            Array.Reverse(uuid, 4, 2);
            Array.Reverse(uuid, 6, 2);
            var sut = new ReplayRing(
                h.slotCount, h.slotCapacity, h.intervalMs, h.maxWidth, h.maxHeight,
                FromMicros(h.sessionStartMicros), new Guid(uuid), h.sdk, h.sdkVersion);

            for (var k = 1; k < frames[0].Seq / 2; k++)
            {
                sut.Write(Encoding.ASCII.GetBytes(new string('x', 300 + k)), 1, 1, DateTime.UtcNow);
            }

            foreach (var frame in frames)
            {
                sut.Write(frame.Payload, frame.Width, frame.Height, FromMicros(frame.CaptureTimeUs));
            }

            var raw = new byte[sut.Size];
            Marshal.Copy(sut.Pointer, raw, 0, sut.Size);
            Assert.AreEqual(h.totalSize, sut.Size);
            Assert.True(raw.SequenceEqual(golden), "the ring's bytes differ from the golden vector");
        }
    }
}
