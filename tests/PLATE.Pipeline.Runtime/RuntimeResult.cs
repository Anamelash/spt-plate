using System;
using System.Collections.Generic;

namespace PLATE.Pipeline.Runtime
{
    public sealed class RuntimeResult
    {
        public string Test;
        public string[] Cases;
        public string Status;
        public string Detail;
        public Dictionary<string, double> Measurements = new Dictionary<string, double>();
    }

    public sealed class PipelineFailure : Exception
    {
        public PipelineFailure(string message) : base(message) { }
    }

    internal static class Check
    {
        public static void That(bool condition, string message)
        {
            if (!condition) throw new PipelineFailure(message);
        }

        public static void Near(double expected, double actual, double tolerance, string label)
        {
            That(!double.IsNaN(actual) && !double.IsInfinity(actual) &&
                Math.Abs(expected - actual) <= tolerance,
                $"{label}: expected {expected:R} +/- {tolerance:R}, actual {actual:R}");
        }
    }
}
