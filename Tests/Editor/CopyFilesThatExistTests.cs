using System;
using System.IO;
using BugSplatUnity.Editor;
using NUnit.Framework;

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
	}
}
