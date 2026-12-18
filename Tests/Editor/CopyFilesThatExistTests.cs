using System;
using System.IO;
using BugSplatUnity.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.EditorTests
{
	public class CopyFilesThatExistTests
	{
		private string source;
		private string destination;

		[SetUp]
		public void SetUp()
		{
			var root = Path.Combine(Path.GetTempPath(), "bugsplat-copy-" + Guid.NewGuid().ToString("N"));
			source = Path.Combine(root, "source");
			destination = Path.Combine(root, "destination");
			Directory.CreateDirectory(source);
			Directory.CreateDirectory(destination);
		}

		[TearDown]
		public void TearDown()
		{
			Directory.Delete(Path.GetDirectoryName(source), true);
		}

		[Test]
		public void CopyFilesThatExist_ShouldCopyWhatIsThereAndReportWhatIsMissing()
		{
			File.WriteAllText(Path.Combine(source, "bugsplat-logo.png"), "logo");

			var all = BuildPostprocessors.CopyFilesThatExist(source, new[] { "bugsplat-logo.png", "bugsplat-logo-dark.png" }, destination);

			Assert.IsFalse(all);
			Assert.AreEqual("logo", File.ReadAllText(Path.Combine(destination, "bugsplat-logo.png")));
			Assert.IsFalse(File.Exists(Path.Combine(destination, "bugsplat-logo-dark.png")));
		}

		[Test]
		public void CopyFilesThatExist_ShouldReturnTrueWhenEveryFileIsThere()
		{
			File.WriteAllText(Path.Combine(source, "bugsplat-logo.png"), "logo");
			File.WriteAllText(Path.Combine(source, "bugsplat-logo-dark.png"), "dark");

			Assert.IsTrue(BuildPostprocessors.CopyFilesThatExist(source, new[] { "bugsplat-logo.png", "bugsplat-logo-dark.png" }, destination));
			Assert.AreEqual("dark", File.ReadAllText(Path.Combine(destination, "bugsplat-logo-dark.png")));
		}

		const string ShipLine = "BugSplat. Copied the Linux native runtime next to the built executable. Ship these with your game: BugSplatMonitor, BugSplatReporter, theme/ and each bugsplat-logo PNG that was copied.";

		[Test]
		public void CopyLinuxLogos_WithOneLogoMissing_ShouldCopyTheOtherAndWarnThatTheDialogMayShowText()
		{
			File.WriteAllText(Path.Combine(source, "bugsplat-logo.png"), "logo");

			BuildPostprocessors.CopyLinuxLogos(source, destination);

			LogAssert.Expect(LogType.Warning, "BugSplat. bugsplat-logo.png or bugsplat-logo-dark.png is missing from Runtime/Plugins/Linux/Support~/x86_64, so the crash dialog may show the product name as text. Run Tools~/fetch-native-runtime for linux-x64 to add them.");
			LogAssert.Expect(LogType.Log, ShipLine);
			Assert.AreEqual("logo", File.ReadAllText(Path.Combine(destination, "bugsplat-logo.png")));
		}

		[Test]
		public void CopyLinuxLogos_WithBothLogos_ShouldCopyThemWithoutAWarning()
		{
			var warnings = 0;
			void Count(string message, string stackTrace, LogType type) => warnings += type == LogType.Warning ? 1 : 0;
			File.WriteAllText(Path.Combine(source, "bugsplat-logo.png"), "logo");
			File.WriteAllText(Path.Combine(source, "bugsplat-logo-dark.png"), "dark");

			Application.logMessageReceived += Count;
			try
			{
				BuildPostprocessors.CopyLinuxLogos(source, destination);
			}
			finally
			{
				Application.logMessageReceived -= Count;
			}

			LogAssert.Expect(LogType.Log, ShipLine);
			Assert.AreEqual(0, warnings);
			Assert.IsTrue(File.Exists(Path.Combine(destination, "bugsplat-logo-dark.png")));
		}
	}
}
