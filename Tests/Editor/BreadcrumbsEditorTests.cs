using System.IO;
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
			var package = JsonUtility.FromJson<PackageJson>(File.ReadAllText(Path.GetFullPath("Packages/com.bugsplat.sdk/package.json")));

			Assert.AreEqual(package.version, SdkInfo.Version);
			Assert.AreEqual("unity", SdkInfo.Name);
		}
	}
}
