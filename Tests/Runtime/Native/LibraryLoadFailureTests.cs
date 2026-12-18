using BugSplatUnity.Runtime.Native;
using NUnit.Framework;

namespace BugSplatUnity.RuntimeTests.Native
{
	public class LibraryLoadFailureTests
	{
		[Test]
		public void LibraryLoadFailure_On32BitArm_SaysCSharpReportsContinueAndDoesNotPointToTheFetchScript()
		{
			var message = NativeCrashReporter.LibraryLoadFailure(true, "libbugsplat.so");

			StringAssert.Contains("32-bit ARM", message);
			StringAssert.Contains("C# exceptions and feedback are still reported", message);
			StringAssert.DoesNotContain("fetch-native-runtime", message);
		}

		[Test]
		public void LibraryLoadFailure_Otherwise_PointsToTheFetchScript()
		{
			var message = NativeCrashReporter.LibraryLoadFailure(false, "libbugsplat.so");

			StringAssert.Contains("(libbugsplat.so)", message);
			StringAssert.Contains("fetch-native-runtime", message);
		}
	}
}
