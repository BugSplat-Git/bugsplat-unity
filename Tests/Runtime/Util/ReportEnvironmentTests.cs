using System.Collections.Generic;
using System.Runtime.InteropServices;
using BugSplatDotNetStandard;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Util;
using NUnit.Framework;

namespace BugSplatUnity.RuntimeTests.Util
{
    public class ReportEnvironmentTests
    {
        [TestCase("Windows 11  (10.0.26200) 64bit", Architecture.X64, "Windows 11 10.0.26200 x64")]
        [TestCase("Windows 11  (10.0.26200) 64bit", Architecture.Arm64, "Windows 11 10.0.26200 arm64")]
        [TestCase("Mac OS X 15.5.0", Architecture.Arm64, "macOS 15.5.0 arm64")]
        [TestCase("macOS 27.2.1", Architecture.Arm64, "macOS 27.2.1 arm64")]
        [TestCase("iOS 27.0", Architecture.Arm64, "iOS 27.0 arm64")]
        [TestCase("Android OS 13 / API-33 (TE1A.220922.031/9012097)", Architecture.Arm64, "Android 13 (TE1A.220922.031) arm64-v8a")]
        [TestCase("Android OS 8.1.0 / API-27 (OPM1.171019.011/4448085)", Architecture.Arm, "Android 8.1.0 (OPM1.171019.011) armeabi-v7a")]
        [TestCase("Linux 5.15 Ubuntu 22.04 64bit", Architecture.X64, "Linux 5.15 Ubuntu 22.04 x64")]
        [TestCase("", Architecture.X64, null)]
        [TestCase(null, Architecture.X64, null)]
        public void Describe_MatchesTheNativeSdks(string operatingSystem, Architecture architecture, string expected)
        {
            Assert.AreEqual(expected, ReportEnvironment.Describe(operatingSystem, architecture));
        }

        [TestCase("Chrome 158.0.0.0", "MacOS 10.15.7", "Chrome 158 macOS")]
        [TestCase("Safari 26.1", "iPhoneOS 18.6", "Safari 26 iOS")]
        [TestCase("Chrome 158.0.0.0", "Unknown OS Unknown OS Version", "Chrome 158")]
        [TestCase("Firefox 130", "Windows 10", "Firefox 130 Windows")]
        [TestCase("", "Windows 10", "Windows")]
        [TestCase(null, null, null)]
        public void DescribeBrowser_NamesTheBrowserAndOs(string browser, string operatingSystem, string expected)
        {
            Assert.AreEqual(expected, ReportEnvironment.DescribeBrowser(browser, operatingSystem));
        }

        [Test]
        public void AddEnvironment_AddsOneFormField()
        {
            ReportEnvironment.Capture();
            var formDataParams = new List<IFormDataParam>();

            DotNetStandardClient.AddEnvironment(formDataParams);

            Assert.AreEqual(1, formDataParams.Count);
            Assert.AreEqual("environment", formDataParams[0].Name);
            Assert.AreEqual(ReportEnvironment.Current, formDataParams[0].Content.ReadAsStringAsync().Result);
        }

        [Test]
        public void AddEnvironment_KeepsTheOneTheAppSent()
        {
            ReportEnvironment.Capture();
            var sent = new BugSplatUnity.FormDataParam { Name = "environment", Content = new System.Net.Http.StringContent("mine") };
            var formDataParams = new List<IFormDataParam> { sent };

            DotNetStandardClient.AddEnvironment(formDataParams);

            CollectionAssert.AreEqual(new[] { sent }, formDataParams);
        }
    }
}
