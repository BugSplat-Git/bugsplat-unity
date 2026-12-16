using BugSplatUnity.Editor;
using NUnit.Framework;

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
	}
}
