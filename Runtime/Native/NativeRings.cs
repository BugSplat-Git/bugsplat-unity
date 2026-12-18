#if (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX || UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
#define BUGSPLAT_NATIVE_SUPPORTED
#endif

using System;
using System.Buffers;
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
		int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data);
		int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight);
		long SessionClockUs();
		int ReplayAddFrame(byte[] jpeg, int width, int height, long captureTimeUs);
		void ReplayEnd();
		int Buffer(bool replay, out IntPtr data, out UIntPtr size);
		int Snapshot(bool replay, byte[] output, out UIntPtr size);
		bool BreadcrumbsEmpty(byte[] data);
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

		private static readonly byte[] logCategory = { (byte)'l', (byte)'o', (byte)'g', 0 };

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
			// bugsplat-native runs until the process ends, so a client created later without it must
			// not turn breadcrumbs and replay off for the client that started it.
			if (nativeRunning)
			{
				return;
			}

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
			Add(false, category, level, message, data);
		}

		public static void AddLogLine(string category, BugSplatBreadcrumbLevel level, string message, IReadOnlyDictionary<string, string> data)
		{
			Add(true, category, level, message, data);
		}

		private static void Add(bool logLine, string category, BugSplatBreadcrumbLevel level, string message, IReadOnlyDictionary<string, string> data)
		{
			var rings = Rings;
			if (rings == null || breadcrumbs == Off)
			{
				return;
			}

			Span<byte> categoryBytes = stackalloc byte[CategoryBytes + 1];
			Span<byte> messageBytes = stackalloc byte[MessageBytes + 1];
			Span<byte> dataBytes = stackalloc byte[DataBytes + 1];
			byte[] rented = null;
			try
			{
				if (logLine && ReferenceEquals(category, BreadcrumbStore.LogCategory))
				{
					categoryBytes = logCategory;
				}
				else
				{
					Utf8.EncodeTerminated(category, categoryBytes);
				}

				Utf8.EncodeTerminated(message ?? string.Empty, messageBytes);
				if (!EncodeData(data, dataBytes))
				{
					// Too big for any entry, but bugsplat-native is what drops it and flags the entry.
					rented = ArrayPool<byte>.Shared.Rent(Utf8.JsonMaxBytes(data) + 1);
					dataBytes = rented;
					EncodeData(data, dataBytes);
				}

				if (logLine)
				{
					rings.AddLogLine(categoryBytes, (int)level, messageBytes, dataBytes);
				}
				else
				{
					rings.AddBreadcrumb(categoryBytes, (int)level, messageBytes, dataBytes);
				}
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				breadcrumbs = Off;
			}
			finally
			{
				if (rented != null)
				{
					ArrayPool<byte>.Shared.Return(rented);
				}
			}
		}

		// False when the object does not fit; the destination then holds nothing usable.
		internal static bool EncodeData(IReadOnlyDictionary<string, string> data, Span<byte> destination)
		{
			if (data == null)
			{
				destination[0] = 0;
				return true;
			}

			var length = Utf8.EncodeJson(data, destination.Slice(0, destination.Length - 1));
			if (length < 0)
			{
				return false;
			}

			destination[length] = 0;
			return true;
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

		// 0, which bugsplat-native reads as now, when replay is off.
		public static long SessionClockUs()
		{
			var rings = Rings;
			return rings == null || !replayCapable ? 0 : rings.SessionClockUs();
		}

		public static BugSplatNative.Result AddFrame(byte[] jpeg, int width, int height, long captureTimeUs)
		{
			var rings = Rings;
			if (rings == null || !replayCapable)
			{
				return BugSplatNative.Result.Unsupported;
			}

			return (BugSplatNative.Result)rings.ReplayAddFrame(jpeg, width, height, captureTimeUs);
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

		// The live region bugsplat-native writes, or IntPtr.Zero and 0 when there is none.
		public static IntPtr Buffer(bool replay, out int size)
		{
			size = 0;
			var rings = Rings;
			if (rings == null || !(replay ? replayCapable : breadcrumbs == On))
			{
				return IntPtr.Zero;
			}

			try
			{
				if (rings.Buffer(replay, out var data, out var length) != (int)BugSplatNative.Result.Ok || data == IntPtr.Zero)
				{
					return IntPtr.Zero;
				}

				size = (int)length;
				return data;
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				return IntPtr.Zero;
			}
		}

		// A consistent copy, or null when there is no region or, for breadcrumbs, no entry in it.
		public static byte[] Snapshot(bool replay)
		{
			var rings = Rings;
			if (rings == null || !(replay ? replayCapable : breadcrumbs == On))
			{
				return null;
			}

			try
			{
				byte[] copy = null;
				for (var attempt = 0; attempt < 3; attempt++)
				{
					var result = (BugSplatNative.Result)rings.Snapshot(replay, copy, out var size);
					if (result == BugSplatNative.Result.Ok && copy != null)
					{
						if ((int)size < copy.Length)
						{
							Array.Resize(ref copy, (int)size);
						}

						return copy.Length > 0 && (replay || !rings.BreadcrumbsEmpty(copy)) ? copy : null;
					}

					if (result != BugSplatNative.Result.Ok && result != BugSplatNative.Result.LimitExceeded || (int)size == 0)
					{
						return null;
					}

					// Asked with no buffer, or the region was replaced by a larger one in between.
					copy = new byte[(int)size];
				}

				return null;
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				return null;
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

			public int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data) =>
				BugSplatNative.bugsplat_add_breadcrumb_ex(ref MemoryMarshal.GetReference(category), level,
					ref MemoryMarshal.GetReference(message), ref MemoryMarshal.GetReference(data));

			public int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight) =>
				BugSplatNative.bugsplat_replay_begin(slotCount, slotCapacity, intervalMs, maxWidth, maxHeight);

			public int ReplayAddFrame(byte[] jpeg, int width, int height, long captureTimeUs) =>
				BugSplatNative.bugsplat_replay_add_frame(jpeg, (UIntPtr)jpeg.Length, (uint)width, (uint)height, captureTimeUs);

			public long SessionClockUs() => BugSplatNative.bugsplat_session_clock_us();

			public void ReplayEnd() => BugSplatNative.bugsplat_replay_end();

			public int Buffer(bool replay, out IntPtr data, out UIntPtr size) =>
				replay ? BugSplatNative.bugsplat_replay_buffer(out data, out size) : BugSplatNative.bugsplat_breadcrumbs_buffer(out data, out size);

			public int Snapshot(bool replay, byte[] output, out UIntPtr size)
			{
				var capacity = (UIntPtr)(output?.Length ?? 0);
				return replay
					? BugSplatNative.bugsplat_replay_snapshot(output, capacity, out size)
					: BugSplatNative.bugsplat_breadcrumbs_snapshot(output, capacity, out size);
			}

			public bool BreadcrumbsEmpty(byte[] data) => BugSplatNative.bugsplat_breadcrumbs_empty(data, (UIntPtr)data.Length) != 0;
		}
#endif
	}
}
