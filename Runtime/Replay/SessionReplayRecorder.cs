using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using BugSplatUnity.Runtime.Util;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BugSplatUnity.Runtime.Replay
{
    [AddComponentMenu("")]
    internal sealed class SessionReplayRecorder : MonoBehaviour
    {
        private SessionReplay replay;
        private RenderTexture screenTexture;
        private RenderTexture frameTexture;
        private byte[] pixels;
        private int busy;
        private bool loggedWriteError;
        private volatile bool destroyed;

        internal static SessionReplayRecorder Attach(GameObject host, SessionReplay replay)
        {
            var recorder = host.AddComponent<SessionReplayRecorder>();
            recorder.replay = replay;
            recorder.StartCoroutine(recorder.Run());
            return recorder;
        }

        private IEnumerator Run()
        {
            if (replay.PendingSink != null)
            {
                StartCoroutine(AttachPendingSink());
            }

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

        private IEnumerator AttachPendingSink()
        {
            if (replay.PreviousRunGraceSeconds > 0)
            {
                yield return new WaitForSecondsRealtime(replay.PreviousRunGraceSeconds);
            }

            Exception error = null;
            var attach = Task.Run(() => replay.TryAttachPendingSink(out error));
            while (!attach.IsCompleted)
            {
                yield return null;
            }

            if (error != null)
            {
                Debug.LogWarning($"BugSplat warning: native crash reports will not include session replay frames: {error.Message}");
            }
        }

        private void Capture()
        {
            var screenWidth = Screen.width;
            var screenHeight = Screen.height;
            var (width, height) = SessionReplaySettings.ScaleToFit(screenWidth, screenHeight, replay.Settings.MaxSize);
            if (width == 0 || height == 0)
            {
                return;
            }

            screenTexture = EnsureTexture(screenTexture, screenWidth, screenHeight);
            frameTexture = EnsureTexture(frameTexture, width, height);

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

            Volatile.Write(ref busy, 1);
            var timestamp = SessionClock.NowUs();
            AsyncGPUReadback.Request(frameTexture, 0, TextureFormat.RGBA32, request => OnReadback(request, width, height, timestamp));
        }

        private void OnReadback(AsyncGPUReadbackRequest request, int width, int height, long timestamp)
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
            var ring = replay.Ring;

            Task.Run(() =>
            {
                try
                {
                    var jpeg = SessionReplaySettings.EncodeToFit(
                        quality => ImageConversion.EncodeArrayToJPG(frame, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height, 0, quality),
                        ring.SlotCapacity);
                    if (jpeg != null)
                    {
                        ring.Write(jpeg, width, height, timestamp);
                    }
                }
                catch (Exception ex)
                {
                    if (!loggedWriteError)
                    {
                        loggedWriteError = true;
                        Debug.LogWarning($"BugSplat warning: could not write a session replay frame: {ex.Message}");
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
                name = "BugSplat Session Replay",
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
