using BugSplatUnity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.EditorTests
{
	public class LineNumberMappingsTests
	{
		[Test]
		public void PlatformMappingNames_ShouldMatchTheBackendContract()
		{
			Assert.AreEqual("LineNumberMappings.json", BuildPostprocessors.WindowsLineNumberMappingsName);
			Assert.AreEqual("LineNumberMappings-macos.json", BuildPostprocessors.MacLineNumberMappingsName);
			Assert.AreEqual("LineNumberMappings-ios.json", BuildPostprocessors.IosLineNumberMappingsName);
			Assert.AreEqual("LineNumberMappings-android.json", BuildPostprocessors.AndroidLineNumberMappingsName);
		}

		[Test]
		public void LogMissingLineNumberMappings_WithoutIl2Cpp_ShouldNotCallTheBuildMono()
		{
			Assume.That(PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone), Is.Not.EqualTo(ScriptingImplementation.IL2CPP));

			BuildPostprocessors.LogMissingLineNumberMappings(NamedBuildTarget.Standalone, "macOS");

			LogAssert.Expect(LogType.Log, "BugSplat: no LineNumberMappings.json, as expected for a build that does not use IL2CPP. C# line numbers in native macOS crash reports need IL2CPP.");
		}
	}
}
