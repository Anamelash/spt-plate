using System;

namespace PLATE.Client.Blood
{
    /// <summary>The constants of <see cref="Circulation"/>, read from the config by the caller.</summary>
    internal struct CirculationTuning
    {
        /// <summary>Share of the volume that is stressed at rest (s0).</summary>
        public float StressedShare;

        /// <summary>Loss at which the output reaches zero under full tone (L_c).</summary>
        public float CollapseLoss;

        /// <summary>Time constant of the sympathetic response, s (tau_r).</summary>
        public float ReflexTimeSec;

        /// <summary>Peripheral resistance at full tone over the resting one, minus one (G).</summary>
        public float VasoGain;

        /// <summary>Fall of the pressure share at which the baroreflex asks for full tone (w).</summary>
        public float BaroSaturation;

        /// <summary>Pressure share below which the vasomotor centre fails.</summary>
        public float CollapsePressure;
    }

    /// <summary>The circulation in one moment.</summary>
    internal struct CirculationReading
    {
        /// <summary>Stressed volume over the resting stressed volume (phi); 1 at rest.</summary>
        public float Filling;

        /// <summary>Cardiac output over the resting output, 0..1.</summary>
        public float Output;

        /// <summary>Mean arterial pressure over the resting pressure (p).</summary>
        public float Pressure;
    }

    /// <summary>
    /// The circulation as the pressure the blood volume can hold (docs/MODEL.md, Blood and
    /// trauma → Circulation). Guyton's venous return: the blood splits into an unstressed
    /// volume that only fills the vessels and a stressed volume that stretches them; the
    /// heart pumps what returns to it, and with the right atrial pressure near zero that is
    /// proportional to the stressed volume. The sympathetic tone moves unstressed volume
    /// into the stressed one and raises the peripheral resistance, and it follows the
    /// baroreflex with a lag — so how fast the blood goes decides how much of it can go.
    ///
    /// No Unity and no game types, like <see cref="BloodReadout"/>: everything here is
    /// arithmetic on shares, checked at a desk.
    /// </summary>
    internal static class Circulation
    {
        /// <summary>
        /// The circulation at a volume share and a tone. The unstressed volume shrinks with
        /// the tone by the reserve the collapse loss leaves over the stressed share; the
        /// output follows the stressed volume left; the pressure is the output times the
        /// resistance the tone raised.
        /// </summary>
        public static CirculationReading Read(float volumeShare, float tone, in CirculationTuning t)
        {
            var s0 = t.StressedShare;
            var unstressed = (1f - s0) - tone * (t.CollapseLoss - s0);
            var stressed = Math.Max(0f, volumeShare - unstressed);
            var filling = s0 > 0f ? stressed / s0 : 0f;
            var output = Math.Min(1f, filling);
            return new CirculationReading
            {
                Filling = filling,
                Output = output,
                Pressure = output * (1f + t.VasoGain * tone),
            };
        }

        /// <summary>The tone the baroreflex asks for at this pressure share.</summary>
        public static float TargetTone(float pressure, in CirculationTuning t)
        {
            return t.BaroSaturation > 0f ? Clamp01((1f - pressure) / t.BaroSaturation) : 1f;
        }

        /// <summary>
        /// One step of the reflex: the tone moves towards what the baroreflex asks for with
        /// its time constant. The target is taken at the end of the step, not the start:
        /// it falls steeply as the tone rises (a tenth of tone moves the pressure past the
        /// saturation), and an explicit step longer than a few seconds would overshoot and
        /// ring. Implicit in the target it is stable at any step and exact for a target
        /// that holds. Returns the circulation at the new tone.
        /// </summary>
        public static CirculationReading Step(ref float tone, float volumeShare, float dt,
            in CirculationTuning t)
        {
            var k = t.ReflexTimeSec > 0f ? 1f - (float)Math.Exp(-dt / t.ReflexTimeSec) : 1f;
            var start = tone;

            // x = start + k (T(x) - start): the left side rises with x and the right falls,
            // so the one crossing is found by bisection
            float lo = 0f, hi = 1f;
            for (var i = 0; i < SteadyIterations; i++)
            {
                var mid = 0.5f * (lo + hi);
                var target = TargetTone(Read(volumeShare, mid, t).Pressure, t);
                if (mid < start + k * (target - start))
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            tone = 0.5f * (lo + hi);
            return Read(volumeShare, tone, t);
        }

        /// <summary>
        /// The tone the body settles at for a volume held long enough: the fixed point of
        /// the baroreflex. The target falls as the tone rises (more tone, more pressure,
        /// less asked for), so there is exactly one, found by bisection.
        /// </summary>
        public static float SteadyTone(float volumeShare, in CirculationTuning t)
        {
            float lo = 0f, hi = 1f;
            if (TargetTone(Read(volumeShare, hi, t).Pressure, t) >= hi)
            {
                return hi;
            }

            for (var i = 0; i < SteadyIterations; i++)
            {
                var mid = 0.5f * (lo + hi);
                if (TargetTone(Read(volumeShare, mid, t).Pressure, t) > mid)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            return 0.5f * (lo + hi);
        }

        /// <summary>Bisection steps of <see cref="SteadyTone"/> — a float's mantissa.</summary>
        private const int SteadyIterations = 24;

        /// <summary>The circulation of a body at rest at this volume — out of a raid, where no
        /// tick runs: the reflex has had all the time it needs.</summary>
        public static CirculationReading Steady(float volumeShare, in CirculationTuning t)
        {
            return Read(volumeShare, SteadyTone(volumeShare, t), t);
        }

        /// <summary>
        /// The volume share at which the pressure reaches the collapse line under full tone —
        /// the most blood the body can lose and keep its vasomotor centre, whatever the
        /// speed. What the countdowns run to: by then the reflex is saturated.
        /// </summary>
        public static float CollapseVolumeShare(in CirculationTuning t)
        {
            var filling = t.CollapsePressure / (1f + t.VasoGain);
            var unstressed = (1f - t.StressedShare) - (t.CollapseLoss - t.StressedShare);
            return Clamp01(unstressed + filling * t.StressedShare);
        }

        /// <summary>A wound's flow against the pressure: p^gamma, with nothing for no pressure.</summary>
        public static float FlowFactor(float pressure, float exponent)
        {
            return pressure > 0f ? (float)Math.Pow(pressure, exponent) : 0f;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
