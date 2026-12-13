using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

[assembly: InternalsVisibleTo("BugSplat.Unity.EditorTests")]

namespace BugSplatUnity.Editor
{
	/// <summary>
	/// The symbol-upload release the package downloads, pinned by version and SHA-256 so a
	/// replaced or corrupted binary is never executed. Bump all of these together.
	/// </summary>
	internal static class SymbolUploadRelease
	{
		internal const string Version = "v11.4.0";

		internal const string Windows = "symbol-upload-windows.exe";
		internal const string MacOS = "symbol-upload-macos";
		internal const string MacOSIntel = "symbol-upload-macos-intel";
		internal const string Linux = "symbol-upload-linux";

		internal static string GetDownloadUrl(string variant) =>
			$"https://github.com/BugSplat-Git/symbol-upload/releases/download/{Version}/{variant}";

		internal static string GetSha256(string variant) =>
			variant switch
			{
				Windows => "116378a6ff01f2f8eac478ce918466727debc666dfab68da6add637226d6d26d",
				MacOS => "4fd02be2ca56cd118659b39c59b4b394bb59a26cfe66848459db17d422bd4727",
				MacOSIntel => "7d2f75e963a122c6a8495ffb186b1e505c7414cd06f00ac34fe6d503d37381f6",
				Linux => "325a38494561a8e3424f86e98b974b3df515664e4be75556dd48c4d9e46cb2cc",
				_ => throw new ArgumentException($"BugSplat. Unknown symbol-upload variant {variant}", nameof(variant))
			};

		internal static string ComputeSha256(string path)
		{
			using (var sha256 = SHA256.Create())
			using (var stream = File.OpenRead(path))
			{
				return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
			}
		}

		internal static bool IsVerified(string path, string variant)
		{
			if (!File.Exists(path)) return false;

			try
			{
				return string.Equals(ComputeSha256(path), GetSha256(variant), StringComparison.OrdinalIgnoreCase);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return false;
			}
		}
	}
}
