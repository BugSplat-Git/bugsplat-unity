using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

[assembly: InternalsVisibleTo("BugSplat.Unity.EditorTests")]

namespace BugSplatUnity.Editor
{
	/// <summary>
	/// The BugSplat CLI release the package downloads to upload symbols with `bugsplat symbols upload`,
	/// pinned by version and by the SHA-256 of each platform's archive, so a replaced or corrupted
	/// download is never extracted or run. Bump the version and every hash together: the release
	/// publishes each archive's hash beside it, as &lt;archive&gt;.sha256.
	/// </summary>
	internal static class SymbolUploadRelease
	{
		internal const string Version = "v0.4.0";

		// The Rust target triples the release names its archives after. There is no Windows arm64
		// build; Windows on Arm runs the x64 one.
		internal const string Windows = "x86_64-pc-windows-msvc";
		internal const string MacOS = "aarch64-apple-darwin";
		internal const string MacOSIntel = "x86_64-apple-darwin";
		internal const string Linux = "x86_64-unknown-linux-musl";
		internal const string LinuxArm64 = "aarch64-unknown-linux-musl";

		internal static readonly string[] Targets = { Windows, MacOS, MacOSIntel, Linux, LinuxArm64 };

		internal const string ReleaseUrl = "https://github.com/BugSplat-Git/bugsplat-cli/releases/download/" + Version;

		// The CLI reads these before SYMBOL_UPLOAD_CLIENT_ID/SECRET, so they are what the package sets
		// for the process it starts: an unrelated pair already in the environment can't win.
		internal const string ClientIdEnvironmentVariable = "BUGSPLAT_CLIENT_ID";
		internal const string ClientSecretEnvironmentVariable = "BUGSPLAT_CLIENT_SECRET";

		// The CLI uses this before any client pair, so the package clears it for the process it starts.
		internal const string AccessTokenEnvironmentVariable = "BUGSPLAT_ACCESS_TOKEN";

		internal static string GetSha256(string target) =>
			target switch
			{
				Windows => "7c73f67c95ceba357097d28d4599c8b5054c74e7c11128e4c2de30d44e319cc8",
				MacOS => "8ac1771df42cb7d86cbe616f4be4ccecc366498b9acab388188a88c63fac6e76",
				MacOSIntel => "f5d79ccba4ea64799b1ee60fe2ec1d451987ebe85283755cb0ae54a2f972089e",
				Linux => "67282193aedace3b326a9b46b625157ed96187fb6b1a106d5d70a81fd3670b5f",
				LinuxArm64 => "43973a93310bf0af5d376f5d88830ba297400c9d90b3f692089f72d53c6c2da5",
				_ => throw new ArgumentException($"BugSplat. Unknown BugSplat CLI target {target}", nameof(target))
			};

		internal static bool IsWindows(string target) => RequireKnown(target).EndsWith("-windows-msvc", StringComparison.Ordinal);

		internal static string GetArchiveName(string target) =>
			$"bugsplat-cli-{target}" + (IsWindows(target) ? ".zip" : ".tar.gz");

		internal static string GetDownloadUrl(string target) => $"{ReleaseUrl}/{GetArchiveName(target)}";

		// The zip holds bugsplat.exe at its root; each tarball holds a bugsplat-cli-<target> folder.
		internal static string GetExecutablePathInArchive(string target) =>
			IsWindows(target) ? "bugsplat.exe" : $"bugsplat-cli-{target}/bugsplat";

		internal static string GetInstallDirectory(string cacheRoot, string target) =>
			Path.Combine(cacheRoot, $"bugsplat-cli-{Version}", RequireKnown(target));

		internal static string GetExecutablePath(string cacheRoot, string target) =>
			Path.Combine(GetInstallDirectory(cacheRoot, target), GetExecutablePathInArchive(target));

		/// <summary>
		/// The command line for `bugsplat symbols upload`. Credentials are not part of it: they go to
		/// the process in <see cref="ClientIdEnvironmentVariable"/> and <see cref="ClientSecretEnvironmentVariable"/>.
		/// </summary>
		internal static string GetUploadArguments(string database, string application, string version, string globPattern, string directory, bool dumpSyms) =>
			$"symbols upload --database \"{database}\" --application \"{application}\" --version \"{version}\" " +
			$"--files \"{globPattern}\" --directory \"{directory}\"" + (dumpSyms ? " --dump-syms" : string.Empty);

