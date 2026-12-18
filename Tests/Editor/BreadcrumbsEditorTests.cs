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

					Assert.IsNull(client.GetBreadcrumbsSnapshot());
					Assert.AreEqual(System.IntPtr.Zero, client.BreadcrumbsBuffer);
					Assert.IsNull(client.BreadcrumbsFilePath);
					Assert.IsNull(BreadcrumbStore.Buffer);
				}
			}
			finally
			{
				Object.DestroyImmediate(options);
				BreadcrumbStore.ResetForTests();
			}
		}

		[Test]
		public void Add_InEditMode_ShouldBeKeptWithTheSdkInTheHeader()
		{
			BreadcrumbStore.ResetForTests();
			new BreadcrumbSettings { Enabled = true }.Apply();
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
