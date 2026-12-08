#if (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX || UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
#define BUGSPLAT_NATIVE_SUPPORTED
#endif

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BugSplatUnity.Runtime.Breadcrumbs;
using UnityEngine;

namespace BugSplatUnity.Runtime.Native
{
	internal interface INativeRings
	{
		bool HasCapability(BugSplatNative.Capability capability);
		int AddBreadcrumb(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data);
		int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message);
		int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight);
		int ReplayAddFrame(byte[] jpeg, int width, int height);
		void ReplayEnd();
	}

	// Breadcrumbs, log lines and replay frames go straight to bugsplat-native, which keeps the rings,
	// stamps them with its session clock and puts them in every report.
	internal static class NativeRings
	{
		private const int Unknown = 0;
		private const int On = 1;
		private const int Off = 2;

		internal const int CategoryBytes = 64;

		// bugsplat-native keeps 512 bytes per entry (40 of them its own), so text a little longer than
		// that still reaches it whole enough to be cut and flagged there.
		internal const int MessageBytes = 480;
		internal const int DataBytes = 480;

		private static readonly byte[] logCategory = { (byte)'u', (byte)'n', (byte)'i', (byte)'t', (byte)'y', 0 };

		private static volatile int breadcrumbs = Unknown;
		private static volatile bool replayCapable;
		private static volatile bool nativeRunning;

		internal static INativeRings Rings =
#if BUGSPLAT_NATIVE_SUPPORTED
			new Library();
#else
			null;
#endif

		public static bool BreadcrumbsOn => breadcrumbs == On;

		public static bool ReplayCapable => replayCapable;

		// Called once bugsplat_init has run or been skipped. Until then entries are handed over on the
		// chance the library has them, since bugsplat-native keeps what is added before it starts.
		public static void Started(bool running, bool breadcrumbsWanted)
		{
			var rings = Rings;
			nativeRunning = running && rings != null;
			if (!nativeRunning)
			{
				breadcrumbs = Off;
				replayCapable = false;
				return;
			}

			var hasBreadcrumbs = Has(rings, BugSplatNative.Capability.Breadcrumbs);
			breadcrumbs = hasBreadcrumbs ? On : Off;
			replayCapable = Has(rings, BugSplatNative.Capability.Replay);
			if (breadcrumbsWanted && !hasBreadcrumbs)
			{
				Debug.Log("BugSplat info: breadcrumbs are off because the native library in this player does not support them.");
			}
		}

		private static bool Has(INativeRings rings, BugSplatNative.Capability capability)
		{
			try
			{
				return rings.HasCapability(capability);
			}
			catch (Exception)
			{
				return false;
			}
		}

		public static void AddBreadcrumb(string category, BugSplatBreadcrumbLevel level, string message, IReadOnlyDictionary<string, string> data)
		{
			var rings = Rings;
			if (rings == null || breadcrumbs == Off)
			{
				return;
			}

			Span<byte> categoryBytes = stackalloc byte[CategoryBytes + 1];
			Span<byte> messageBytes = stackalloc byte[MessageBytes + 1];
			Span<byte> dataBytes = stackalloc byte[DataBytes + 1];
			Utf8.EncodeTerminated(category, categoryBytes);
			Utf8.EncodeTerminated(message ?? string.Empty, messageBytes);
			EncodeData(data, dataBytes);

			try
			{
				rings.AddBreadcrumb(categoryBytes, (int)level, messageBytes, dataBytes);
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				breadcrumbs = Off;
			}
		}

		public static void AddLogLine(string category, BugSplatBreadcrumbLevel level, string message)
		{
			var rings = Rings;
			if (rings == null || breadcrumbs == Off)
			{
				return;
			}

			Span<byte> messageBytes = stackalloc byte[MessageBytes + 1];
			Utf8.EncodeTerminated(message ?? string.Empty, messageBytes);

			try
			{
				if (ReferenceEquals(category, BreadcrumbStore.LogCategory))
				{
					rings.AddLogLine(logCategory, (int)level, messageBytes);
				}
				else
				{
					Span<byte> categoryBytes = stackalloc byte[CategoryBytes + 1];
					Utf8.EncodeTerminated(category, categoryBytes);
					rings.AddLogLine(categoryBytes, (int)level, messageBytes);
				}
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				breadcrumbs = Off;
			}
		}

		internal static void EncodeData(IReadOnlyDictionary<string, string> data, Span<byte> destination)
		{
			if (data == null)
			{
				destination[0] = 0;
				return;
			}

			var body = destination.Slice(0, destination.Length - 1);
			var length = Utf8.EncodeJson(data, body);
			if (length < 0)
			{
				// An object longer than any entry, so bugsplat-native drops the data and flags the
				// entry, as it does for data that does not fit. Never a cut piece of the real object.
				body[0] = (byte)'{';
				body[1] = (byte)'"';
				body[2] = (byte)'"';
				body[3] = (byte)':';
				body[4] = (byte)'"';
				body.Slice(5, body.Length - 7).Fill((byte)' ');
				body[body.Length - 2] = (byte)'"';
				body[body.Length - 1] = (byte)'}';
				length = body.Length;
			}

			destination[length] = 0;
		}

		// False when the library cannot record here; the caller then leaves replay off.
		public static bool BeginReplay(int frameCount, int slotCapacity, int intervalMs, int maxSize, out string reason)
		{
			reason = null;
			var rings = Rings;
			if (rings == null || !nativeRunning)
			{
				reason = "native crash reporting is not running";
				return false;
			}

			if (!replayCapable)
			{
				reason = "the native library in this player does not support it";
				return false;
			}

			try
			{
				var result = (BugSplatNative.Result)rings.ReplayBegin((uint)frameCount, (uint)slotCapacity, (uint)intervalMs, (uint)maxSize, (uint)maxSize);
				if (result != BugSplatNative.Result.Ok)
				{
					reason = $"the native library could not start it ({result})";
					return false;
				}

				return true;
			}
			catch (Exception ex)
			{
				reason = $"the native library could not start it ({ex.Message})";
				return false;
			}
		}

		public static BugSplatNative.Result AddFrame(byte[] jpeg, int width, int height)
		{
			var rings = Rings;
			if (rings == null || !replayCapable)
			{
				return BugSplatNative.Result.Unsupported;
			}

			return (BugSplatNative.Result)rings.ReplayAddFrame(jpeg, width, height);
		}

		public static void EndReplay()
		{
			var rings = Rings;
			if (rings == null || !replayCapable)
			{
				return;
			}

			try
			{
				rings.ReplayEnd();
			}
			catch (Exception)
			{
			}
		}

		// Tests only: back to the state of a process that has not started BugSplat.
		internal static void ResetForTests(INativeRings rings)
		{
			Rings = rings;
			breadcrumbs = Unknown;
			replayCapable = false;
			nativeRunning = false;
		}

#if BUGSPLAT_NATIVE_SUPPORTED
		private sealed class Library : INativeRings
		{
			public bool HasCapability(BugSplatNative.Capability capability) => NativeCrashReporter.HasCapability(capability);

			public int AddBreadcrumb(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data) =>
				BugSplatNative.bugsplat_add_breadcrumb_ex(ref MemoryMarshal.GetReference(category), level,
					ref MemoryMarshal.GetReference(message), ref MemoryMarshal.GetReference(data));

			public int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message) =>
				BugSplatNative.bugsplat_add_log_line(ref MemoryMarshal.GetReference(category), level, ref MemoryMarshal.GetReference(message));

			public int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight) =>
				BugSplatNative.bugsplat_replay_begin(slotCount, slotCapacity, intervalMs, maxWidth, maxHeight);

			public int ReplayAddFrame(byte[] jpeg, int width, int height) =>
				BugSplatNative.bugsplat_replay_add_frame(jpeg, (UIntPtr)jpeg.Length, (uint)width, (uint)height);

			public void ReplayEnd() => BugSplatNative.bugsplat_replay_end();
		}
#endif
	}
}
