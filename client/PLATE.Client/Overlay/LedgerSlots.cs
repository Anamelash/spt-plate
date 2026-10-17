using System.Collections.Generic;
using PLATE.Client.Ballistics;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// Facts the model learns about a hit that the health system never sees, held per
    /// victim until the hit's recorder reads them: which critical organ the channel
    /// reached, how much of the main stamina bar the blow to the torso took, and the
    /// debuffs of the mod's own that are not effects of the game's (an internal bleed) or
    /// that land before the recorder's window opens (the fracture of a lumbar channel,
    /// decided in the DamageInfo the hit is built from).
    ///
    /// All are written in the same frame as the hit's ApplyDamage, so a fact from another
    /// frame is never read. Each reader takes a
    /// fact once, like <see cref="HitFeed.TryConsumeImpact"/>; one reader taking it does
    /// not take it from another. The frame comes in as an argument, so the rules are
    /// checked without a game.
    /// </summary>
    internal static class LedgerSlots
    {
        private sealed class Entry
        {
            public int OrganFrame = -1;
            public OrganZone Organ;
            public bool OrganDirect;
            public HitReader OrganReadBy;

            public int StaminaFrame = -1;
            public float Stamina;
            public HitReader StaminaReadBy;

            public int EffectsFrame = -1;
            public HitEffect Effects;
            public HitReader EffectsReadBy;
        }

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();

        /// <summary>
        /// The organ this hit reached, or None. Every hit the wound model handles writes
        /// it, None included, so a hit without an organ cannot pick up the one before it.
        /// </summary>
        public static void SetOrgan(string victimId, OrganZone organ, int frame,
            bool direct = true)
        {
            var e = EntryOf(victimId);
            if (e == null)
            {
                return;
            }

            e.OrganFrame = frame;
            e.Organ = organ;
            e.OrganDirect = organ != OrganZone.None && direct;
            e.OrganReadBy = 0;
        }

        public static bool TakeOrgan(string victimId, HitReader reader, int frame,
            out OrganZone organ)
        {
            return TakeOrgan(victimId, reader, frame, out organ, out _);
        }

        /// <summary>The organ and whether the channel itself struck it (false: only the
        /// temporary cavity reached it).</summary>
        public static bool TakeOrgan(string victimId, HitReader reader, int frame,
            out OrganZone organ, out bool direct)
        {
            organ = OrganZone.None;
            direct = false;
            if (victimId == null || !Entries.TryGetValue(victimId, out var e) ||
                e.OrganFrame != frame || (e.OrganReadBy & reader) != 0)
            {
                return false;
            }

            e.OrganReadBy |= reader;
            organ = e.Organ;
            direct = e.OrganDirect;
            return organ != OrganZone.None;
        }

        /// <summary>
        /// Stamina the blow took. A volley is one blow that upgrades its drain pellet by
        /// pellet within a frame, so what arrives after a read is the next pellet's share
        /// and starts a new figure; what arrives before one adds to it.
        /// </summary>
        public static void AddStamina(string victimId, float loss, int frame)
        {
            var e = EntryOf(victimId);
            if (e == null || !(loss > 0f))
            {
                return;
            }

            if (e.StaminaFrame != frame || e.StaminaReadBy != 0)
            {
                e.StaminaFrame = frame;
                e.Stamina = 0f;
                e.StaminaReadBy = 0;
            }

            e.Stamina += loss;
        }

        public static bool TakeStamina(string victimId, HitReader reader, int frame,
            out float loss)
        {
            loss = 0f;
            if (victimId == null || !Entries.TryGetValue(victimId, out var e) ||
                e.StaminaFrame != frame || (e.StaminaReadBy & reader) != 0)
            {
                return false;
            }

            e.StaminaReadBy |= reader;
            loss = e.Stamina;
            return loss > 0f;
        }

        /// <summary>
        /// A debuff this hit caused that the game's effect list will not show the recorder.
        /// What arrives after a read belongs to the next hit of the frame, like stamina.
        /// </summary>
        public static void AddEffect(string victimId, HitEffect effect, int frame)
        {
            var e = EntryOf(victimId);
            if (e == null || effect == HitEffect.None)
            {
                return;
            }

            if (e.EffectsFrame != frame || e.EffectsReadBy != 0)
            {
                e.EffectsFrame = frame;
                e.Effects = HitEffect.None;
                e.EffectsReadBy = 0;
            }

            e.Effects |= effect;
        }

        public static bool TakeEffects(string victimId, HitReader reader, int frame,
            out HitEffect effects)
        {
            effects = HitEffect.None;
            if (victimId == null || !Entries.TryGetValue(victimId, out var e) ||
                e.EffectsFrame != frame || (e.EffectsReadBy & reader) != 0)
            {
                return false;
            }

            e.EffectsReadBy |= reader;
            effects = e.Effects;
            return effects != HitEffect.None;
        }

        /// <summary>Raid boundary.</summary>
        public static void Clear()
        {
            Entries.Clear();
        }

        private static Entry EntryOf(string victimId)
        {
            if (victimId == null)
            {
                return null;
            }

            if (!Entries.TryGetValue(victimId, out var e))
            {
                e = new Entry();
                Entries[victimId] = e;
            }

            return e;
        }
    }
}
