using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Threading;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_RECORD=&lt;ffmpeg.exe&gt;: the game films itself into rec/&lt;who&gt;.mp4. At the end of each frame (at most 20 a second)
    /// the screen is copied on the GPU, scaled to 1280x720 and read back without waiting; a thread hands ffmpeg exactly 20
    /// frames a second (the newest one, again if nothing newer came), so a second of film is a second of play, loading
    /// screens and hitches included. (The copy is the right way up on DirectX 11; set SIEGE_RECORD_FLIP if it isn't.) Every log line goes to rec/&lt;who&gt;.marks.tsv with the second of the film it came at, so
    /// clips can be cut at each event. Works whether the window's in front, behind another or on another screen.
    /// </summary>
    internal sealed class Recorder : MonoBehaviour, ILogListener
    {
        private const int W = 1280, H = 720;
        private const float Fps = 20f;
        private static readonly int Bytes = W * H * 4;

        private string ffmpeg, folder, who;
        private Process ff;
        private Stream pipe;
        private Thread writer;
        private volatile bool stopping;
        private RenderTexture grab, small;
        private readonly Stopwatch clock = new Stopwatch();
        private StreamWriter marks;
        private readonly object markLock = new object(), frameLock = new object();
        // The newest frame read back (front), the one being filled (back), and the writer's own copy.
        private byte[] front = new byte[Bytes], back = new byte[Bytes], sending = new byte[Bytes];
        private bool haveFrame;
        private float nextGrab;
        private int inFlight;
        private long written, grabbed;

        internal static Recorder Begin(GameObject on, string ffmpeg, string folder, string who)
        {
            var r = on.AddComponent<Recorder>();
            r.ffmpeg = ffmpeg;
            r.folder = folder;
            r.who = who;
            return r;
        }

        private void Start()
        {
            if (!SystemInfo.supportsAsyncGPUReadback) { DevDriver.Log.LogWarning("[rec] This GPU can't read back without waiting: not filming."); enabled = false; return; }
            Directory.CreateDirectory(folder);
            string film = Path.Combine(folder, who + ".mp4");
            string codec = Environment.GetEnvironmentVariable("SIEGE_RECORD_CODEC") ?? "h264_amf";
            string quality = codec == "libx264" ? "-preset veryfast -crf 26" : codec == "h264_amf" ? "-quality balanced -rc cqp -qp_i 24 -qp_p 26" : "";
            // Fragmented, so the film plays even if the game's killed before ffmpeg finishes it.
            string flip = Environment.GetEnvironmentVariable("SIEGE_RECORD_FLIP") != null ? "-vf vflip " : "";
            string args = $"-hide_banner -loglevel error -y -f rawvideo -pix_fmt rgba -s {W}x{H} -framerate {Fps} -i - {flip}" +
                          $"-c:v {codec} {quality} -pix_fmt yuv420p -g 40 -movflags +frag_keyframe+empty_moov+default_base_moof \"{film}\"";
            try
            {
                ff = new Process
                {
                    StartInfo = new ProcessStartInfo(ffmpeg, args)
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true,
                    },
                };
                ff.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) DevDriver.Log.LogWarning("[rec] ffmpeg: " + e.Data); };
                ff.Start();
                ff.BeginErrorReadLine();
                pipe = ff.StandardInput.BaseStream;
            }
            catch (Exception e) { DevDriver.Log.LogError("[rec] Couldn't start ffmpeg: " + e.Message); enabled = false; return; }
            marks = new StreamWriter(Path.Combine(folder, who + ".marks.tsv"), false) { AutoFlush = true };
            BepInEx.Logging.Logger.Listeners.Add(this);
            clock.Start();
            writer = new Thread(Write) { IsBackground = true, Name = "siege recorder" };
            writer.Start();
            DevDriver.Log.LogInfo($"[rec] Filming to {film} ({codec}, {W}x{H}, {Fps} fps).");
            StartCoroutine(Grab());
        }

        private IEnumerator Grab()
        {
            var end = new WaitForEndOfFrame();
            while (!stopping)
            {
                yield return end;
                if (Time.realtimeSinceStartup < nextGrab || inFlight >= 3) continue;
                nextGrab = Time.realtimeSinceStartup + 1f / Fps * .9f;
                try
                {
                    if (grab == null || grab.width != Screen.width || grab.height != Screen.height)
                    {
                        if (grab != null) grab.Release();
                        grab = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                    }
                    if (small == null) small = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32);
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(grab);
                    Graphics.Blit(grab, small);
                    inFlight++;
                    AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, Read);
                }
                catch (Exception e) { DevDriver.Log.LogWarning("[rec] " + e.Message); nextGrab = Time.realtimeSinceStartup + 2f; }
            }
        }

        private void Read(AsyncGPUReadbackRequest request)
        {
            inFlight--;
            if (request.hasError || stopping) return;
            var data = request.GetData<byte>();
            if (data.Length != Bytes) return;
            data.CopyTo(back);
            lock (frameLock) { var t = front; front = back; back = t; haveFrame = true; }
            grabbed++;
        }

        // Exactly Fps frames a second of play, from when the first frame's there.
        private void Write()
        {
            try
            {
                while (!stopping)
                {
                    bool any;
                    lock (frameLock) any = haveFrame;
                    if (!any) { Thread.Sleep(10); continue; }
                    long due = (long)(clock.Elapsed.TotalSeconds * Fps) + 1;
                    if (written >= due) { Thread.Sleep(5); continue; }
                    lock (frameLock) Buffer.BlockCopy(front, 0, sending, 0, Bytes);
                    while (written < due && !stopping) { pipe.Write(sending, 0, Bytes); written++; }
                }
            }
            catch (Exception e) { if (!stopping) DevDriver.Log.LogWarning("[rec] Writing to ffmpeg stopped: " + e.Message); }
        }

        // The first frame starts the film's clock, so the marks line up with it.
        public void LogEvent(object sender, LogEventArgs e)
        {
            if (marks == null) return;
            string line = e.Data?.ToString() ?? "";
            int cut = line.IndexOf('\n');
            if (cut >= 0) line = line.Substring(0, cut);
            if (line.Length > 400) line = line.Substring(0, 400);
            lock (markLock)
            {
                try { marks.WriteLine($"{clock.Elapsed.TotalSeconds:F2}\t{e.Level}\t{e.Source?.SourceName}\t{line.Replace('\t', ' ')}"); }
                catch (Exception) { }
            }
        }

        public void Dispose() { }

        private void OnApplicationQuit() => Stop();

        private void OnDestroy() => Stop();

        private void Stop()
        {
            if (stopping) return;
            stopping = true;
            BepInEx.Logging.Logger.Listeners.Remove(this);
            try { writer?.Join(2000); } catch (Exception) { }
            try { pipe?.Close(); } catch (Exception) { }
            try { ff?.WaitForExit(8000); } catch (Exception) { }
            lock (markLock) { try { marks?.Close(); } catch (Exception) { } marks = null; }
        }
    }
}
