using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using PLATE.Client.Ballistics;
using PLATE.Client.Overlay;
using PLATE.Client.Patches;
using UnityEngine;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// The damage lag's queue — docs/MODEL.md, "Stopping power latency"; the arithmetic is
    /// <see cref="DamageLag"/>. A lagged hit happens in full inside the game's ApplyDamage —
    /// wound, bleeding, pain, the events the AI reacts to, the ledger's row — except that
    /// every health change it makes (the struck part and, past what that part had, the
    /// spill) is taken out of <c>ChangeHealth</c> by <see cref="SurvivabilityPatches"/> and
    /// parked here. When it falls due, <see cref="Tick"/> hands it back to the same
    /// <c>ChangeHealth</c> and then does what ApplyDamage would have done with a part at
    /// minimum: destroy it, kill on a destroyed head or chest, kill on no health left.
    ///
    /// Re-applying the damage through ApplyDamage was rejected: it would spill a second
    /// time against the body as it is by then, pain and react a second time, and every
    /// hook of the mod's on ApplyDamage would have to tell the echo from a hit.
    /// </summary>
    internal static class DamageLagSystem
    {
        /// <summary>One health change, parked.</summary>
        internal sealed class Entry
        {
            public ActiveHealthController Ahc;
            public string VictimId;
            public EBodyPart Part;

            /// <summary>The change, negative — as ChangeHealth was given it, overflow rule applied.</summary>
            public float Value;

            public DamageInfo Info;
            public float Due;

            /// <summary>The struck part's own change, as opposed to a spill share.</summary>
            public bool Direct;

            public EBodyPart Source;

            /// <summary>What the game spilled from this hit, worked out against the part's
            /// health at the hit — which did not yet carry this or any other parked change.</summary>
            public float ExcessAtHit;

            public DamageOverflowMode Mode;
            public DamageOverflow.Shares Shares;

            /// <summary>The ledger's row of the hit, and of the part this change lands on
            /// (an overflow row for a spill share); 0 when the ledger is off.</summary>
            public int HitSeq;

            public int RowSeq;

            /// <summary>Handed back already — by <see cref="Tick"/>, or with the rest of the
            /// victim's at its death (<see cref="FlushOnDeath"/>).</summary>
            public bool Done;
        }

        private static readonly List<Entry> Queue = new List<Entry>();

        /// <summary>A parked change is being handed back: ChangeHealth must take it.</summary>
        public static bool Delivering { get; private set; }

        /// <summary>
        /// A parked change is falling due (<see cref="Tick"/>, not a flush at death): a death
        /// it causes comes seconds after any hit, and the corpse is not pushed by one
        /// (<see cref="SurvivabilityPatches"/>, the corpse impulse).
        /// </summary>
        public static bool LateDeath { get; private set; }

        public static int Pending => Queue.Count;

        // --- What the hit was: its projectile's energy and draw, and the zones' verdict ---

        private struct Arrival
        {
            public int Frame;
            public float EnergyJ;
            public float U;
        }

        private static readonly Dictionary<string, Arrival> Arrivals = new Dictionary<string, Arrival>();
        private static readonly Dictionary<string, int> NoLagFrames = new Dictionary<string, int>();

        /// <summary>
        /// The projectile that is about to hurt this victim, as it arrived — before any
        /// armour took from it, because what a stop and a pierce of the same round have in
        /// common is the round. <paramref name="u"/> is its draw of the delay, from the
        /// shot's own seed so the same shot always lags the same.
        /// </summary>
        public static void NoteArrival(string victimId, float energyJ, float u)
        {
            if (victimId != null)
            {
                Arrivals[victimId] = new Arrival { Frame = Time.frameCount, EnergyJ = energyJ, U = u };
            }
        }

        /// <summary>The organ zones decided something about this hit that cannot wait.</summary>
        public static void NoteNoLag(string victimId)
        {
            if (victimId != null)
            {
                NoLagFrames[victimId] = Time.frameCount;
            }
        }

        public static bool CategoryOn(Player player)
        {
            return PlateBloodManager.CategoryOn(player, PlateClientConfig.DamageLagPlayer.Value,
                PlateClientConfig.DamageLagPmc.Value, PlateClientConfig.DamageLagScav.Value);
        }

        private static DamageLag.Anchors Anchors()
        {
            return new DamageLag.Anchors
            {
                LowEnergyJ = PlateClientConfig.DamageLagLowEnergyJ.Value,
                CapMaxS = PlateClientConfig.DamageLagCapMaxS.Value,
                HighEnergyJ = PlateClientConfig.DamageLagHighEnergyJ.Value,
                CapMinS = PlateClientConfig.DamageLagCapMinS.Value,
            };
        }

        /// <summary>
        /// Whether this ApplyDamage is to lag, and by how long. Asked once, as it opens.
        /// </summary>
        public static bool TryDelay(ActiveHealthController ahc, DamageInfo info, out float delayS)
        {
            delayS = 0f;
            if (Delivering || ahc == null || !ahc.IsAlive)
            {
                return false;
            }

            var player = ahc.Player;
            var id = player?.ProfileId;
            if (id == null || !CategoryOn(player))
            {
                return false;
            }

            var type = info.DamageType;
            if (!DamageLag.Applies(VictimLedger.IsChronic(type.ToString()), type == EDamageType.Fall,
                    type.IsSelfInflicted()))
            {
                return false;
            }

            var frame = Time.frameCount;
            var zoneNoLag = NoLagFrames.TryGetValue(id, out var f) && f == frame;
            if (DamageLag.Exempt(zoneNoLag, BallisticsPatches.ApplyingCentralWound))
            {
                return false;
            }

            // a projectile's own draw; anything without one (a blast, a blow) draws here
            var energy = 0f;
            var u = UnityEngine.Random.value;
            if (Arrivals.TryGetValue(id, out var a) && a.Frame == frame)
            {
                energy = a.EnergyJ;
                u = a.U;
            }

            delayS = DamageLag.DelaySeconds(energy, u, Anchors());
            return delayS > 0f;
        }

        public static void Enqueue(Entry e)
        {
            Queue.Add(e);
        }

        /// <summary>
        /// Ties the changes parked by the ApplyDamage now closing to the ledger's rows: the
        /// struck part's to the hit's row, a spill share to its overflow row when the
        /// overflow rule wrote one (the hit's otherwise). The rows were written with what
        /// has landed — nothing — and carry the rest as pending.
        /// </summary>
        public static void Bind(List<Entry> entries, VictimLedger.Hit hit,
            Dictionary<EBodyPart, VictimLedger.Hit> overflowRows)
        {
            if (entries == null || hit == null)
            {
                return;
            }

            foreach (var e in entries)
            {
                e.HitSeq = hit.Seq;
                e.RowSeq = hit.Seq;
                hit.PendingHp += -e.Value;

                // nothing of it has taken effect: effective_at is the delivery's
                hit.EffectiveAt = float.NaN;
                if (!e.Direct && overflowRows != null && overflowRows.TryGetValue(e.Part, out var row))
                {
                    e.RowSeq = row.Seq;
                    row.AppliedHp = 0f;
                    row.PendingHp += -e.Value;
                    row.EffectiveAt = float.NaN;
                }
            }
        }

        /// <summary>Hands back every change that has fallen due.</summary>
        public static void Tick(float now)
        {
            if (Queue.Count == 0)
            {
                return;
            }

            // in the order they fall due; a list of a few dozen at most. A delivery that
            // kills hands back the rest of that victim's at once (FlushOnDeath), so the
            // entries are marked done rather than taken out while the loop walks them
            Queue.Sort((x, y) => x.Due.CompareTo(y.Due));
            for (var i = 0; i < Queue.Count && Queue[i].Due <= now; i++)
            {
                var e = Queue[i];
                if (e.Done)
                {
                    continue;
                }

                e.Done = true;
                try
                {
                    Deliver(e);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[PLATE] Damage lag: delivery failed: {ex}");
                }
            }

            Queue.RemoveAll(x => x.Done);
        }

        private static bool _flushing;

        /// <summary>
        /// The victim is dying: whatever of its health is still parked for a part that still
        /// stands lands now, before the death, so the body shows every wound it took. A death
        /// does not undo the hits that were on their way — they were made, only not felt yet —
        /// and a corpse whose parts stand at full health beside their bleeding and pain (a
        /// grenade's fragments in every part, the head's first to land) is a body that tells a
        /// false story.
        ///
        /// What was on its way to a part already destroyed — by the lethal wound, or by a
        /// change landed earlier in this same flush — is dropped: a black part takes nothing
        /// more, and a row of nothing on a body that is dead changes nothing. The ledger gives
        /// it up as it does any change that never landed (<see cref="VictimLedger.Abandon"/>).
        ///
        /// Only the health is handed back, and the parts it empties are destroyed — what the
        /// game's ApplyDamage would do with them; no spill (the body is past keeping what is
        /// left), no second kill: a head or a chest emptied here is destroyed with the
        /// death's own damage type, so the death that follows is the one already under way.
        /// Called from the prefix of <c>Kill</c> while the victim is still alive.
        /// </summary>
        public static void FlushOnDeath(ActiveHealthController ahc, EDamageType killType)
        {
            if (_flushing || ahc == null || !ahc.IsAlive || Queue.Count == 0)
            {
                return;
            }

            List<Entry> mine = null;
            foreach (var e in Queue)
            {
                if (!e.Done && e.Ahc == ahc)
                {
                    (mine = mine ?? new List<Entry>()).Add(e);
                }
            }

            if (mine == null)
            {
                return;
            }

            var victim = ahc.Player;
            var now = Time.time;
            var vital = new List<EBodyPart>();
            var wasDelivering = Delivering;
            _flushing = true;
            Delivering = true;
            try
            {
                foreach (var e in mine)
                {
                    e.Done = true;

                    // a head or chest emptied earlier in this flush is still standing until
                    // the end (it is destroyed last, with the death's type): it takes nothing
                    // more either
                    if (ahc.IsBodyPartDestroyed(e.Part) || vital.Contains(e.Part))
                    {
                        Drop(e, "dropped at death (part already destroyed)");
                        continue;
                    }

                    var commonBefore = ahc.GetBodyPartHealth(EBodyPart.Common).Current;
                    var before = ahc.GetBodyPartHealth(e.Part).Current;
                    var window = e.HitSeq > 0 ? VictimLedgerPatches.OpenDelivery(ahc, e.VictimId) : null;
                    try
                    {
                        ahc.ChangeHealth(e.Part, e.Value, e.Info);
                        if (!ahc.IsBodyPartDestroyed(e.Part) && ahc.GetBodyPartHealth(e.Part).AtMinimum)
                        {
                            if (e.Part == EBodyPart.Head || e.Part == EBodyPart.Chest)
                            {
                                vital.Add(e.Part); // destroying it kills: last
                            }
                            else
                            {
                                ahc.DestroyBodyPart(e.Part, e.Info.DamageType);
                            }
                        }
                    }
                    finally
                    {
                        VictimLedgerPatches.CloseDelivery(ahc, window, e.HitSeq, e.RowSeq);
                    }

                    var landed = Mathf.Max(0f, before - ahc.GetBodyPartHealth(e.Part).Current);
                    var lostCommon = Mathf.Max(0f, commonBefore - ahc.GetBodyPartHealth(EBodyPart.Common).Current);
                    VictimLedger.Deliver(e.VictimId, e.HitSeq, lostCommon, -e.Value, now);
                    if (e.RowSeq != e.HitSeq)
                    {
                        VictimLedger.Deliver(e.VictimId, e.RowSeq, landed, -e.Value, now);
                    }

                    HitFeed.PushHit(victim, $"  lag delivered at death: {e.Part} -{landed:0.#}");
                    if (e.HitSeq > 0 && LedgerDiagnostics.On)
                    {
                        LedgerDiagnostics.Log($"flushed at death {OverlayHud.NameOf(victim)} {e.Part} " +
                                              $"-{landed:0.#} of -{-e.Value:0.#}; ledger #{e.HitSeq}");
                    }
                }

                // the game's own order: a destroyed head or chest kills, with the death's type
                foreach (var part in vital)
                {
                    if (!ahc.IsBodyPartDestroyed(part))
                    {
                        ahc.DestroyBodyPart(part, killType);
                    }
                }
            }
            finally
            {
                Delivering = wasDelivering;
                _flushing = false;
            }
        }

        private static void Deliver(Entry e)
        {
            var ahc = e.Ahc;
            var victim = ahc?.Player;
            if (ahc == null || !ahc.IsAlive)
            {
                // died before it landed: it never will
                Drop(e, "never landed (dead first)");
                return;
            }

            var type = e.Info.DamageType;
            var commonBefore = ahc.GetBodyPartHealth(EBodyPart.Common).Current;
            var before = ahc.GetBodyPartHealth(e.Part).Current;
            var wasDestroyed = ahc.IsBodyPartDestroyed(e.Part);

            // what the landing causes goes on the hit's rows, not on nothing
            var window = e.HitSeq > 0 ? VictimLedgerPatches.OpenDelivery(ahc, e.VictimId) : null;

            Delivering = true;
            LateDeath = true;
            try
            {
                ahc.ChangeHealth(e.Part, e.Value, e.Info);

                // what ApplyDamage does with a part at minimum, in its order
                if (!ahc.IsBodyPartDestroyed(e.Part) && ahc.GetBodyPartHealth(e.Part).AtMinimum)
                {
                    ahc.DestroyBodyPart(e.Part, type);
                }
                else if (ahc.IsBodyPartDestroyed(e.Part))
                {
                    ahc.TryToKillAfterDestroyPart(e.Part, type);
                }

                // the spill the game could not see at the hit: this part was still owed
                // other parked damage then, so it had less to give than the game thought
                if (e.Direct && ahc.IsAlive && !type.IsSelfInflicted())
                {
                    var leftover = Mathf.Max(0f, -e.Value - (wasDestroyed ? 0f : before));
                    var extra = leftover - e.ExcessAtHit;
                    if (extra > 0f)
                    {
                        Spill(e, extra);
                    }
                }

                if (ahc.IsAlive)
                {
                    var common = ahc.GetBodyPartHealth(EBodyPart.Common);
                    if (common.AtMinimum)
                    {
                        ahc.Kill(type);
                    }
                    else if (common.Current <= ActiveHealthController.Effect.EffectsSettings.LowEdgeHealth.StartCommonHealth)
                    {
                        ahc.AddEffect<ActiveHealthController.LowEdgeHealth>(EBodyPart.Head);
                    }
                }
            }
            finally
            {
                Delivering = false;
                LateDeath = false;
            }

            VictimLedgerPatches.CloseDelivery(ahc, window, e.HitSeq, e.RowSeq);

            var landed = Mathf.Max(0f, before - ahc.GetBodyPartHealth(e.Part).Current);
            var lostCommon = Mathf.Max(0f, commonBefore - ahc.GetBodyPartHealth(EBodyPart.Common).Current);
            var at = Time.time;
            VictimLedger.Deliver(e.VictimId, e.HitSeq, lostCommon, -e.Value, at);
            if (e.RowSeq != e.HitSeq)
            {
                VictimLedger.Deliver(e.VictimId, e.RowSeq, landed, -e.Value, at);
            }

            var killed = !ahc.IsAlive;
            HitFeed.PushHit(victim, $"  lag delivered: {e.Part} -{landed:0.#}" +
                                    (killed ? " -> DEAD" : ""));
            if (killed && e.HitSeq > 0 && VictimLedger.MarkLethal(e.VictimId, e.HitSeq))
            {
                LedgerDiagnostics.Death(OverlayHud.NameOf(victim), e.VictimId,
                    $"killed by #{e.HitSeq} (delayed)");
            }
        }

        /// <summary>
        /// The share of a parked hit that spills past its part once the other parked damage
        /// on that part has landed first — by the overflow rule the hit was made under,
        /// over the parts alive now. One row per receiving part in the ledger.
        /// </summary>
        private static void Spill(Entry e, float extra)
        {
            var ahc = e.Ahc;
            var stomachDestroyed = ahc.IsBodyPartDestroyed(EBodyPart.Stomach);
            var sumMax = 0f;
            var totalWeight = 0f;
            foreach (var part in ahc.BodyState.Keys)
            {
                if (part != e.Source && part != EBodyPart.Common && !ahc.IsBodyPartDestroyed(part))
                {
                    sumMax += ahc.GetBodyPartHealth(part).Maximum;
                    totalWeight += SurvivabilityPatches.Weight(ahc, part);
                }
            }

            var factor = SourceFactor(e.Source);
            var overDamage = e.Info.GetOverDamage(e.Source);
            var hit = VictimLedger.HitsOf(e.VictimId);
            VictimLedger.Hit source = null;
            for (var i = hit.Count - 1; i >= 0; i--)
            {
                if (hit[i].Seq == e.HitSeq)
                {
                    source = hit[i];
                    break;
                }
            }

            foreach (var part in new List<EBodyPart>(ahc.BodyState.Keys))
            {
                if (part == e.Source || part == EBodyPart.Common || ahc.IsBodyPartDestroyed(part))
                {
                    continue;
                }

                var route = DamageOverflow.Decide(e.Mode, e.Source, part, stomachDestroyed, e.Shares);
                float loss;
                switch (route.Action)
                {
                    case DamageOverflow.Action.Vanilla:
                        loss = DamageOverflow.VanillaLoss(extra, factor,
                            ahc.GetBodyPartHealth(part).Maximum, SurvivabilityPatches.Received(part), sumMax);
                        break;
                    case DamageOverflow.Action.Spread:
                        loss = DamageOverflow.SpreadLoss(extra, route.Share,
                            SurvivabilityPatches.Weight(ahc, part), totalWeight);
                        break;
                    case DamageOverflow.Action.Direct:
                        loss = DamageOverflow.DirectLoss(extra, route.Share);
                        break;
                    default:
                        loss = 0f;
                        break;
                }

                if (!(loss > 0f))
                {
                    continue;
                }

                var had = ahc.GetBodyPartHealth(part).Current;
                ahc.ChangeHealth(part, -loss, overDamage);
                if (ahc.GetBodyPartHealth(part).AtMinimum)
                {
                    ahc.DestroyBodyPart(part, e.Info.DamageType);
                }

                var took = Mathf.Max(0f, had - ahc.GetBodyPartHealth(part).Current);
                if (source != null && took > 0f)
                {
                    VictimLedger.AddOverflow(e.VictimId, source, part.ToString(), took,
                        PlateClientConfig.LedgerMaxHits.Value);
                }

                if (!ahc.IsAlive)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// A parked change that will never land. The ledger is what was applied, so it gives
        /// the health up (and the row, if the hit left nothing else); the event journal keeps
        /// the trace of what was on its way.
        /// </summary>
        private static void Drop(Entry e, string why)
        {
            var victim = e.Ahc?.Player;
            var hitFate = VictimLedger.Abandon(e.VictimId, e.HitSeq, -e.Value);
            var rowFate = e.RowSeq != e.HitSeq
                ? VictimLedger.Abandon(e.VictimId, e.RowSeq, -e.Value)
                : hitFate;
            var ledger = e.HitSeq <= 0
                ? ""
                : $"; ledger #{e.HitSeq} {Fate(hitFate)}" +
                  (e.RowSeq != e.HitSeq ? $", #{e.RowSeq} {Fate(rowFate)}" : "");
            HitFeed.PushHit(victim, $"  lag abandoned: {e.Part} -{-e.Value:0.#} {why}{ledger}");
            if (e.HitSeq > 0 && LedgerDiagnostics.On)
            {
                LedgerDiagnostics.Log($"abandoned {OverlayHud.NameOf(victim)} {e.Part} " +
                                      $"-{-e.Value:0.#} {why}{ledger}");
            }
        }

        private static string Fate(VictimLedger.Abandoned fate)
        {
            switch (fate)
            {
                case VictimLedger.Abandoned.Removed:
                    return "removed (nothing of it applied)";
                case VictimLedger.Abandoned.Kept:
                    return "kept without its damage";
                case VictimLedger.Abandoned.PartlyLanded:
                    return "kept, part had landed";
                case VictimLedger.Abandoned.StillPending:
                    return "still pending";
                default:
                    return "not on record";
            }
        }

        private static float SourceFactor(EBodyPart source)
        {
            try
            {
                var factors = Singleton<GlobalConfiguration>.Instantiated
                    ? Singleton<GlobalConfiguration>.Instance.OverDamageFactor
                    : null;
                return factors != null && factors.TryGetValue(source, out var f) ? f : 1f;
            }
            catch
            {
                return 1f;
            }
        }

        /// <summary>Raid boundary: whatever was parked belongs to a world that is gone.</summary>
        public static void Clear()
        {
            Queue.Clear();
            Arrivals.Clear();
            NoLagFrames.Clear();
            Delivering = false;
            LateDeath = false;
        }
    }
}
