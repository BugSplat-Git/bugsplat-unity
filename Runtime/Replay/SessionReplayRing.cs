using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BugSplatUnity.Runtime.Replay
{
    internal sealed class SessionReplayRing
    {
        internal const string ManifestFileName = "bugsplat-replay.json";
        internal const string FramePrefix = "bugsplat-replay-";
        internal const string FrameExtension = ".jpg";
        internal const string TempSuffix = ".tmp";
        internal const int MaxFrameCount = 100;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private readonly object gate = new object();
        private readonly bool[] valid;
        private readonly DateTime[] timestamps;
        private int next;
        private int width;
        private int height;

        public string Directory { get; }
        public int FrameCount { get; }
        public int IntervalMs { get; }
        public string Sdk { get; }

        public SessionReplayRing(string directory, int frameCount, int intervalMs, string sdk = "unity")
        {
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("directory cannot be null or empty", nameof(directory));
            }

            if (frameCount < 1 || frameCount > MaxFrameCount)
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, $"must be between 1 and {MaxFrameCount}");
            }

            Directory = directory;
            FrameCount = frameCount;
            IntervalMs = intervalMs;
            Sdk = sdk;
            valid = new bool[frameCount];
            timestamps = new DateTime[frameCount];
        }

        public static string FrameFileName(int slot)
        {
            return FramePrefix + slot.ToString("00", CultureInfo.InvariantCulture) + FrameExtension;
        }

        public string ManifestPath => Path.Combine(Directory, ManifestFileName);

        public string FramePath(int slot) => Path.Combine(Directory, FrameFileName(slot));

        public IEnumerable<string> FixedPaths()
        {
            yield return ManifestPath;
            for (var slot = 0; slot < FrameCount; slot++)
            {
                yield return FramePath(slot);
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                System.IO.Directory.CreateDirectory(Directory);

                // Every possible slot, not just this run's count: an earlier run may have kept more frames.
                for (var slot = 0; slot < MaxFrameCount; slot++)
                {
                    DeleteIfExists(Path.Combine(Directory, FrameFileName(slot)));
                    DeleteIfExists(Path.Combine(Directory, FrameFileName(slot) + TempSuffix));
                }

                DeleteIfExists(ManifestPath);
                DeleteIfExists(ManifestPath + TempSuffix);

                Array.Clear(valid, 0, valid.Length);
                next = 0;
                width = 0;
                height = 0;
            }
        }

        public void Write(byte[] jpeg, int frameWidth, int frameHeight, DateTime timestampUtc)
        {
            if (jpeg == null || jpeg.Length == 0)
            {
                return;
            }

            lock (gate)
            {
                var slot = next;

                // A crash between these steps must never find the manifest naming a half-replaced slot.
                if (valid[slot])
                {
                    valid[slot] = false;
                    WriteAtomic(ManifestPath, Utf8.GetBytes(BuildManifest()));
                }

                WriteAtomic(FramePath(slot), jpeg);

                valid[slot] = true;
                timestamps[slot] = timestampUtc;
                width = frameWidth;
                height = frameHeight;
                next = (slot + 1) % FrameCount;

                WriteAtomic(ManifestPath, Utf8.GetBytes(BuildManifest()));
            }
        }

        public List<string> CurrentPaths()
        {
            var paths = new List<string>();

            lock (gate)
            {
                foreach (var slot in ValidSlotsOldestFirst())
                {
                    paths.Add(FramePath(slot));
                }

                if (paths.Count > 0)
                {
                    paths.Insert(0, ManifestPath);
                }
            }

            return paths;
        }

        public List<string> CopyTo(string destinationDirectory)
        {
            var copies = new List<string>();

            lock (gate)
            {
                var frames = new List<string>();

                foreach (var slot in ValidSlotsOldestFirst().ToList())
                {
                    var destination = Path.Combine(destinationDirectory, FrameFileName(slot));
                    try
                    {
                        if (frames.Count == 0)
                        {
                            System.IO.Directory.CreateDirectory(destinationDirectory);
                        }

                        File.Copy(FramePath(slot), destination, true);
                        frames.Add(destination);
                    }
                    catch (IOException)
                    {
                        valid[slot] = false;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        valid[slot] = false;
                    }
                }

                if (frames.Count == 0)
                {
                    return copies;
                }

                var manifest = Path.Combine(destinationDirectory, ManifestFileName);
                File.WriteAllText(manifest, BuildManifest(), new UTF8Encoding(false));
                copies.Add(manifest);
                copies.AddRange(frames);
            }

            return copies;
        }

        internal string BuildManifest()
        {
            lock (gate)
            {
                var json = new StringBuilder();
                json.Append("{\"version\":1,\"sdk\":\"").Append(Sdk)
                    .Append("\",\"intervalMs\":").Append(IntervalMs.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"width\":").Append(width.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"height\":").Append(height.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"frames\":[");

                var first = true;
                foreach (var slot in ValidSlotsOldestFirst())
                {
                    if (!first)
                    {
                        json.Append(',');
                    }

                    first = false;
                    json.Append("{\"file\":\"").Append(FrameFileName(slot))
                        .Append("\",\"timestamp\":\"").Append(FormatTimestamp(timestamps[slot]))
                        .Append("\"}");
                }

                json.Append("]}");
                return json.ToString();
            }
        }

        internal static string FormatTimestamp(DateTime timestamp)
        {
            return timestamp.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        private IEnumerable<int> ValidSlotsOldestFirst()
        {
            for (var i = 0; i < FrameCount; i++)
            {
                var slot = (next + i) % FrameCount;
                if (valid[slot])
                {
                    yield return slot;
                }
            }
        }

        private static void WriteAtomic(string path, byte[] contents)
        {
            var temp = path + TempSuffix;
            File.WriteAllBytes(temp, contents);

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
