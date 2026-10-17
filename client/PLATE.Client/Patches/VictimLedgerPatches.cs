using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using HarmonyLib;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The hit ledger's recorder: every hit on everyone, as the health system received
    /// it. Read-only — nothing here changes a number the game uses.
    ///
    /// Its own class rather than a branch of the overlay's damage postfix, because that
    /// one is applied only with the overlay and filtered by "only my fights": the ledger
    /// has to see the bot that died across the map from the player as well as the one
    /// the player killed. Labels carry the `ledger:` prefix so its row in the hook report
    /// is not folded into the overlay's on the same method.
    /// </summary>
    internal static class VictimLedgerPatches
    {
        public static void Apply(Harmony harmony)
        {
            var target = PatchTargets.Health_ApplyDamage;
            var label = $"ledger:{nameof(HealthApplyDamagePostfix)}";
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogError("[PLATE] Ledger: ApplyDamage target not resolved, hits not recorded");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(VictimLedgerPatches),
                        nameof(HealthApplyDamagePrefix)),
                    postfix: new HarmonyMethod(typeof(VictimLedgerPatches),
                        nameof(HealthApplyDamagePostfix)),
                    finalizer: new HarmonyMethod(typeof(VictimLedgerPatches),
                        nameof(HealthApplyDamageFinalizer)));
                PatchStats.Track(harmony, target, label);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Ledger: failed to patch {target.Name}: {ex.Message}");
            }

            // healing: a medkit, a stimulant, regeneration go through ChangeHealth; surgery
            // through RestoreBodyPart. Read-only: what the part had before and after
            PatchHeal(harmony, PatchTargets.Health_ChangeHealth, nameof(HealPostfix));
            PatchHeal(harmony, PatchTargets.Health_RestoreBodyPart, nameof(SurgeryPostfix));

            // the effects window opens at the shot, not at its damage: the behind-armour
            // contusion, tremor and pain are added on the way to ApplyDamage
            var shot = PatchTargets.Player_ApplyShot;
            var shotLabel = $"ledger:{nameof(ApplyShotPrefix)}";
            if (shot == null)
            {
                PatchStats.MarkFailed(null, shotLabel, "target not resolved");
                Plugin.Log.LogError("[PLATE] Ledger: Player.ApplyShot not resolved, the " +
                                    "debuffs added on the way to the damage are not recorded");
                return;
            }

            try
            {
                harmony.Patch(shot,
                    prefix: new HarmonyMethod(typeof(VictimLedgerPatches), nameof(ApplyShotPrefix)),
                    finalizer: new HarmonyMethod(typeof(VictimLedgerPatches),
                        nameof(ApplyShotFinalizer)));
                PatchStats.Track(harmony, shot, shotLabel);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(shot, shotLabel, ex.Message);
                Plugin.Log.LogError($"[PLATE] Ledger: failed to patch {shot.Name}: {ex.Message}");
            }
        }

        private static bool Off => !PlateClientConfig.CorpseHealthTab.Value;

        private static void PatchHeal(Harmony harmony, MethodBase target, string postfix)
        {
            var label = $"ledger:{postfix}";
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Ledger: target for {label} not resolved, healing not recorded");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(VictimLedgerPatches), nameof(HealPrefix)),
                    postfix: new HarmonyMethod(typeof(VictimLedgerPatches), postfix));
                PatchStats.Track(harmony, target, label);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Ledger: failed to patch {target.Name}: {ex.Message}");
            }
        }

        /// <summary>The part's health going in; NaN when nothing is to be recorded.</summary>
        private static void HealPrefix(ActiveHealthController __instance, EBodyPart bodyPart,
            out float __state)
        {
            __state = float.NaN;
            if (Off || __instance == null || !__instance.IsAlive)
            {
                return;
            }

            try
            {
                __state = __instance.GetBodyPartHealth(bodyPart).Current;
            }
            catch
            {
                // a part the controller does not have: nothing to record
            }
        }

        private static void HealPostfix(ActiveHealthController __instance, EBodyPart bodyPart,
            float __state)
        {
            RecordHeal(__instance, bodyPart, __state, nameof(HealPostfix));
        }

        private static void SurgeryPostfix(ActiveHealthController __instance, EBodyPart bodyPart,
            float __state)
        {
            RecordHeal(__instance, bodyPart, __state, nameof(SurgeryPostfix));
        }

        /// <summary>
        /// Health the part gained, as a record of healing — on a part a hit on record took
        /// health from, a run of it as one record (<see cref="VictimLedger.AddHeal"/>).
        /// Without it a bot that patched itself up is a corpse with whole parts beside the
        /// pain and bleeding their hits left.
        /// </summary>
        private static void RecordHeal(ActiveHealthController ahc, EBodyPart bodyPart, float before,
            string label)
        {
            if (float.IsNaN(before))
            {
                return;
            }

            try
            {
                var gained = ahc.GetBodyPartHealth(bodyPart).Current - before;
                var id = ahc.Player?.ProfileId;
                if (!(gained > 0f) || VictimLedger.Get(id) == null)
                {
                    return;
                }

                PatchStats.Hit($"ledger:{label}");
                var row = VictimLedger.AddHeal(id, bodyPart.ToString(), gained, Time.time,
                    PlateClientConfig.LedgerMaxHits.Value);
                if (row != null && row.HealedHp <= gained && LedgerDiagnostics.On)
                {
                    LedgerDiagnostics.Hit(OverlayHud.NameOf(ahc.Player), row, VictimLedger.HealType);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger: healing not recorded: {ex.Message}");
            }
        }

        /// <summary>
        /// One ApplyDamage as the recorder sees it: whether the victim was alive going in
        /// — the only way to tell the killing hit from a hit on a body already dead — and,
        /// for a hit worth a row, what the body had before it, so the finalizer can tell
        /// which debuffs it added: the effect ids, the destroyed parts, the number the hit's
        /// record would get.
        /// </summary>
        private sealed class Window
        {
            public bool Alive;
            public bool Open;
            public string VictimId;
            public int FromSeq;
            public List<LedgerEffects.Seen> Effects;
            public int Destroyed;
        }

        private static readonly Window DeadGoingIn = new Window();
        private static readonly Window AliveNoWindow = new Window { Alive = true };

        /// <summary>The effect ids a victim had when its shot arrived, for the shot's
        /// damage to start its window from. Taken by the first ApplyDamage of that frame.</summary>
        private sealed class ShotSnapshot
        {
            public int Frame;
            public List<LedgerEffects.Seen> Effects;
        }

        private static readonly Dictionary<string, ShotSnapshot> PendingShots =
            new Dictionary<string, ShotSnapshot>();

        /// <summary>Per victim, what this frame's windows have already put on a row.</summary>
        private sealed class Claims
        {
            public int Frame = -1;
            public readonly HashSet<int> Effects = new HashSet<int>();
            public int Destroyed;
        }

        private static readonly Dictionary<string, Claims> ClaimsByVictim =
            new Dictionary<string, Claims>();

        private static void ApplyShotPrefix(Player __instance, out ShotSnapshot __state)
        {
            PatchStats.Hit($"ledger:{nameof(ApplyShotPrefix)}");
            __state = null;
            if (Off)
            {
                return;
            }

            try
            {
                var ahc = __instance?.ActiveHealthController;
                if (__instance?.ProfileId == null || ahc == null || !ahc.IsAlive)
                {
                    return;
                }

                __state = new ShotSnapshot { Frame = Time.frameCount, Effects = SeenEffects(ahc) };
                PendingShots[__instance.ProfileId] = __state;
            }
            catch (Exception ex)
            {
                __state = null;
                LogError(ex);
            }
        }

        /// <summary>A shot that never reached its damage (a bot's veto, a dead body) leaves
        /// no snapshot behind for the next one.</summary>
        private static void ApplyShotFinalizer(Player __instance, ShotSnapshot __state)
        {
            if (__state == null || __instance?.ProfileId == null)
            {
                return;
            }

            if (PendingShots.TryGetValue(__instance.ProfileId, out var pending) &&
                ReferenceEquals(pending, __state))
            {
                PendingShots.Remove(__instance.ProfileId);
            }
        }

        private static void HealthApplyDamagePrefix(ActiveHealthController __instance,
            DamageInfo damageInfo, out Window __state)
        {
            __state = null;
            if (Off)
            {
                return;
            }

            if (__instance == null || !__instance.IsAlive)
            {
                __state = DeadGoingIn;
                return;
            }

            __state = AliveNoWindow;
            try
            {
                var id = __instance.Player?.ProfileId;
                if (id == null || VictimLedger.IsChronic(damageInfo.DamageType.ToString()))
                {
                    return; // a running condition's tick is not a row with debuffs
                }

                // the shot's own snapshot when this damage is the shot's, taken so the
                // chest half of a cavity wound, delivered from inside this damage, starts
                // its own window instead of sharing this one
                List<LedgerEffects.Seen> before;
                if (PendingShots.TryGetValue(id, out var shot) && shot.Frame == Time.frameCount)
                {
                    PendingShots.Remove(id);
                    before = shot.Effects;
                }
                else
                {
                    before = SeenEffects(__instance);
                }

                __state = new Window
                {
                    Alive = true,
                    Open = true,
                    VictimId = id,
                    FromSeq = VictimLedger.Get(id)?.NextSeq ?? 1,
                    Effects = before,
                    Destroyed = DestroyedParts(__instance),
                };
            }
            catch (Exception ex)
            {
                LogError(ex);
            }
        }

        /// <summary>
        /// After everything that reacts to the hit has run — the bleed and fracture rolls,
        /// the guaranteed light bleed, the blast's internal bleed — the debuffs it added go
        /// on its row (and a destroyed part on the overflow row of that part, when there is
        /// one). A finalizer, so it sees every postfix through.
        /// </summary>
        private static void HealthApplyDamageFinalizer(ActiveHealthController __instance,
            Window __state)
        {
            if (__state == null || !__state.Open)
            {
                return;
            }

            try
            {
                var id = __state.VictimId;
                var frame = Time.frameCount;
                var claims = ClaimsOf(id, frame);

                var placed = LedgerEffects.Diff(__state.Effects, SeenEffects(__instance),
                    claims.Effects);
                placed.AddRange(LedgerEffects.Destroyed(__state.Destroyed,
                    DestroyedParts(__instance), ref claims.Destroyed,
                    i => ((EBodyPart)i).ToString()));

                // the mod's own debuffs belong to the shot's hit, not to the chest half of
                // its cavity wound delivered from inside it
                var own = HitEffect.None;
                if (!BallisticsPatches.ApplyingCentralWound)
                {
                    LedgerSlots.TakeEffects(id, HitReader.Ledger, frame, out own);
                }

                if (placed.Count == 0 && own == HitEffect.None)
                {
                    return;
                }

                // what each record had before, so the log names only what this delivery
                // changed — an outer window would otherwise repeat the inner one's lines
                var before = LedgerDiagnostics.On ? EffectsFrom(id, __state.FromSeq) : null;
                var hit = VictimLedger.AttachEffects(id, __state.FromSeq, placed, own);
                if (hit != null && before != null)
                {
                    LedgerDiagnostics.Effects(OverlayHud.NameOf(__instance.Player), id, before);
                }
            }
            catch (Exception ex)
            {
                LogError(ex);
            }
        }

        /// <summary>The body before a delayed hit's health lands, for <see cref="CloseDelivery"/>.</summary>
        internal sealed class DeliveryWindow
        {
            public string VictimId;
            public int FromSeq;
            public List<LedgerEffects.Seen> Effects;
            public int Destroyed;
        }

        /// <summary>
        /// Opens a window around the damage lag handing a parked change back: the hit's own
        /// window closed long ago, and what the landing causes — the part destroyed, the
        /// bleeding that comes with that — would otherwise be on no row at all.
        /// </summary>
        internal static DeliveryWindow OpenDelivery(ActiveHealthController ahc, string victimId)
        {
            if (Off || ahc == null || victimId == null || VictimLedger.Get(victimId) == null)
            {
                return null;
            }

            try
            {
                return new DeliveryWindow
                {
                    VictimId = victimId,
                    FromSeq = VictimLedger.Get(victimId).NextSeq,
                    Effects = SeenEffects(ahc),
                    Destroyed = DestroyedParts(ahc),
                };
            }
            catch (Exception ex)
            {
                LogError(ex);
                return null;
            }
        }

        /// <summary>Puts what the landing caused on the hit's records (<see cref="VictimLedger.AttachDelivered"/>).</summary>
        internal static void CloseDelivery(ActiveHealthController ahc, DeliveryWindow window,
            int hitSeq, int rowSeq)
        {
            if (window == null || ahc == null)
            {
                return;
            }

            try
            {
                var id = window.VictimId;
                var claims = ClaimsOf(id, Time.frameCount);
                var placed = LedgerEffects.Diff(window.Effects, SeenEffects(ahc), claims.Effects);
                placed.AddRange(LedgerEffects.Destroyed(window.Destroyed, DestroyedParts(ahc),
                    ref claims.Destroyed, i => ((EBodyPart)i).ToString()));
                if (placed.Count == 0)
                {
                    return;
                }

                var before = LedgerDiagnostics.On
                    ? EffectsOf(id, h => h.Seq == hitSeq || h.Seq == rowSeq || h.Seq >= window.FromSeq)
                    : null;
                var hit = VictimLedger.AttachDelivered(id, hitSeq, rowSeq, window.FromSeq, placed);
                if (hit != null && before != null)
                {
                    LedgerDiagnostics.Effects(OverlayHud.NameOf(ahc.Player), id, before);
                }
            }
            catch (Exception ex)
            {
                LogError(ex);
            }
        }

        private static Claims ClaimsOf(string id, int frame)
        {
            if (!ClaimsByVictim.TryGetValue(id, out var claims))
            {
                claims = new Claims();
                ClaimsByVictim[id] = claims;
            }

            if (claims.Frame != frame)
            {
                claims.Frame = frame;
                claims.Effects.Clear();
                claims.Destroyed = 0;
            }

            return claims;
        }

        private static Dictionary<int, HitEffect> EffectsFrom(string id, int fromSeq)
        {
            return EffectsOf(id, h => h.Seq >= fromSeq);
        }

        private static Dictionary<int, HitEffect> EffectsOf(string id, Func<VictimLedger.Hit, bool> which)
        {
            var effects = new Dictionary<int, HitEffect>();
            foreach (var h in VictimLedger.HitsOf(id))
            {
                if (which(h))
                {
                    effects[h.Seq] = h.Effects;
                }
            }

            return effects;
        }

        // Every effect the controller lists, started or not: the game's bleedings and some
        // others start after a delay, so in the window that saw them added they are not
        // yet Active — reading only the active ones lost every external bleed (0 of 138 in
        // the raid of 2026-10-15) while pain and fractures, which start at once, came through.
        // With type and part, not ids alone: a debuff the part already had before the hit
        // is not one the hit left, even when the game renews it under a new id (pain).
        private static List<LedgerEffects.Seen> SeenEffects(ActiveHealthController ahc)
        {
            var seen = new List<LedgerEffects.Seen>();
            foreach (var effect in ahc.GetAllEffects())
            {
                if (effect is ActiveHealthController.Effect e)
                {
                    seen.Add(new LedgerEffects.Seen
                    {
                        Id = e.Id,
                        Type = e.GetType().Name,
                        Part = e.BodyPart.ToString(),
                        Over = e.State == EEffectState.Residued,
                    });
                }
            }

            return seen;
        }

        /// <summary>The destroyed parts, bit i = <c>(EBodyPart)i</c>, the seven real ones.</summary>
        private static int DestroyedParts(ActiveHealthController ahc)
        {
            var mask = 0;
            for (var i = (int)EBodyPart.Head; i <= (int)EBodyPart.RightLeg; i++)
            {
                if (ahc.IsBodyPartDestroyed((EBodyPart)i))
                {
                    mask |= 1 << i;
                }
            }

            return mask;
        }

        /// <summary>Raid boundary.</summary>
        public static void Clear()
        {
            PendingShots.Clear();
            ClaimsByVictim.Clear();
        }

        /// <summary>
        /// First among the postfixes on ApplyDamage, so a hit is on record before anything
        /// that runs after it reacts to it. The wound model's central-wound postfix delivers
        /// the chest half of a lethal cavity wound as a second ApplyDamage from inside this
        /// chain; recorded later than us, it lands after the hit it continues, takes the
        /// lethal mark that belongs to it, and leaves the hit's own numbers with the hit.
        /// </summary>
        [HarmonyPriority(Priority.First)]
        private static void HealthApplyDamagePostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, float damage, DamageInfo damageInfo, float __result, Window __state)
        {
            PatchStats.Hit($"ledger:{nameof(HealthApplyDamagePostfix)}");
            if (Off || __state == null || !__state.Alive)
            {
                return; // a body that was already dead takes nothing that says how it died
            }

            var perf = PerfTrace.Begin();
            try
            {
                var victim = __instance.Player;
                if (victim?.ProfileId == null)
                {
                    return;
                }

                var killed = !__instance.IsAlive;
                var typeName = damageInfo.DamageType.ToString();

                // a running condition's tick is not a hit — unless it is the one that
                // killed, which is exactly what the record is for
                if (VictimLedger.IsChronic(typeName) && !killed)
                {
                    return;
                }

                // the same bullet carrying on inside a part it already wounded, or a pierced
                // plate with nothing behind it: the model resolved the hit to nothing, and an
                // empty row would only say so. A stop (blunt, even zero) is still an event,
                // and so is a lagged hit — nothing has landed yet, but it is on its way.
                if (!killed && __result <= 0f && !damageInfo.BlockedBy.HasValue &&
                    !SurvivabilityPatches.TryParked(__instance, out _) &&
                    BallisticsPatches.IsSilentHit(victim.ProfileId, Time.frameCount))
                {
                    return;
                }

                // what was asked of the health system for THIS delivery: for a central wound
                // that is the chest's remaining health, not the whole shot's damage, which
                // its DamageInfo still carries
                var hit = new VictimLedger.Hit
                {
                    Part = bodyPart.ToString(),
                    Label = LabelOf(damageInfo, typeName),
                    SourceId = damageInfo.SourceId,
                    DamageType = (int)damageInfo.DamageType,
                    TypeName = typeName,
                    AppliedHp = Mathf.Max(0f, __result),
                    RawHp = damage,
                    Blocked = damageInfo.BlockedBy.HasValue,
                    AggressorId = damageInfo.Player?.iPlayer?.ProfileId,

                    // the Ledger pattern's two times: when it happened, and when what it cost
                    // took effect — the same moment unless the damage lag parks it (Bind)
                    CreatedAt = Time.time,
                    EffectiveAt = Time.time,
                };

                var cap = PlateClientConfig.LedgerMaxHits.Value;
                if (BallisticsPatches.ApplyingCentralWound)
                {
                    // the projectile's numbers — impact, armour, the wound/BABT split, the
                    // organ, the stamina — belong to the hit this continues, which already
                    // took them
                    // a lethal zone of another part than the entry's: its organ is this
                    // row's, not the entry's (the head's brain, reached along the neck)
                    hit.Organ = BallisticsPatches.CentralWoundOrgan;
                    hit.OrganDirect = BallisticsPatches.CentralWoundOrganDirect;
                    VictimLedger.AddCentral(victim.ProfileId, hit, cap);
                }
                else
                {
                    hit.HasBabt = BallisticsPatches.TryGetActiveBabtBreakdown(victim, damageInfo,
                        out hit.WoundHp, out hit.BabtHp);
                    hit.ArmorLoss = HitMarkerDamage.ConsumeArmor(victim,
                        damageInfo.HittedBallisticCollider, HitReader.Ledger, out hit.Armour);

                    if (HitFeed.TryConsumeImpact(victim.ProfileId, HitReader.Ledger, out var imp))
                    {
                        hit.HasImpact = true;
                        hit.EnergyJ = imp.EnergyJ;
                        hit.SpeedMs = imp.SpeedMs;
                        hit.PenPower = imp.PenPower;
                        hit.ChainId = imp.ChainId;
                        hit.Pellets = imp.Pellets;
                    }

                    hit.Role = RoleOf(damageInfo.DamageType, hit.HasImpact ? imp.Role : HitRole.None);

                    var frame = Time.frameCount;
                    LedgerSlots.TakeOrgan(victim.ProfileId, HitReader.Ledger, frame, out hit.Organ,
                        out hit.OrganDirect);
                    hit.HasStamina = LedgerSlots.TakeStamina(victim.ProfileId, HitReader.Ledger,
                        frame, out hit.StaminaLoss);

                    VictimLedger.Add(victim.ProfileId, hit, cap);

                    // what the hit's excess did to other parts went through ChangeHealth,
                    // never through here: a chest destroyed by a stomach wound's overflow
                    // used to have an empty page. The window is still open — the finalizer
                    // that closes it runs after every postfix
                    Dictionary<EBodyPart, VictimLedger.Hit> overflowRows = null;
                    if (SurvivabilityPatches.TryLandedShares(__instance, out var shares))
                    {
                        for (var i = 0; i < shares.Count; i++)
                        {
                            var row = VictimLedger.AddOverflow(victim.ProfileId, hit,
                                shares[i].Part.ToString(), shares[i].Hp, cap);
                            if (row != null)
                            {
                                overflowRows = overflowRows ?? new Dictionary<EBodyPart, VictimLedger.Hit>();
                                overflowRows[shares[i].Part] = row;
                                LedgerDiagnostics.Hit(OverlayHud.NameOf(victim), row, row.TypeName);
                            }
                        }
                    }

                    // a lagged hit took nothing yet: its health is parked, and lands on
                    // these rows when it falls due
                    if (SurvivabilityPatches.TryParked(__instance, out var parked))
                    {
                        Blood.DamageLagSystem.Bind(parked, hit, overflowRows);
                    }
                }
                LedgerDiagnostics.Hit(OverlayHud.NameOf(victim), hit, typeName);

                if (!killed)
                {
                    return;
                }

                var marked = VictimLedger.MarkLethal(victim.ProfileId);
                if (marked && PlateClientConfig.VerboseLog.Value)
                {
                    Plugin.Log.LogInfo(
                        $"[PLATE] ledger: {VictimLedger.HitsOf(victim.ProfileId).Count} hits on " +
                        $"{OverlayHud.NameOf(victim)}, killed by #{hit.Seq} {hit.Part} ({hit.Label})");
                }

                LedgerDiagnostics.Death(OverlayHud.NameOf(victim), victim.ProfileId, marked
                    ? $"killed by #{hit.Seq}"
                    : $"killed by #{hit.Seq} but NOT marked (a death already on record)");
            }
            catch (Exception ex)
            {
                LogError(ex);
            }
            finally
            {
                PerfTrace.End("ledger.record", perf);
            }
        }

        /// <summary>
        /// Which projectile it was. A grenade's fragment is one by its damage type; a
        /// bullet's role came with its impact — none when the instruments did not see it
        /// arrive; anything without a projectile has none.
        /// </summary>
        private static HitRole RoleOf(EDamageType type, HitRole seen)
        {
            switch (type)
            {
                case EDamageType.GrenadeFragment:
                    return HitRole.Fragment;
                case EDamageType.Bullet:
                case EDamageType.Sniper:
                case EDamageType.Btr:
                    return seen;
                default:
                    return HitRole.None;
            }
        }

        /// <summary>
        /// What did it, in the words the game's own tooltip would use: the cartridge's
        /// name for a projectile; the weapon's for anything dealt by one without a
        /// cartridge (a sledgehammer, a bayonet); the damage type's for the rest (a fall).
        /// Resolved now, while the locale is loaded and the hit is in hand.
        /// </summary>
        private static string LabelOf(DamageInfo damageInfo, string typeName)
        {
            if (!string.IsNullOrEmpty(damageInfo.SourceId))
            {
                // a cartridge the locale does not know is still a cartridge, not its gun
                return TryLocalized(damageInfo.SourceId + " Name", out var source) ? source : typeName;
            }

            string weaponId = null;
            try
            {
                weaponId = damageInfo.Weapon?.TemplateId.ToString();
            }
            catch
            {
                // an item without a template says nothing
            }

            if (!string.IsNullOrEmpty(weaponId) && TryLocalized(weaponId + " Name", out var weapon))
            {
                return weapon;
            }

            return TryLocalized("DamageType_" + typeName, out var type) ? type : typeName;
        }

        private static bool TryLocalized(string key, out string text)
        {
            try
            {
                text = key.Localized();
            }
            catch
            {
                text = null;
            }

            // the game hands an unknown key back unchanged
            return !string.IsNullOrEmpty(text) && text != key;
        }

        private static float _lastErrorLogged;

        private static void LogError(Exception ex)
        {
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Ledger record: {ex}");
        }
    }
}
