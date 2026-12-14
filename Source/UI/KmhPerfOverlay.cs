using System.Collections.Generic;
using System.Globalization;
using KMHPatch.Diagnostics;
using KMHPatch.SubProtocol;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    internal static class KmhPerfOverlay
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static long _lastIn = -1, _lastOut, _lastStamp;
        private static double _inPerSec, _outPerSec;

        private static void SampleRates()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long bytesIn = KmhClientTransportStats.BytesIn, bytesOut = KmhClientTransportStats.BytesOut;
            if (_lastIn < 0) { _lastIn = bytesIn; _lastOut = bytesOut; _lastStamp = now; return; }
            double seconds = (now - _lastStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (seconds < 1.0) return;
            _inPerSec  = (bytesIn - _lastIn) / seconds;
            _outPerSec = (bytesOut - _lastOut) / seconds;
            _lastIn = bytesIn; _lastOut = bytesOut; _lastStamp = now;
        }

        internal static string Line(KmhPerfSampler.Snapshot p, double inPerSec, double outPerSec)
        {
            if (p == null || p.FramesSampled == 0) return "Colony Nexus · " + KmhText.Get("KMH_Perf_Measuring", "measuring…");
            string s = $"{p.FpsAvg.ToString("0", Inv)} fps · " + KmhText.Get("KMH_Perf_Low1", "1% low {0}", p.FpsLow1.ToString("0", Inv));
            if (p.Tps >= 0f)
                s += p.TpsTarget <= 0f ? " · " + KmhText.Get("KMH_Perf_Paused", "paused") : $" · {p.Tps.ToString("0", Inv)}/{p.TpsTarget.ToString("0", Inv)} TPS";
            s += $" · Colony Nexus {p.KmhMsPerFrame.ToString("0.00", Inv)} ms";
            if (KmhDispatcher.IsKmhServer) s += $" · ↓{Rate(inPerSec)} ↑{Rate(outPerSec)}";
            return s;
        }

        internal static List<string> PanelLines(KmhPerfSampler.Snapshot p, IList<KeyValuePair<string, long>> net, int backlog)
        {
            var lines = new List<string>();
            if (p == null || p.FramesSampled == 0) { lines.Add(KmhText.Get("KMH_Perf_MeasuringLong", "Measuring - numbers appear after a few frames.")); return lines; }

            lines.Add(KmhText.Get("KMH_Perf_FrameRate",
                "Frame rate: {0} fps on average, {1} fps in the slowest 1% of frames (frame time: typical {2} ms, 95% under {3} ms, worst {4} ms - over the last {5} frames).",
                p.FpsAvg.ToString("0", Inv), p.FpsLow1.ToString("0", Inv), p.FrameMsP50.ToString("0.0", Inv), p.FrameMsP95.ToString("0.0", Inv),
                p.FrameMsWorst.ToString("0.0", Inv), p.FramesSampled));

            if (p.Tps < 0f) lines.Add(KmhText.Get("KMH_Perf_NoGame", "Game speed: no game is loaded."));
            else if (p.TpsTarget <= 0f) lines.Add(KmhText.Get("KMH_Perf_SpeedPaused", "Game speed: paused."));
            else
            {
                float share = p.TpsTarget > 0f ? p.Tps / p.TpsTarget * 100f : 0f;
                lines.Add(KmhText.Get("KMH_Perf_Speed", "Game speed: {0} ticks per second of a {1} target ({2}%).",
                              p.Tps.ToString("0", Inv), p.TpsTarget.ToString("0", Inv), share.ToString("0", Inv))
                          + (share < 90f ? " " + KmhText.Get("KMH_Perf_Slower", "The game is running slower than the speed you picked.") : ""));
            }

            double frameMs = p.FpsAvg > 0f ? 1000.0 / p.FpsAvg : 0.0;
            string busiest = p.Steps.Count > 0 && p.Steps[0].AvgMs > 0.005
                ? " - " + KmhText.Get("KMH_Perf_Busiest", "busiest: {0} at {1} ms", p.Steps[0].Step, p.Steps[0].AvgMs.ToString("0.00", Inv)) : "";
            lines.Add(KmhText.Get("KMH_Perf_OwnWork", "Colony Nexus's own work each frame: {0} ms", p.KmhMsPerFrame.ToString("0.00", Inv))
                    + (frameMs > 0 ? " (" + KmhText.Get("KMH_Perf_OfFrame", "{0}% of a frame", (p.KmhMsPerFrame / frameMs * 100.0).ToString("0.0", Inv)) + ")" : "") + busiest + ".");

            long Get(string k) { foreach (var kv in net) if (kv.Key == k) return kv.Value; return 0; }
            long bytesOut = Get("bytes_out"), rawOut = Get("bytes_out_uncompressed");
            string saved = rawOut > 0 && bytesOut < rawOut ? "; " + KmhText.Get("KMH_Perf_Saved", "compression saved {0}% of what was sent", 100 - bytesOut * 100 / rawOut) : "";
            lines.Add(KmhText.Get("KMH_Perf_Network", "Network this session: received {0} in {1} frames, sent {2} in {3} frames",
                          Size(Get("bytes_in")), Get("frames_in").ToString("N0"), Size(bytesOut), Get("frames_out").ToString("N0")) + saved + ".");
            lines.Add(KmhText.Get("KMH_Perf_Backlog", "Waiting for the game thread: {0} message(s) now, {1} at most this session.",
                          backlog, Get("main_thread_backlog_peak").ToString("N0")));
            lines.Add(KmhText.Get("KMH_Perf_Queue",
                "Game-thread queue: oldest waiting {0} ms, longest wait {1} ms; {2} outdated snapshot(s) skipped, {3} frame(s) hit the per-frame cap, {4} overload reset(s).",
                Get("main_thread_oldest_ms").ToString("N0"), Get("main_thread_wait_peak_ms").ToString("N0"), Get("main_thread_coalesced").ToString("N0"),
                Get("main_thread_frames_capped").ToString("N0"), Get("main_thread_overloads").ToString("N0")));
            long failures = Get("main_thread_failures");
            if (failures > 0)
                lines.Add(KmhText.Get("KMH_Perf_Failures", "Game-thread failures: {0}; last: {1}.", failures.ToString("N0"), KmhDisplayText.Inert(KmhMainThread.LastFailure ?? "", 200)));
            return lines;
        }

        public static void Draw()
        {
            SampleRates();
            string line = Line(KmhPerfSampler.Read(), _inPerSec, _outPerSec);

            GameFont font = Text.Font;
            TextAnchor anchor = Text.Anchor;
            Color color = GUI.color;
            try
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleLeft;
                Vector2 size = Text.CalcSize(line);
                Rect box = new Rect(6f, 6f, size.x + 12f, size.y + 6f);
                Widgets.DrawBoxSolid(box, new Color(0.08f, 0.09f, 0.10f, 0.78f));
                GUI.color = new Color(0.90f, 0.92f, 0.88f);
                Widgets.Label(new Rect(box.x + 6f, box.y, box.width - 6f, box.height), line);
            }
            finally
            {
                GUI.color = color;
                Text.Anchor = anchor;
                Text.Font = font;
            }
        }

        internal static string Size(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", Inv) + " GB";
            if (bytes >= 1024L * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", Inv) + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0", Inv) + " KB";
            return bytes + " B";
        }

        private static string Rate(double bytesPerSecond) => Size((long)bytesPerSecond) + "/s";
    }
}
