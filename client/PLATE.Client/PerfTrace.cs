using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace PLATE.Client
{
    /// <summary>
    /// Lightweight built-in profiler for PLATE subsystems, used to diagnose freezes.
    /// Every 5 seconds writes total/max time per bucket to the log, and every long frame
    /// that had hits in it gets a line of its own (<see cref="Frame"/>).
    /// Enabled via Debug -> Perf trace.
    /// </summary>
    internal static class PerfTrace
    {
        private class Bucket
        {
            public long Calls;
            public double TotalMs;
            public double MaxMs;
        }

        private static readonly Dictionary<string, Bucket> Buckets =
            new Dictionary<string, Bucket>();

        private static double _nextReport;
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        public static bool Enabled => PlateClientConfig.PerfTrace?.Value == true;

        public static long Begin()
        {
            return Enabled ? Stopwatch.GetTimestamp() : 0L;
        }

        /// <summary>Closes a span; the milliseconds it took, 0 when tracing was off.</summary>
        public static double End(string bucket, long begin)
        {
            if (begin == 0L)
            {
                return 0d;
            }

            var ms = (Stopwatch.GetTimestamp() - begin) * TicksToMs;
            if (!Buckets.TryGetValue(bucket, out var b))
            {
                b = new Bucket();
                Buckets[bucket] = b;
            }

            b.Calls++;
            b.TotalMs += ms;
            if (ms > b.MaxMs)
            {
                b.MaxMs = ms;
            }

            return ms;
        }

        // ------------------------------------------------------------------ frame spikes

        /// <summary>A frame at least this long, ms, with hits in it is logged on its own
        /// line: a hitch the eye notices at 60 fps is two to three frames dropped.</summary>
        private const double SpikeMs = 50d;

        /// <summary>What happened between two plugin updates: the hits handled and what
        /// the hit path and the ballistic tick cost.</summary>
        private struct Interval
        {
            public int Hits;
            public double HitMs;
            public double TickMs;
        }

        private static Interval _now;
        private static Interval _before;
        private static int _gc0 = -1;
        private static int _gc2 = -1;
        private static int _quietSpikes;

        /// <summary>One hit through Player.ApplyShot, the game's handling and every mod's
        /// hooks on it included.</summary>
        public static void CountHit(double ms)
        {
            _now.Hits++;
            _now.HitMs += ms;
        }

        /// <summary>One ballistic tick: projectiles moved, collisions resolved, hits handled.</summary>
        public static void CountTick(double ms)
        {
            _now.TickMs += ms;
        }

        /// <summary>
        /// Called once per frame from the plugin's update with the frame's unscaled length.
        /// A long frame is set against the hits of the last two intervals — a hit handled
        /// before this update in the frame that ran long is in the interval before — so the
        /// line tells a hitch spent in the hit path (hit ms close to the frame) from one
        /// spent elsewhere (rendering, effects, a collection: the GC counters).
        /// </summary>
        public static void Frame(float unscaledDt, float now)
        {
            if (!Enabled)
            {
                _now = _before = default;
                _gc0 = _gc2 = -1;
                return;
            }

            var gc0 = GC.CollectionCount(0);
            var gc2 = GC.CollectionCount(GC.MaxGeneration);
            var ms = unscaledDt * 1000d;
            var hits = _now.Hits + _before.Hits;
            if (ms >= SpikeMs && _gc0 >= 0)
            {
                if (hits > 0)
                {
                    Plugin.Log.LogInfo(
                        $"[PLATE-PERF] spike {ms:0} ms: {hits} hits, ApplyShot " +
                        $"{_now.HitMs + _before.HitMs:0.0} ms, ballistic tick " +
                        $"{_now.TickMs + _before.TickMs:0.0} ms, GC gen0 +{gc0 - _gc0}, " +
                        $"gen{GC.MaxGeneration} +{gc2 - _gc2}");
                }
                else
                {
                    _quietSpikes++;
                }
            }

            _gc0 = gc0;
            _gc2 = gc2;
            _before = _now;
            _now = default;
            Report(now);
        }

        /// <summary>Called once per frame.</summary>
        public static void Report(float now)
        {
            if (!Enabled || now < _nextReport)
            {
                return;
            }

            _nextReport = now + 5f;
            if (Buckets.Count == 0 && _quietSpikes == 0)
            {
                return;
            }

            var sb = new StringBuilder("[PLATE-PERF]");
            foreach (var kv in Buckets)
            {
                sb.Append($" {kv.Key}: n={kv.Value.Calls} sum={kv.Value.TotalMs:0.0}ms max={kv.Value.MaxMs:0.00}ms;");
            }

            if (_quietSpikes > 0)
            {
                sb.Append($" frames over {SpikeMs:0} ms without hits: {_quietSpikes};");
            }

            Plugin.Log.LogInfo(sb.ToString());
            Buckets.Clear();
            _quietSpikes = 0;
        }
    }
}
