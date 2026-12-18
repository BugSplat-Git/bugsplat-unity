using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using BugSplatUnity.Runtime.Native;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BugSplatUnity.Runtime.Replay
{
    [AddComponentMenu("")]
    internal sealed class ReplayRecorder : MonoBehaviour
    {
        private ReplayCapture replay;
        private RenderTexture screenTexture;
        private RenderTexture frameTexture;
        private byte[] pixels;
        private int busy;
        private bool loggedWriteError;
        private volatile bool destroyed;

        internal static ReplayRecorder Attach(GameObject host, ReplayCapture replay)
        {
            var recorder = host.AddComponent<ReplayRecorder>();
            recorder.replay = replay;
            recorder.StartCoroutine(recorder.Run());
            return recorder;
        }

        private IEnumerator Run()
        {
            var endOfFrame = new WaitForEndOfFrame();
            var interval = replay.Settings.IntervalMs / 1000f;
            var nextCapture = Time.realtimeSinceStartup;

            while (true)
            {
                while (Time.realtimeSinceStartup < nextCapture)
                {
                    yield return null;
                }

                yield return endOfFrame;

                nextCapture = Mathf.Max(nextCapture + interval, Time.realtimeSinceStartup);

                if (replay.Paused || Volatile.Read(ref busy) != 0)
                {
                    continue;
                }

                Capture();
            }
        }

        private void Capture()
        {
            var screenWidth = Screen.width;
            var screenHeight = Screen.height;
            var (width, height) = ReplaySettings.ScaleToFit(screenWidth, screenHeight, replay.Settings.MaxSize);
            if (width == 0 || height == 0)
            {
                return;
            }

            screenTexture = EnsureTexture(screenTexture, screenWidth, screenHeight);
            frameTexture = EnsureTexture(frameTexture, width, height);

            var capturedUs = NativeRings.SessionClockUs();

            // Blit leaves the frame texture active; whatever runs after this end-of-frame callback gets its own back.
            var active = RenderTexture.active;
            try
            {
                ScreenCapture.CaptureScreenshotIntoRenderTexture(screenTexture);

                // The back buffer comes back upside down on APIs whose texture origin is the top left.
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    Graphics.Blit(screenTexture, frameTexture, new Vector2(1f, -1f), new Vector2(0f, 1f));
                }
                else
                {
                    Graphics.Blit(screenTexture, frameTexture);
                }
            }
            finally
            {
                RenderTexture.active = active;
            }

            Volatile.Write(ref busy, 1);
            AsyncGPUReadback.Request(frameTexture, 0, TextureFormat.RGBA32, request => OnReadback(request, width, height, capturedUs));
        }

        private void OnReadback(AsyncGPUReadbackRequest request, int width, int height, long capturedUs)
        {
            if (destroyed || request.hasError || replay.Paused)
            {
                Volatile.Write(ref busy, 0);
                return;
            }

            var data = request.GetData<byte>();
            if (pixels == null || pixels.Length != data.Length)
            {
                pixels = new byte[data.Length];
            }

            data.CopyTo(pixels);
            var frame = pixels;
            var slotCapacity = replay.Settings.SlotCapacity;

            Task.Run(() =>
            {
                try
                {
                    var jpeg = ReplaySettings.EncodeToFit(
                        quality => ImageConversion.EncodeArrayToJPG(frame, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height, 0, quality),
                        slotCapacity);
                    if (jpeg != null)
                    {
                        var result = NativeRings.AddFrame(jpeg, width, height, capturedUs);
                        if (result != BugSplatNative.Result.Ok)
                        {
                            throw new InvalidOperationException($"the native library returned {result}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!loggedWriteError)
                    {
                        loggedWriteError = true;
                        Debug.LogWarning($"BugSplat warning: could not keep a replay frame: {ex.Message}");
                    }
                }
                finally
                {
                    Volatile.Write(ref busy, 0);
                }
            });
        }

        private static RenderTexture EnsureTexture(RenderTexture texture, int width, int height)
        {
            if (texture != null && texture.width == width && texture.height == height)
            {
                return texture;
            }

            if (texture != null)
            {
                texture.Release();
                Destroy(texture);
            }

            texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "BugSplat Replay",
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.Create();
            return texture;
        }

        private void OnDestroy()
        {
            destroyed = true;

            if (screenTexture != null)
            {
                screenTexture.Release();
                Destroy(screenTexture);
            }

            if (frameTexture != null)
            {
                frameTexture.Release();
                Destroy(frameTexture);
            }
        }
    }
}