		internal static bool IsSha256(string value) => value != null && Regex.IsMatch(value, "^[0-9a-f]{64}$");

		internal static string ComputeSha256(string path)
		{
			using (var sha256 = SHA256.Create())
			using (var stream = File.OpenRead(path))
			{
				return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
			}
		}

		/// <summary>
		/// Returns the path of the CLI for <paramref name="target"/> under <paramref name="cacheRoot"/>,
		/// downloading, verifying and extracting it first if it isn't there. Returns null, having
		/// logged why, when it can't. The install folder only appears, by a rename, after its archive
		/// passed the SHA-256 check, so an interrupted or failed attempt never leaves a runnable file.
		/// </summary>
		internal static string Install(string target, string cacheRoot, TimeSpan timeout, Action<string> log, Action<string> logError)
		{
			var installDir = GetInstallDirectory(cacheRoot, target);
			var executable = GetExecutablePath(cacheRoot, target);
			if (File.Exists(executable))
				return executable;

			var archiveName = GetArchiveName(target);
			var url = GetDownloadUrl(target);
			var expectedSha256 = GetSha256(target);
			if (!IsSha256(expectedSha256))
			{
				logError($"BugSplat. This version of the package pins no SHA-256 for {archiveName} ({expectedSha256}), so it can't verify the BugSplat CLI and won't download it. Skipping symbol upload.");
				return null;
			}

			var stagingDir = $"{installDir}.partial-{Guid.NewGuid():N}";
			try
			{
				Directory.CreateDirectory(stagingDir);
				var archivePath = Path.Combine(stagingDir, archiveName);

				log($"BugSplat. Downloading {archiveName} {Version} from {url}");
				using (var client = new WebClient())
				{
					// DownloadFile has no overall deadline, so run it off this thread and abort it at the upload timeout.
					var download = Task.Run(() => client.DownloadFile(url, archivePath));
					if (Task.WaitAny(new Task[] { download }, timeout) < 0)
					{
						client.CancelAsync();
						download.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
						logError($"BugSplat. Downloading {url} did not finish within {ProcessRunner.FormatDuration(timeout)} and was stopped. Skipping symbol upload.");
						return null;
					}
					download.GetAwaiter().GetResult();
				}

				var actualSha256 = ComputeSha256(archivePath);
				if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
				{
					logError(
						$"BugSplat. {archiveName} from {url} failed its integrity check and was deleted without being extracted. " +
						$"Expected SHA-256 {expectedSha256}, got {actualSha256}. Skipping symbol upload.");
					return null;
				}

				var entry = GetExecutablePathInArchive(target);
				var stagedExecutable = Path.Combine(stagingDir, entry);
				var found = IsWindows(target)
					? ExtractZipEntry(archivePath, entry, stagedExecutable)
					: ExtractTarGzEntry(archivePath, entry, stagedExecutable);
				File.Delete(archivePath);

				if (!found)
				{
					logError($"BugSplat. {archiveName} from {url} has no {entry}. Skipping symbol upload.");
					return null;
				}

				if (!IsWindows(target))
				{
					var chmod = ProcessRunner.Run(new ProcessStartInfo("chmod", $"+x \"{stagedExecutable}\""), TimeSpan.FromSeconds(30));
					if (!chmod.Succeeded)
					{
						logError($"BugSplat. Failed to make {stagedExecutable} executable{(chmod.TimedOut ? " (chmod timed out)" : "")}. Output: {chmod.Output}");
						return null;
					}
				}

				// Never delete an existing install: another upload may be running it. If one appeared
				// since the check above, the move fails and the catch below uses it instead.
				Directory.Move(stagingDir, installDir);

				log($"BugSplat. BugSplat CLI {Version} downloaded and verified at {executable}");
				return executable;
			}
			catch (WebException ex)
			{
				logError($"BugSplat. Failed to download {url}. Error: {ex.Message}");
				return null;
			}
			catch (Exception ex)
			{
				// Another build may have installed the same release a moment earlier.
				if (File.Exists(executable))
					return executable;

				var leftover = Directory.Exists(installDir) ? $" If {installDir} is left from an interrupted install, delete it and build again." : string.Empty;
				logError($"BugSplat. Could not install the BugSplat CLI from {url}.{leftover} Error: {ex}");
				return null;
			}
			finally
			{
				TryDeleteDirectory(stagingDir);
			}
		}

