using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using BugSplatUnity.Editor;
using NUnit.Framework;

namespace BugSplatUnity.EditorTests
{
	public class SymbolUploadReleaseTests
	{
		static readonly string[] Targets = SymbolUploadRelease.Targets;

		string tempDir;

		[SetUp]
		public void SetUp()
		{
			tempDir = Path.Combine(Path.GetTempPath(), "bugsplat-cli-tests-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempDir);
		}

		[TearDown]
		public void TearDown()
		{
			if (Directory.Exists(tempDir))
				Directory.Delete(tempDir, true);
		}

		// Fails until the v0.2.0 hashes replace the placeholders, so a release can't ship without them.
		[TestCaseSource(nameof(Targets))]
		public void GetSha256_ShouldReturnALowercaseSha256ForEveryTarget(string target)
		{
			StringAssert.IsMatch("^[0-9a-f]{64}$", SymbolUploadRelease.GetSha256(target));
		}

		[TestCase(SymbolUploadRelease.Windows, "bugsplat-cli-x86_64-pc-windows-msvc.zip")]
		[TestCase(SymbolUploadRelease.MacOS, "bugsplat-cli-aarch64-apple-darwin.tar.gz")]
		[TestCase(SymbolUploadRelease.MacOSIntel, "bugsplat-cli-x86_64-apple-darwin.tar.gz")]
		[TestCase(SymbolUploadRelease.Linux, "bugsplat-cli-x86_64-unknown-linux-musl.tar.gz")]
		[TestCase(SymbolUploadRelease.LinuxArm64, "bugsplat-cli-aarch64-unknown-linux-musl.tar.gz")]
		public void GetDownloadUrl_ShouldNameThePinnedReleaseAndTheTargetsArchive(string target, string archive)
		{
			Assert.AreEqual(archive, SymbolUploadRelease.GetArchiveName(target));
			Assert.AreEqual(
				$"https://github.com/BugSplat-Git/bugsplat-cli/releases/download/{SymbolUploadRelease.Version}/{archive}",
				SymbolUploadRelease.GetDownloadUrl(target));
		}

		[TestCase(SymbolUploadRelease.Windows, "bugsplat.exe")]
		[TestCase(SymbolUploadRelease.MacOS, "bugsplat-cli-aarch64-apple-darwin/bugsplat")]
		[TestCase(SymbolUploadRelease.Linux, "bugsplat-cli-x86_64-unknown-linux-musl/bugsplat")]
		public void GetExecutablePathInArchive_ShouldMatchTheReleaseLayout(string target, string expected)
		{
			Assert.AreEqual(expected, SymbolUploadRelease.GetExecutablePathInArchive(target));
		}

		[Test]
		public void GetExecutablePath_ShouldBeUnderAFolderForTheVersionAndTarget()
		{
			Assert.AreEqual(
				Path.Combine(tempDir, $"bugsplat-cli-{SymbolUploadRelease.Version}", SymbolUploadRelease.Linux, "bugsplat-cli-x86_64-unknown-linux-musl/bugsplat"),
				SymbolUploadRelease.GetExecutablePath(tempDir, SymbolUploadRelease.Linux));
		}

		[Test]
		public void GetSha256_ShouldThrowForAnUnknownTarget()
		{
			Assert.Throws<ArgumentException>(() => SymbolUploadRelease.GetSha256("x86_64-unknown-plan9"));
			Assert.Throws<ArgumentException>(() => SymbolUploadRelease.GetArchiveName("x86_64-unknown-plan9"));
		}

		[TestCase(null)]
		[TestCase("REPLACE_WITH_V0.2.0_SHA256")]
		[TestCase("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
		public void IsSha256_ShouldRejectAnythingButALowercaseDigest(string value)
		{
			Assert.IsFalse(SymbolUploadRelease.IsSha256(value));
		}

		[Test]
		public void ComputeSha256_ShouldMatchAKnownDigest()
		{
			var path = Path.Combine(tempDir, "abc");
			File.WriteAllText(path, "abc");
			Assert.AreEqual(
				"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
				SymbolUploadRelease.ComputeSha256(path));
		}

		[Test]
		public void GetUploadArguments_ShouldBuildASymbolsUploadCommandWithoutCredentials()
		{
			Assert.AreEqual(
				"symbols upload --database \"fred\" --application \"My Game\" --version \"1.2.3\" " +
				"--files \"**/{*.pdb,*.dll,*.exe}\" --directory \"C:\\Builds\\My Game\"",
				SymbolUploadRelease.GetUploadArguments("fred", "My Game", "1.2.3", "**/{*.pdb,*.dll,*.exe}", "C:\\Builds\\My Game", false));
		}

		[Test]
		public void GetUploadArguments_ShouldAddDumpSymsWhenAsked()
		{
			StringAssert.EndsWith(" --dump-syms", SymbolUploadRelease.GetUploadArguments("fred", "a", "1", "**/*.so", "/tmp/symbols", true));
		}

		[Test]
		public void ExtractZipEntry_ShouldWriteTheNamedEntry()
		{
			var archive = Path.Combine(tempDir, "cli.zip");
			using (var zip = new ZipArchive(File.Create(archive), ZipArchiveMode.Create))
			{
				WriteZipEntry(zip, "README.md", "readme");
				WriteZipEntry(zip, "bugsplat.exe", "the executable");
			}

			var destination = Path.Combine(tempDir, "out", "bugsplat.exe");
			Assert.IsTrue(SymbolUploadRelease.ExtractZipEntry(archive, "bugsplat.exe", destination));
			Assert.AreEqual("the executable", File.ReadAllText(destination));
			Assert.IsFalse(SymbolUploadRelease.ExtractZipEntry(archive, "missing.exe", Path.Combine(tempDir, "missing.exe")));
		}

		[Test]
		public void ExtractTarGzEntry_ShouldWriteTheNamedRegularFile()
		{
			var big = new string('x', 1500);
			var archive = Path.Combine(tempDir, "cli.tar.gz");
			WriteTarGz(archive, new[]
			{
				("bugsplat-cli-x86_64-unknown-linux-musl/", '5', ""),
				("bugsplat-cli-x86_64-unknown-linux-musl/README.md", '0', big),
				("bugsplat-cli-x86_64-unknown-linux-musl/bugsplat", '0', "the executable"),
			});

			var destination = Path.Combine(tempDir, "out", "bugsplat");
			Assert.IsTrue(SymbolUploadRelease.ExtractTarGzEntry(archive, "bugsplat-cli-x86_64-unknown-linux-musl/bugsplat", destination));
			Assert.AreEqual("the executable", File.ReadAllText(destination));

			var readme = Path.Combine(tempDir, "out", "README.md");
			Assert.IsTrue(SymbolUploadRelease.ExtractTarGzEntry(archive, "bugsplat-cli-x86_64-unknown-linux-musl/README.md", readme));
			Assert.AreEqual(big, File.ReadAllText(readme));

			Assert.IsFalse(SymbolUploadRelease.ExtractTarGzEntry(archive, "bugsplat-cli-x86_64-unknown-linux-musl/", Path.Combine(tempDir, "dir")));
			Assert.IsFalse(SymbolUploadRelease.ExtractTarGzEntry(archive, "missing", Path.Combine(tempDir, "missing")));
		}

		[Test]
		public void Install_ShouldReuseAnInstalledExecutableWithoutDownloading()
		{
			var executable = SymbolUploadRelease.GetExecutablePath(tempDir, SymbolUploadRelease.Linux);
			Directory.CreateDirectory(Path.GetDirectoryName(executable));
			File.WriteAllText(executable, "installed");

			var errors = new List<string>();
			var logs = new List<string>();
			var path = SymbolUploadRelease.Install(SymbolUploadRelease.Linux, tempDir, TimeSpan.FromSeconds(1), logs.Add, errors.Add);

			Assert.AreEqual(executable, path);
			CollectionAssert.IsEmpty(errors);
			CollectionAssert.IsEmpty(logs);
		}

		static void WriteZipEntry(ZipArchive zip, string name, string content)
		{
			using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
				writer.Write(content);
		}

		// A minimal ustar writer: Unity's .NET profile has none, and the test shouldn't need the network.
		static void WriteTarGz(string path, IEnumerable<(string name, char type, string content)> entries)
		{
			using (var file = File.Create(path))
			using (var gzip = new GZipStream(file, CompressionMode.Compress))
			{
				foreach (var (name, type, content) in entries)
				{
					var data = Encoding.UTF8.GetBytes(content);
					var header = new byte[512];
					Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
					Encoding.ASCII.GetBytes("0000755\0").CopyTo(header, 100);
					Encoding.ASCII.GetBytes(Convert.ToString(data.Length, 8).PadLeft(11, '0') + "\0").CopyTo(header, 124);
					header[156] = (byte)type;
					Encoding.ASCII.GetBytes("ustar\0" + "00").CopyTo(header, 257);
					// The checksum is computed with its own field as spaces.
					for (var i = 148; i < 156; i++)
						header[i] = (byte)' ';
					var sum = 0;
					foreach (var b in header)
						sum += b;
					Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ").CopyTo(header, 148);

					gzip.Write(header, 0, header.Length);
					gzip.Write(data, 0, data.Length);
					var padding = (512 - data.Length % 512) % 512;
					gzip.Write(new byte[padding], 0, padding);
				}

				gzip.Write(new byte[1024], 0, 1024);
			}
		}
	}
}
