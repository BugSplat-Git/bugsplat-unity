using System.IO;
using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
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
			Assert.AreEqual("unity", SdkInfo.Name);
		}

		[Test]
		public void Breadcrumbs_ShouldBeOffByDefaultOnBothWaysOfCreatingAClient()
		{
			BreadcrumbStore.ResetForTests();
			var options = ScriptableObject.CreateInstance<BugSplatOptions>();
			options.Database = "database";
			options.Application = "application";
			options.Version = "version";
			try
			{
				Assert.False(options.CaptureBreadcrumbs);
				foreach (var client in new[] { BugSplat.CreateFromOptions(options), new BugSplat("database", "application", "version", false, false) })
				{
					BugSplatBreadcrumbs.Add("Ignored");

					Assert.False(client.NativeSettings.Breadcrumbs);
					Assert.IsNull(client.GetBreadcrumbsSnapshot());
					Assert.AreEqual(System.IntPtr.Zero, client.BreadcrumbsBuffer);
					Assert.IsNull(client.BreadcrumbsFilePath);
					Assert.False(BreadcrumbStore.Enabled);
				}
			}
			finally
			{
				Object.DestroyImmediate(options);
				BreadcrumbStore.ResetForTests();
			}
		}
	}
}