		/// <summary>Writes the zip entry named <paramref name="entryName"/> to <paramref name="destination"/>. False if there is none.</summary>
		internal static bool ExtractZipEntry(string archivePath, string entryName, string destination)
		{
			// ZipArchive rather than ZipFile: ZipFile lives in System.IO.Compression.FileSystem, which
			// not every Unity API compatibility level references.
			using (var archive = new ZipArchive(File.OpenRead(archivePath), ZipArchiveMode.Read))
			{
				foreach (var entry in archive.Entries)
				{
					if (entry.FullName.Replace('\\', '/') != entryName)
						continue;

					using (var source = entry.Open())
						WriteFile(source, destination);
					return true;
				}
			}

			return false;
		}

		/// <summary>
		/// Writes the regular file named <paramref name="entryName"/> in a .tar.gz to <paramref name="destination"/>.
		/// False if there is none. Reads the ustar format the release archives use; Unity's .NET profile has no tar reader.
		/// </summary>
		internal static bool ExtractTarGzEntry(string archivePath, string entryName, string destination)
		{
			using (var file = File.OpenRead(archivePath))
			using (var tar = new GZipStream(file, CompressionMode.Decompress))
			{
				var header = new byte[512];
				while (ReadFully(tar, header, header.Length))
				{
					// Two zero blocks end the archive; one is enough to stop looking.
					if (Array.TrueForAll(header, b => b == 0))
						return false;

					var name = ReadString(header, 0, 100);
					var size = ReadOctal(header, 124, 12);
					var type = (char)header[156];
					var prefix = ReadString(header, 345, 155);
					if (prefix.Length > 0 && Encoding.ASCII.GetString(header, 257, 5) == "ustar")
						name = prefix + "/" + name;
					if (name.StartsWith("./", StringComparison.Ordinal))
						name = name.Substring(2);

					var padded = (size + 511) / 512 * 512;
					if ((type == '0' || type == '\0') && name == entryName)
					{
						WriteFile(new LimitedStream(tar, size), destination);
						return true;
					}

					Skip(tar, padded);
				}
			}

			return false;
		}

		static void WriteFile(Stream source, string destination)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(destination));
			using (var target = File.Create(destination))
				source.CopyTo(target);
		}

		static bool ReadFully(Stream stream, byte[] buffer, int count)
		{
			var read = 0;
			while (read < count)
			{
				var n = stream.Read(buffer, read, count - read);
				if (n == 0)
					return false;
				read += n;
			}
			return true;
		}

		static void Skip(Stream stream, long count)
		{
			var buffer = new byte[81920];
			while (count > 0)
			{
				var n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
				if (n == 0)
					throw new EndOfStreamException("The archive ended in the middle of an entry.");
				count -= n;
			}
		}

		static string ReadString(byte[] header, int offset, int length)
		{
			var end = Array.IndexOf(header, (byte)0, offset, length);
			return Encoding.UTF8.GetString(header, offset, (end < 0 ? offset + length : end) - offset);
		}

		static long ReadOctal(byte[] header, int offset, int length)
		{
			var text = ReadString(header, offset, length).Trim(' ', '\0');
			return text.Length == 0 ? 0 : Convert.ToInt64(text, 8);
		}

		static void TryDeleteDirectory(string path)
		{
			try
			{
				if (Directory.Exists(path))
					Directory.Delete(path, true);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}

		static string RequireKnown(string target) =>
			Array.IndexOf(Targets, target) >= 0
				? target
				: throw new ArgumentException($"BugSplat. Unknown BugSplat CLI target {target}", nameof(target));

		/// <summary>Reads at most a fixed number of bytes from a stream it doesn't own.</summary>
		sealed class LimitedStream : Stream
		{
			readonly Stream inner;
			long remaining;

			internal LimitedStream(Stream inner, long length)
			{
				this.inner = inner;
				remaining = length;
			}

			public override int Read(byte[] buffer, int offset, int count)
			{
				if (remaining <= 0)
					return 0;
				var n = inner.Read(buffer, offset, (int)Math.Min(count, remaining));
				if (n == 0)
					throw new EndOfStreamException("The archive ended in the middle of an entry.");
				remaining -= n;
				return n;
			}

			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => throw new NotSupportedException();
			public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
			public override void Flush() { }
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		}
	}
}
