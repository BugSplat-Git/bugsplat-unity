using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Native;
using NUnit.Framework;
using UnityEngine;

namespace BugSplatUnity.RuntimeTests.Native
{
	public class XboxNativeReportingTests
	{
		[TestCase(true, false, true)]
		[TestCase(false, true, false)]
		public void NativeCrashReportingRequested_OnXbox_FollowsTheXboxOption(bool forXbox, bool general, bool expected)
		{
			var options = ScriptableObject.CreateInstance<BugSplatOptions>();
			options.UseNativeCrashReportingForXbox = forXbox;
			options.UseNativeCrashReporting = general;

			Assert.AreEqual(expected, BugSplat.NativeCrashReportingRequested(options, true));
		}

		[TestCase(true, false, false)]
		[TestCase(false, true, true)]
		public void NativeCrashReportingRequested_Elsewhere_IgnoresTheXboxOption(bool forXbox, bool general, bool expected)
		{
			var options = ScriptableObject.CreateInstance<BugSplatOptions>();
			options.UseNativeCrashReportingForXbox = forXbox;
			options.UseNativeCrashReporting = general;

			Assert.AreEqual(expected, BugSplat.NativeCrashReportingRequested(options, false));
		}

		[TestCase(UploadPolicy.Dialog, UploadPolicy.Quiet)]
		[TestCase(UploadPolicy.Quiet, UploadPolicy.Quiet)]
		[TestCase(UploadPolicy.Manual, UploadPolicy.Manual)]
		public void EffectiveUploadPolicy_WithoutACrashDialog_NeverAsksForOne(UploadPolicy requested, UploadPolicy expected)
		{
			Assert.AreEqual(expected, NativeCrashReporter.EffectiveUploadPolicy(requested, false));
		}

		[TestCase(UploadPolicy.Dialog)]
		[TestCase(UploadPolicy.Quiet)]
		[TestCase(UploadPolicy.Manual)]
		public void EffectiveUploadPolicy_WithACrashDialog_IsTheRequestedPolicy(UploadPolicy requested)
		{
			Assert.AreEqual(requested, NativeCrashReporter.EffectiveUploadPolicy(requested, true));
		}

		[Test]
		public void XboxAddOnMissingMessage_SaysManagedExceptionsContinueAndHowToSilenceIt()
		{
			StringAssert.Contains("BugSplat Xbox add-on", NativeCrashReporter.XboxAddOnMissingMessage);
			StringAssert.Contains("Managed exceptions are still reported", NativeCrashReporter.XboxAddOnMissingMessage);
			StringAssert.Contains("Use Native Crash Reporting For Xbox", NativeCrashReporter.XboxAddOnMissingMessage);
		}
	}
}
