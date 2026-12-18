using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using BugSplatUnity.Editor;
using BugSplatUnity.Runtime.Client;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.EditorTests
{
	public class SymbolUploadOptionsTests
	{
		BugSplatOptions options;

		[SetUp]
		public void SetUp() => options = ScriptableObject.CreateInstance<BugSplatOptions>();

		[TearDown]
		public void TearDown() => UnityEngine.Object.DestroyImmediate(options);

		[Test]
		public void Defaults_ShouldBoundTheUploadWithoutFailingTheBuild()
		{
			Assert.AreEqual(30, options.SymbolUploadTimeoutMinutes);
			Assert.IsFalse(options.FailBuildOnSymbolUploadError);
			Assert.IsTrue(string.IsNullOrEmpty(options.WindowsLineNumberMappingsPath));
		}

		[Test]
		public void GetSymbolUploadTimeout_ShouldConvertMinutes()
		{
			Assert.AreEqual(TimeSpan.FromMinutes(30), BuildPostprocessors.GetSymbolUploadTimeout(30));
		}

		[TestCase(0)]
		[TestCase(-5)]
		public void GetSymbolUploadTimeout_ShouldWaitIndefinitelyForZeroOrLess(int minutes)
		{
			Assert.AreEqual(Timeout.InfiniteTimeSpan, BuildPostprocessors.GetSymbolUploadTimeout(minutes));
		}

		[Test]
		public void DescribeSymbolUploadFailures_ShouldBeNullWithoutFailures()
		{
			Assert.IsNull(BuildPostprocessors.DescribeSymbolUploadFailures(new string[0], true));
			Assert.IsNull(BuildPostprocessors.DescribeSymbolUploadFailures(null, false));
		}

		[Test]
		public void DescribeSymbolUploadFailures_ShouldNameEachFailureAndTheOption()
		{
			var message = BuildPostprocessors.DescribeSymbolUploadFailures(new[] { "**/*.pdb from C:/Build", "LineNumberMappings.json from C:/Temp" }, false);

			StringAssert.Contains("2 symbol uploads failed", message);
			StringAssert.Contains("**/*.pdb from C:/Build", message);
			StringAssert.Contains("LineNumberMappings.json from C:/Temp", message);
			StringAssert.Contains("turn on Fail Build On Symbol Upload Error", message);
		}

		[Test]
		public void DescribeSymbolUploadFailures_ShouldSayWhenItFailsTheBuild()
		{
			var message = BuildPostprocessors.DescribeSymbolUploadFailures(new[] { "**/*.dSYM from /build" }, true);

			StringAssert.Contains("1 symbol upload failed", message);
			StringAssert.Contains("Failing the build", message);
		}

		[TestCase(BuildTarget.StandaloneWindows64)]
		[TestCase(BuildTarget.StandaloneWindows)]
		public void ShouldWarnCopyPdbFilesOff_ShouldWarnForWindowsWithoutPdbs(BuildTarget target)
		{
			Assert.IsTrue(BuildPostprocessors.ShouldWarnCopyPdbFilesOff(target, options, false));
		}

		[Test]
		public void ShouldWarnCopyPdbFilesOff_ShouldNotWarnWhenItDoesNotApply()
		{
			Assert.IsFalse(BuildPostprocessors.ShouldWarnCopyPdbFilesOff(BuildTarget.StandaloneWindows64, options, true));
			Assert.IsFalse(BuildPostprocessors.ShouldWarnCopyPdbFilesOff(BuildTarget.StandaloneOSX, options, false));
			Assert.IsFalse(BuildPostprocessors.ShouldWarnCopyPdbFilesOff(BuildTarget.StandaloneWindows64, null, false));

			options.UploadDebugSymbolsForWindows = false;
			Assert.IsFalse(BuildPostprocessors.ShouldWarnCopyPdbFilesOff(BuildTarget.StandaloneWindows64, options, false));
		}

		[Test]
		public void ShouldWarnAndroidArmv7_ShouldNotWarnForIl2CppArm64Only()
		{
			Assert.IsFalse(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "", ScriptingImplementation.IL2CPP, AndroidArchitecture.ARM64));
		}

		[Test]
		public void ShouldWarnAndroidArmv7_ShouldWarnForIl2CppWithArmv7()
		{
			Assert.IsTrue(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "", ScriptingImplementation.IL2CPP, AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64));
		}

		[Test]
		public void ShouldWarnAndroidArmv7_ShouldWarnForMono()
		{
			Assert.IsTrue(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "", ScriptingImplementation.Mono2x, AndroidArchitecture.ARM64));
		}

		[Test]
		public void ShouldWarnAndroidArmv7_ShouldNotWarnWhenBugSplatIsOffForTheBuild()
		{
			Assert.IsFalse(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "FOO;BUGSPLAT_DISABLED", ScriptingImplementation.Mono2x, AndroidArchitecture.ARMv7));

			options.Enabled = false;
			Assert.IsFalse(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "", ScriptingImplementation.Mono2x, AndroidArchitecture.ARMv7));
		}

		[Test]
		public void ShouldWarnAndroidArmv7_ShouldNotWarnWithoutNativeCrashReporting()
		{
			options.UseNativeCrashReporting = false;

			Assert.IsFalse(BuildPostprocessors.ShouldWarnAndroidArmv7(options, "", ScriptingImplementation.Mono2x, AndroidArchitecture.ARMv7));
		}

		[TestCase(RuntimePlatform.WindowsEditor, Architecture.X64, SymbolUploadRelease.Windows)]
		[TestCase(RuntimePlatform.WindowsEditor, Architecture.Arm64, SymbolUploadRelease.Windows)]
		[TestCase(RuntimePlatform.OSXEditor, Architecture.Arm64, SymbolUploadRelease.MacOS)]
		[TestCase(RuntimePlatform.OSXEditor, Architecture.X64, SymbolUploadRelease.MacOSIntel)]
		[TestCase(RuntimePlatform.LinuxEditor, Architecture.X64, SymbolUploadRelease.Linux)]
		[TestCase(RuntimePlatform.LinuxEditor, Architecture.Arm64, SymbolUploadRelease.LinuxArm64)]
		public void GetCliTarget_ShouldPickTheEditorsBuild(RuntimePlatform platform, Architecture architecture, string expected)
		{
			Assert.AreEqual(expected, BuildPostprocessors.GetCliTarget(platform, architecture));
		}

		[Test]
		public void GetIosUploadScript_ShouldRunTheCliWithCredentialsFromTheEnvironment()
		{
			var script = BuildPostprocessors.GetIosUploadScript("fred", "My Game", "1.2.3", ".bugsplat/credentials/fred.sh");

			StringAssert.Contains($"{SymbolUploadRelease.ReleaseUrl}/bugsplat-cli-$TARGET.tar.gz", script);
			StringAssert.Contains("tar -xzf", script);
			StringAssert.Contains("export BUGSPLAT_CLIENT_ID BUGSPLAT_CLIENT_SECRET", script);
			StringAssert.Contains("unset BUGSPLAT_ACCESS_TOKEN", script);
			StringAssert.DoesNotContain("/tmp", script);
			StringAssert.Contains("\"$BUGSPLAT_CLI\" symbols upload \\\n    --database 'fred'", script);
			StringAssert.Contains("--files \"**/*.dSYM\"", script);
			StringAssert.Contains($"--files \"{BuildPostprocessors.IosLineNumberMappingsName}\"", script);
			StringAssert.DoesNotContain("--client-secret", script);
			StringAssert.DoesNotContain("--clientSecret", script);
		}

		[Test]
		public void GetIosUploadScript_ShouldUploadDsymsAsBreakpadSymFilesAndTheMappingsAsTheyAre()
		{
			var script = BuildPostprocessors.GetIosUploadScript("fred", "My Game", "1.2.3", ".bugsplat/credentials/fred.sh");

			StringAssert.Contains("--files \"**/*.dSYM\" \\\n    --directory \"${BUILT_PRODUCTS_DIR}\" \\\n    --dump-syms\n", script);
			Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(script, "\\s--dump-syms\\s").Count, "only the dSYM upload passes --dump-syms");
			StringAssert.EndsWith(
				$"--files \"{BuildPostprocessors.IosLineNumberMappingsName}\" \\\n        --directory \"${{PROJECT_DIR}}\"\nfi", script);
		}

		[Test]
		public void GetIosUploadScript_ShouldQuoteValuesForTheShell()
		{
			var script = BuildPostprocessors.GetIosUploadScript("fred", "Bob's $(game)", "1.0 `beta`", ".bugsplat/credentials/fred.sh");

			StringAssert.Contains("--application 'Bob'\\''s $(game)' \\\n", script);
			StringAssert.Contains("--version '1.0 `beta`' \\\n", script);
			StringAssert.DoesNotContain("\"Bob", script);
		}

		[Test]
		public void HasMacSymbolsToUpload_ShouldSkipABuildWithoutIl2CppThatHasNoDsym()
		{
			var buildDir = Path.Combine(Path.GetTempPath(), "bugsplat-mac-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Path.Combine(buildDir, "Game.app", "Contents", "PlugIns"));
			try
			{
				Assert.IsFalse(BuildPostprocessors.HasMacSymbolsToUpload(buildDir, ScriptingImplementation.Mono2x));
				LogAssert.Expect(LogType.Log, $"BugSplat: no dSYM in {buildDir}, so there are no macOS symbols to upload. A build that does not use IL2CPP has a dSYM only when one of its native plugins ships one.");

				Assert.IsTrue(BuildPostprocessors.HasMacSymbolsToUpload(buildDir, ScriptingImplementation.IL2CPP), "a missing IL2CPP dSYM stays an upload error");

				Directory.CreateDirectory(Path.Combine(buildDir, "Game.app", "Contents", "PlugIns", "plugin.dylib.dSYM"));
				Assert.IsTrue(BuildPostprocessors.HasMacSymbolsToUpload(buildDir, ScriptingImplementation.Mono2x), "a plugin's dSYM is uploaded");
			}
			finally
			{
				Directory.Delete(buildDir, true);
			}
		}

		[Test]
		public void IosUploadPhaseScript_ShouldOnlyRunTheScriptFile()
		{
			Assert.AreEqual(
				"SCRIPT=\"$PROJECT_DIR/bugsplat-upload-symbols.sh\"\nif [ -f \"$SCRIPT\" ]; then /bin/sh \"$SCRIPT\"; fi",
				BuildPostprocessors.IosUploadPhaseScript);
		}
	}
}
