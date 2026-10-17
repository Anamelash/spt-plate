using System;

namespace PLATE.Client.Blood
{
    /// <summary>How a wound stops bleeding (docs/MODEL.md, Blood and trauma → Hemostasis).</summary>
    internal enum WoundClass
    {
        /// <summary>
        /// An opened vessel: bleeds in full while the pressure pushes, a clot closes it
        /// once the pressure falls, and a rising pressure tears the clot off.
        /// </summary>
        Vessel,

        /// <summary>
        /// A torn solid organ or a contused cavity (liver, spleen, blast, blunt trauma):
        /// as a vessel, but the low sinusoidal pressure and the cavity seal it completely.
        /// </summary>
        Parenchyma,

        /// <summary>A light bleed from small vessels and skin: it dies down by itself.</summary>
        Ooze,
    }

    /// <summary>What the clot did in a step — for the journal.</summary>
    internal enum ClotEvent
    {
        None,

        /// <summary>The pressure fell below the clot line and a clot began.</summary>
        Forming,

        /// <summary>The pressure rose above the rebleed line and tore the clot off.</summary>
        Burst,

        /// <summary>A light bleed died down.</summary>
        Stopped,
    }

    /// <summary>The constants of <see cref="Hemostasis"/>, read from the config by the caller.</summary>
    internal struct HemostasisTuning
    {
        /// <summary>Damage of the smallest bleeding wound, HP, and its light bleed's stop time, s.</summary>
        public float OozeShortestHp;

        public float OozeShortestSec;

        /// <summary>Damage of the wound whose light bleed lasts the longest, HP, and that time, s.</summary>
        public float OozeLongestHp;

        public float OozeLongestSec;

        /// <summary>Share of its first flow at which a light bleed has stopped.</summary>
        public float OozeStoppedAt;

        /// <summary>Pressure share below which a clot forms.</summary>
        public float ClotPressure;

        /// <summary>Pressure share above which a clot is torn off.</summary>
        public float RebleedPressure;

        /// <summary>Time a clot takes to close the vessel, s.</summary>
        public float ClotTimeSec;

        /// <summary>Share of the flow a closed vessel still leaks.</summary>
        public float ClotResidual;

        /// <summary>The coagulopathy's factor on the clot time and the leak.</summary>
        public float CoagulopathyFactor;
    }

    /// <summary>
    /// One wound's own hemostasis: the share of its flow still running, h, and how that
    /// share changes. The flow itself is the wound's resting rate times the pressure term
    /// times this share — the pressure belongs to the circulation, the clot to the wound.
    /// </summary>
    internal sealed class WoundFlow
    {
        public WoundClass Class;

        /// <summary>The wound's flow at resting pressure with nothing holding it back, ml/s.</summary>
        public float RateMlSec;

        /// <summary>Seconds the wound has bled.</summary>
        public float Age;

        /// <summary>How far the clot has grown, 0 (none) .. 1 (closed).</summary>
        public float Clot;

        /// <summary>A light bleed's stop time, s (decided when it opens).</summary>
        public float StopAfterSec;

        /// <summary>A light bleed that died down — its effect is to be taken off.</summary>
        public bool Stopped;

        /// <summary>Blood this wound has asked for so far, ml — for the journal.</summary>
        public float LostMl;

        /// <summary>The share of the flow it let through at its last step (<see cref="Hemostasis.Factor"/>).</summary>
        public float Share = 1f;
    }

    /// <summary>
    /// The clot and the dying light bleed as arithmetic: no Unity, no game types, so the
    /// bleeding-time and the aortotomy anchors are tests at a desk.
    /// </summary>
    internal static class Hemostasis
    {
        /// <summary>
        /// When a light bleed stops: linear in the damage of the hit that opened it between
        /// the two anchors, clamped beyond them. No hit on record — the shortest.
        /// </summary>
        public static float OozeStopSeconds(float damageHp, in HemostasisTuning t)
        {
            var span = t.OozeLongestHp - t.OozeShortestHp;
            var u = span > 0f ? (damageHp - t.OozeShortestHp) / span : 0f;
            u = u < 0f || float.IsNaN(u) ? 0f : u > 1f ? 1f : u;
            return t.OozeShortestSec + u * (t.OozeLongestSec - t.OozeShortestSec);
        }

        /// <summary>The share of the flow the wound lets through now.</summary>
        public static float Factor(WoundFlow w, in HemostasisTuning t, bool coagulopathy)
        {
            if (w.Class == WoundClass.Ooze)
            {
                if (w.Stopped)
                {
                    return 0f;
                }

                // exponential decay that reaches the stopped share exactly at the stop time
                return w.StopAfterSec > 0f
                    ? (float)Math.Pow(t.OozeStoppedAt, w.Age / w.StopAfterSec)
                    : 0f;
            }

            return 1f - w.Clot * (1f - Residual(w.Class, t, coagulopathy));
        }

        /// <summary>What a closed wound of this class still leaks.</summary>
        public static float Residual(WoundClass c, in HemostasisTuning t, bool coagulopathy)
        {
            if (c == WoundClass.Parenchyma)
            {
                return 0f;
            }

            var r = t.ClotResidual * (coagulopathy ? t.CoagulopathyFactor : 1f);
            return r > 1f ? 1f : r;
        }

        /// <summary>
        /// One step of the wound at this pressure share: a light bleed ages towards its stop;
        /// a vessel or an organ grows a clot below the clot line, holds it between the
        /// lines, loses it above the rebleed line.
        /// </summary>
        public static ClotEvent Step(WoundFlow w, float pressure, float dt, in HemostasisTuning t,
            bool coagulopathy)
        {
            w.Age += dt;
            if (w.Class == WoundClass.Ooze)
            {
                if (!w.Stopped && w.Age >= w.StopAfterSec)
                {
                    w.Stopped = true;
                    return ClotEvent.Stopped;
                }

                return ClotEvent.None;
            }

            if (pressure < t.ClotPressure)
            {
                var time = t.ClotTimeSec * (coagulopathy ? t.CoagulopathyFactor : 1f);
                var was = w.Clot;
                w.Clot = time > 0f ? Math.Min(1f, w.Clot + dt / time) : 1f;
                return was <= 0f && w.Clot > 0f ? ClotEvent.Forming : ClotEvent.None;
            }

            if (pressure > t.RebleedPressure && w.Clot > 0f)
            {
                w.Clot = 0f;
                return ClotEvent.Burst;
            }

            return ClotEvent.None;
        }
    }
}
