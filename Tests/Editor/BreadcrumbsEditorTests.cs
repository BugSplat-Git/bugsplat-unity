using System.IO;
using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Util;
using NUnit.Framework;
using UnityEngine;

namespace BugSplatUnity.EditorTests
{
	public class BreadcrumbsEditorTests
	{
		[System.Serializable]
		class PackageJson
		{
			public string version;
		}

		[Test]
		public void SdkVersion_ShouldMatchThePackageVersion()
		{
			var root = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SdkInfo).Assembly)?.resolvedPath ?? Path.GetFullPath("Packages/com.bugsplat.sdk");
			var package = JsonUtility.FromJson<PackageJson>(File.ReadAllText(Path.Combine(root, "package.json")));

			Assert.AreEqual(package.version, SdkInfo.Version);
		}

		[Test]
		public void Add_InEditMode_ShouldBeKeptWithTheSdkInTheHeader()
		{
			BreadcrumbStore.ResetForTests();
			try
			{
				BugSplatBreadcrumbs.Add("Edit mode", "default", BugSplatBreadcrumbLevel.Debug);

				var blob = BreadcrumbStore.Snapshot();
				Assert.AreEqual("BSCRUMBS", System.Text.Encoding.ASCII.GetString(blob, 0, 8));
				Assert.AreEqual("unity", System.Text.Encoding.UTF8.GetString(blob, 40, 16).TrimEnd('\0'));
				Assert.AreEqual(SdkInfo.Version, System.Text.Encoding.UTF8.GetString(blob, 56, 16).TrimEnd('\0'));
				Assert.AreEqual(SessionClock.StartUs, System.BitConverter.ToInt64(blob, 32));
			}
			finally
			{
				BreadcrumbStore.ResetForTests();
			}
		}
	}
}
