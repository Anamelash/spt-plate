using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using PLATE.Client.Ballistics;
using PLATE.Server.Services; // BallisticLimit, compiled into both halves from one file
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// Energy-based damage transfer model plus fixes for vanilla damage zeroing.
    ///
    /// 1. DamageInfo built from a bullet: the body part receives a (1-F) share of the
    ///    damage on overpenetration (F is retention derived from expansiveness X), and
    ///    full damage when the bullet stops. Also cancels the vanilla AVOID zeroing.
    /// 2. ArmorComponent.ApplyDamage: on penetration damage = input * m(pen, class, wear)
    ///    instead of the vanilla "no mitigation or zero".
    /// 3. method_24: the overpenetration "child" carries the F share instead of the vanilla k.
    /// </summary>
    internal static class BallisticsPatches
    {
        private const double MillimetresPerMetre = 1000.0;
        private const double GramsPerKilogram = 1000.0;
        private const double CircleAreaDenominator = 4.0;
        private const float NormalMagnitudeEpsilon = 1e-8f;
        private const int MaxPendingBabtDeliveries = 32;

        public static void Apply(Harmony harmony)
        {
            PatchSafe(harmony, PatchTargets.DamageInfo_CtorFromShot, nameof(DamageInfoCtorPostfix));
            PatchSafe(harmony, PatchTargets.Armor_ApplyDamage, nameof(ArmorMitigationPostfix),
                prefixName: nameof(ArmorMitigationPrefix));
            PatchSafe(harmony, PatchTargets.Player_ProceedDamageThroughArmor,
                nameof(ProceedDamageThroughArmorPostfix));
            PatchSafe(harmony, PatchTargets.Player_ApplyDamageInfo,
                nameof(ApplyDamageInfoPostfix), prefixName: nameof(ApplyDamageInfoPrefix));
            PatchApplyShotScopeSafe(harmony);
            PatchSafe(harmony, PatchTargets.Bullet_Overpenetrate, nameof(OverpenChildPostfix));
            PatchSafe(harmony, PatchTargets.Bullet_Fragment, nameof(FragmentBudgetPostfix));

            // second half of a lethal organ wound outside the chest and head pools
            PatchSafe(harmony, PatchTargets.Health_ApplyDamage, nameof(CentralWoundPostfix));

            // absolute penetration derived from impact energy density
            PatchSafe(harmony, PatchTargets.Bullet_DegradeOnHit, nameof(AbsolutePenPostfix));

            // overpenetration is decided by physics (L > chord, stopped-by-bone), not PenetrationLevel
            if (PatchTargets.BodyPart_IsPenetrated != null)
            {
                harmony.Patch(PatchTargets.BodyPart_IsPenetrated,
                    prefix: new HarmonyMethod(typeof(BallisticsPatches),
                        nameof(IsPenetratedPrefix)));
                PatchStats.Track(harmony, PatchTargets.BodyPart_IsPenetrated,
                    nameof(IsPenetratedPrefix));
            }
            else
            {
                PatchStats.MarkFailed(null, nameof(IsPenetratedPrefix), "target not resolved");
                Plugin.Log.LogError("[PLATE] Ballistics: IsPenetrated not resolved, " +
                                    "vanilla overpen rule stays");
            }

            // physical armor model (U threshold + projectile mutation);
            // fallback: GOST fragment gate + vanilla roll
            if (PatchTargets.Armor_SetPenetrationStatus != null)
            {
                harmony.Patch(PatchTargets.Armor_SetPenetrationStatus,
                    prefix: new HarmonyMethod(typeof(BallisticsPatches),
                        nameof(ArmorPenetrationPrefix)));
                PatchStats.Track(harmony, PatchTargets.Armor_SetPenetrationStatus,
                    nameof(ArmorPenetrationPrefix));
            }
            else
            {
                PatchStats.MarkFailed(null, nameof(ArmorPenetrationPrefix), "target not resolved");
                Plugin.Log.LogError("[PLATE] Ballistics: SetPenetrationStatus not resolved, " +
                                    "physical armor / fragment block skipped");
            }
        }

        /// <summary>
        /// Context of the current shot (energy/diameter/victim) — DamageInfo knows it,
        /// but ArmorComponent.ApplyDamage (same frame, same Player.ApplyShot stack) does not.
        /// </summary>
        private struct ShotContext
        {
            public float EnergyJ;
            public float DiameterMm;
            public Player Victim;
            public Player Attacker;
            public int Frame;

            /// <summary>The bone that was hit. A hit marker has to hang on the body
            /// rather than at the place the body used to be.</summary>
            public Transform Bone;

            /// <summary>The projectile of this hit, for what the armour postfixes need
            /// to ask ProjectileState about it (which panels it has already paid).</summary>
            public Shot Shot;
        }

        private static ShotContext _shotCtx;

        private sealed class PendingBabtDelivery
        {
            public BabtHitContext.Token Token;
            public int Frame;
            public PendingBabtInjury Injury;
        }

        private sealed class ApplyShotBabtState
        {
            public Overlay.HitMarkerDamage MarkerDamage;
            public PendingBabtDelivery BoundDelivery;
            public PendingBabtDelivery PreviousDelivery;
        }

        private sealed class PendingBabtInjury
        {
            public bool Applies;
            public bool HasLoad;
            public bool ReplacesProjectileWound;
            public float DamageHp;
            public double BodyWorkJ;
            public double ContactAreaM2;
            public double BluntCriterion;
            public double Severity;
            public string ShotIdentity;
            public string Outcome;
            public string Snapshot;
            public string Provenance;
        }

        private struct ActiveBabtOverlayContext
        {
            public bool Active;
            public int Frame;
            public object Victim;
            public BabtHitContext.DeliveryFingerprint Fingerprint;
            public float WoundDamageHp;
            public float BabtDamageHp;
        }

        [ThreadStatic]
        private static ActiveBabtOverlayContext _activeBabtOverlay;

        [ThreadStatic]
        private static List<PendingBabtDelivery> _pendingBabtDeliveries;

        [ThreadStatic]
        private static PendingBabtDelivery _activeApplyShotBabtDelivery;

        /// <summary>Bullet energy of the current frame (for the fracture roll in BloodPatches), -1 if none.</summary>
        internal static float ShotEnergyThisFrame =>
            _shotCtx.Frame == Time.frameCount ? _shotCtx.EnergyJ : -1f;

        /// <summary>
        /// The bone this frame's hit landed on, for the debug marker to follow; null if
        /// there is no hit this frame. The damage event downstream knows the victim and
        /// the damage but not where on the rig it happened, and a marker pinned to a
        /// world point is left behind the moment the target takes a step.
        /// </summary>
        internal static Transform HitBoneThisFrame =>
            _shotCtx.Frame == Time.frameCount ? _shotCtx.Bone : null;

        private static void PatchSafe(Harmony harmony, MethodBase target, string postfixName,
            string prefixName = null)
        {
            if (target == null)
            {
                PatchStats.MarkFailed(null, postfixName, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Ballistics: target for {postfixName} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: prefixName == null
                        ? null
                        : new HarmonyMethod(typeof(BallisticsPatches), prefixName),
                    postfix: new HarmonyMethod(typeof(BallisticsPatches), postfixName));
                PatchStats.Track(harmony, target, postfixName);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, postfixName, ex.ToString());
                Plugin.Log.LogError($"[PLATE] Ballistics: failed to patch {target.Name}: {ex.Message}");
            }
        }

        private static bool Off => !PlateClientConfig.BallisticsEnabled.Value;

        // one-time dump of hitbox geometry (checking whether they are plates or volumes)
        private static bool _collidersDumped;

        // --- What the victim wears: once per victim and assembly, so a panel that did or
        // did not answer can be checked against what was there to answer ---

        private static readonly Dictionary<string, string> _wornDumped = new Dictionary<string, string>();

        /// <summary>The slot a piece sits in, as the game names it ("Front_plate", "Soft_armor_back"); "?" when none.</summary>
        private static string SlotOf(ArmorComponent armor)
        {
            return armor?.Item?.CurrentAddress?.Container?.ID ?? "?";
        }

        /// <summary>
        /// Slot and the colliders the piece is named on: "[Soft_armor_back: SpineTop, SpineDown]"
        /// or "[Front_plate: Plate_Granit_SAPI_chest]" — the front and the back insert of a
        /// 6B5 print the same material and class, and only this tells them apart.
        /// </summary>
        private static string ArmorTag(ArmorComponent armor)
        {
            if (armor == null)
            {
                return "[?]";
            }

            var named = armor.ArmorPlateCollidersMask != 0
                ? armor.ArmorPlateCollidersMask.ToString()
                : armor.ArmorColliders != null ? string.Join(", ", armor.ArmorColliders) : "";
            return $"[{SlotOf(armor)}: {named}]";
        }

        private static void DumpWornOnce(Player victim)
        {
            var id = victim?.ProfileId;
            if (id == null || victim.Inventory == null)
            {
                return;
            }

            try
            {
                var worn = new List<ArmorComponent>(16);
                victim.Inventory.GetPutOnArmorsNonAlloc(worn);
                var parts = new List<string>(worn.Count);
                foreach (var a in worn)
                {
                    if (a == null)
                    {
                        continue;
                    }

                    parts.Add($"{a.Template.ArmorMaterial} cl.{a.ArmorClass} {ArmorTag(a)} " +
                              $"{a.Repairable.Durability:0.#}/{a.Repairable.MaxDurability:0.#}");
                }

                // the assembly, not the durability, is the identity: a plate shot down to
                // nothing is the same assembly, a plate swapped between raids is not
                var signature = string.Join("|", parts.ConvertAll(p => p.Substring(0, p.LastIndexOf(' '))));
                if (_wornDumped.TryGetValue(id, out var seen) && seen == signature)
                {
                    return;
                }

                _wornDumped[id] = signature;
                Overlay.HitFeed.PushHit(victim,
                    $"WORN {Overlay.OverlayHud.NameOf(victim)}: " +
                    (parts.Count == 0 ? "nothing" : string.Join("; ", parts)));
            }
            catch (Exception ex)
            {
                LogError(nameof(DumpWornOnce), ex);
            }
        }

        /// <summary>The slots of the worn pieces named on a collider type, for the journal; "none worn" when none.</summary>
        private static string WornNamedOn(Player victim, EBodyPartColliderType type)
        {
            if (victim?.Inventory == null)
            {
                return "none worn";
            }

            var worn = new List<ArmorComponent>(16);
            victim.Inventory.GetPutOnArmorsNonAlloc(worn);
            var slots = new List<string>(2);
            foreach (var a in worn)
            {
                if (a != null && a.ShotMatches(type, (EArmorPlateCollider)0))
                {
                    slots.Add(SlotOf(a));
                }
            }

            return slots.Count == 0 ? "none worn" : string.Join(", ", slots);
        }

        private static void DumpCollidersOnce(Player victim)
        {
            // a debugging dump: written only when the hitbox geometry is asked for
            if (_collidersDumped || victim == null || !PlateClientConfig.AnatomyDebug.Value)
            {
                return;
            }

            _collidersDumped = true;
            try
            {
                var parts = victim.gameObject.GetComponentsInChildren<BodyPartCollider>();
                // to both logs: the organ zones are cut out of these boxes, so a raid
                // journal that does not say what the boxes were cannot be read afterwards
                Say($"Victim hitboxes ({parts.Length} total), " +
                    "local sizes, world AABB and resolved axes:");
                foreach (var p in parts)
                {
                    var c = p.Collider;
                    string geom;
                    switch (c)
                    {
                        case BoxCollider b:
                            geom = $"Box {b.size.x:0.000}x{b.size.y:0.000}x{b.size.z:0.000}";
                            break;
                        case CapsuleCollider cap:
                            geom = $"Capsule r={cap.radius:0.000} h={cap.height:0.000} dir={cap.direction}";
                            break;
                        case SphereCollider s:
                            geom = $"Sphere r={s.radius:0.000}";
                            break;
                        default:
                            geom = c == null ? "NULL" : c.GetType().Name;
                            break;
                    }

                    // how the box reads once its axes are pointed at the character:
                    // the same list twice over is what makes a wrong axis obvious
                    var body = victim.gameObject.transform;
                    // "thin" is the flesh skin box (SpineTop 17 mm…); an armour plate is
                    // its own collider class and is named by its plate type
                    var anat = Anatomy.TryDescribe(c, body, out var box)
                        ? Anatomy.Describe(box) + (Anatomy.IsSpinePlate(box) ? " thin" : "")
                        : "";

                    var world = c != null ? c.bounds.size : Vector3.zero;
                    Say($"  {ColliderLabel(p),-22} {geom,-40} " +
                        $"AABB {world.x:0.00}x{world.y:0.00}x{world.z:0.00} m  {anat}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Collider dump failed: {ex.Message}");
            }
        }

        private static void Say(string line)
        {
            Plugin.Log.LogInfo("[PLATE] " + line);
            Overlay.HitFeed.LogEvent(line);
        }

        /// <summary>Fragments lighter than this are not projectiles (their energy stays in the body part).</summary>
        private const float MinFragMassG = 0.3f;

        /// <summary>Share of damage the bullet keeps when passing through a body part.</summary>
        private static float Retention(Shot shot)
        {
            var x = (float)AmmoDataCache.GetX(shot.Ammo?.TemplateId);
            return Mathf.Lerp(PlateClientConfig.FleshRetentionAp.Value,
                PlateClientConfig.FleshRetentionHp.Value, x);
        }

        // --- 1. Energy transfer to the body part + cancelling the AVOID zeroing ---

        /// <summary>
        /// Source of truth for body-part damage: the absolute wound model
        /// W(m, d, v_impact, X, T_chord) — the template Damage value plays no part
        /// in the calculation. Priority.Last makes this the last writer of Damage
        /// relative to other mods. Fallback (model disabled / server without it):
        /// the legacy branches on top of the baked-in Damage.
        /// </summary>
        [HarmonyPriority(Priority.Last)]
        private static void DamageInfoCtorPostfix(ref DamageInfo __instance,
            EDamageType damageType, Shot shot)
        {
            PatchStats.Hit(nameof(DamageInfoCtorPostfix));
            var isFragment = damageType == EDamageType.GrenadeFragment ||
                             damageType == EDamageType.Landmine;
            if (Off || (damageType != EDamageType.Bullet && !isFragment))
            {
                return;
            }

            try
            {
                if (!(shot.HittedBallisticCollider is BodyPartCollider bpc))
                {
                    return;
                }

                // the silent mark is one hit's: a continuation earlier in this frame says
                // nothing about the next projectile of the same burst (or of the same
                // shot, re-entering another part)
                _silentFrame = -1;

                // context for BABT in ArmorComponent.ApplyDamage (same call stack)
                var v = shot._currentVelocity.magnitude;
                _shotCtx = new ShotContext
                {
                    EnergyJ = 0.5f * (shot.BulletMassGram / 1000f) * v * v,
                    DiameterMm = shot.BulletDiameterMilimeters,
                    Victim = bpc.Player as Player,
                    Attacker = shot.Player?.iPlayer as Player,
                    Frame = Time.frameCount,
                    Bone = bpc.transform,
                    Shot = shot,
                };

                QueueBabtDeliverySafely(shot, bpc, __instance);

                // everything this hit writes to the journal from here on belongs to
                // whoever fired it — the second journal file is built out of this
                Overlay.HitFeed.Attribute(
                    Overlay.LocalPlayerRef.IsShooter(shot.PlayerProfileID));

                DumpCollidersOnce(_shotCtx.Victim);
                DumpWornOnce(_shotCtx.Victim);

                var wound = AmmoDataCache.Wound;
                if (PlateClientConfig.PhysDamageModel.Value && wound is { Enabled: true })
                {
                    // The continuation of a crossing of this same part of this same body:
                    // its tissue was paid for at the first entry, and this is the bullet
                    // meeting the next collider of the part — the skin of the back, the
                    // pelvis the abdomen boxes overlap, the back plate's box whose flesh
                    // is the part just crossed. No wound, no bleeding, no zones; the
                    // armour named on that collider (a back panel, met from inside) still
                    // pays its durability, and loads no body (BABT: struck from inside).
                    var continuationPart = ContinuationPart(bpc, __instance.HitPoint,
                        __instance.Direction, shot.BulletDiameterMilimeters);
                    if (ProjectileState.IsContinuationOf(shot, bpc.Player?.ProfileId,
                            (int)continuationPart))
                    {
                        __instance.Damage = 0f;
                        __instance.HeavyBleedingDelta = 0f;
                        __instance.LightBleedingDelta = 0f;
                        if (!shot.BlockedBy.HasValue)
                        {
                            MarkSilentHit(bpc.Player?.ProfileId); // nothing for the ledger: no wound, no armour
                        }
                        Overlay.HitFeed.PushHit(_shotCtx.Victim, ShotOrigin(shot),
                            $"same {continuationPart} via {bpc.BodyPartColliderType}: continuation, no second wound");
                        return;
                    }

                    ApplyAbsoluteWound(ref __instance, shot, bpc, v, wound);
                    return;
                }

                // --- fallback: baked-in Damage + legacy correction branches ---

                if (isFragment)
                {
                    return; // fragments only need the context (BABT/fractures) — bullet branches don't apply
                }

                var overpen = shot.BulletState == Shot.EBulletState.DeviationHit &&
                              shot.IsForwardHit;
                var fragmented = shot.BulletState == Shot.EBulletState.FragmentationHit;

                if (overpen)
                {
                    // overpenetration: the part receives (1-F), the "child" carries the rest
                    __instance.Damage = shot.Damage * (1f - Retention(shot));
                }
                else if (fragmented && PlateClientConfig.FragRescale.Value)
                {
                    // fragmentation: fragments carry a share of the energy deeper,
                    // the part receives the remainder (vanilla gave full damage + fragment bonus)
                    __instance.Damage = shot.Damage * (1f - PlateClientConfig.FragEnergyShare.Value);
                }
                else if (shot.AvoidAdditionalDamage)
                {
                    __instance.Damage = shot.Damage; // cancel the vanilla AVOID zeroing
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(DamageInfoCtorPostfix), ex);
            }
        }

        /// <summary>
        /// The part a hit on this collider continues in: the flesh the wound path lands in
        /// (behind a plate collider, the flesh along the shot, not the part the plate is
        /// filed under), the collider's own part when no flesh was found. Rule 5 compares
        /// the continuation mark against this, so a round leaving the pelvis into the
        /// back plate's box is the same crossing.
        /// </summary>
        private static EBodyPart ContinuationPart(BodyPartCollider bpc, Vector3 entry,
            Vector3 direction, float diaMm)
        {
            if (diaMm <= 0f)
            {
                return bpc.BodyPartType;
            }

            var path = ResolvePath(bpc, entry, direction, diaMm);
            return path.NoFlesh ? bpc.BodyPartType : path.Part;
        }

        /// <summary>
        /// Absolute energy-deposition calculation: on a through-and-through hit
        /// (BulletState is already set by our IsPenetrated) deposit along the chord;
        /// stopped by bone / lodged / fragmented — the full channel.
        /// Also runs for armor-blocked hits: W becomes the "incoming" pre-armor damage
        /// (then either BABT or the penetration mitigation from the __state snapshot).
        /// </summary>
        private static void ApplyAbsoluteWound(ref DamageInfo __instance,
            Shot shot, BodyPartCollider bpc, float v,
            AmmoDataCache.WoundParams wound)
        {
            var mass = shot.BulletMassGram;
            var dia = shot.BulletDiameterMilimeters;
            if (mass <= 0f || dia <= 0f)
            {
                return; // malformed modded template — leave it alone
            }

            var x = EffectiveX(shot); // accounts for armor-induced deformation in this hit

            // fragmentation is no longer the vanilla FragmentationChance field: the
            // wound model derives it from what the bullet is made of and how fast it
            // is where it turns (3.6). All it needs from here is the core share.
            AmmoDataCache.GetCore(shot.Ammo?.TemplateId, out _, out var coreMassFrac);

            // the path through this part bounds everything: the cavity it can cut and
            // the energy it can leave behind. Whether the projectile carries on past it
            // is the drag law's answer, not the game's bullet state
            var t = PerfTrace.Begin();
            var path = ResolvePath(bpc, __instance.HitPoint, __instance.Direction, dia);
            var chordMm = path.ChordMm;
            PerfTrace.End("wound.chord", t);

            // the flesh behind the plate belongs to another part: the wound goes there
            if (path.ThroughPlate && !path.NoFlesh && path.Part != bpc.BodyPartType)
            {
                _redirect = new PoolRedirect
                {
                    Frame = Time.frameCount,
                    Collider = bpc,
                    Point = __instance.HitPoint,
                    To = path.Part,
                };
            }

            // a pierced plate with nothing behind it on this line: the bullet is in the
            // air past the body, and there is no tissue to wound
            if (path.NoFlesh && !shot.BlockedBy.HasValue)
            {
                __instance.Damage = 0f;
                __instance.HeavyBleedingDelta = 0f;
                __instance.LightBleedingDelta = 0f;
                Overlay.LedgerSlots.SetOrgan(bpc.Player?.ProfileId, OrganZone.None, Time.frameCount);
                MarkSilentHit(bpc.Player?.ProfileId);
                Overlay.HitFeed.PushHit(bpc.Player as Player, ShotOrigin(shot),
                    $"W {AmmoLabel(shot)} {ColliderLabel(bpc)}: plate pierced, no flesh behind it on this line -> 0");
                return;
            }

            // what is not the same twice about this particular shot, drawn once
            var spread = ShotSpread.For(shot, dia, wound);

            // the cartridge's measured length, where the book has one: the same figure the
            // server baked the card's Damage with, so the two halves cannot disagree
            var lengthMm = (float)AmmoDataCache.GetLengthMm(shot.Ammo?.TemplateId);

            var d = ClientWoundModel.Compute(mass, dia, v, x, coreMassFrac, chordMm, wound,
                spread.NeckMm, spread.TissueScale, lengthMm);
            // no multiplier by collider type any more: what makes a head or a neck hit
            // grave is the brain or the cord, and those are zones (ApplyOrganZones)
            __instance.Damage = d.DamageHp * DamageScale(bpc.Player as Player);

            // what the projectile actually travelled in here: the chord bounds it, but so
            // does the channel, and a round that stopped short never reached its turn
            var alongMm = Mathf.Max(Mathf.Min(chordMm, d.ChannelMm), 1f);

            var ammo = AmmoLabel(shot);
            Overlay.HitFeed.PushHit(bpc.Player as Player, ShotOrigin(shot), d.Contact
                ? $"W {ammo} {bpc.BodyPartType}: contact {v:0} m/s -> {__instance.Damage:0.#}"
                : $"W {ammo} {bpc.BodyPartColliderType}: {v:0}/{shot.InitialSpeed:0} m/s" +
                  $", L {d.ChannelMm:0}" +
                  $"/T {chordMm:0} mm, E {d.DepositFrac * 100f:0}%" +
                  $", PC {d.Pc:0.#}+TC {d.Tc:0.#}" +
                  $" -> {__instance.Damage:0.#}" +
                  (d.ChannelMm > chordMm ? " (through)" : "") +
                  // where it turned and what it went through: two identical-looking hits
                  // that differ have to say why they differ
                  (d.Contact
                      ? ""
                      : $" [yaw {(spread.NeckMm < alongMm ? $"{spread.NeckMm:0} mm" : "none")}" +
                        (d.Frag > 0f ? $", frag {d.Frag:0.00}" : "") +
                        $", tissue x{spread.TissueScale:0.00}]"));

            // the energy the tissue took, over the length it took it along: what the
            // radial cavity is driven by
            var deposited = 0.5f * (mass / 1000f) * v * v * d.DepositFrac;

            // the hit ledger's organ slot is this hit's from here on: cleared now, so a hit
            // that reaches no organ cannot pick up the one before it
            Overlay.LedgerSlots.SetOrgan(bpc.Player?.ProfileId, OrganZone.None, Time.frameCount);
            // the zones this hit can reach lie within this part's flesh: past the chord the
            // round is in another part, and that part's zones are tested by its own hit
            // (the child the engine spawns there) — a channel run on past an arm's 25 mm
            // used to find the spine 300 mm further along the line
            var arteryOpened = ApplyOrganZones(ref __instance, shot, bpc, path,
                Mathf.Min(d.ChannelMm, chordMm), deposited / alongMm, v, spread);

            ApplyWoundBleeding(ref __instance, shot, bpc, d, alongMm, wound, arteryOpened);

            // The stretch component of a penetrating wound is the blunt insult the
            // torso feels: a pistol through-and-through barely disturbs breathing
            // (TC ~ 0 below the Fackler sigmoid), a rifle's cavity winds hard.
            // Blocked hits are excluded — their blow is the behind-armour energy and
            // ApplyBabt delivers it. Backface hits are excluded too: they are the
            // flesh crossings of a bullet whose forward (plate) hit already brought
            // its whole cavity here, and counting both would wind twice per bullet.
            if (!shot.BlockedBy.HasValue && !d.Contact && d.Tc > 0f &&
                __instance.IsForwardHit &&
                WoundBleeding.Region(bpc.BodyPartColliderType) == BleedRegion.Torso)
            {
                Blood.WindedSystem.OnTorsoImpact(bpc.Player as Player,
                    shot.Player?.iPlayer as Player,
                    d.Tc * (float)wound.TcEnergyPerHp, __instance.HitPoint);
            }

            WarnIfEngineDiscards(ref __instance, bpc);
            LogAnatomy(bpc, __instance.HitPoint);
        }

        /// <summary>
        /// A wound the engine is about to throw away, called out in the journal.
        /// BodyPartCollider.ApplyHit forwards only forward hits to ApplyShot: a child
        /// spawned inside a collider (typically the flesh box a pierced plate collider
        /// is embedded in) meets its back face first, and the whole DamageInfo is
        /// dropped, wound and all. Zero damage the model itself expects stays silent:
        /// a blocked hit is paid in BABT, a corpse and an already-blacked part take
        /// nothing by design, and a sliver below 1 HP is not worth a line.
        /// </summary>
        private static void WarnIfEngineDiscards(ref DamageInfo info, BodyPartCollider bpc)
        {
            if (info.IsForwardHit || info.Damage < 1f || info.BlockedBy.HasValue)
            {
                return;
            }

            var victim = bpc.Player as Player;
            var ahc = victim?.ActiveHealthController;
            if (ahc == null || !ahc.IsAlive ||
                ahc.GetBodyPartHealth(bpc.BodyPartType).Current <= 0f)
            {
                return;
            }

            Overlay.HitFeed.PushHit(victim,
                $"  ! W {info.Damage:0.#} to {bpc.BodyPartColliderType} discarded by the engine " +
                "(backface hit: ApplyHit applies forward hits only)");
        }

        /// <summary>
        /// Whether this wound bleeds badly, from what the channel crossed rather than
        /// from what was fired. The ammo template's own bleed chance is overwritten:
        /// a projectile does not carry a bleeding rate around with it, it cuts whatever
        /// was in front of it.
        /// </summary>
        /// <param name="arteryOpened">The channel crossed the femoral or an iliac artery
        /// (<see cref="ApplyOrganZones"/>): the heavy bleed is certain, not a chance.</param>
        private static void ApplyWoundBleeding(ref DamageInfo info, Shot shot,
            BodyPartCollider bpc, ClientWoundModel.Deposit d, float pathMm,
            AmmoDataCache.WoundParams wound, bool arteryOpened)
        {
            if (!PlateClientConfig.OrganZones.Value || shot.BlockedBy.HasValue || d.Contact)
            {
                return; // armour took it, or there is no channel to sweep anything
            }

            var volume = d.Pc * (float)wound.WoundVolumePerHp;
            var swept = WoundBleeding.SweptMm2(volume, pathMm);
            var region = WoundBleeding.Region(bpc.BodyPartColliderType);

            var victim = bpc.Player as Player;
            var chance = arteryOpened ? 1f : WoundBleeding.HeavyChance(region, swept, BleedTuning());

            // section 7: the chance the model worked out, scaled by what the player asked
            // for on themselves. It is already a probability, so this is a plain multiply
            // and vanilla still rolls it.
            var factor = Blood.PlateBloodManager.BleedChanceFactor(victim);
            chance *= factor;

            var before = info.HeavyBleedingDelta;
            info.HeavyBleedingDelta = chance;

            Overlay.HitFeed.PushHit(victim,
                $"  bleed {region}: swept {swept:0} mm², " +
                $"heavy {before * 100f:0.#}% -> {chance * 100f:0.#}%" +
                (arteryOpened ? " (artery opened)" : "") +
                (factor < 1f ? $" (x{factor:0.00} yours)" : ""));
        }

        private static WoundBleeding.Tuning BleedTuning()
        {
            return new WoundBleeding.Tuning
            {
                VesselsTorso = PlateClientConfig.BleedVesselsTorso.Value,
                VesselsJunction = PlateClientConfig.BleedVesselsJunction.Value,
                VesselsLimb = PlateClientConfig.BleedVesselsLimb.Value,
                VesselsHead = PlateClientConfig.BleedVesselsHead.Value,
                MaxChance = PlateClientConfig.BleedHeavyMaxChance.Value,
            };
        }

        // --- Organ zones ---

        private static OrganZones.Tuning ZoneTuning(AmmoDataCache.WoundParams wound)
        {
            return new OrganZones.Tuning
            {
                TissueStrengthMPa = PlateClientConfig.OrganTissueStrengthMPa.Value,
                KHeart = PlateClientConfig.OrganKHeart.Value,
                KLiver = PlateClientConfig.OrganKLiver.Value,
                KSpine = PlateClientConfig.OrganKSpine.Value,
                KBrain = PlateClientConfig.OrganKBrain.Value,
                KSpleen = PlateClientConfig.OrganKSpleen.Value,
                BrainLethalMm = PlateClientConfig.OrganBrainLethalMm.Value,
                ArrestChance = PlateClientConfig.OrganArrestChance.Value,
                AvulsionChance = PlateClientConfig.OrganAvulsionChance.Value,
                LiverRadiusMm = PlateClientConfig.OrganLiverRadiusMm.Value,
                SpleenRadiusMm = PlateClientConfig.OrganSpleenRadiusMm.Value,
                StripCrossShare = PlateClientConfig.OrganStripCrossShare.Value,

                // the same boundary the wound model's own TC term uses, from the server:
                // two velocity sigmoids that disagreed would be two models
                VelocityCenter = (float)wound.TcVelocityCenter,
                VelocityWidth = (float)wound.TcVelocityWidth,
            };
        }

        /// <summary>Which share of each collider is the tissue that decides a wound — the config's, defaults from MODEL.md.</summary>
        private static BodyZoneSet.Fractions ZoneFractions()
        {
            return new BodyZoneSet.Fractions
            {
                SkullShell = PlateClientConfig.OrganSkullShell.Value,
                NeckShell = PlateClientConfig.OrganNeckShell.Value,
                SpineStrip = PlateClientConfig.OrganSpineStrip.Value,
                LiverHeightShare = PlateClientConfig.OrganLiverHeightShare.Value,
                Heart = Geometry(PlateClientConfig.OrganGeoHeart, BodyZoneSet.Defaults.Heart),
                LiverLeftLobe = Geometry(PlateClientConfig.OrganGeoLiverLeftLobe,
                    BodyZoneSet.Defaults.LiverLeftLobe),
                Spleen = Geometry(PlateClientConfig.OrganGeoSpleen, BodyZoneSet.Defaults.Spleen),
                AortaChest = Geometry(PlateClientConfig.OrganGeoAortaChest,
                    BodyZoneSet.Defaults.AortaChest),
                AortaAbdomen = Geometry(PlateClientConfig.OrganGeoAortaAbdomen,
                    BodyZoneSet.Defaults.AortaAbdomen),
                AortaPelvis = Geometry(PlateClientConfig.OrganGeoAortaPelvis,
                    BodyZoneSet.Defaults.AortaPelvis),
                Iliac = Geometry(PlateClientConfig.OrganGeoIliac, BodyZoneSet.Defaults.Iliac),
                FemoralTopOffset = PlateClientConfig.OrganFemoralTopOffset.Value,
                FemoralBottomOffset = PlateClientConfig.OrganFemoralBottomOffset.Value,
                FemoralRadiusMm = PlateClientConfig.OrganFemoralRadiusMm.Value,
            };
        }

        private static readonly HashSet<string> GeometryWarned = new HashSet<string>();

        /// <summary>
        /// A zone's box from its config line; a line that does not parse is the shipped
        /// box, said once in the log — a typo must not leave a zone the size of nothing.
        /// </summary>
        private static ZoneBox Geometry(BepInEx.Configuration.ConfigEntry<string> entry,
            ZoneBox fallback)
        {
            if (ZoneBox.TryParse(entry.Value, out var box))
            {
                return box;
            }

            if (GeometryWarned.Add(entry.Definition.Key + "|" + entry.Value))
            {
                Plugin.Log.LogWarning($"[PLATE] '{entry.Definition.Key}' = '{entry.Value}' " +
                                      $"does not parse; using '{fallback}'");
            }

            return fallback;
        }

        // --- Hits with nothing to record: a continuation inside the part, a pierced plate with no flesh behind ---

        private static string _silentVictim;
        private static int _silentFrame = -1;

        private static void MarkSilentHit(string victimId)
        {
            _silentVictim = victimId;
            _silentFrame = Time.frameCount;
        }

        /// <summary>
        /// Whether the hit the health system is about to see was one the model resolved
        /// to nothing — the same bullet carrying on inside a part it already wounded, or a
        /// pierced plate with air behind it — so the ledger can skip the empty row. A stop
        /// still writes its row: a blocked round is an event even at zero blunt damage.
        /// The mark is the current hit's: every body hit clears it as it starts, so a
        /// continuation cannot silence the projectile after it in the same frame.
        /// </summary>
        internal static bool IsSilentHit(string victimId, int frame)
        {
            return victimId != null && _silentFrame == frame && _silentVictim == victimId;
        }

        /// <summary>
        /// Runs the channel against every organ zone of the body, from where it entered
        /// the flesh — not against the zone of the collider it happened to enter — and
        /// does what <see cref="CriticalZoneDecision"/> decided: floors a lethal wound,
        /// multiplies the wound's pool, opens the bleeds, cripples the lumbar spine.
        /// Armour that stopped the shot ends it here: behind-armour trauma is a separate
        /// mechanism and nothing reached an organ.
        /// </summary>
        /// <returns>The channel opened the femoral or an iliac artery on this hit.</returns>
        private static bool ApplyOrganZones(ref DamageInfo info, Shot shot,
            BodyPartCollider bpc, in WoundPath path, float channelMm, float dEdxJPerMm,
            float velocity, ShotSpread spread)
        {
            if (!PlateClientConfig.OrganZones.Value || shot.BlockedBy.HasValue || path.NoFlesh)
            {
                return false;
            }

            // A back-face hit is thrown away by the engine (ApplyHit applies forward hits
            // only), so nothing it decides may happen: its zones opened real bleeds — the
            // same liver three times over on one bullet's way out — and spent the shot's
            // memory of which zones it had crossed, which would leave the forward hit that
            // does land without them.
            if (!info.IsForwardHit)
            {
                return false;
            }

            var wound = AmmoDataCache.Wound;
            if (wound == null)
            {
                return false;
            }

            var victim = bpc.Player as Player;
            var zones = BodyZoneSet.Build(GetVictimColliders(victim),
                victim?.gameObject.transform, ZoneFractions());
            if (zones.Count == 0)
            {
                return false; // a rig with none of the boxes the zones are cut from
            }

            var tuning = ZoneTuning(wound);
            var hits = OrganZones.HitAll(zones, path.Entry, info.Direction, channelMm,
                dEdxJPerMm, tuning, spread.ZoneShiftMm);

            var decision = CriticalZoneDecision.Decide(hits, spread, tuning,
                new CriticalZoneDecision.Options
                {
                    CritsOn = OrganCritsAllowed(victim),
                    BloodOn = PlateClientConfig.BloodEnabled.Value,
                    // the paralysis lives in the blood module's cripple system
                    ParalysisOn = PlateClientConfig.BloodEnabled.Value &&
                                  Blood.CrippleSystem.ParalysisAllowed(victim),
                    Pool = path.Part,
                    Velocity = velocity,
                    OrganBleedMlSec = PlateClientConfig.OrganBleedMlSec.Value,
                    SpleenHilumMlSec = PlateClientConfig.OrganSplenicRestingFlowMlSec.Value *
                                       PlateClientConfig.OpenVesselFlowGain.Value,
                    SpleenBleedShare = PlateClientConfig.OrganSpleenBleedShare.Value,
                    AortaBleedMlSec = PlateClientConfig.CardiacOutputMlSec.Value,
                    ToEmptyMl = PlateClientConfig.BloodVolumeMl *
                                (1f - Blood.PlateBloodManager.OutShare()),
                });

            foreach (var line in decision.Log)
            {
                Overlay.HitFeed.PushHit(victim, line);
            }

            var arteryOpened = false;
            foreach (var bleed in decision.Bleeds)
            {
                if (bleed.External)
                {
                    // the heavy bleed this hit opens runs at the arterial rate
                    Blood.PlateBloodManager.MarkArtery(victim, bleed.Part);
                    arteryOpened = true;
                    continue;
                }

                // charged to the pool the organ lives in, not the collider that was
                // entered: a liver reached through a chest plate still bleeds from the abdomen
                Blood.PlateBloodManager.AddInternal(victim, bleed.ExtraMlSec,
                    Blood.EInternalBleedSource.Organ, bleed.Part, bpc.BodyPartColliderType,
                    bleed.Class);
            }

            // the damage lag waits for none of these: a death, a channel through an organ,
            // a roll that fired
            if (decision.NoLag)
            {
                Blood.DamageLagSystem.NoteNoLag(victim?.ProfileId);
            }

            if (decision.Organ != OrganZone.None)
            {
                NoteOrgan(victim, decision.Organ, decision.OrganDirect);
            }

            if (decision.Lethal && !decision.LethalElsewhere)
            {
                FloorDamageToLethal(ref info, path.Part, victim, decision.LethalHit);
                return arteryOpened;
            }

            if (decision.Lethal)
            {
                CarryLethal(path.Part, victim, decision.LethalHit,
                    decision.Cause != LethalCause.Arrest);
            }

            if (decision.Paralyse && !Blood.CrippleSystem.Paralyse(victim))
            {
                Overlay.HitFeed.PushHit(victim, "    paralysis not applied: effect unavailable");
            }

            if (decision.Multiplier > 1.001f)
            {
                var before = info.Damage;
                info.Damage = before * decision.Multiplier;
                Overlay.HitFeed.PushHit(victim,
                    $"    x{decision.Multiplier:0.00} " +
                    $"{decision.MultiplierZone.ToString().ToLowerInvariant()} " +
                    $"({before:0.#} -> {info.Damage:0.#})");
            }

            return arteryOpened;
        }

        /// <summary>
        /// The organ goes on the hit ledger's slot: the channel reached it and that changed
        /// the hit — a death, a multiplier, an organ opened. Read once by the ledger's
        /// recorder when this hit's damage lands, in the same frame.
        /// </summary>
        private static void NoteOrgan(Player victim, OrganZone kind, bool direct)
        {
            Overlay.LedgerSlots.SetOrgan(victim?.ProfileId, kind, Time.frameCount, direct);
        }

        /// <summary>
        /// Death is dealt as damage and never as a Kill call. The damage is raised to
        /// what the body part has left — a floor, not a replacement, so a category
        /// multiplier cannot save a pierced heart and the ordinary calculation still
        /// wins wherever it is larger. Everything downstream then works by itself:
        /// the kill is attributed to the shot, other mods hooking damage still see the
        /// event, and our own hooks fire without a private path around them.
        /// </summary>
        private static void FloorDamageToLethal(ref DamageInfo info, EBodyPart part,
            Player victim, OrganZones.Result hit)
        {
            var ahc = victim?.ActiveHealthController;
            if (ahc == null)
            {
                Overlay.HitFeed.PushHit(victim, "    no health controller, damage left as is");
                return;
            }

            var remaining = ahc.GetBodyPartHealth(part).Current;
            var before = info.Damage;

            // a death, whatever the part had left: the smallest-damage threshold must not
            // turn a fatal wound to a part at half a point into nothing
            _lethalFloorFrame = Time.frameCount;
            _lethalFloorVictim = victim;

            if (remaining > before)
            {
                info.Damage = remaining;
                Overlay.HitFeed.PushHit(victim,
                    $"    damage floored {before:0.#} -> {remaining:0.#} ({part} remaining)");
            }
            else
            {
                Overlay.HitFeed.PushHit(victim,
                    $"    damage {before:0.#} already above {part} remaining " +
                    $"{remaining:0.#}, left as is");
            }

            if (part == EBodyPart.Head || part == EBodyPart.Chest)
            {
                return; // zeroing one of these is death by itself
            }

            // The stomach pool does not kill — the game dies of Head or Thorax and
            // nothing else. But every mechanism on the autopsy list is central: a severed
            // cord or a torn vena cava kills the brain that stops being supplied, not the
            // abdomen. So the shot reaches the chest as well, as its own damage event,
            // once the primary one has landed.
            _central = new CentralWound
            {
                Victim = victim,
                Part = part,
                Target = EBodyPart.Chest,
                Zone = hit.Name,
                Frame = Time.frameCount,
            };
        }

        /// <summary>
        /// A lethal zone of another part than the one the wound is charged to: colliders
        /// overlap, so the chord of the neck already runs inside the skull's brain core.
        /// The entry wound stays the wound it is — flooring it would kill the chest of a
        /// body whose head is whole — and the death goes to the zone's own part as its
        /// own damage event once the entry has landed: the head or the chest directly,
        /// any other part through the chest, as a central wound.
        /// </summary>
        private static void CarryLethal(EBodyPart pool, Player victim, OrganZones.Result hit,
            bool direct)
        {
            var target = hit.Part == EBodyPart.Head || hit.Part == EBodyPart.Chest
                ? hit.Part
                : EBodyPart.Chest;
            _central = new CentralWound
            {
                Victim = victim,
                Part = pool,
                Target = target,
                Zone = hit.Name,
                Organ = hit.Kind,
                OrganDirect = direct,
                Frame = Time.frameCount,
            };
            Overlay.HitFeed.PushHit(victim,
                $"    the {hit.Name} is {hit.Part}'s, the wound {pool}'s: the wound stays, " +
                $"the death goes to {target}");
        }

        private static int _lethalFloorFrame = -1;
        private static Player _lethalFloorVictim;

        private struct CentralWound
        {
            public Player Victim;

            /// <summary>The part the primary hit lands in.</summary>
            public EBodyPart Part;

            /// <summary>Where the death is delivered.</summary>
            public EBodyPart Target;

            public string Zone;

            /// <summary>The organ, when it is not the primary hit's to show (a zone of
            /// another part): the delivered row carries it.</summary>
            public OrganZone Organ;

            /// <summary>The channel struck it; false for an arrest by the cavity.</summary>
            public bool OrganDirect;

            public int Frame;
        }

        private static CentralWound _central;
        private static bool _applyingCentral;

        /// <summary>
        /// The damage being delivered right now is the chest half of a lethal cavity wound,
        /// not a hit of its own. Read by the hit ledger, which records it as part of the
        /// hit it continues rather than as a second shot.
        /// </summary>
        internal static bool ApplyingCentralWound => _applyingCentral;

        /// <summary>
        /// The second half of a lethal wound in a body part whose pool does not kill.
        /// Runs after the primary damage has landed so the order of events reads the way
        /// it happened. One per shot however many pellets a volley put into the same
        /// frame, and guarded against re-entering itself.
        /// </summary>
        private static void CentralWoundPostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, DamageInfo damageInfo)
        {
            PatchStats.Hit(nameof(CentralWoundPostfix));
            if (Off || _applyingCentral || _central.Frame != Time.frameCount ||
                bodyPart != _central.Part ||
                !ReferenceEquals(__instance?.Player, _central.Victim))
            {
                return;
            }

            var pending = _central;
            _central = default;

            try
            {
                var left = __instance.GetBodyPartHealth(pending.Target).Current;
                if (left <= 0f)
                {
                    return; // already gone
                }

                _applyingCentral = true;
                _centralOrgan = pending.Organ;
                _centralOrganDirect = pending.OrganDirect;
                __instance.ApplyDamage(pending.Target, left, damageInfo);
                OrganZones.TallyCentral();
                Overlay.HitFeed.PushHit(pending.Victim,
                    pending.Organ != OrganZone.None
                        ? $"    + lethal {left:0.#} to {pending.Target} ({pending.Zone} sits " +
                          $"there, the wound was {pending.Part}'s)"
                        : $"    + central {left:0.#} to {pending.Target} ({pending.Zone} sits in " +
                          $"{pending.Part}, whose pool does not kill)");
            }
            catch (Exception ex)
            {
                LogError(nameof(CentralWoundPostfix), ex);
            }
            finally
            {
                _applyingCentral = false;
                _centralOrgan = OrganZone.None;
            }
        }

        private static OrganZone _centralOrgan;
        private static bool _centralOrganDirect;

        /// <summary>Whether the channel struck <see cref="CentralWoundOrgan"/>.</summary>
        internal static bool CentralWoundOrganDirect => _applyingCentral && _centralOrganDirect;

        /// <summary>The organ of the death being delivered right now, when it belongs on
        /// the delivered row rather than the primary hit's (a zone of another part).</summary>
        internal static OrganZone CentralWoundOrgan => _applyingCentral ? _centralOrgan : OrganZone.None;

        /// <summary>
        /// Where in the hitbox the bullet went in, once the box has been pointed at the
        /// character. The organ zones are thirds of these boxes, so a width axis resolved
        /// the wrong way round would move the liver to the left side of the body and
        /// nothing else would look wrong. Shooting a known side and reading the signs
        /// back is the check, and it is the only one there is.
        /// </summary>
        private static void LogAnatomy(BodyPartCollider bpc, Vector3 hitPoint)
        {
            if (!PlateClientConfig.AnatomyDebug.Value)
            {
                return;
            }

            var victim = bpc.Player as Player;
            var isPlate = bpc is ArmorPlateCollider;

            // the chord this hit was charged with, and where it was measured from: for a
            // plate entry that is the flesh behind it, the gap between the two not tissue
            var tr = _chordTrace;
            if (tr.Frame == Time.frameCount && ReferenceEquals(tr.Entry, bpc))
            {
                Overlay.HitFeed.PushHit(victim,
                    $"CHORD {tr.AllMm:0} mm via {ColliderLabel(tr.AllVia)}" +
                    $" | entry {ColliderLabel(bpc)}" +
                    (isPlate
                        ? tr.NoFlesh
                            ? " (PLATE collider, no flesh behind it on this line)"
                            : $" (PLATE collider) -> flesh {ColliderLabel(tr.FleshVia)} of {tr.Part} after {tr.GapMm:0} mm gap"
                        : "") +
                    $", {tr.Crossed} flesh colliders of {tr.Part} on the line");
            }

            if (!Anatomy.TryDescribe(bpc.Collider, victim?.gameObject.transform, out var box))
            {
                return; // capsule or sphere — the head, where no zone lives
            }

            var f = Anatomy.FractionsWorld(box, hitPoint);
            var third = Anatomy.Third(f.x);
            Overlay.HitFeed.PushHit(victim,
                // the body part as well as the collider: which HP pool a collider belongs
                // to is the whole reason the lethal zones need a second damage event
                $"BOX {ColliderLabel(bpc)}/{bpc.BodyPartType} {Anatomy.Describe(box)}" +
                $": entry w{f.x:+0.00;-0.00} h{f.y:+0.00;-0.00} d{f.z:+0.00;-0.00}" +
                $", {(third > 0 ? "right" : third < 0 ? "left" : "middle")} third" +
                (Anatomy.IsSpinePlate(box) ? ", thin" : "") +
                // organ zones are cut out of whatever box was hit: on a plate that is the
                // plate's box, not the flesh behind it
                (isPlate ? ", ARMOR PLATE box (organ zones are cut from it)" : ""));
        }

        /// <summary>
        /// What was fired, for the journal. The template name carries both caliber and
        /// load ("762x51_M80"); the "patron_" prefix every one of them shares is
        /// dropped. Reading a hit without knowing the round tells you very little.
        /// </summary>
        internal static string AmmoLabel(Shot shot)
        {
            var name = RawTemplateName(shot?.Ammo?.Template);
            if (string.IsNullOrEmpty(name))
            {
                return "?";
            }

            return name.StartsWith("patron_", StringComparison.OrdinalIgnoreCase)
                ? name.Substring("patron_".Length)
                : name;
        }

        /// <summary>
        /// The template's internal _name, never its display Name. BSG clones new items
        /// from old ones and leaves _props.Name stale — by that field every 12.7x33
        /// round "is" 9x19 PSO, every 12x70 slug "is" buckshot and the Desert Eagle
        /// "is" an M1911 (108 of 199 vanilla ammo templates carry someone else's
        /// name). _name is what the database is keyed by and is always the item's own.
        /// </summary>
        private static string RawTemplateName(EFT.InventoryLogic.ItemTemplate template)
        {
            var name = template?._name;
            return string.IsNullOrEmpty(name) ? template?.Name ?? "" : name;
        }

        /// <summary>
        /// Who fired and from what, for the head line of a hit. The weapon is the
        /// template name with its "weapon_" prefix dropped — the same technical
        /// register as the ammo label — and the shooter goes through NameOf, so the
        /// local player reads YOU here exactly as they do as a victim. A shot with no
        /// owner (environmental, some mod paths) degrades to the old victim-only line.
        /// </summary>
        private static string ShotOrigin(Shot shot)
        {
            try
            {
                var shooter = shot?.Player?.iPlayer as Player;
                if (shooter == null)
                {
                    return "";
                }

                var weapon = RawTemplateName(shot?.Weapon?.Template);
                if (weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase))
                {
                    weapon = weapon.Substring("weapon_".Length);
                }

                var name = Overlay.OverlayHud.NameOf(shooter);
                return weapon.Length > 0 ? $"{name} [{weapon}]" : name;
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// Damage scale of the hit VICTIM's category — same split as the blood knobs,
        /// so "PMCs are made of paper, scavs are not" is one setting each.
        /// </summary>
        private static float DamageScale(Player victim)
        {
            return Blood.PlateBloodManager.CategoryValue(victim,
                PlateClientConfig.DamageScalePlayer.Value,
                PlateClientConfig.DamageScalePmc.Value,
                PlateClientConfig.DamageScaleScav.Value);
        }

        /// <summary>Survivability override (section 7) — see PlateBloodManager.</summary>
        private static bool OrganCritsAllowed(Player victim)
        {
            return Blood.PlateBloodManager.OrganCritsAllowed(victim);
        }

        // --- Absolute penetration from impact energy density ---

        /// <summary>
        /// Postfix on method_4: after the vanilla degradation, PenPower is overwritten
        /// with an absolute value — template pen × the ratio of energy densities
        /// (E/A at impact vs the template's E0/A0). At the muzzle it equals the template
        /// value (the ammo card stays honest, the server's blend calibration is kept),
        /// with distance it falls as v²; fragments/children get their own value
        /// automatically (their mass and cross-section have already been split by the
        /// overpenetration/fragmentation code). Stateless: recomputed on every hit,
        /// multipliers do not accumulate along the chain. A slingshot-speed bullet
        /// penetrates nothing.
        /// </summary>
        private static void AbsolutePenPostfix(Shot __instance)
        {
            PatchStats.Hit(nameof(AbsolutePenPostfix));
            if (Off || !PlateClientConfig.PhysDamageModel.Value)
            {
                return;
            }

            var wound = AmmoDataCache.Wound;
            if (wound == null || !wound.Enabled)
            {
                return;
            }

            try
            {
                if (!__instance.IsForwardHit)
                {
                    return; // like vanilla: pen changes only on forward hits
                }

                if (!(__instance.Ammo?.Template is AmmoTemplate tpl))
                {
                    return;
                }

                var m0 = tpl.BulletMassGram;
                var d0 = tpl.BulletDiameterMilimeters;
                var v0 = tpl.InitialSpeed;
                float pen0 = tpl.PenetrationPower;
                var m = __instance.BulletMassGram;
                var d = __instance.BulletDiameterMilimeters;
                if (m0 <= 0f || d0 <= 0f || v0 <= 0f || pen0 <= 0f || m <= 0f || d <= 0f)
                {
                    return; // malformed template — keep vanilla degradation
                }

                var v = __instance._currentVelocity.magnitude;
                // energy density ∝ m·v²/d² (shared constants cancel in the ratio)
                var ratio = (m * v * v / (d * d)) / (m0 * v0 * v0 / (d0 * d0));
                __instance.PenetrationPower = pen0 * Mathf.Clamp(ratio, 0f, 1.2f);
            }
            catch (Exception ex)
            {
                LogError(nameof(AbsolutePenPostfix), ex);
            }
        }

        // --- Chord through the collider and the physical overpenetration decision ---

        // cache of the victim's hitboxes (29 per body, lives as long as the Player)
        private static readonly ConditionalWeakTable<Player, BodyPartCollider[]>
            _victimColliders = new ConditionalWeakTable<Player, BodyPartCollider[]>();

        private static BodyPartCollider[] GetVictimColliders(Player p)
        {
            return p == null
                ? null
                : _victimColliders.GetValue(p,
                    pl => pl.gameObject.GetComponentsInChildren<BodyPartCollider>());
        }

        /// <summary>
        /// Builds the collider list for a player before anyone shoots them. The scan
        /// walks a fully rigged character and is the one piece of per-victim work heavy
        /// enough to be felt as a hitch, so it must not happen on the frame of a hit.
        /// Called from the plugin's Update for one player at a time.
        /// </summary>
        internal static void WarmVictimColliders(Player p)
        {
            var t = PerfTrace.Begin();
            GetVictimColliders(p);
            PerfTrace.End("wound.warmColliders", t);
        }

        /// <summary>
        /// Projectile path length inside the body part, mm. Some EFT hitboxes are thin
        /// surface plates (SpineTop 1.7 cm, SideChestUp 1.1 cm — measured in raid), so
        /// the chord of a single collider underestimates the path. We treat the body as
        /// solid between boundaries: from the actual entry point to the FARTHEST exit
        /// surface among all colliders of the same body part (entry through the lower
        /// chest plate → exit through the back plate = an honest ~24 cm). A tangential
        /// graze stays a graze: its exits are near the entry. If every raycast misses,
        /// it is a degenerate tangent — minimal chord (2 calibers). The table of typical
        /// thicknesses is used only when there is no collider at all.
        /// </summary>
        /// <summary>
        /// Where a wound is measured from and through what — docs/MODEL.md, "Hitbox
        /// anatomy" (rules R1–R2, R18). A plate collider gives the armour decision and
        /// nothing else: the wound starts where the ray first enters flesh behind it, in
        /// whatever part that flesh belongs to, and the gap between plate and body is
        /// not tissue. A flesh entry is its own start. The chord then runs to the
        /// farthest exit among the flesh colliders of that part, plates never counted:
        /// the part is one solid volume, and its thin skins are not bodies of their own.
        /// </summary>
        internal struct WoundPath
        {
            /// <summary>Where the flesh was entered, world.</summary>
            public Vector3 Entry;

            /// <summary>Whose flesh — the pool the wound lands in.</summary>
            public EBodyPart Part;

            /// <summary>The flesh collider entered.</summary>
            public BodyPartCollider Flesh;

            /// <summary>Plate surface to flesh along the ray, mm; 0 for a flesh entry.</summary>
            public float GapMm;

            public float ChordMm;
            public bool ThroughPlate;

            /// <summary>A plate was pierced and there is no flesh behind it on this line.</summary>
            public bool NoFlesh;

            /// <summary>The flesh collider that gave the farthest exit.</summary>
            public BodyPartCollider FarthestVia;

            /// <summary>How many flesh colliders of the part the ray crossed.</summary>
            public int Crossed;
        }

        /// <summary>The last path, for the per-hit hitbox line. Instrumentation only.</summary>
        private struct ChordTrace
        {
            public int Frame;
            public BodyPartCollider Entry;
            public float AllMm;
            public BodyPartCollider AllVia;
            public BodyPartCollider FleshVia;
            public EBodyPart Part;
            public float GapMm;
            public bool NoFlesh;
            public int Crossed;
        }

        private static ChordTrace _chordTrace;

        private static string ColliderLabel(BodyPartCollider c)
        {
            if (c == null)
            {
                return "-";
            }

            return c is ArmorPlateCollider apc
                ? $"{c.BodyPartColliderType}@{apc.ArmorPlateColliderType}"
                : c.BodyPartColliderType.ToString();
        }

        // One hit asks for its path several times (the exit decision, the wound, the
        // child's launch); the raycasts are done once per hit point and frame.
        private static int _pathFrame = -1;
        private static BodyPartCollider _pathBpc;
        private static Vector3 _pathEntry;
        private static WoundPath _path;

        /// <summary>Half a millimetre past the plate surface, so the search for flesh does not start on it.</summary>
        private const float PlateSkinM = 0.0005f;

        /// <summary>How far behind a plate flesh is looked for, m — further than any body is deep.</summary>
        private const float FleshSearchM = 2f;

        internal static WoundPath ResolvePath(BodyPartCollider bpc, Vector3 entry,
            Vector3 direction, float diaMm)
        {
            if (_pathFrame == Time.frameCount && ReferenceEquals(_pathBpc, bpc) &&
                _pathEntry == entry)
            {
                return _path;
            }

            var p = ComputePath(bpc, entry, direction, diaMm);
            _pathFrame = Time.frameCount;
            _pathBpc = bpc;
            _pathEntry = entry;
            _path = p;
            _chordTrace = new ChordTrace
            {
                Frame = Time.frameCount,
                Entry = bpc,
                AllMm = p.ChordMm,
                AllVia = p.FarthestVia,
                FleshVia = p.Flesh,
                Part = p.Part,
                GapMm = p.GapMm,
                NoFlesh = p.NoFlesh,
                Crossed = p.Crossed,
            };
            return p;
        }

        private static WoundPath ComputePath(BodyPartCollider bpc, Vector3 entry,
            Vector3 direction, float diaMm)
        {
            var minChord = diaMm * 2f;
            var path = new WoundPath
            {
                Entry = entry,
                Part = bpc.BodyPartType,
                Flesh = bpc,
                ChordMm = minChord,
            };

            if (bpc.Collider == null)
            {
                path.ChordMm = FallbackThicknessMm(bpc.BodyPartType);
                return path;
            }

            var dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            var all = GetVictimColliders(bpc.Player as Player);
            if (all == null)
            {
                // no Player (fragment dummies etc.) — chord from the single collider
                var col = bpc.Collider;
                var dFar = col.bounds.size.magnitude + 0.05f;
                var back = new Ray(entry + dir * dFar, -dir);
                if (col.Raycast(back, out var exitHit, dFar + 0.05f))
                {
                    path.ChordMm = Mathf.Max((dFar - exitHit.distance) * 1000f, minChord);
                    path.FarthestVia = bpc;
                    path.Crossed = 1;
                }

                return path;
            }

            if (bpc is ArmorPlateCollider)
            {
                // the first flesh surface along the ray past the plate — of any part: the
                // back plate hangs over the pelvis, and what it covers there is the abdomen
                path.ThroughPlate = true;
                var from = new Ray(entry + dir * PlateSkinM, dir);
                var best = float.MaxValue;
                BodyPartCollider bestC = null;
                var bestP = entry;
                foreach (var c in all)
                {
                    if (c == null || c.Collider == null || c is ArmorPlateCollider)
                    {
                        continue;
                    }

                    if (c.Collider.Raycast(from, out var h, FleshSearchM) && h.distance < best)
                    {
                        best = h.distance;
                        bestC = c;
                        bestP = h.point;
                    }
                }

                if (bestC == null)
                {
                    path.NoFlesh = true;
                    return path;
                }

                path.Entry = bestP;
                path.Part = bestC.BodyPartType;
                path.Flesh = bestC;
                path.GapMm = (best + PlateSkinM) * 1000f;
            }

            // the farthest exit among the flesh of that part, from the flesh entry
            var tExitMax = -1f;
            foreach (var part in all)
            {
                if (part == null || part.Collider == null || part is ArmorPlateCollider ||
                    part.BodyPartType != path.Part)
                {
                    continue;
                }

                var col = part.Collider;
                var dFar = (col.bounds.center - path.Entry).magnitude +
                           col.bounds.extents.magnitude + 0.1f;
                var back = new Ray(path.Entry + dir * dFar, -dir);
                if (col.Raycast(back, out var exitHit, dFar + 0.05f))
                {
                    var tExit = dFar - exitHit.distance; // exit along the ray, from the entry
                    path.Crossed++;
                    if (tExit > tExitMax)
                    {
                        tExitMax = tExit;
                        path.FarthestVia = part;
                    }
                }
            }

            path.ChordMm = tExitMax > 0f ? Mathf.Max(tExitMax * 1000f, minChord) : minChord;
            return path;
        }

        /// <summary>The chord of this hit's part, mm — the path's, measured from the flesh entry.</summary>
        private static float ChordMm(BodyPartCollider bpc, Vector3 entry, Vector3 direction,
            float diaMm)
        {
            return ResolvePath(bpc, entry, direction, diaMm).ChordMm;
        }

        // --- The pool a plate hit lands in ---

        /// <summary>
        /// A hit on a plate whose flesh behind it belongs to another part than the
        /// plate's (the back plate over the pelvis): the engine would score it to the
        /// plate's part. The wound was computed against the flesh actually crossed, and
        /// it is delivered there — the body part argument of ApplyShot is rewritten on
        /// the way in, so armour, damage, bleeding and the ledger all follow.
        /// </summary>
        private struct PoolRedirect
        {
            public int Frame;
            public BodyPartCollider Collider;
            public Vector3 Point;
            public EBodyPart To;
        }

        private static PoolRedirect _redirect;

        private static void RedirectPool(Player player, DamageInfo damageInfo,
            ref EBodyPart bodyPartType)
        {
            if (_redirect.Frame != Time.frameCount ||
                !ReferenceEquals(damageInfo.HittedBallisticCollider, _redirect.Collider) ||
                damageInfo.HitPoint != _redirect.Point)
            {
                return;
            }

            var from = bodyPartType;
            bodyPartType = _redirect.To;
            _redirect = default;
            Overlay.HitFeed.PushHit(player,
                $"  pool {from} -> {bodyPartType}: the flesh behind the plate is {bodyPartType}'s");
        }

        /// <summary>Typical part thicknesses (mm) — used only when no collider is present.</summary>
        private static float FallbackThicknessMm(EBodyPart part)
        {
            switch (part)
            {
                case EBodyPart.Head: return 140f;
                case EBodyPart.Chest:
                case EBodyPart.Stomach: return 350f;
                case EBodyPart.LeftArm:
                case EBodyPart.RightArm: return 90f;
                default: return 130f;
            }
        }

        // stopped-by-bone: one roll per hit, shared with the fracture roll
        // (BloodPatches.TryBoneFracture): bone -> the bullet stays in the part + fracture per the energy ramp
        private static int _boneFrame = -1;
        private static EBodyPartColliderType _boneCollider;
        private static bool _boneHit;

        /// <summary>Bone roll of this hit, if the overpenetration check has already made it.</summary>
        internal static bool TryGetBoneHit(EBodyPartColliderType collider, out bool boneHit)
        {
            if (_boneFrame == Time.frameCount && _boneCollider == collider)
            {
                boneHit = _boneHit;
                return true;
            }

            boneHit = false;
            return false;
        }

        /// <summary>
        /// Which hitbox this frame's bullet went into, read off the collider it actually
        /// struck. The health controller is handed the same fact in DamageInfo and it does
        /// not survive the trip, so anything downstream that needs the segment rather than
        /// the body part has to ask here.
        /// </summary>
        internal static bool TryGetHitCollider(out EBodyPartColliderType collider)
        {
            if (_boneFrame == Time.frameCount)
            {
                collider = _boneCollider;
                return true;
            }

            collider = EBodyPartColliderType.None;
            return false;
        }

        /// <summary>
        /// Physical overpenetration decision instead of the vanilla
        /// penPower·CF > PenetrationLevel. Exit ⇔ L(v_impact) > T_chord and not
        /// stopped by bone. Armor block (BlockedBy) is kept as in vanilla.
        /// </summary>
        private static bool IsPenetratedPrefix(BodyPartCollider __instance,
            Shot shot, Vector3 hitPoint, ref bool __result)
        {
            PatchStats.Hit(nameof(IsPenetratedPrefix));
            if (Off || !PlateClientConfig.PhysDamageModel.Value)
            {
                return true;
            }

            var p = AmmoDataCache.Wound;
            if (p == null || !p.Enabled)
            {
                return true;
            }

            try
            {
                if (shot.BlockedBy.HasValue)
                {
                    __result = false; // stopped by armor — like vanilla
                    return false;
                }

                var mass = shot.BulletMassGram;
                var dia = shot.BulletDiameterMilimeters;
                if (mass <= 0f || dia <= 0f)
                {
                    return true; // malformed template — vanilla rule
                }

                var v = shot._currentVelocity.magnitude;
                var x = EffectiveX(shot);

                // the same tissue this shot's damage will be computed against: the exit
                // decision and the wound have to be told the same story about the body
                var spread = ShotSpread.For(shot, dia, p);
                var l = ClientWoundModel.ChannelMm(mass, dia, v, x, p, spread.TissueScale);
                var chord = ChordMm(__instance, hitPoint, shot._currentVelocity, dia);

                // bone: probability per collider (shared with fractures), stashed for
                // BloodPatches. Not rolled again on a continuation — the tissue of this
                // part had its roll at the first entry (a plate hit rolls it for the
                // flesh behind), and a second roll would be a second chance to stop
                var continuation = ProjectileState.IsContinuationOf(shot,
                    __instance.Player?.ProfileId,
                    (int)ContinuationPart(__instance, hitPoint, shot._currentVelocity, dia));
                _boneFrame = Time.frameCount;
                _boneCollider = __instance.BodyPartColliderType;
                _boneHit = !continuation && UnityEngine.Random.value <
                           BloodPatches.BoneChance(__instance.BodyPartColliderType);

                __result = !_boneHit && l > chord;
                return false;
            }
            catch (Exception ex)
            {
                LogError(nameof(IsPenetratedPrefix), ex);
                return true;
            }
        }

        // --- Physical armor: projectile state modifier ---

        // X_out after armor-induced deformation: frame+projectile context (same hit
        // stack as ShotContext) — downstream wound/penetration code reads it via EffectiveX
        private static int _xOvrFrame = -1;
        private static Shot _xOvrShot;
        private static float _xOvrValue;

        /// <summary>
        /// Projectile X accounting for whatever has already deformed it.
        ///
        /// Three answers in order of how specific they are: this frame's armor
        /// deformation, then anything durable a barrier recorded for this projectile or
        /// for the one that spawned it, then the cartridge's own figure.
        ///
        /// The walk up the chain is what makes the durable record work without anyone
        /// having to propagate it: a bullet that came through a wall spawns a child on
        /// the far side, that child spawns another through the next wall, and each of
        /// them finds the nearest ancestor a barrier had its way with. It also fixes the
        /// armor case for a post-plate projectile that outlives its frame, which the
        /// single frame-scoped slot never covered.
        /// </summary>
        internal static float EffectiveX(Shot shot)
        {
            if (_xOvrFrame == Time.frameCount && ReferenceEquals(_xOvrShot, shot))
            {
                return _xOvrValue;
            }

            for (var s = shot; s != null; s = s.Parent)
            {
                if (ProjectileState.TryGetX(s, out var recorded))
                {
                    return recorded;
                }
            }

            return (float)AmmoDataCache.GetX(shot?.Ammo?.TemplateId);
        }

        // --- Hit-location memory (local U_limit degradation) ---

        private struct ArmorHitMark
        {
            public EBodyPartColliderType Zone;
            public Vector3 LocalPos; // in the body-part bone's local space (the plate follows it)
        }

        private static readonly ConditionalWeakTable<ArmorComponent, List<ArmorHitMark>>
            _armorHits = new ConditionalWeakTable<ArmorComponent, List<ArmorHitMark>>();

        private const int MaxHitMemory = 64;

        /// <summary>Local U_limit multiplier from previous hits within the DArea radius.</summary>
        /// <summary>
        /// Recorded previous hits within the material's damage radius of this one.
        /// The count is the geometry's answer to "how damaged is this spot" — what to
        /// make of it is ArmorWear's business, per layer.
        /// </summary>
        private static int HitsNearby(ArmorComponent armor, BodyPartCollider bpc,
            Vector3 localPos, AmmoDataCache.ArmorMatProfile prof)
        {
            if (!PlateClientConfig.ArmorLocalDegradation.Value || prof.DAreaMm <= 0 ||
                !_armorHits.TryGetValue(armor, out var marks))
            {
                return 0;
            }

            var r2 = (float)(prof.DAreaMm / 1000.0 * (prof.DAreaMm / 1000.0));
            var n = 0;
            foreach (var m in marks)
            {
                if (m.Zone == bpc.BodyPartColliderType &&
                    (m.LocalPos - localPos).sqrMagnitude <= r2)
                {
                    n++;
                }
            }

            return n;
        }

        private static void RecordArmorHit(ArmorComponent armor, BodyPartCollider bpc,
            Vector3 localPos)
        {
            if (!PlateClientConfig.ArmorLocalDegradation.Value)
            {
                return;
            }

            var marks = _armorHits.GetOrCreateValue(armor);
            if (marks.Count >= MaxHitMemory)
            {
                marks.RemoveAt(0);
            }

            marks.Add(new ArmorHitMark { Zone = bpc.BodyPartColliderType, LocalPos = localPos });
        }

        // --- Durability loss handoff (frame+armor context) ---
        //
        // Priced where the hit is decided (the penetration prefix knows v, the limit,
        // the material's failure class and what the plate absorbed — see
        // ArmorDamageCalculator), applied where vanilla writes durability (the
        // ApplyDamage postfix), so the write always overrides vanilla's own wear —
        // including with a loss of zero, which is what a sub-half-depth dent on steel
        // now costs.

        private static int _duraLossFrame = -1;
        private static readonly List<KeyValuePair<ArmorComponent, float>> _duraLoss =
            new List<KeyValuePair<ArmorComponent, float>>(4);

        private static void RecordDurabilityLoss(ArmorComponent armor, float loss)
        {
            if (_duraLossFrame != Time.frameCount)
            {
                _duraLoss.Clear();
                _duraLossFrame = Time.frameCount;
            }

            _duraLoss.Add(new KeyValuePair<ArmorComponent, float>(armor, loss));
        }

        private static bool TryConsumeDurabilityLoss(ArmorComponent armor, out float loss)
        {
            loss = 0f;
            if (_duraLossFrame != Time.frameCount)
            {
                return false;
            }

            for (var i = 0; i < _duraLoss.Count; i++)
            {
                if (ReferenceEquals(_duraLoss[i].Key, armor))
                {
                    loss = _duraLoss[i].Value;
                    _duraLoss.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Prefix on SetPenetrationStatus. With the physical armor model enabled — the
        /// U decision and projectile mutation (vanilla is always skipped); otherwise —
        /// the GOST fragment gate + vanilla.
        /// </summary>
        private static bool ArmorPenetrationPrefix(ArmorComponent __instance, Shot shot)
        {
            PatchStats.Hit(nameof(ArmorPenetrationPrefix));
            if (Off)
            {
                return true;
            }

            var armor = AmmoDataCache.Armor;
            if (PlateClientConfig.PhysDamageModel.Value && PlateClientConfig.PhysArmorModel.Value &&
                armor is { Enabled: true } && AmmoDataCache.Wound is { Enabled: true })
            {
                try
                {
                    // a panel this projectile was already decided against — in the
                    // collision of the plate in front of it (MODEL.md, Hitbox anatomy,
                    // rule 6): the engine is meeting the panel's own collider now, and
                    // there is nothing left to decide, block or price
                    if (ProjectileState.IsPanelPaid(shot, __instance.Item.Id.ToString()))
                    {
                        return false;
                    }

                    // a panel named on the flesh type the engine matched, met through a face
                    // of the torso that is not the one it protects (rule 7): the front panel
                    // of a round coming in over the shoulder from behind. It is not met; the
                    // panel of the face entered is decided below in its place
                    var flesh = shot.HittedBallisticCollider as BodyPartCollider;
                    if (flesh != null && !(flesh is ArmorPlateCollider) &&
                        __instance.ShotMatches(flesh.BodyPartColliderType, (EArmorPlateCollider)0))
                    {
                        var facing = FacingPanelType(flesh, shot._hit.point, out var differs);
                        if (differs &&
                            (facing == null || !__instance.ShotMatches(facing.Value, (EArmorPlateCollider)0)))
                        {
                            NotMet(__instance);
                            Overlay.HitFeed.PushHit(flesh.Player as Player,
                                $"  {__instance.Template.ArmorMaterial} cl.{__instance.ArmorClass} on " +
                                $"{flesh.BodyPartColliderType}: not on the face entered, not met");
                            DecideFacingPanels(flesh, facing, shot, armor);
                            return false;
                        }
                    }

                    var vanilla = PhysicalArmorDecision(__instance, shot, armor);
                    if (!vanilla && !shot.BlockedBy.HasValue &&
                        shot.HittedBallisticCollider is ArmorPlateCollider plate)
                    {
                        DecideFleshPanelsBehindPlate(plate, shot, armor);
                    }
                    else if (!vanilla && !shot.BlockedBy.HasValue && flesh != null &&
                             !(flesh is ArmorPlateCollider))
                    {
                        // the panels of the face entered that the engine does not iterate,
                        // because they are not named on the type it matched
                        var facing = FacingPanelType(flesh, shot._hit.point, out var differs);
                        if (differs)
                        {
                            DecideFacingPanels(flesh, facing, shot, armor);
                        }
                    }

                    return vanilla;
                }
                catch (Exception ex)
                {
                    LogError(nameof(PhysicalArmorDecision), ex);
                    return true;
                }
            }

            return FragmentArmorBlockPrefix(__instance, shot);
        }

        // --- The soft panel behind a pierced plate (MODEL.md, Hitbox anatomy, rule 6) ---
        //
        // The engine names a vest's panels one of two ways. A plate carrier's panel is
        // named on the plate slot itself and is iterated in the plate's own collision,
        // right after the plate: the decision above runs for it there, with the shot as
        // the plate left it, and nothing more is needed. A panel named on flesh types
        // (6B13, 6B43, Zhuk, Redut, IOTV...) is met by the engine one collision later,
        // on the flesh collider behind the plate — after the wound has been measured
        // here, and by a child that carries the post-armour state. So that panel is
        // decided here, in the plate's collision, against the flesh collider the ray
        // enters first, and the engine's own call for it on the next collision is
        // answered with "already paid" (ProjectileState.IsPanelPaid).

        private static int _fleshPanelsFrame = -1;
        private static Shot _fleshPanelsShot;
        private static int _paidPanelsFrame = -1;
        private static readonly List<ArmorComponent> _paidPanels = new List<ArmorComponent>(2);
        private static readonly List<ArmorComponent> _wornScratch = new List<ArmorComponent>(16);

        /// <summary>A soft panel this frame's plate hit decided, found by the item id the engine put in BlockedBy.</summary>
        private static ArmorComponent PaidPanelBlocking(DamageInfo damageInfo)
        {
            if (_paidPanelsFrame != Time.frameCount || !damageInfo.BlockedBy.HasValue)
            {
                return null;
            }

            var blockedBy = damageInfo.BlockedBy.Value.ToString();
            for (var i = 0; i < _paidPanels.Count; i++)
            {
                if (BabtHitContext.IsBlockingArmor(_paidPanels[i].Item.Id.ToString(), blockedBy))
                {
                    return _paidPanels[i];
                }
            }

            return null;
        }

        // --- The face of the torso entered (MODEL.md, Hitbox anatomy, rule 7) ---
        //
        // The engine applies the panel named on the collider type the round touched first,
        // and tells the back and the flanks from the front only by the thin skins laid on
        // the volume boxes. A round entering a volume box past its skins — over the
        // shoulder from behind, through the flank above the side skin, through the bottom —
        // is a front hit to it. Here the face entered decides (TorsoFacing): the panel
        // type is the skin of that face, as if the skins were complete.

        private static int _facingFrame = -1;
        private static BodyPartCollider _facingBpc;
        private static Vector3 _facingPoint;
        private static EBodyPartColliderType? _facingType;
        private static bool _facingDiffers;
        private static int _notMetFrame = -1;
        private static readonly List<ArmorComponent> _notMetPanels = new List<ArmorComponent>(2);
        private static int _facingPanelsFrame = -1;
        private static Shot _facingPanelsShot;

        /// <summary>
        /// The panel type the flesh entry at <paramref name="point"/> answers to: the
        /// collider's own type for skins, capsules and plates, the skin of the face entered
        /// for a volume box; null for a face no panel is named on.
        /// <paramref name="differs"/> says whether that is not the collider's own type.
        /// </summary>
        private static EBodyPartColliderType? FacingPanelType(BodyPartCollider bpc, Vector3 point,
            out bool differs)
        {
            differs = false;
            var own = bpc.BodyPartColliderType;
            if (bpc is ArmorPlateCollider || !TorsoFacing.IsVolumeBox(own))
            {
                return own;
            }

            if (_facingFrame == Time.frameCount && ReferenceEquals(_facingBpc, bpc) &&
                _facingPoint == point)
            {
                differs = _facingDiffers;
                return _facingType;
            }

            var victim = bpc.Player as Player;
            EBodyPartColliderType? type = own;
            if (Anatomy.TryDescribe(bpc.Collider, victim?.gameObject.transform, out var box) &&
                Anatomy.TryFrame(box, out var frame))
            {
                var fractions = Anatomy.FractionsWorld(box, point);
                var face = TorsoFacing.FaceOf(fractions);
                // what lies on that face is read off the rig: the flesh boxes around this
                // one, each seen from this box's own frame
                _neighbourScratch.Clear();
                var all = GetVictimColliders(victim);
                for (var i = 0; all != null && i < all.Length; i++)
                {
                    var other = all[i];
                    if (other == null || ReferenceEquals(other, bpc) || other is ArmorPlateCollider ||
                        !Anatomy.TryDescribe(other.Collider, victim?.gameObject.transform, out var otherBox) ||
                        !Anatomy.TryFrame(otherBox, out var otherFrame))
                    {
                        continue;
                    }
                    _neighbourScratch.Add(new TorsoFacing.Neighbour
                    {
                        Type = other.BodyPartColliderType,
                        Centre = Anatomy.CentreFractions(frame, otherFrame.Center),
                        Half = Anatomy.ExtentFractions(frame, otherFrame),
                    });
                }
                type = TorsoFacing.SkinOnFace(own, face, _neighbourScratch);
                if (type.HasValue)
                {
                    type = TorsoFacing.FlankFallback(type.Value, HasUpperFlankPanel(victim, face));
                }
                // every entry into a volume box, not only the ones the rule redirects: a
                // front hit that the rule left alone has to be checkable against the BOX
                // fractions too, and "named on it: none worn" is the one line that says a
                // panel that should have answered was not there to answer
                Overlay.HitFeed.PushHit(victim,
                    $"  face: {own} entered through its {face.ToString().ToLowerInvariant()} face" +
                    $" (w{fractions.x:+0.00;-0.00} d{fractions.z:+0.00;-0.00}) -> " +
                    (type.HasValue
                        ? $"panels of {type.Value}: {WornNamedOn(victim, type.Value)}"
                        : "no panel protects it"));
            }

            _facingFrame = Time.frameCount;
            _facingBpc = bpc;
            _facingPoint = point;
            _facingType = type;
            _facingDiffers = type != own;
            differs = _facingDiffers;
            return type;
        }

        private static readonly List<TorsoFacing.Neighbour> _neighbourScratch =
            new List<TorsoFacing.Neighbour>(32);

        /// <summary>Whether the victim wears anything named on the chest's own flank skin of that side.</summary>
        private static bool HasUpperFlankPanel(Player victim, TorsoFace face)
        {
            if (victim?.Inventory == null || (face != TorsoFace.Left && face != TorsoFace.Right))
            {
                return false;
            }

            var upper = face == TorsoFace.Left
                ? EBodyPartColliderType.LeftSideChestUp
                : EBodyPartColliderType.RightSideChestUp;
            _wornScratch.Clear();
            victim.Inventory.GetPutOnArmorsNonAlloc(_wornScratch);
            var found = false;
            for (var i = 0; i < _wornScratch.Count && !found; i++)
            {
                found = _wornScratch[i] != null &&
                        _wornScratch[i].ShotMatches(upper, (EArmorPlateCollider)0);
            }

            _wornScratch.Clear();
            return found;
        }

        private static void NotMet(ArmorComponent panel)
        {
            if (_notMetFrame != Time.frameCount)
            {
                _notMetPanels.Clear();
                _notMetFrame = Time.frameCount;
            }

            _notMetPanels.Add(panel);
        }

        /// <summary>A panel the engine iterated this frame that the round did not meet: not on the face entered.</summary>
        private static bool IsNotMet(ArmorComponent panel)
        {
            if (_notMetFrame != Time.frameCount)
            {
                return false;
            }

            for (var i = 0; i < _notMetPanels.Count; i++)
            {
                if (ReferenceEquals(_notMetPanels[i], panel))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Decides the panels of the face entered that the engine does not iterate in this
        /// collision — those named on the facing type and not on the type it matched — the
        /// way the panel behind a plate is decided: against this flesh collider at the
        /// entry, paid and worn here, once per collision.
        /// </summary>
        private static void DecideFacingPanels(BodyPartCollider flesh, EBodyPartColliderType? facing,
            Shot shot, AmmoDataCache.ArmorParams cfg)
        {
            if (facing == null ||
                (_facingPanelsFrame == Time.frameCount && ReferenceEquals(_facingPanelsShot, shot)))
            {
                return;
            }

            _facingPanelsFrame = Time.frameCount;
            _facingPanelsShot = shot;

            var victim = flesh.Player as Player;
            if (victim?.Inventory == null)
            {
                return;
            }

            var own = flesh.BodyPartColliderType;
            var worn = new List<ArmorComponent>(16);
            victim.Inventory.GetPutOnArmorsNonAlloc(worn);
            for (var i = 0; i < worn.Count && !shot.BlockedBy.HasValue; i++)
            {
                var panel = worn[i];
                if (panel == null || !panel.ShotMatches(facing.Value, (EArmorPlateCollider)0) ||
                    panel.ShotMatches(own, (EArmorPlateCollider)0) ||
                    ProjectileState.IsPanelPaid(shot, panel.Item.Id.ToString()))
                {
                    continue; // the engine's own loop has it, or it is already decided
                }

                Overlay.HitFeed.PushHit(victim,
                    $"  on the face entered: {panel.Template.ArmorMaterial} cl.{panel.ArmorClass} " +
                    $"named on {facing.Value}");

                if (PhysicalArmorDecision(panel, shot, cfg, flesh, shot._hit.point))
                {
                    continue; // malformed template: vanilla would roll, we have no price to pay
                }

                ProjectileState.MarkPanelPaid(shot, panel.Item.Id.ToString());
                if (_paidPanelsFrame != Time.frameCount)
                {
                    _paidPanels.Clear();
                    _paidPanelsFrame = Time.frameCount;
                }

                _paidPanels.Add(panel);
                var before = panel.Repairable.Durability;
                if (TryConsumeDurabilityLoss(panel, out var loss) && loss > 0f)
                {
                    panel.ApplyDurabilityDamage(loss, worn);
                }

                RememberSelfDecidedLoss(flesh, panel, before);
            }
        }

        // --- Durability of the panels the model decides itself, for the hit ledger ---
        //
        // The ledger's armour column is filled from the engine's ApplyDamage on each
        // component, inside Player.ApplyShot where HitMarkerDamage's scope is open. A
        // panel decided here — behind a plate, or on the face entered — never gets that
        // call, and the decision runs in SetShotStatus, before the scope opens. So its
        // loss is held for the frame and handed to the scope when ApplyShot opens it.

        private struct SelfDecidedLoss
        {
            public object Collider;
            public string Slot;
            public float Before;
            public float After;
        }

        private static int _selfLossFrame = -1;
        private static readonly List<SelfDecidedLoss> _selfLosses = new List<SelfDecidedLoss>(2);

        private static void RememberSelfDecidedLoss(BodyPartCollider hitCollider, ArmorComponent panel,
            float before)
        {
            if (_selfLossFrame != Time.frameCount)
            {
                _selfLosses.Clear();
                _selfLossFrame = Time.frameCount;
            }

            _selfLosses.Add(new SelfDecidedLoss
            {
                Collider = hitCollider,
                Slot = SlotOf(panel),
                Before = before,
                After = panel.Repairable.Durability,
            });
        }

        /// <summary>Hands this frame's self-decided losses on this collider to the open armour-loss scope.</summary>
        private static void FlushSelfDecidedLosses(object hitCollider)
        {
            if (_selfLossFrame != Time.frameCount)
            {
                return;
            }

            for (var i = 0; i < _selfLosses.Count; i++)
            {
                if (ReferenceEquals(_selfLosses[i].Collider, hitCollider))
                {
                    Overlay.HitMarkerDamage.RecordArmor(hitCollider, _selfLosses[i].Before,
                        _selfLosses[i].After, _selfLosses[i].Slot);
                }
            }
        }

        private static void DecideFleshPanelsBehindPlate(ArmorPlateCollider plate, Shot shot,
            AmmoDataCache.ArmorParams cfg)
        {
            // once per collision: the engine's loop calls the prefix for every component
            // the plate mask matches, and a carrier's own panel is one of them
            if (_fleshPanelsFrame == Time.frameCount && ReferenceEquals(_fleshPanelsShot, shot))
            {
                return;
            }

            _fleshPanelsFrame = Time.frameCount;
            _fleshPanelsShot = shot;

            var victim = plate.Player as Player;
            if (victim?.Inventory == null)
            {
                return;
            }

            var path = ResolvePath(plate, shot._hit.point, shot._currentVelocity,
                shot.BulletDiameterMilimeters);
            if (path.NoFlesh || path.Flesh == null || path.Flesh is ArmorPlateCollider)
            {
                return; // no flesh on this line, so nothing named on flesh either
            }

            // the panel type is the skin of the face the flesh is entered through (rule 7),
            // which behind a plate is nearly always the face the plate covers
            var facing = FacingPanelType(path.Flesh, path.Entry, out _);
            if (facing == null)
            {
                return; // a face no panel is named on
            }

            var fleshType = facing.Value;
            _wornScratch.Clear();
            victim.Inventory.GetPutOnArmorsNonAlloc(_wornScratch);
            for (var i = 0; i < _wornScratch.Count && !shot.BlockedBy.HasValue; i++)
            {
                var panel = _wornScratch[i];
                if (panel == null || !panel.ShotMatches(fleshType, (EArmorPlateCollider)0))
                {
                    continue; // the plate mask's own components are the engine's loop
                }

                Overlay.HitFeed.PushHit(victim,
                    $"  behind the plate: {panel.Template.ArmorMaterial} cl.{panel.ArmorClass} " +
                    $"on {fleshType}, {path.GapMm:0} mm in");

                // decided against the flesh surface the ray enters, where the panel
                // sits; the shot already carries what the plate left of it
                if (PhysicalArmorDecision(panel, shot, cfg, path.Flesh, path.Entry))
                {
                    continue; // malformed template: vanilla would roll, we have no price to pay
                }

                ProjectileState.MarkPanelPaid(shot, panel.Item.Id.ToString());
                if (_paidPanelsFrame != Time.frameCount)
                {
                    _paidPanels.Clear();
                    _paidPanelsFrame = Time.frameCount;
                }

                _paidPanels.Add(panel);

                // the engine will not call this panel's ApplyDamage in this collision —
                // it is not on the plate mask — so the price is written here, through
                // the same call vanilla uses, so the item refreshes
                var before = panel.Repairable.Durability;
                if (TryConsumeDurabilityLoss(panel, out var loss) && loss > 0f)
                {
                    panel.ApplyDurabilityDamage(loss, _wornScratch);
                }

                RememberSelfDecidedLoss(plate, panel, before);
            }

            _wornScratch.Clear();
        }

        /// <summary>
        /// Physical armor decision: U_hit = E/A_core versus U_limit = class·material·
        /// wear·(1/cos angle). Below the band — block (BABT); above — penetration with a
        /// price: E_cost, the jacket stripped off in the hole, and what is left eroded by
        /// the barrier (K_frag) and blunted by it (K_def).
        /// A weakened projectile enters the body — the wound model takes it from there.
        /// </summary>
        private static bool PhysicalArmorDecision(ArmorComponent armor, Shot shot,
            AmmoDataCache.ArmorParams cfg, BodyPartCollider surface = null,
            Vector3? point = null)
        {
            if (armor.Repairable.Durability <= 0f)
            {
                return false; // broken armor does not protect (like vanilla: no block)
            }

            var mass = shot.BulletMassGram;
            var dia = shot.BulletDiameterMilimeters;
            if (mass <= 0f || dia <= 0f)
            {
                return true; // malformed template — vanilla roll
            }

            var v = shot._currentVelocity.magnitude;
            var e = 0.5f * (mass / 1000f) * v * v;
            var x = EffectiveX(shot);
            RecordSimpleLayer(armor, e);

            // uneven grenade fragmentation: a large fragment (base/fuze) carries a
            // multiple of the energy with 1/N chance — the GOST-gate mechanic ported to the U threshold
            var eForU = e;
            var name = shot.Ammo?.Template?.Name ?? "";
            if (name.StartsWith("shrapnel", StringComparison.OrdinalIgnoreCase))
            {
                var share = (float)AmmoDataCache.GetLargeShare(shot.Ammo?.TemplateId);
                if (share < 0f)
                {
                    share = PlateClientConfig.LargeFragShare.Value;
                }

                if (UnityEngine.Random.value < share)
                {
                    eForU *= PlateClientConfig.LargeFragEnergyMult.Value;
                }
            }

            // The armour meets the hard core, not the calibre. A 5.6 mm carbide core in
            // a 7.85 mm bullet arrives at twice the energy density of the same energy
            // spread over the full jacket — that is where armour piercing comes from,
            // and it used to be imitated by a multiplier keyed off how soft the bullet was.
            AmmoDataCache.GetCore(shot.Ammo?.TemplateId, out var coreArea, out var coreMass);
            var hitArea = ArmorExit.ImpactArea(dia, coreArea, x, (float)cfg.ExpansionOnArmor);
            var uHit = eForU / hitArea;

            // threshold: class × material × slanted (oblique) thickness; wear joins
            // below, once this hit knows whether it found a damaged spot
            var prof = cfg.Profile(armor.Template.ArmorMaterial.ToString());
            var duraShare = armor.Repairable.TemplateDurability > 0
                ? Mathf.Clamp01(armor.Repairable.Durability /
                                armor.Repairable.TemplateDurability)
                : 1f;
            var dir = shot._currentVelocity.sqrMagnitude > 1e-6f
                ? shot._currentVelocity.normalized
                : Vector3.forward;

            // the raw one is kept for the log. Angle moves a limit harder than any
            // constant in the model — a 70° read costs a plate three times its
            // thickness — and reconstructing it afterwards from a v50 is guesswork, so
            // the hit line says what angle it was decided at and whether the floor,
            // rather than the geometry, is what set it
            var hasSurfaceNormal = shot.HitNormal.sqrMagnitude > NormalMagnitudeEpsilon;
            var rawCos = hasSurfaceNormal
                ? Mathf.Abs(Vector3.Dot(dir, shot.HitNormal.normalized))
                : 0f;
            var cos = Mathf.Max(rawCos, (float)cfg.AngleMinCos);
            var uLimit = (float)(cfg.ClassULimit(armor.ArmorClass) * prof.ULimitMult) / cos;

            // fibers (UHMWPE/aramid) get pushed apart by sharp-nosed projectiles — lower threshold for X<0.5
            if (prof.SharpVulnMult > 0)
            {
                uLimit *= 1f - (float)prof.SharpVulnMult * Mathf.Clamp01((0.5f - x) * 2f);
            }

            // Wear, probabilistic (3.4). Seen damage — this hit landed within the
            // damage radius of recorded previous hits — is answered by geometry.
            // Unseen damage (a worn item entering the raid, memory overflow) is
            // rolled: the chance of striking a damaged spot IS the missing
            // durability. The current hit is recorded below.
            // the surface the item sits on: the collider that was struck, or — for a
            // panel decided behind a plate — the flesh collider at the flesh entry, so
            // its wear spots are recorded where its own hits would find them
            var bpc = surface ?? shot.HittedBallisticCollider as BodyPartCollider;
            var hitPoint = point ?? shot._hit.point;
            var localPos = Vector3.zero;
            var hitsNearby = 0;
            if (bpc != null)
            {
                localPos = bpc.ColliderTransformCached != null
                    ? bpc.ColliderTransformCached.InverseTransformPoint(hitPoint)
                    : hitPoint;
                hitsNearby = HitsNearby(armor, bpc, localPos, prof);
            }

            // one draw per hit; both layers share it — it is one event, answered per
            // layer by that layer's own q and k
            var wearRoll = UnityEngine.Random.value;
            var wornFace = ArmorWear.WornFraction(hitsNearby, 1f - duraShare,
                (float)prof.SpotDamageQ, (float)prof.WearExponentK, wearRoll);
            uLimit *= wornFace;

            // --- Ballistic limit, where the item's construction is known ---
            //
            // A class threshold is a statement about a certificate; a ballistic limit is
            // a statement about a plate. Where the server resolved the item to a real
            // thickness and a real material, the question stops being "is this энергия
            // per mm² over the line" and becomes "is this faster than v_bl", and the
            // energy the plate takes stops being a tuned constant: it is whatever
            // ½m(v² − v_r²) comes to once Recht-Ipson has answered.
            var tuning = BallisticLimit.Tuning.Default;
            var limitCore = BallisticLimit.Driving(mass, dia, coreArea, coreMass,
                AmmoDataCache.GetCoreHardness(shot.Ammo?.TemplateId), tuning);

            // TemplateId, not Template: the latter is an ItemTemplate object whose
            // ToString is a type name, so it matched nothing and every plate in the game
            // fell back to its class threshold without saying so
            var haveGeometry = AmmoDataCache.TryBarrier(armor.Item.TemplateId.ToString(),
                out var barrier);
            var pristineBarrier = barrier;
            var backingWear = 1f;
            float ratio;
            float eCost;
            float v50 = 0f;
            float plugMassG = 0f;
            var coreFate = BallisticLimit.CoreFate.Rigid;
            if (haveGeometry)
            {
                // wear thins the plate rather than lowering a number — per LAYER: the
                // tile of a ceramic composite is rubble after a hit, the fibre panel
                // behind it wears like the fibre it is
                barrier.ThicknessMm *= wornFace;
                if (barrier.BackingMm > 0)
                {
                    var backProf = cfg.Profile(
                        AmmoDataCache.BackingMaterialOf(armor.Item.TemplateId.ToString()));
                    backingWear = ArmorWear.WornFraction(hitsNearby, 1f - duraShare,
                        (float)backProf.SpotDamageQ, (float)backProf.WearExponentK, wearRoll);
                    barrier.BackingMm *= backingWear;
                }

                v50 = (float)BallisticLimit.V50(barrier, limitCore, cos, v, tuning);
                coreFate = BallisticLimit.FateOf(barrier, limitCore, v, tuning);
                ratio = v50 > 0f ? v / v50 : 999f;
            }
            else
            {
                ratio = uHit / Mathf.Max(uLimit, 1e-3f);
            }

            // probabilistic band around the limit (the material is not uniform)
            var band = Mathf.Max((float)cfg.ThresholdBand, 0.001f);
            var pierceChance = Mathf.Clamp01((ratio - (1f - band)) / (2f * band));
            var pierce = pierceChance > 0f && UnityEngine.Random.value < pierceChance;

            float eOut;
            if (haveGeometry && v50 > 0f)
            {
                // Recht-Ipson: what is left after the plate, plug and all
                var plug = (float)BallisticLimit.PlugMassG(barrier, limitCore, cos, tuning);
                plugMassG = plug;
                // the same mass the limit was computed against — a tile and a fibre pack
                // meet the whole bullet, a metal plate meets the core
                var vr = (float)BallisticLimit.ResidualVelocity(v, v50,
                    (float)BallisticLimit.MassAgainst(barrier, limitCore), plug);
                eOut = 0.5f * (mass / 1000f) * vr * vr;
                eCost = Mathf.Max(e - eOut, 0f);
            }
            else
            {
                // energy price of penetration: work ∝ strength × hole area × thickness,
                // and the hole is the size of what makes it — a core punches a narrower
                // one and a bullet that flattened on the way in punches a wider one
                eCost = (float)prof.ECostMult * uLimit * hitArea;
                eOut = e - eCost;
            }

            // how the limit was arrived at, for the log: the angle it was read at, and
            // what the hardness argument between core and plate was worth. Those two
            // terms multiply, and between them they are most of the spread a raid shows
            // on one plate against one round
            var geometry = haveGeometry
                ? $"{barrier.ThicknessMm:0.0} mm, v {v:0}/{v50:0} m/s, " +
                  $"{Mathf.Acos(Mathf.Clamp01(rawCos)) * Mathf.Rad2Deg:0}°" +
                  (rawCos < cos ? " (at the floor)" : "") +
                  $", H x{BallisticLimit.HardnessFactor(barrier, limitCore, v, tuning):0.00}"
                : $"U {uHit:0.#}/{uLimit:0.#} J/mm², " +
                  $"{Mathf.Acos(Mathf.Clamp01(rawCos)) * Mathf.Rad2Deg:0}°" +
                  (rawCos < cos ? " (at the floor)" : "");

            if (!pierce || eOut < 1f)
            {
                AppendBabtResolvedContactSafely(armor, shot, mass, dia, v, x,
                    0f, 0f, 0f, 0f, hitArea, hasSurfaceNormal, rawCos, cos,
                    dir, localPos, bpc, hitsNearby, duraShare, wearRoll, wornFace,
                    backingWear, haveGeometry, pristineBarrier, barrier, v50, coreFate,
                    0f, e, 0f, penetrated: false);
                shot.BlockedBy = armor.Item.Id; // block (or lodged in the soft pack) -> BABT

                // what the stop cost the plate: nothing at all for a metal dent under
                // half depth, the spot but no durability for a fibre pack, the full
                // energy price for a ceramic — see ArmorDamageCalculator. A projectile
                // that died on the face digs shallower than a rigid punch, and the
                // fate is already this hit's own physics
                var wear = ArmorDamageCalculator.Assess(
                    haveGeometry ? barrier.Class : null,
                    haveGeometry ? barrier.FailureMode : null,
                    penetrated: false, v, v50, e, (float)prof.JPerDurability,
                    (float)cfg.WearDepthFraction, (float)cfg.FibreBlockWearFraction,
                    haveGeometry && BallisticLimit.FateOf(barrier, limitCore, v, tuning)
                        != BallisticLimit.CoreFate.Rigid);
                if (bpc != null && wear.RecordSpot)
                {
                    RecordArmorHit(armor, bpc, localPos); // a blocked hit damages the zone too
                }

                if (prof.JPerDurability > 0)
                {
                    RecordDurabilityLoss(armor, wear.DurabilityLoss);
                }
                // the victim comes from this shot's own collider rather than _shotCtx:
                // a stale frame there would put someone else's name on the line
                Overlay.HitFeed.PushHit(bpc?.Player as Player,
                    $"armor {armor.Template.ArmorMaterial} cl.{armor.ArmorClass} {ArmorTag(armor)}: " + geometry +
                    (wornFace < 1f ? $" (wear x{wornFace:0.00}, {hitsNearby} prior)" : "") + " -> block");
                return false;
            }

            // Only a barrier with a hole in it can strip a jacket off. Where the item's
            // construction is on file the barrier itself says whether it is a fibre pack;
            // where it is not, the material does.
            var stripsJacket = haveGeometry
                ? barrier.Class != BallisticLimit.Fibrous
                : !IsSoftPack(armor.Template.ArmorMaterial);

            var exit = ArmorExit.Compute(mass, dia, x, eOut, coreArea, coreMass,
                (float)prof.KFrag, (float)prof.KDef, stripsJacket);
            var mOut = exit.MassG;
            var dOut = exit.DiaMm;
            var vOut = exit.V;
            var xOut = exit.X;

            AppendBabtResolvedContactSafely(armor, shot, mass, dia, v, x,
                mOut, dOut, vOut, xOut, hitArea, hasSurfaceNormal, rawCos, cos,
                dir, localPos, bpc, hitsNearby, duraShare, wearRoll, wornFace,
                backingWear, haveGeometry, pristineBarrier, barrier, v50, coreFate,
                plugMassG, eCost, exit.JacketEnergyJ, penetrated: true);

            shot.BulletMassGram = mOut;
            shot.BulletDiameterMilimeters = dOut;
            shot._currentVelocity = dir * vOut;
            _xOvrFrame = Time.frameCount;
            _xOvrShot = shot;
            _xOvrValue = xOut;

            // the penetration work plus whatever the shed jacket was still carrying
            var wearPen = ArmorDamageCalculator.Assess(
                haveGeometry ? barrier.Class : null,
                haveGeometry ? barrier.FailureMode : null,
                penetrated: true, v, v50, eCost + exit.JacketEnergyJ,
                (float)prof.JPerDurability,
                (float)cfg.WearDepthFraction, (float)cfg.FibreBlockWearFraction,
                haveGeometry && BallisticLimit.FateOf(barrier, limitCore, v, tuning)
                    != BallisticLimit.CoreFate.Rigid);
            if (bpc != null && wearPen.RecordSpot)
            {
                RecordArmorHit(armor, bpc, localPos); // a hole weakens the zone
            }

            if (prof.JPerDurability > 0)
            {
                RecordDurabilityLoss(armor, wearPen.DurabilityLoss);
            }

            Overlay.HitFeed.PushHit(bpc?.Player as Player,
                $"armor {armor.Template.ArmorMaterial} cl.{armor.ArmorClass} {ArmorTag(armor)}: " + geometry +
                (wornFace < 1f ? $" (wear x{wornFace:0.00}, {hitsNearby} prior)" : "") +
                $" -> pierce, -{eCost:0} J, v {v:0}->{vOut:0}, X {x:0.00}->{xOut:0.00}" +
                (mOut < mass * 0.995f
                    ? $", core {mass:0.0}->{mOut:0.0} g / {dia:0.0}->{dOut:0.0} mm"
                    : ""));
            return false; // vanilla does not roll
        }

        private static void PatchApplyShotScopeSafe(Harmony harmony)
        {
            var target = PatchTargets.Player_ApplyShot;
            if (target == null)
            {
                PatchStats.MarkFailed(null, nameof(ApplyShotBabtFinalizer),
                    "target not resolved");
                Plugin.Log.LogError("[PLATE] Ballistics: Player.ApplyShot not resolved, " +
                                    "transferred BABT disabled");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(BallisticsPatches),
                        nameof(ApplyShotBabtPrefix)),
                    finalizer: new HarmonyMethod(typeof(BallisticsPatches),
                        nameof(ApplyShotBabtFinalizer)));
                PatchStats.Track(harmony, target, nameof(ApplyShotBabtFinalizer));
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, nameof(ApplyShotBabtFinalizer), ex.ToString());
                Plugin.Log.LogError($"[PLATE] Ballistics: failed to patch ApplyShot scope: {ex.Message}");
            }
        }

        /// <summary>
        /// Records one completed physical armor decision without allowing BABT capture
        /// to change penetration, projectile mutation or durability. Inputs are the
        /// state entering this exact ArmorComponent; outputs are the actual primary
        /// state which the next component receives.
        /// </summary>
        private static void AppendBabtResolvedContactSafely(ArmorComponent armor, Shot shot,
            float massInG, float diameterInMm, float speedInMps, float expansivenessIn,
            float massOutG, float diameterOutMm, float speedOutMps, float expansivenessOut,
            float nominalImpactAreaMm2, bool hasSurfaceNormal, float rawNormalCosine,
            float effectiveNormalCosine, Vector3 projectileDirection,
            Vector3 localPosition, BodyPartCollider hitBodyCollider,
            int hitsNearby, float durabilityFraction, float wearRoll, float faceWear,
            float backingWear, bool hasBarrier, BallisticLimit.Barrier pristineBarrier,
            BallisticLimit.Barrier wornBarrier, float ballisticLimitVelocityMps,
            BallisticLimit.CoreFate coreFate, float estimatedPlugMassG,
            float existingBarrierWorkJ, float embeddedProjectileEnergyJ, bool penetrated)
        {
            try
            {
                var mode = PlateClientConfig.BabtMode?.Value ?? BabtRuntimeMode.Extended;
                if (!PlateClientConfig.BabtEnabled.Value || mode == BabtRuntimeMode.Simple ||
                    armor?.Item == null || shot == null)
                {
                    return;
                }

                var readiness = hasSurfaceNormal
                    ? BabtModel.Readiness.Provisional
                    : BabtModel.Readiness.Unsupported;
                var incoming = new BabtTransferModel.ProjectileState
                {
                    MassKg = massInG / GramsPerKilogram,
                    SpeedMps = speedInMps,
                    NormalVelocityMps = speedInMps * rawNormalCosine,
                    Provenance = "Shot state immediately before this ArmorComponent decision",
                    Readiness = readiness,
                };
                var outgoing = new BabtTransferModel.ProjectileState
                {
                    MassKg = penetrated ? massOutG / GramsPerKilogram : 0.0,
                    SpeedMps = penetrated ? speedOutMps : 0.0,
                    NormalVelocityMps = penetrated ? speedOutMps * rawNormalCosine : 0.0,
                    Provenance = penetrated
                        ? "ArmorExit primary state passed to the next ArmorComponent"
                        : "Primary projectile stopped in this ArmorComponent",
                    Readiness = readiness,
                };

                var secondaries = new BabtTransferModel.OutgoingBody[0];
                if (penetrated && hasBarrier && estimatedPlugMassG > 0f)
                {
                    // Recht-Ipson solved a metal plug travelling with the primary. The
                    // runtime has no independent fragment direction, so the shared
                    // forward velocity is an explicit engineering estimate.
                    secondaries = new[]
                    {
                        new BabtTransferModel.OutgoingBody
                        {
                            Name = string.Equals(wornBarrier.Class, BallisticLimit.Brittle,
                                StringComparison.Ordinal)
                                ? "estimated co-moving brittle rubble"
                                : "estimated co-moving plug",
                            MassKg = estimatedPlugMassG / GramsPerKilogram,
                            SpeedMps = speedOutMps,
                            NormalVelocityMps = speedOutMps * rawNormalCosine,
                            Provenance = "BallisticLimit.PlugMassG at ArmorExit primary velocity; " +
                                         "direction assumed collinear",
                            Readiness = BabtModel.Readiness.Provisional,
                        },
                    };
                }

                var outcome = penetrated
                    ? BabtTransferModel.Outcome.Pierce
                    : BabtTransferModel.Outcome.Stop;
                var impact = new BabtTransferModel.ResolvedImpact
                {
                    LayerId = armor.Item.Id + ":" + armor.Item.TemplateId,
                    Outcome = outcome,
                    Incoming = incoming,
                    OutgoingPrimary = outgoing,
                    OutgoingSecondaries = secondaries,
                    ExistingBarrierWorkJ = Math.Max(0.0, existingBarrierWorkJ),
                    EmbeddedProjectileEnergyJ = Math.Max(0.0, embeddedProjectileEnergyJ),
                    FaceWearFraction = Mathf.Clamp01(faceWear),
                    BackingWearFraction = Mathf.Clamp01(backingWear),
                    Provenance = "PLATE PhysicalArmorDecision resolved pre/post state; " +
                                 "nominal impact area is a ballistic contact estimate, not a measured footprint",
                    Readiness = readiness,
                };

                var incomingEnergy = 0.5 * incoming.MassKg * incoming.SpeedMps *
                                     incoming.SpeedMps;
                var outgoingPrimaryEnergy = 0.5 * outgoing.MassKg * outgoing.SpeedMps *
                                            outgoing.SpeedMps;
                var outgoingSecondaryEnergy = 0.0;
                for (var i = 0; i < secondaries.Length; i++)
                {
                    outgoingSecondaryEnergy += 0.5 * secondaries[i].MassKg *
                                               secondaries[i].SpeedMps *
                                               secondaries[i].SpeedMps;
                }

                BabtHitContext.AppendResolved(shot, new BabtHitContext.ArmorContactResult
                {
                    Armor = armor,
                    ArmorItemId = armor.Item.Id.ToString(),
                    ArmorTemplateId = armor.Item.TemplateId.ToString(),
                    AmmoTemplateId = shot.Ammo?.TemplateId,
                    Material = armor.Template.ArmorMaterial.ToString(),
                    ArmorClass = armor.ArmorClass,
                    BluntThroughput = armor.BluntThroughput,
                    ShotIdentity = Overlay.HitFeed.ShotId(shot),
                    IncomingDiameterM = diameterInMm / MillimetresPerMetre,
                    IncomingExpansiveness = expansivenessIn,
                    IncomingDirectionX = projectileDirection.x,
                    IncomingDirectionY = projectileDirection.y,
                    IncomingDirectionZ = projectileDirection.z,
                    OutgoingDiameterM = diameterOutMm / MillimetresPerMetre,
                    OutgoingExpansiveness = expansivenessOut,
                    OutgoingDirectionX = penetrated ? projectileDirection.x : 0.0,
                    OutgoingDirectionY = penetrated ? projectileDirection.y : 0.0,
                    OutgoingDirectionZ = penetrated ? projectileDirection.z : 0.0,
                    NominalImpactAreaM2 = nominalImpactAreaMm2 /
                                          (MillimetresPerMetre * MillimetresPerMetre),
                    ProjectileEnergyLossJ = Math.Max(0.0,
                        incomingEnergy - outgoingPrimaryEnergy),
                    ExplicitOutgoingSecondaryEnergyJ = outgoingSecondaryEnergy,
                    RawNormalCosine = rawNormalCosine,
                    EffectiveNormalCosine = effectiveNormalCosine,
                    HasSurfaceNormal = hasSurfaceNormal,
                    LocalX = localPosition.x,
                    LocalY = localPosition.y,
                    LocalZ = localPosition.z,
                    LocalCoordinateSpace = hitBodyCollider != null
                        ? "BodyPartCollider local coordinates; plate frame unavailable"
                        : "world hit coordinates; BodyPartCollider transform unavailable",
                    HitBodyCollider = hitBodyCollider,
                    HitsNearby = hitsNearby,
                    DurabilityFraction = durabilityFraction,
                    WearRoll = wearRoll,
                    HasBarrier = hasBarrier,
                    PristineBarrier = pristineBarrier,
                    WornBarrier = wornBarrier,
                    BallisticLimitVelocityMps = ballisticLimitVelocityMps,
                    CoreFate = coreFate,
                    EstimatedPlugMassKg = estimatedPlugMassG / GramsPerKilogram,
                    Impact = impact,
                    Provenance = "projectile state, surface normal, local hit and wear from the live Shot; " +
                                 "Barrier and V50 from the existing armor reference path",
                });
            }
            catch
            {
                // Mechanical capture must never alter the established armor decision.
            }
        }

        /// <summary>
        /// A pack of woven fibre rather than a rigid element — no hole, so nothing for a
        /// jacket to shear against. Used only where the item's construction is not on
        /// file; where it is, the barrier carries its own class.
        /// </summary>
        private static bool IsSoftPack(EArmorMaterial material)
        {
            return material == EArmorMaterial.Aramid || material == EArmorMaterial.UHMWPE;
        }

        // --- Fragments do not penetrate class 1+ armor (IRL: soft armor is anti-fragment armor) ---

        /// <summary>
        /// Prefix on the penetration roll for fragments (shrapnel* templates, including
        /// clones from GrenadePhysics): calibrated against GOST armor classes. If the
        /// fragment's energy AT IMPACT is below the class threshold (BR1 = 400 J = the
        /// 5.9 g @ 335 m/s test bullet +20% for shape, each class above is x1.45) — a
        /// forced block (BlockedBy, as the game itself does). Above the threshold — an
        /// honest vanilla roll: a large fragment near the epicenter can pierce BR1.
        /// The shrapnel BC of 0.013 bleeds the energy below the threshold by ~5 m —
        /// matching the GOST tests.
        /// </summary>
        private static bool FragmentArmorBlockPrefix(ArmorComponent __instance, Shot shot)
        {
            if (Off || !PlateClientConfig.FragmentsStoppedByArmor.Value)
            {
                return true;
            }

            try
            {
                // class 0 is the anti-fragment tier since the Br realignment — stopping
                // fragments is the one thing it does, so only broken armor stands aside
                if (__instance.Repairable.Durability <= 0f)
                {
                    return true; // broken armor does not stop a fragment
                }

                var name = shot?.Ammo?.Template?.Name ?? "";
                if (!name.StartsWith("shrapnel", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // impact energy: template mass, current speed (BC has already eaten the distance)
                var energyJ = 0.5f * (shot.BulletMassGram / 1000f) * shot._currentVelocity.sqrMagnitude;

                // uneven fragmentation: one base/fuze per FragmentsCount grenade
                // fragments (LargeShare from the server, 1/N) — only a large piece with
                // a multiple of the energy can step over the GOST threshold
                var share = (float)Ballistics.AmmoDataCache.GetLargeShare(shot.Ammo?.TemplateId);
                if (share < 0f)
                {
                    share = PlateClientConfig.LargeFragShare.Value; // the server did not report the share
                }

                if (UnityEngine.Random.value < share)
                {
                    energyJ *= PlateClientConfig.LargeFragEnergyMult.Value;
                }

                // the base threshold sits on class 0 — the tier whose whole job is
                // fragments — and each Br class above raises it by the factor
                var threshold = PlateClientConfig.FragBlockEnergyJ.Value *
                                Mathf.Pow(PlateClientConfig.FragBlockClassFactor.Value,
                                    __instance.ArmorClass);
                if (energyJ >= threshold)
                {
                    return true; // large energetic fragment — honest roll
                }

                shot.BlockedBy = __instance.Item.Id;
                return false;
            }
            catch (Exception ex)
            {
                LogError(nameof(FragmentArmorBlockPrefix), ex);
                return true;
            }
        }

        // --- 2. Damage mitigation on armor penetration (and removing the plate+overpen zeroing) ---

        private struct ArmorCallState
        {
            public float Damage;
            public float Durability;
        }

        private static void ArmorMitigationPrefix(ArmorComponent __instance,
            ref DamageInfo damageInfo, out ArmorCallState __state)
        {
            __state = new ArmorCallState
            {
                Damage = damageInfo.Damage,
                Durability = __instance.Repairable.Durability,
            };
        }

        private static void ArmorMitigationPostfix(ArmorComponent __instance,
            ref DamageInfo damageInfo, ArmorCallState __state)
        {
            PatchStats.Hit(nameof(ArmorMitigationPostfix));
            var dt = damageInfo.DamageType;
            if (Off || (dt != EDamageType.Bullet && dt != EDamageType.GrenadeFragment &&
                        dt != EDamageType.Landmine))
            {
                return;
            }

            try
            {
                // a panel this projectile paid in the plate's collision (rule 6): its
                // durability was written there and its decision is made; this call is
                // the engine meeting the panel's own collider, and vanilla's wear and
                // mitigation here are both undone — the hit itself is a continuation
                if (_shotCtx.Frame == Time.frameCount && _shotCtx.Shot != null &&
                    ProjectileState.IsPanelPaid(_shotCtx.Shot, __instance.Item.Id.ToString()))
                {
                    __instance.Repairable.Durability = __state.Durability;
                    damageInfo.Damage = __state.Damage;
                    return;
                }

                // a panel the round did not meet — named on the type the engine matched, but
                // not on the face of the torso entered (rule 7): vanilla's wear and
                // mitigation here are undone the same way
                if (IsNotMet(__instance))
                {
                    __instance.Repairable.Durability = __state.Durability;
                    damageInfo.Damage = __state.Damage;
                    return;
                }

                // physical armor: the loss was priced at the penetration decision
                // (ArmorDamageCalculator), this write applies it over vanilla's —
                // a zero restores the pre-hit durability, which is what a metal
                // plate dented under half depth is owed. Fallback — vanilla loss
                // with material multipliers.
                var armorData = AmmoDataCache.Armor;
                if (PlateClientConfig.PhysDamageModel.Value &&
                    PlateClientConfig.PhysArmorModel.Value &&
                    armorData is { Enabled: true } &&
                    TryConsumeDurabilityLoss(__instance, out var duraLoss))
                {
                    __instance.Repairable.Durability = Mathf.Max(0f,
                        __state.Durability - duraLoss);
                }
                else
                {
                    // wear per material: "gong" steel is not worn down by non-penetrating
                    // bullets, ceramics crumble from any hit
                    AdjustDurability(__instance, __state.Durability, damageInfo.BlockedBy.HasValue);
                }

                if (damageInfo.BlockedBy.HasValue)
                {
                    // Only the component which actually stopped the projectile owns the
                    // blunt response. Transfer mode waits until the complete armor
                    // traversal has been evaluated; legacy/diagnostic keep the previous
                    // stopped-round injury here.
                    if (BabtHitContext.IsBlockingArmor(__instance.Item.Id.ToString(),
                            damageInfo.BlockedBy.Value.ToString()))
                    {
                        if (PlateClientConfig.BabtMode?.Value != BabtRuntimeMode.Extended)
                        {
                            ApplyBabt(__instance, ref damageInfo);
                        }
                    }
                    else if (PlateClientConfig.BabtMode?.Value != BabtRuntimeMode.Extended &&
                             PaidPanelBlocking(damageInfo) is { } panel)
                    {
                        // the round went through this plate and stopped in the panel
                        // behind it, decided in this same collision (rule 6). The engine
                        // never calls that panel's ApplyDamage — it is not on the plate
                        // mask — so the blunt response it owns is delivered from the
                        // plate's call, the only one the engine makes
                        ApplyBabt(panel, ref damageInfo);
                    }
                    return;
                }

                if (PlateClientConfig.PhysDamageModel.Value && PlateClientConfig.PhysArmorModel.Value &&
                    AmmoDataCache.Armor is { Enabled: true } && AmmoDataCache.Wound is { Enabled: true })
                {
                    // The armor already took its price in energy/mass/deformation at the
                    // penetration decision — W in DamageInfo was computed from the
                    // weakened projectile, no multiplier needed. But the vanilla original
                    // has just run, and on a penetrated hit it does not leave Damage
                    // alone: a hit on an armor-plate collider is zeroed outright (vanilla
                    // expects the flesh collider behind the plate to deal the damage on
                    // the next collision — our model has already priced that flesh into
                    // this very W, and the child's hit on it is a continuation that
                    // deposits nothing, rule 5), and a penetrated soft panel is scaled by
                    // the resistance CF. Either write destroys the wound — put it back.
                    // Deflections keep vanilla's halving: a ricochet is not a penetration
                    // and its wound is not this branch's to restore.
                    if (!damageInfo.DeflectedBy.HasValue &&
                        !Mathf.Approximately(damageInfo.Damage, __state.Damage))
                    {
                        var victim = _shotCtx.Frame == Time.frameCount ? _shotCtx.Victim : null;
                        Overlay.HitFeed.PushHit(victim,
                            $"  dmg restored {damageInfo.Damage:0.#} -> {__state.Damage:0.#} " +
                            "(vanilla zeroes pierced plate hits, scales soft pen by CF)");
                        damageInfo.Damage = __state.Damage;
                    }

                    return;
                }

                var duraShare = __instance.Repairable.TemplateDurability > 0
                    ? Mathf.Clamp01(__instance.Repairable.Durability /
                                    __instance.Repairable.TemplateDurability)
                    : 1f;
                var resist = __instance.ArmorClass * PlateClientConfig.ArmorResistPerClass.Value *
                             (PlateClientConfig.ArmorDurabilityFloor.Value +
                              (1f - PlateClientConfig.ArmorDurabilityFloor.Value) * duraShare);
                var pen = Mathf.Max((float)damageInfo.PenetrationPower, 1f);
                var k = PlateClientConfig.ArmorMitigationK.Value;
                var m = k <= 0f
                    ? 1f
                    : Mathf.Clamp(pen / (pen + k * resist),
                        PlateClientConfig.ArmorMitigationMin.Value, 1f);

                // __state.Damage is the pre-armor damage: this overwrites both the
                // vanilla "no mitigation" and the buggy zeroing on overpenetration
                damageInfo.Damage = __state.Damage * m;
            }
            catch (Exception ex)
            {
                LogError(nameof(ArmorMitigationPostfix), ex);
            }
        }

        /// <summary>Durability wear recalculation per material: loss_new = loss_vanilla * mult(material, outcome).</summary>
        private static void AdjustDurability(ArmorComponent armor, float durabilityBefore, bool blocked)
        {
            if (!PlateClientConfig.Materials.TryGetValue(armor.Template.ArmorMaterial, out var profile))
            {
                return;
            }

            var mult = blocked ? profile.DuraBlockMult.Value : profile.DuraPenMult.Value;
            if (Mathf.Approximately(mult, 1f))
            {
                return;
            }

            var loss = durabilityBefore - armor.Repairable.Durability;
            if (loss <= 0f)
            {
                return;
            }

            armor.Repairable.Durability = Mathf.Clamp(
                durabilityBefore - loss * mult, 0f, armor.Repairable.MaxDurability);
        }

        // --- Behind-armor mechanical transfer and injury delivery ---

        /// <summary>
        /// All ArmorComponent.ApplyDamage calls and their restore postfixes have
        /// completed. Resolve the ordered construction now, but defer the health write
        /// until ApplyDamageInfo so ApplyShot's absorbed-damage accounting remains based
        /// on the projectile wound alone.
        /// </summary>
        private static void ProceedDamageThroughArmorPostfix(Player __instance,
            ref DamageInfo damageInfo, EBodyPartColliderType colliderType,
            EArmorPlateCollider armorPlateCollider, bool damageInfoIsLocal,
            List<ArmorComponent> __result)
        {
            PatchStats.Hit(nameof(ProceedDamageThroughArmorPostfix));
            var mode = PlateClientConfig.BabtMode?.Value ?? BabtRuntimeMode.Extended;
            if (Off || !PlateClientConfig.BabtEnabled.Value || mode == BabtRuntimeMode.Simple)
            {
                return;
            }

            PendingBabtDelivery pending = null;
            BabtHitContext.ArmorContactResult[] contacts = null;
            try
            {
                if (!damageInfoIsLocal || !damageInfo.IsForwardHit ||
                    !TryPrepareBabtDelivery(ref damageInfo, out pending, out contacts))
                {
                    if (mode == BabtRuntimeMode.Extended && damageInfo.BlockedBy.HasValue)
                    {
                        SafeBabtLog(__instance,
                            "BABT Transfer kept the established armor damage because no exact " +
                            "shot-scoped contact ledger reached the aggregate boundary");
                    }
                    return;
                }

                if (!TryEvaluateBabt(__instance, colliderType, armorPlateCollider,
                        contacts, damageInfo, out var injury, out var diagnostic))
                {
                    // The mechanical path is the only path. What it cannot compute is
                    // zero blunt injury with a reason in the journal and a count in the
                    // raid summary — not an estimate from a throughput coefficient, which
                    // stood two orders of magnitude above the mechanics it replaced
                    pending.Injury = RefusedBabt(contacts, diagnostic);
                    CountBabtRefusal(diagnostic);
                    SafeBabtLog(__instance,
                        $"BABT mechanical {mode} refused: {OneLine(diagnostic)}; zero BABT delivered");
                    SafeBabtLog(__instance, BabtContactAudit(contacts));
                    return;
                }

                pending.Injury = injury;
                SafeBabtLog(__instance,
                    $"BABT mechanical {mode} shot={injury.ShotIdentity} {injury.Outcome} " +
                    $"contacts={contacts.Length} Wbody={injury.BodyWorkJ:0.###}J " +
                    $"A={injury.ContactAreaM2:0.######}m2 bc={injury.BluntCriterion:0.###} " +
                    $"babt={injury.DamageHp:0.###}HP; {injury.Snapshot}; " +
                    $"source={OneLine(injury.Provenance)}" +
                    "; queued for the single health delivery");
                SafeBabtLog(__instance, BabtContactAudit(contacts));
            }
            catch (Exception ex)
            {
                // an exception is a refusal with a worse reason: the same zero
                if (pending != null)
                {
                    pending.Injury = RefusedBabt(contacts, "exception: " + ex.Message);
                }

                CountBabtRefusal("exception: " + ex.GetType().Name);
                SafeBabtLog(__instance,
                    $"BABT mechanical {mode} failed: {OneLine(ex.Message)}; zero BABT delivered");
            }
        }

        /// <summary>
        /// Zero blunt injury, delivered: a stop keeps its wound at nothing (the vanilla
        /// blunt it would otherwise fall back to is the throughput tax this model
        /// replaces), a pierce keeps its residual wound with nothing added.
        /// </summary>
        private static PendingBabtInjury RefusedBabt(
            BabtHitContext.ArmorContactResult[] contacts, string diagnostic)
        {
            var any = contacts != null && contacts.Length > 0;
            var stopped = any && contacts[contacts.Length - 1].Impact?.Outcome ==
                          BabtTransferModel.Outcome.Stop;
            return new PendingBabtInjury
            {
                Applies = true,
                HasLoad = false,
                ReplacesProjectileWound = stopped,
                DamageHp = 0f,
                BodyWorkJ = 0,
                ContactAreaM2 = 0,
                BluntCriterion = 0,
                Severity = 0,
                ShotIdentity = any ? contacts[0].ShotIdentity : "",
                Outcome = stopped ? "stop/refused" : "pierce/refused",
                Snapshot = "no mechanical response",
                Provenance = diagnostic ?? "",
            };
        }

        // --- Refusals per raid, by reason: a zero has to be visible, not silent ---

        private static readonly Dictionary<string, int> _babtRefusals =
            new Dictionary<string, int>(StringComparer.Ordinal);

        private static void CountBabtRefusal(string diagnostic)
        {
            var key = string.IsNullOrWhiteSpace(diagnostic) ? "unspecified" : diagnostic;
            var cut = key.IndexOf(';');
            if (cut > 0)
            {
                key = key.Substring(0, cut);
            }

            key = key.Trim();
            if (key.Length > 90)
            {
                key = key.Substring(0, 90);
            }

            _babtRefusals.TryGetValue(key, out var n);
            _babtRefusals[key] = n + 1;
        }

        public static IEnumerable<string> BabtRefusalReport()
        {
            var total = 0;
            foreach (var pair in _babtRefusals)
            {
                total += pair.Value;
            }

            var reasons = new List<string>(_babtRefusals.Count);
            foreach (var pair in _babtRefusals)
            {
                reasons.Add($"{pair.Key}: {pair.Value}");
            }

            reasons.Sort(StringComparer.Ordinal);
            yield return $"-- BABT refused: {total}" +
                         (reasons.Count > 0 ? " (" + string.Join("; ", reasons) + ")" : "");
        }

        public static void ResetBabtRefusalTally()
        {
            _babtRefusals.Clear();
        }

        private static bool TryEvaluateBabt(Player victim,
            EBodyPartColliderType colliderType, EArmorPlateCollider armorPlateCollider,
            BabtHitContext.ArmorContactResult[] contacts, DamageInfo damageInfo,
            out PendingBabtInjury injury, out string diagnostic)
        {
            injury = null;
            if (!TryResolveBabtAssembly(victim, colliderType, armorPlateCollider,
                    contacts, out var rootTemplateId, out var rootDamage,
                    out var supports, out diagnostic))
            {
                return false;
            }

            // where on the plate, what is behind it, through what (MODEL.md, BABT: the
            // impact spot). Resolved before the coupling so the modal factor is the
            // spot's, and before the body so the body is the one behind the spot
            var spot = ResolveImpactSpot(contacts[0], damageInfo, victim, supports);
            if (spot.Coupling <= 0f)
            {
                // the bulge pushes air: the lower edge of a back plate below the pelvis,
                // a side plate past the flank. Nothing to work on — a complete answer,
                // not a refusal
                var stoppedShort = contacts[contacts.Length - 1].Impact?.Outcome ==
                                   BabtTransferModel.Outcome.Stop;
                injury = new PendingBabtInjury
                {
                    Applies = true,
                    HasLoad = false,
                    ReplacesProjectileWound = stoppedShort,
                    DamageHp = 0f,
                    ShotIdentity = contacts[0].ShotIdentity,
                    Outcome = stoppedShort ? "stop/no body behind the spot" : "pierce/no body behind the spot",
                    Snapshot = spot.Note,
                    Provenance = "no flesh along the plate normal at the impact footprint; the impulse goes into the plate's own motion",
                };
                diagnostic = "complete: no body behind the impact spot";
                return true;
            }

            // a panel met from inside: the round has crossed the part behind the spot and
            // leaves the body through the panel, which it pushes away from the body. The
            // panel pays its durability (the engine's decision stands); it loads nothing.
            // A complete answer, not a refusal (Hitbox anatomy, rule 5)
            var shot = _shotCtx.Frame == Time.frameCount && ReferenceEquals(_shotCtx.Victim, victim)
                ? _shotCtx.Shot
                : null;
            if (spot.HasPart && shot != null &&
                ProjectileState.IsContinuationOf(shot, victim.ProfileId, (int)spot.Part))
            {
                var stoppedInside = contacts[contacts.Length - 1].Impact?.Outcome ==
                                    BabtTransferModel.Outcome.Stop;
                injury = new PendingBabtInjury
                {
                    Applies = true,
                    HasLoad = false,
                    ReplacesProjectileWound = stoppedInside,
                    DamageHp = 0f,
                    ShotIdentity = contacts[0].ShotIdentity,
                    Outcome = stoppedInside ? "stop/struck from inside" : "pierce/struck from inside",
                    Snapshot = spot.Note + $" leaving {spot.Part}",
                    Provenance = "the panel was met by a round leaving the part behind it; it recedes from the body and loads nothing",
                };
                diagnostic = "complete: panel struck from inside the body";
                return true;
            }

            // the bulge zone on the panel's rear is the local zone of the reduction; the
            // body-contact area is κ of it, but the zone moves whether or not flesh is
            // behind. A woven package's cone widens with depth at the pad spread angle
            var bulgeZoneM2 = Mathf.PI * spot.FootprintRadiusM * spot.FootprintRadiusM;
            var coneSpread = Mathf.Tan(PlateClientConfig.BabtPadSpreadDeg.Value * Mathf.Deg2Rad);
            // a woven package's cone starts at the round itself, not at a plate's bulge
            var roundRadius = contacts[0].IncomingDiameterM / 2.0;
            var roundFootprintM2 = Math.PI * roundRadius * roundRadius;
            if (!AmmoDataCache.TryResolveBabtCoupling(rootTemplateId, supports,
                    rootDamage, bulgeZoneM2, coneSpread, roundFootprintM2,
                    out var coupling, out var couplingDiagnostic))
            {
                diagnostic = "construction/coupling: " + couplingDiagnostic;
                return false;
            }

            var impacts = new BabtTransferModel.ResolvedImpact[contacts.Length];
            for (var i = 0; i < contacts.Length; i++)
            {
                if (!contacts[i].HasSurfaceNormal || !contacts[i].HasBarrier)
                {
                    diagnostic = $"contact {i} lacks a surface normal or resolved Barrier";
                    return false;
                }
                impacts[i] = contacts[i].Impact;
            }

            // the modal factor is the retained shape's value at the hit, not a centre
            coupling.ImpactModeFactor = spot.Phi;
            coupling.Provenance += $"; impact mode factor {spot.Phi:0.###} at u={spot.U:0.##} v={spot.V:0.##}";

            var transfer = BabtTransferModel.EvaluateAggregate(impacts, coupling);
            if (!transfer.IsValid || transfer.Status != BabtTransferModel.EvaluationStatus.Complete ||
                transfer.Readiness < BabtModel.Readiness.Provisional)
            {
                diagnostic = $"transfer {transfer.Status}: {transfer.Reason}";
                return false;
            }

            // the body is whatever the bulge meets along the plate's normal, not the
            // part the plate collider is filed under: a back plate over the pelvis
            // loads the abdomen
            var region = spot.Region ?? BabtBodyRegion(colliderType);
            if (region != "Thorax" && region != "Abdomen")
            {
                diagnostic = $"no regional transferred-BABT body profile is applied to {region}";
                return false;
            }

            var construction = coupling.PostImpactConstruction;
            var contactArea = spot.AreaM2;
            var thorax = region == "Thorax";

            // the body follows the width of the load (MODEL.md, BABT: two bodies). A plate
            // pushes with its whole face: the pendulum chain and its criteria. A woven
            // panel's cone is a few centimetres wide: the chain's skin is a face's worth of
            // stiffness and its criteria read a chest wall, so the cone is read against the
            // witness of the soft-armour standard and its backface signature
            var cone = transfer.Kinematics == BabtModel.Kinematics.Cone;
            BabtModel.BodyProfile body;
            string padNote;
            string bodyDiagnostic;
            if (cone)
            {
                if (!AmmoDataCache.TryResolveBabtWitness(contactArea, out body, out bodyDiagnostic))
                {
                    diagnostic = "witness: " + bodyDiagnostic;
                    return false;
                }
                padNote = "pad=none (witness)";
            }
            else
            {
                if (!AmmoDataCache.TryResolveBabtBody(region, contactArea,
                        out body, out bodyDiagnostic))
                {
                    diagnostic = "body/contact: " + bodyDiagnostic;
                    return false;
                }

                // the depth the compression and the Viscous Criterion are normalised by is the
                // region's, from the config: the body profile knows its stiffness, not its size
                body.DepthM = (thorax
                    ? PlateClientConfig.BabtChestDepthCm.Value
                    : PlateClientConfig.BabtAbdomenDepthCm.Value) / CentimetresPerMetre;
                ApplyPadStack(body, spot.Pads, contactArea, out padNote);
            }
            if (!AmmoDataCache.TryResolveBabtNumerics(out var numerics,
                    out var numericsDiagnostic))
            {
                diagnostic = "numerics: " + numericsDiagnostic;
                return false;
            }

            var response = BabtModel.EvaluateTransferred(construction, transfer, body,
                numerics);
            if (!response.IsValid || !response.BodyWorkConverged ||
                response.Status != BabtModel.EvaluationStatus.Complete ||
                response.Readiness < BabtModel.Readiness.Provisional)
            {
                diagnostic = $"mechanical response {response.Status}: {response.Reason}";
                return false;
            }

            var closed = BabtTransferModel.Close(transfer, response);
            if (!closed.IsValid)
            {
                diagnostic = "closed ledger: " + closed.Reason;
                return false;
            }

            // injury from how the wall moved: VC and compression for the chest; VC,
            // compression and the force on the body for the abdomen — the three Viano
            // et al. (1989) read their abdominal injuries by. HP from the AIS squares.
            // Body work stays in the ledger as the energy control, not as the measure of
            // harm. The force is the force through the skin, what the pendulum's load cell
            // read, not a solver constant
            var anchors = new BabtInjuryModel.Anchors
            {
                ThoraxVcAis4 = PlateClientConfig.BabtVcAis4.Value,
                ThoraxCompressionAis4 = PlateClientConfig.BabtCompressionAis4.Value,
                AbdomenVcAis4 = PlateClientConfig.BabtAbdomenVcAis4.Value,
                AbdomenCompressionAis4 = PlateClientConfig.BabtAbdomenCompressionAis4.Value,
                AbdomenForceAis4N = PlateClientConfig.BabtAbdomenForceAis4Kn.Value * NewtonsPerKilonewton,
            };
            var mapped = cone
                ? BabtInjuryModel.Backface(response.BackfaceSignatureMm / MillimetresPerMetre,
                    PlateClientConfig.BabtWitnessBfsAis1Mm.Value / MillimetresPerMetre,
                    PlateClientConfig.BabtWitnessBfsAis4Mm.Value / MillimetresPerMetre,
                    PlateClientConfig.BabtHpPerAisSquare.Value,
                    PlateClientConfig.BabtAisCap.Value)
                : BabtInjuryModel.Deformation(thorax,
                    response.ViscousCriterionMps, response.BodyCompressionFraction,
                    response.PeakBodyForceN, anchors,
                    PlateClientConfig.BabtHpPerAisSquare.Value,
                    PlateClientConfig.BabtAisCap.Value);
            if (!mapped.IsValid || mapped.DamageHp > float.MaxValue)
            {
                diagnostic = "injury mapping: " + mapped.Diagnostic;
                return false;
            }

            // the effects band (internal bleed, winded) is still read in BC units: the
            // severity is laid across it, so the band's own thresholds keep their meaning
            var bc1 = PlateClientConfig.BabtBc1.Value;
            var bc2 = PlateClientConfig.BabtBc2.Value;
            var bandPosition = bc1 + mapped.Severity * (bc2 - bc1);

            var finalOutcome = impacts[impacts.Length - 1].Outcome;
            var spotSummary = spot.Note + $" {padNote} {response.Kinematics} " +
                              $"M={construction.ParticipatingMassKg:0.###}kg m_zone={transfer.LocalZoneMassKg:0.####}->" +
                              $"{response.LocalZoneFinalMassKg:0.####}kg VC={response.ViscousCriterionMps:0.###}m/s " +
                              $"C={response.BodyCompressionFraction:0.###} " +
                              $"F={response.PeakBodyForceN:0}N Waccr={response.AccretionDissipationJ:0.###}J " +
                              $"BFS={response.BackfaceSignatureMm:0.#}mm Wwit={response.WitnessDissipationJ:0.###}J " +
                              $"Wpad={response.PadDissipationJ:0.###}J crush={response.PadCrushMaxMm:0.##}mm " +
                              $"AIS={mapped.Ais:0.##} by {mapped.Criterion}";
            injury = new PendingBabtInjury
            {
                Applies = true,
                HasLoad = mapped.HasLoad,
                ReplacesProjectileWound = finalOutcome == BabtTransferModel.Outcome.Stop,
                DamageHp = (float)mapped.DamageHp,
                BodyWorkJ = response.BodyNetWorkJ,
                ContactAreaM2 = response.EffectiveContactAreaM2,
                BluntCriterion = bandPosition,
                Severity = mapped.Severity,
                ShotIdentity = contacts[0].ShotIdentity,
                Outcome = finalOutcome == BabtTransferModel.Outcome.Stop ? "stop" : "pierce",
                Snapshot = spotSummary + "; " + BabtSnapshot(contacts, transfer, response, closed),
                Provenance = couplingDiagnostic + "; " + bodyDiagnostic + "; " +
                             numericsDiagnostic + "; " + mapped.Diagnostic + "; " +
                             response.ProvenanceSummary,
            };
            diagnostic = "complete transferred mechanical response and deformation injury";
            return true;
        }

        private const double NewtonsPerKilonewton = 1000.0;
        private const double CentimetresPerMetre = 100.0;

        // --- The impact spot: where on the plate, what is behind it, through what ---

        private struct PadLayer
        {
            public float ThicknessMm;
            public float ModulusMPa;
            public float PlateauMPa;
            public float DensificationStrain;
            public string Material;
        }

        private struct ImpactSpot
        {
            public float Phi;
            public float U;
            public float V;
            public float Coupling;
            public int Hits;
            public string Region;

            /// <summary>The part of the flesh behind the spot (the centre ray's, else any ray's).</summary>
            public EBodyPart Part;
            public bool HasPart;
            public float FootprintRadiusM;
            public float AreaM2;
            public float StackMm;
            public List<PadLayer> Pads;
            public string Note;
        }

        /// <summary>How far behind a plate flesh is looked for along its normal, m: deeper than any torso, shorter than a leg below it.</summary>
        private const float BodyBehindSearchM = 0.35f;

        private static readonly Vector3[] _spotSamples = new Vector3[BabtImpactSpot.SampleCount];

        private static ImpactSpot ResolveImpactSpot(BabtHitContext.ArmorContactResult root,
            DamageInfo damageInfo, Player victim,
            List<BabtConstructionResolver.SupportingComponent> supports)
        {
            var spot = new ImpactSpot
            {
                Phi = 1f,
                Coupling = 1f,
                Hits = BabtImpactSpot.SampleCount,
                Pads = CollectPads(supports, out var stackMm),
                StackMm = stackMm,
            };

            // the bulge footprint on the body: the plate's rear bulge widened through
            // whatever lies between the plate and the body
            spot.FootprintRadiusM = BabtImpactSpot.FootprintRadiusM(
                (float)(root.IncomingDiameterM * MillimetresPerMetre),
                PlateClientConfig.BabtBulgeRadiusCalibres.Value, stackMm,
                PlateClientConfig.BabtPadSpreadDeg.Value);
            var footprint = Mathf.PI * spot.FootprintRadiusM * spot.FootprintRadiusM;

            var plate = root.HitBodyCollider as ArmorPlateCollider;
            if (plate == null)
            {
                // soft armour struck on its own flesh collider (a helmet, a vest panel with
                // no plate): it lies on the body, the whole footprint is coupled, and the
                // retained mode has no plate edge to be measured against
                spot.Region = null;
                if (root.HitBodyCollider is BodyPartCollider flesh)
                {
                    spot.Part = flesh.BodyPartType;
                    spot.HasPart = true;
                }
                spot.AreaM2 = footprint;
                spot.Note = $"spot: on flesh, phi=1 kappa=1 A={footprint * SquareCentimetresPerSquareMetre:0.#}cm2";
                return spot;
            }

            // where on the plate: the collider's own frame, its box's in-plane extents
            if (plate.Collider is BoxCollider box)
            {
                var scale = box.transform.lossyScale;
                var half = new Vector3(Mathf.Abs(box.size.x * scale.x), Mathf.Abs(box.size.y * scale.y),
                    Mathf.Abs(box.size.z * scale.z)) * 0.5f;
                var local = new Vector3((float)root.LocalX, (float)root.LocalY, (float)root.LocalZ) -
                            box.center;
                var resolved = BabtImpactSpot.Resolve(local, half);
                spot.Phi = resolved.Phi;
                spot.U = resolved.U;
                spot.V = resolved.V;
            }

            // what is behind it: rays along the plate's inward normal from the footprint's
            // centre and rim, against the body's flesh colliders
            var outward = damageInfo.HitNormal;
            var colliders = GetVictimColliders(victim);
            if (outward.sqrMagnitude <= NormalMagnitudeEpsilon || colliders == null)
            {
                spot.AreaM2 = footprint;
                spot.Note = $"spot: phi={spot.Phi:0.###} (u={spot.U:0.##} v={spot.V:0.##}) " +
                            $"kappa=1 (no normal to cast along) A={footprint * SquareCentimetresPerSquareMetre:0.#}cm2";
                return spot;
            }

            var inward = -outward.normalized;
            BabtImpactSpot.PlaneBasis(inward, out var right, out var up);
            var samples = BabtImpactSpot.SamplePoints(damageInfo.HitPoint, right, up,
                spot.FootprintRadiusM, _spotSamples);
            var hits = 0;
            string centreRegion = null;
            string anyRegion = null;
            BodyPartCollider centreFlesh = null;
            BodyPartCollider anyFlesh = null;
            for (var s = 0; s < samples; s++)
            {
                var ray = new Ray(_spotSamples[s], inward);
                var nearest = float.MaxValue;
                BodyPartCollider found = null;
                for (var i = 0; i < colliders.Length; i++)
                {
                    var flesh = colliders[i];
                    if (flesh == null || flesh is ArmorPlateCollider || flesh.Collider == null ||
                        !flesh.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    if (flesh.Collider.Raycast(ray, out var hit, BodyBehindSearchM) &&
                        hit.distance < nearest)
                    {
                        nearest = hit.distance;
                        found = flesh;
                    }
                }

                if (found == null)
                {
                    continue;
                }

                hits++;
                var region = BabtBodyRegion(found.BodyPartColliderType);
                if (s == 0)
                {
                    centreRegion = region;
                    centreFlesh = found;
                }

                anyRegion = anyRegion ?? region;
                anyFlesh = anyFlesh ?? found;
            }

            spot.Hits = hits;
            spot.Coupling = BabtImpactSpot.Coupling(hits, samples);
            spot.Region = centreRegion ?? anyRegion;
            var behind = centreFlesh ?? anyFlesh;
            if (behind != null)
            {
                spot.Part = behind.BodyPartType;
                spot.HasPart = true;
            }
            spot.AreaM2 = spot.Coupling * footprint;
            spot.Note = $"spot: phi={spot.Phi:0.###} (u={spot.U:0.##} v={spot.V:0.##}) " +
                        $"kappa={spot.Coupling:0.##} ({hits}/{samples} rays into {spot.Region ?? "nothing"}) " +
                        $"r={spot.FootprintRadiusM * MillimetresPerMetre:0.#}mm A={spot.AreaM2 * SquareCentimetresPerSquareMetre:0.#}cm2";
            return spot;
        }

        private const double SquareCentimetresPerSquareMetre = 10000.0;

        /// <summary>
        /// The soft panels between the plate and the body, as pads: every supporting
        /// component whose construction is a woven pack of a material with a crush law.
        /// A plate's own bonded backing is a stiffness layer of the assembly already and
        /// is not counted again as a pad.
        /// </summary>
        private static List<PadLayer> CollectPads(
            List<BabtConstructionResolver.SupportingComponent> supports, out float stackMm)
        {
            stackMm = 0f;
            var pads = new List<PadLayer>(2);
            if (supports == null)
            {
                return pads;
            }

            for (var i = 0; i < supports.Count; i++)
            {
                var support = supports[i];
                if (support == null ||
                    !AmmoDataCache.TryGetConstruction(support.ArmorTemplateId, out var geometry) ||
                    geometry.BabtForm != "SoftWoven" || geometry.T <= 0 ||
                    !Enum.TryParse(geometry.M, true, out EArmorMaterial material) ||
                    !PlateClientConfig.Materials.TryGetValue(material, out var profile) ||
                    profile.PadModulusMPa.Value <= 0f || profile.PadPlateauMPa.Value <= 0f)
                {
                    continue;
                }

                var layer = new PadLayer
                {
                    ThicknessMm = (float)geometry.T,
                    ModulusMPa = profile.PadModulusMPa.Value,
                    PlateauMPa = profile.PadPlateauMPa.Value,
                    DensificationStrain = profile.PadDensificationStrain.Value,
                    Material = geometry.M,
                };
                pads.Add(layer);
                stackMm += layer.ThicknessMm;
            }

            return pads;
        }

        private const double PascalsPerMegapascal = 1e6;

        /// <summary>
        /// One equivalent pad for the stack: thicknesses add, the moduli combine in series,
        /// the weakest plateau governs, the earliest densification governs.
        /// </summary>
        private static void ApplyPadStack(BabtModel.BodyProfile body, List<PadLayer> pads,
            double areaM2, out string note)
        {
            if (pads == null || pads.Count == 0 || !(areaM2 > 0))
            {
                note = "pad=none";
                return;
            }

            var thicknessM = 0.0;
            var compliance = 0.0;
            var plateauPa = double.MaxValue;
            var strain = double.MaxValue;
            var names = new List<string>(pads.Count);
            foreach (var pad in pads)
            {
                var h = pad.ThicknessMm / MillimetresPerMetre;
                thicknessM += h;
                compliance += h / (pad.ModulusMPa * PascalsPerMegapascal);
                plateauPa = Math.Min(plateauPa, pad.PlateauMPa * PascalsPerMegapascal);
                strain = Math.Min(strain, pad.DensificationStrain);
                names.Add($"{pad.Material} {pad.ThicknessMm:0.#}mm");
            }

            var modulusPa = thicknessM / compliance;
            body.PadThicknessM = thicknessM;
            body.PadStiffnessNPerM = modulusPa * areaM2 / thicknessM;
            body.PadPlateauForceN = plateauPa * areaM2;
            body.PadDensificationStrain = strain;
            body.Provenance += "; pad stack: " + string.Join(" + ", names) +
                               " as one elastic/plateau/densification crush law over the contact footprint (engineering estimate)";
            note = $"pad={string.Join("+", names)} k={body.PadStiffnessNPerM / 1000.0:0.#}kN/m Fp={body.PadPlateauForceN:0}N";
        }

        private static string BabtSnapshot(BabtHitContext.ArmorContactResult[] contacts,
            BabtTransferModel.Transfer transfer, BabtModel.Response response,
            BabtTransferModel.ClosedBudget closed)
        {
            var first = contacts[0];
            var last = contacts[contacts.Length - 1];
            var incomingProjectileEnergy = 0.5 * first.Impact.Incoming.MassKg *
                                           first.Impact.Incoming.SpeedMps *
                                           first.Impact.Incoming.SpeedMps;
            var outgoingProjectileEnergy = 0.5 *
                                            last.Impact.OutgoingPrimary.MassKg *
                                            last.Impact.OutgoingPrimary.SpeedMps *
                                            last.Impact.OutgoingPrimary.SpeedMps;
            return $"m={first.Impact.Incoming.MassKg * GramsPerKilogram:0.###}->" +
                   $"{last.Impact.OutgoingPrimary.MassKg * GramsPerKilogram:0.###}g " +
                   $"d={first.IncomingDiameterM * MillimetresPerMetre:0.###}->" +
                   $"{last.OutgoingDiameterM * MillimetresPerMetre:0.###}mm " +
                   $"v={first.Impact.Incoming.SpeedMps:0.###}->" +
                   $"{last.Impact.OutgoingPrimary.SpeedMps:0.###}m/s " +
                   $"X={first.IncomingExpansiveness:0.###}->" +
                   $"{last.OutgoingExpansiveness:0.###} " +
                   $"Ein={transfer.IncomingEnergyJ:0.###}J " +
                   $"EprimaryOut={transfer.OutgoingPrimaryEnergyJ:0.###}J " +
                   $"dKEprojectile={incomingProjectileEnergy - outgoingProjectileEnergy:0.###}J " +
                   $"EsecondaryLeaving={transfer.OutgoingSecondaryEnergyJ:0.###}J " +
                   $"Edeposited={transfer.DepositedEnergyJ:0.###}J " +
                   $"seed={transfer.MechanicalSeedEnergyJ:0.###}J " +
                   $"auditWork={transfer.ExistingBarrierWorkJ:0.###}J " +
                   $"embeddedProjectile={transfer.EmbeddedProjectileEnergyJ:0.###}J " +
                   $"rearDyn/resid/maxFlex={response.RearDynamicDeflectionMm:0.###}/" +
                   $"{response.RearResidualDeflectionMm:0.###}/" +
                   $"{response.MaximumAbsoluteFlexuralDeflectionMm:0.###}mm " +
                   $"rigid={response.RigidTranslationMaxMm:0.###}mm " +
                   $"contact/bodyComp={response.ContactCompressionMaxMm:0.###}/" +
                   $"{response.BodyCompressionMaxMm:0.###}mm " +
                   $"Fpeak={response.PeakBodyForceN:0.###}N " +
                   $"Jbody={response.BodyImpulseNs:0.###}Ns " +
                   $"WbodyNet={response.BodyNetWorkJ:0.###}J " +
                   $"EbodyRetained={response.BodyRetainedMechanicalEnergyJ:0.###}J " +
                   $"dissAccr/stage/struct/plastic/brittle=" +
                   $"{response.AccretionDissipationJ:0.###}/" +
                   $"{response.BodyFoundationDissipationJ:0.###}/" +
                   $"{response.StructuralDissipationJ:0.###}/" +
                   $"{response.PlasticDissipationJ:0.###}/" +
                   $"{response.BrittleFractureDissipationJ:0.###}J " +
                   $"brittleDropouts={response.ResolvedBrittleDropoutCount} " +
                   $"p={transfer.IncomingNormalMomentumNs:0.###}->" +
                   $"{transfer.OutgoingPrimaryNormalMomentumNs + transfer.OutgoingSecondaryNormalMomentumNs:0.###}Ns " +
                   $"ledgerErr={closed.EnergyBalanceErrorJ:0.######}J " +
                   $"area={first.NominalImpactAreaM2:0.########}m2 cos={first.RawNormalCosine:0.###}/" +
                   $"{first.EffectiveNormalCosine:0.###} local=({first.LocalX:0.###}," +
                   $"{first.LocalY:0.###},{first.LocalZ:0.###}) hits={first.HitsNearby} " +
                   $"wear={first.Impact.FaceWearFraction:0.###}/" +
                   $"{first.Impact.BackingWearFraction:0.###} V50={first.BallisticLimitVelocityMps:0.###} " +
                   $"barrier={first.WornBarrier.Class}/{first.WornBarrier.FailureMode} " +
                   $"T={first.PristineBarrier.ThicknessMm:0.###}->" +
                   $"{first.WornBarrier.ThicknessMm:0.###}mm backing=" +
                   $"{first.PristineBarrier.BackingMm:0.###}->" +
                   $"{first.WornBarrier.BackingMm:0.###}mm core={first.CoreFate}";
        }

        private static string BabtContactAudit(
            BabtHitContext.ArmorContactResult[] contacts)
        {
            if (contacts == null || contacts.Length == 0)
            {
                return "BABT contact ledger unavailable";
            }

            var entries = new string[contacts.Length];
            for (var i = 0; i < contacts.Length; i++)
            {
                var contact = contacts[i];
                var impact = contact.Impact;
                var secondaryEnergy = 0.0;
                var secondaryDisposition = "none";
                if (impact.OutgoingSecondaries.Length > 0)
                {
                    var dispositions = new string[impact.OutgoingSecondaries.Length];
                    for (var s = 0; s < impact.OutgoingSecondaries.Length; s++)
                    {
                        var secondary = impact.OutgoingSecondaries[s];
                        secondaryEnergy += 0.5 * secondary.MassKg * secondary.SpeedMps *
                                           secondary.SpeedMps;
                        dispositions[s] = secondary.Name + ":" + secondary.Disposition;
                    }
                    secondaryDisposition = string.Join(",", dispositions);
                }

                var barrier = contact.HasBarrier
                    ? $"{contact.WornBarrier.Class}/{contact.WornBarrier.FailureMode} " +
                      $"T={contact.PristineBarrier.ThicknessMm:0.###}->" +
                      $"{contact.WornBarrier.ThicknessMm:0.###}mm B=" +
                      $"{contact.PristineBarrier.BackingMm:0.###}->" +
                      $"{contact.WornBarrier.BackingMm:0.###}mm"
                    : "unresolved";
                entries[i] = $"#{contact.DecisionOrdinal} item={contact.ArmorItemId} " +
                             $"tpl={contact.ArmorTemplateId} {contact.Material} " +
                             $"cl={contact.ArmorClass} bt={contact.BluntThroughput:0.###} " +
                             $"{impact.Outcome} " +
                             $"m={impact.Incoming.MassKg * GramsPerKilogram:0.###}->" +
                             $"{impact.OutgoingPrimary.MassKg * GramsPerKilogram:0.###}g " +
                             $"d={contact.IncomingDiameterM * MillimetresPerMetre:0.###}->" +
                             $"{contact.OutgoingDiameterM * MillimetresPerMetre:0.###}mm " +
                             $"v={impact.Incoming.SpeedMps:0.###}->" +
                             $"{impact.OutgoingPrimary.SpeedMps:0.###}m/s " +
                             $"X={contact.IncomingExpansiveness:0.###}->" +
                             $"{contact.OutgoingExpansiveness:0.###} " +
                             $"dKEprojectile={contact.ProjectileEnergyLossJ:0.###}J " +
                             $"Esecondary={secondaryEnergy:0.###}J({secondaryDisposition}) " +
                             $"workAudit={impact.ExistingBarrierWorkJ:0.###}J " +
                             $"embedded={impact.EmbeddedProjectileEnergyJ:0.###}J " +
                             $"areaNominal={contact.NominalImpactAreaM2:0.########}m2 " +
                             $"cosLayer={contact.RawNormalCosine:0.###}/" +
                             $"{contact.EffectiveNormalCosine:0.###} " +
                             $"normalVcommon={impact.Incoming.NormalVelocityMps:0.###}->" +
                             $"{impact.OutgoingPrimary.NormalVelocityMps:0.###}m/s " +
                             $"local=({contact.LocalX:0.###},{contact.LocalY:0.###}," +
                             $"{contact.LocalZ:0.###})[{contact.LocalCoordinateSpace}] " +
                             $"nearby={contact.HitsNearby} durability={contact.DurabilityFraction:0.###} " +
                             $"wearDraw={contact.WearRoll:0.###} retainedT=" +
                             $"{impact.FaceWearFraction:0.###}/{impact.BackingWearFraction:0.###} " +
                             $"V50={contact.BallisticLimitVelocityMps:0.###} " +
                             $"core={contact.CoreFate} barrier={barrier}";
            }
            return "BABT resolved contact ledger: " + string.Join(" | ", entries);
        }

        private static void SafeBabtLog(Player victim, string line)
        {
            try
            {
                Overlay.HitFeed.PushHit(victim, line);
            }
            catch
            {
                // A journal failure cannot interrupt armor or health delivery.
            }
        }

        /// <summary>
        /// A wound cut to nothing by the smallest damage of a hit opens no bleeding: the
        /// game rolls its bleeds on the damage share plus the hit's deltas, and the deltas
        /// alone (the mod's geometric chance among them) would still bleed a scratch that
        /// took no health.
        /// </summary>
        private static void NoBleedFromNothing(ref DamageInfo damageInfo)
        {
            damageInfo.HeavyBleedingDelta = 0f;
            damageInfo.LightBleedingDelta = 0f;
        }

        private static string OneLine(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? "none"
                : value.Replace('\r', ' ').Replace('\n', ' ');
        }

        private static void ApplyDamageInfoPrefix(Player __instance,
            ref DamageInfo damageInfo, EBodyPart bodyPartType,
            EBodyPartColliderType colliderType)
        {
            PatchStats.Hit(nameof(ApplyDamageInfoPrefix));
            _activeBabtOverlay = default(ActiveBabtOverlayContext);
            var injuryWritten = false;

            // a projectile hit this model resolved: its wound and its blow are each cut to
            // nothing below the smallest damage a hit deals (a lethal floor never is)
            var frame = Time.frameCount;
            var ours = _shotCtx.Frame == frame && ReferenceEquals(_shotCtx.Victim, __instance);
            var lethal = _lethalFloorFrame == frame && ReferenceEquals(_lethalFloorVictim, __instance);
            var minimum = PlateClientConfig.MinimumHitDamageHp.Value;
            try
            {
                if (!TryConsumeBabtDelivery(ref damageInfo, __instance, out var pending) ||
                    pending.Injury == null || !pending.Injury.Applies)
                {
                    if (ours)
                    {
                        var asked = damageInfo.Damage;
                        damageInfo.Damage = HitDamageFloor.Apply(asked, minimum, lethal);
                        if (asked > 0f && damageInfo.Damage <= 0f)
                        {
                            NoBleedFromNothing(ref damageInfo);
                            Overlay.HitFeed.PushHit(__instance,
                                $"  {asked:0.##} HP is below {minimum:0.##}: no damage, no bleeding, the hit stands");
                        }
                    }

                    return;
                }

                var injury = pending.Injury;
                var woundAsked = injury.ReplacesProjectileWound ? 0f : damageInfo.Damage;
                var woundDamage = HitDamageFloor.Apply(woundAsked, minimum, lethal);
                var babtDamage = HitDamageFloor.Apply((float)injury.DamageHp, minimum);
                damageInfo.Damage = woundDamage + babtDamage;
                injuryWritten = true;
                if (woundDamage <= 0f && !lethal)
                {
                    NoBleedFromNothing(ref damageInfo);
                }

                if ((woundAsked > 0f && woundDamage <= 0f) ||
                    (injury.DamageHp > 0f && babtDamage <= 0f))
                {
                    Overlay.HitFeed.PushHit(__instance,
                        $"  below {minimum:0.##} HP is no damage: wound {woundAsked:0.##} -> " +
                        $"{woundDamage:0.##}, blunt {injury.DamageHp:0.##} -> {babtDamage:0.##}");
                }
                _activeBabtOverlay = new ActiveBabtOverlayContext
                {
                    Active = true,
                    Frame = Time.frameCount,
                    Victim = __instance,
                    Fingerprint = BabtFingerprint(damageInfo,
                        damageInfo.HittedBallisticCollider as BodyPartCollider, __instance),
                    WoundDamageHp = woundDamage,
                    BabtDamageHp = babtDamage,
                };

                // a blow below the smallest damage did nothing to the body: none of what a
                // blow does follows it either — winded, pain, contusion, an internal bleed
                if (injury.HasLoad && babtDamage > 0f)
                {
                    var attacker = damageInfo.Player?.iPlayer as Player;
                    if (WoundBleeding.Region(colliderType) == BleedRegion.Torso)
                    {
                        Blood.WindedSystem.OnTorsoImpact(__instance, attacker,
                            (float)injury.BodyWorkJ, damageInfo.HitPoint);
                    }
                    ApplyBabtEffects(__instance, colliderType,
                        (float)injury.BluntCriterion,
                        PlateClientConfig.BabtBc1.Value,
                        PlateClientConfig.BabtBc2.Value,
                        deduplicateLegacyVolley: false, part: bodyPartType);
                }

                SafeBabtLog(__instance,
                    $"BABT health shot={injury.ShotIdentity} {injury.Outcome}: " +
                    $"wound {woundDamage:0.###}HP + babt {babtDamage:0.###}HP = " +
                    $"{damageInfo.Damage:0.###}HP; Wbody={injury.BodyWorkJ:0.###}J " +
                    $"bc={injury.BluntCriterion:0.###}; source={OneLine(injury.Provenance)}");
            }
            catch (Exception ex)
            {
                SafeBabtLog(__instance,
                    "BABT health delivery failed " +
                    (injuryWritten
                        ? "after writing the computed total; secondary effects may be incomplete: "
                        : "before changing the established projectile wound: ") +
                    OneLine(ex.Message));
            }
        }

        private static void ApplyDamageInfoPostfix()
        {
            PatchStats.Hit(nameof(ApplyDamageInfoPostfix));
            _activeBabtOverlay = default(ActiveBabtOverlayContext);
        }

        internal static bool TryGetActiveBabtBreakdown(Player victim,
            DamageInfo damageInfo, out float woundDamageHp, out float babtDamageHp)
        {
            woundDamageHp = 0f;
            babtDamageHp = 0f;
            if (!_activeBabtOverlay.Active || _activeBabtOverlay.Frame != Time.frameCount ||
                !ReferenceEquals(_activeBabtOverlay.Victim, victim))
            {
                return false;
            }
            var bpc = damageInfo.HittedBallisticCollider as BodyPartCollider;
            if (!BabtHitContext.SameDelivery(_activeBabtOverlay.Fingerprint,
                    BabtFingerprint(damageInfo, bpc, victim)))
            {
                return false;
            }
            woundDamageHp = _activeBabtOverlay.WoundDamageHp;
            babtDamageHp = _activeBabtOverlay.BabtDamageHp;
            return true;
        }

        private static void ApplyShotBabtPrefix(Player __instance,
            DamageInfo damageInfo, out ApplyShotBabtState __state, ref EBodyPart bodyPartType)
        {
            __state = new ApplyShotBabtState
            {
                MarkerDamage = Overlay.HitMarkerDamage.Begin(__instance,
                    damageInfo.HittedBallisticCollider),
                PreviousDelivery = _activeApplyShotBabtDelivery,
            };
            _activeApplyShotBabtDelivery = null;
            FlushSelfDecidedLosses(damageInfo.HittedBallisticCollider);
            RedirectPool(__instance, damageInfo, ref bodyPartType);
            try
            {
                if (_pendingBabtDeliveries == null || !damageInfo.IsForwardHit)
                {
                    return;
                }

                ExpireBabtDeliveries();
                var bpc = damageInfo.HittedBallisticCollider as BodyPartCollider;
                var fingerprint = BabtFingerprint(damageInfo, bpc, __instance);
                for (var i = _pendingBabtDeliveries.Count - 1; i >= 0; i--)
                {
                    var candidate = _pendingBabtDeliveries[i];
                    if (!BabtHitContext.Matches(candidate.Token, fingerprint))
                    {
                        continue;
                    }
                    __state.BoundDelivery = candidate;
                    _activeApplyShotBabtDelivery = candidate;
                    return;
                }
            }
            catch
            {
                // A diagnostic scope must never interrupt Player.ApplyShot.
            }
        }

        private static Exception ApplyShotBabtFinalizer(Exception __exception,
            ApplyShotBabtState __state)
        {
            __state?.MarkerDamage?.End();
            try
            {
                if (__state?.BoundDelivery != null && _pendingBabtDeliveries != null)
                {
                    _pendingBabtDeliveries.Remove(__state.BoundDelivery);
                }
                _activeApplyShotBabtDelivery = __state?.PreviousDelivery;
                _activeBabtOverlay = default(ActiveBabtOverlayContext);
            }
            catch
            {
                // Cleanup cannot replace the game's original exception.
            }
            return __exception;
        }

        /// <summary>
        /// DamageInfo has no Shot reference. The constructor is the last point which
        /// still has both the final projectile state and the exact pooled Shot identity.
        /// The token remains generation-bound until the single health delivery.
        /// </summary>
        private static void QueueBabtDeliverySafely(Shot shot, BodyPartCollider bpc,
            DamageInfo damageInfo)
        {
            try
            {
                QueueBabtDelivery(shot, bpc, damageInfo);
            }
            catch
            {
                // Correlation must never interrupt wound construction.
            }
        }

        private static void QueueBabtDelivery(Shot shot, BodyPartCollider bpc,
            DamageInfo damageInfo)
        {
            var mode = PlateClientConfig.BabtMode?.Value ?? BabtRuntimeMode.Extended;
            if (!PlateClientConfig.BabtEnabled.Value || mode == BabtRuntimeMode.Simple ||
                !damageInfo.IsForwardHit)
            {
                return;
            }

            var token = BabtHitContext.Activate(shot, BabtFingerprint(damageInfo, bpc));
            if (token == null)
            {
                return;
            }

            if (_pendingBabtDeliveries == null)
            {
                _pendingBabtDeliveries = new List<PendingBabtDelivery>(4);
            }

            ExpireBabtDeliveries();
            if (_pendingBabtDeliveries.Count >= MaxPendingBabtDeliveries)
            {
                _pendingBabtDeliveries.RemoveAt(0);
            }
            _pendingBabtDeliveries.Add(new PendingBabtDelivery
            {
                Token = token,
                Frame = Time.frameCount,
            });
        }

        private static bool TryPrepareBabtDelivery(ref DamageInfo damageInfo,
            out PendingBabtDelivery pending,
            out BabtHitContext.ArmorContactResult[] contacts)
        {
            pending = null;
            contacts = null;
            var candidate = _activeApplyShotBabtDelivery;
            if (candidate == null || !damageInfo.IsForwardHit)
            {
                return false;
            }

            ExpireBabtDeliveries();
            var bpc = damageInfo.HittedBallisticCollider as BodyPartCollider;
            var fingerprint = BabtFingerprint(damageInfo, bpc);
            if (!BabtHitContext.TryPrepare(candidate.Token, fingerprint, out contacts))
            {
                return false;
            }
            pending = candidate;
            return true;
        }

        private static bool TryConsumeBabtDelivery(ref DamageInfo damageInfo,
            Player victim, out PendingBabtDelivery pending)
        {
            pending = null;
            var candidate = _activeApplyShotBabtDelivery;
            if (candidate == null || !damageInfo.IsForwardHit)
            {
                return false;
            }

            ExpireBabtDeliveries();
            var bpc = damageInfo.HittedBallisticCollider as BodyPartCollider;
            var fingerprint = BabtFingerprint(damageInfo, bpc, victim);
            if (!BabtHitContext.TryConsume(candidate.Token, fingerprint))
            {
                return false;
            }
            _pendingBabtDeliveries.Remove(candidate);
            _activeApplyShotBabtDelivery = null;
            pending = candidate;
            return true;
        }

        private static void ExpireBabtDeliveries()
        {
            if (_pendingBabtDeliveries == null)
            {
                return;
            }

            // A frame is only a short synchronous lifetime bound. Token generation and
            // the full fingerprint, not the frame, establish physical identity.
            var frame = Time.frameCount;
            _pendingBabtDeliveries.RemoveAll(p => p.Frame != frame);
        }

        private static BabtHitContext.DeliveryFingerprint BabtFingerprint(
            DamageInfo damageInfo, BodyPartCollider bpc, Player victim = null)
        {
            return new BabtHitContext.DeliveryFingerprint
            {
                Victim = victim ?? bpc?.Player,
                Collider = damageInfo.HittedBallisticCollider,
                FireIndex = damageInfo.FireIndex,
                ColliderType = (int)(bpc != null
                    ? bpc.BodyPartColliderType
                    : damageInfo.BodyPartColliderType),
                IsForwardHit = damageInfo.IsForwardHit,
                NormalX = damageInfo.HitNormal.x,
                NormalY = damageInfo.HitNormal.y,
                NormalZ = damageInfo.HitNormal.z,
                HitX = damageInfo.HitPoint.x,
                HitY = damageInfo.HitPoint.y,
                HitZ = damageInfo.HitPoint.z,
                SourceId = Convert.ToString(damageInfo.SourceId),
            };
        }

        private static BabtConstructionResolver.ResolvedImpactDamage BabtDamageOf(
            BabtHitContext.ArmorContactResult contact)
        {
            var impact = contact.Impact;
            var retainedMass = Math.Max(0.0,
                impact.Incoming.MassKg - impact.OutgoingPrimary.MassKg);
            var ejectedArmorMass = 0.0;
            var outgoingInventoryComplete = contact.HasSurfaceNormal && contact.HasBarrier;
            for (var i = 0; i < impact.OutgoingSecondaries.Length; i++)
            {
                var secondary = impact.OutgoingSecondaries[i];
                if (secondary.Disposition ==
                    BabtTransferModel.AggregateDisposition.LeavesAggregateSystem)
                {
                    ejectedArmorMass += secondary.MassKg;
                }
                else if (secondary.Disposition ==
                         BabtTransferModel.AggregateDisposition.Unknown)
                {
                    outgoingInventoryComplete = false;
                }
            }

            var perforated = impact.Outcome == BabtTransferModel.Outcome.Pierce;
            return new BabtConstructionResolver.ResolvedImpactDamage
            {
                Perforated = perforated,
                HoleAreaM2 = perforated ? contact.NominalImpactAreaM2 : 0.0,
                // Width/height live in the construction resolver. Let that one
                // source derive 1-A_hole/(W H) rather than duplicating geometry here.
                CoherentFractionsKnown = false,
                LocalStateResolved = true,
                FaceRetainedThicknessFraction = impact.FaceWearFraction,
                BackingRetainedThicknessFraction = impact.BackingWearFraction,
                BrittleFaceFailed = perforated && contact.HasBarrier &&
                    string.Equals(contact.WornBarrier.Class, BallisticLimit.Brittle,
                        StringComparison.Ordinal),
                OutgoingInventoryComplete = outgoingInventoryComplete,
                KnownOutgoingEjectedMassKg = ejectedArmorMass,
                RetainedProjectileMassKg = retainedMass,
                Provenance = contact.Provenance + "; post-impact coherence derived from " +
                             (perforated ? "the resolved hole area" : "a non-perforating event") +
                             "; retained-thickness fractions are the already sampled local face/backing wear; " +
                             "projectile retention is m_in-m_out; only armor ejecta proven to leave the " +
                             "aggregate is removed from participating mass",
            };
        }

        /// <summary>
        /// Replays EFT's armor ordering read-only to prove the decision ledger and to
        /// retain skipped broken/support components in their physical order. Components
        /// which EFT does not ask to decide penetration are mechanical support only and
        /// never receive a second projectile debit.
        /// </summary>
        /// <summary>
        /// Whether this component is in the resolved chain as a panel decided against the
        /// flesh collider it is named on — a soft panel behind a pierced plate, met by the
        /// model at the flesh entry rather than by the engine on the plate mask.
        /// </summary>
        private static bool DecidedOnItsOwnFlesh(ArmorComponent component,
            BabtHitContext.ArmorContactResult[] contacts)
        {
            for (var i = 0; i < contacts.Length; i++)
            {
                var contact = contacts[i];
                // a contact of this component on a flesh collider is the model's own
                // decision — behind a plate on the flesh the ray enters, or on the face
                // entered — and the component is in the chain by construction, whatever
                // type it is named on
                if (ReferenceEquals(contact.Armor, component) &&
                    contact.HitBodyCollider is BodyPartCollider flesh &&
                    !(flesh is ArmorPlateCollider))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryResolveBabtAssembly(Player victim,
            EBodyPartColliderType colliderType, EArmorPlateCollider plateCollider,
            BabtHitContext.ArmorContactResult[] contacts,
            out string rootTemplateId,
            out BabtConstructionResolver.ResolvedImpactDamage rootDamage,
            out List<BabtConstructionResolver.SupportingComponent> supports,
            out string diagnostic)
        {
            rootTemplateId = null;
            rootDamage = null;
            supports = null;
            if (victim == null || contacts == null || contacts.Length == 0)
            {
                diagnostic = "victim or resolved armor-contact chain is missing";
                return false;
            }

            var worn = new List<ArmorComponent>();
            victim.Inventory.GetPutOnArmorsNonAlloc(worn);
            var matching = new List<ArmorComponent>();
            for (var i = 0; i < worn.Count; i++)
            {
                var component = worn[i];
                if (component == null)
                {
                    continue;
                }

                // the components the engine itself iterates for this collider — less the
                // ones the round did not meet, not being on the face entered (rule 7) —
                // and the panels the model decided on flesh itself: behind a plate (rule
                // 6) or on the face entered (rule 7), which the engine's match does not name
                if ((component.ShotMatches(colliderType, plateCollider) && !IsNotMet(component)) ||
                    DecidedOnItsOwnFlesh(component, contacts))
                {
                    matching.Add(component);
                }
            }

            var rootIndex = -1;
            for (var i = 0; i < matching.Count; i++)
            {
                if (ReferenceEquals(matching[i], contacts[0].Armor))
                {
                    rootIndex = i;
                    break;
                }
            }
            if (rootIndex < 0)
            {
                diagnostic = "the first resolved ArmorComponent is no longer in the matching worn assembly";
                return false;
            }
            if (rootIndex > 0)
            {
                diagnostic = "a skipped matching component precedes the first resolved armor contact; mechanical ordering is ambiguous";
                return false;
            }

            rootTemplateId = contacts[0].ArmorTemplateId;
            rootDamage = BabtDamageOf(contacts[0]);
            supports = new List<BabtConstructionResolver.SupportingComponent>(
                Math.Max(0, matching.Count - 1));

            var stopped = contacts[contacts.Length - 1].Impact.Outcome ==
                          BabtTransferModel.Outcome.Stop;
            var nextContact = 1;
            for (var i = rootIndex + 1; i < matching.Count; i++)
            {
                var component = matching[i];
                if (nextContact < contacts.Length &&
                    ReferenceEquals(component, contacts[nextContact].Armor))
                {
                    supports.Add(new BabtConstructionResolver.SupportingComponent
                    {
                        ArmorTemplateId = contacts[nextContact].ArmorTemplateId,
                        Damage = BabtDamageOf(contacts[nextContact]),
                    });
                    nextContact++;
                    continue;
                }

                if (component.Repairable.Durability > 0f &&
                    (nextContact < contacts.Length || !stopped))
                {
                    diagnostic = "a live matching armor component was skipped by the resolved decision chain";
                    return false;
                }

                // SetShotStatus skips destroyed components and all decisions following
                // BlockedBy. Reuse the blocker's already-sampled wear roll at the same
                // body-collider coordinate for this exact support. Zero durability is
                // f=0 stiffness, while pristine physical mass remains in the assembly.
                if (!TryEstimateSupportingWear(component,
                        contacts[contacts.Length - 1], out var supportFaceWear,
                        out var supportBackingWear, out var supportWearProvenance))
                {
                    diagnostic = "supporting armor local state: " + supportWearProvenance;
                    return false;
                }
                supports.Add(new BabtConstructionResolver.SupportingComponent
                {
                    ArmorTemplateId = component.Item.TemplateId.ToString(),
                    Damage = new BabtConstructionResolver.ResolvedImpactDamage
                    {
                        CoherentFractionsKnown = false,
                        LocalStateResolved = true,
                        FaceRetainedThicknessFraction = supportFaceWear,
                        BackingRetainedThicknessFraction = supportBackingWear,
                        OutgoingInventoryComplete = true,
                        Provenance = supportWearProvenance + "; support-only component; no projectile debit",
                    },
                });
            }

            if (nextContact != contacts.Length)
            {
                diagnostic = "the worn assembly does not contain the complete resolved contact chain in order";
                return false;
            }

            diagnostic = "resolved contact chain matches the ordered worn assembly";
            return true;
        }

        private static bool TryEstimateSupportingWear(ArmorComponent armor,
            BabtHitContext.ArmorContactResult referenceContact,
            out double faceWear, out double backingWear, out string provenance)
        {
            faceWear = 0;
            backingWear = 0;
            var bpc = referenceContact?.HitBodyCollider as BodyPartCollider;
            var cfg = AmmoDataCache.Armor;
            if (armor?.Repairable == null || bpc == null || cfg == null)
            {
                provenance = "exact hit coordinate, support repair state or armor wear policy is unavailable";
                return false;
            }

            var templateDurability = armor.Repairable.TemplateDurability;
            if (!(templateDurability > 0f))
            {
                provenance = "support template durability is not positive";
                return false;
            }

            var durabilityFraction = Mathf.Clamp01(
                armor.Repairable.Durability / templateDurability);
            if (durabilityFraction <= 0f)
            {
                faceWear = 0;
                backingWear = 0;
                provenance = "exact matching destroyed support at the blocker collider-local point; " +
                             "retained thickness is zero while pristine rubble/material mass remains in the assembly";
                return true;
            }
            var material = armor.Template.ArmorMaterial.ToString();
            var profile = cfg.Profile(material);
            var localPosition = new Vector3((float)referenceContact.LocalX,
                (float)referenceContact.LocalY, (float)referenceContact.LocalZ);
            var nearby = HitsNearby(armor, bpc, localPosition, profile);
            var sharedWearRoll = Mathf.Clamp01((float)referenceContact.WearRoll);
            faceWear = ArmorWear.WornFraction(nearby, 1f - durabilityFraction,
                (float)profile.SpotDamageQ, (float)profile.WearExponentK,
                sharedWearRoll);
            backingWear = 1.0;

            if (AmmoDataCache.TryBarrier(armor.Item.TemplateId.ToString(),
                    out var supportBarrier) && supportBarrier.BackingMm > 0)
            {
                var backingMaterial = AmmoDataCache.BackingMaterialOf(
                    armor.Item.TemplateId.ToString());
                var backingProfile = cfg.Profile(backingMaterial);
                backingWear = ArmorWear.WornFraction(nearby,
                    1f - durabilityFraction,
                    (float)backingProfile.SpotDamageQ,
                    (float)backingProfile.WearExponentK,
                    sharedWearRoll);
            }

            provenance = $"exact matching support at the blocker collider-local point; " +
                         $"wear={faceWear:0.###}/{backingWear:0.###}, nearby={nearby}, " +
                         $"durability={durabilityFraction:0.###}; reused blocker wear draw " +
                         $"{sharedWearRoll:0.###} as a correlated deterministic estimate";
            return true;
        }

        internal static string BabtBodyRegion(EBodyPartColliderType collider)
        {
            switch (collider)
            {
                case EBodyPartColliderType.HeadCommon:
                case EBodyPartColliderType.ParietalHead:
                case EBodyPartColliderType.BackHead:
                case EBodyPartColliderType.Ears:
                case EBodyPartColliderType.Eyes:
                case EBodyPartColliderType.Jaw:
                    return "Head";

                // by what the boxes are anatomically (MODEL.md, Hitbox anatomy), not by
                // their names: the "lower ribcage" and the "side chest" boxes are the
                // abdomen's front skin and its two halves, filed under Stomach
                case EBodyPartColliderType.RibcageUp:
                case EBodyPartColliderType.RightSideChestUp:
                case EBodyPartColliderType.LeftSideChestUp:
                case EBodyPartColliderType.SpineTop:
                    return "Thorax";

                case EBodyPartColliderType.RibcageLow:
                case EBodyPartColliderType.RightSideChestDown:
                case EBodyPartColliderType.LeftSideChestDown:
                case EBodyPartColliderType.Pelvis:
                case EBodyPartColliderType.PelvisBack:
                case EBodyPartColliderType.SpineDown:
                    return "Abdomen";

                case EBodyPartColliderType.NeckFront:
                case EBodyPartColliderType.NeckBack:
                    return "Neck";

                case EBodyPartColliderType.LeftUpperArm:
                case EBodyPartColliderType.LeftForearm:
                case EBodyPartColliderType.RightUpperArm:
                case EBodyPartColliderType.RightForearm:
                case EBodyPartColliderType.LeftThigh:
                case EBodyPartColliderType.LeftCalf:
                case EBodyPartColliderType.RightThigh:
                case EBodyPartColliderType.RightCalf:
                    return "Limb";

                default:
                    return "Unknown";
            }
        }
        // --- Simple BABT: the layers of this collision, for one averaged response ---
        //
        // A plate pierced and a panel behind it stopping the round are two layers of one
        // hit. Simple used to price the blunt load from the energy the hit was created
        // with and the blocker's throughput — and could be asked twice. One response per
        // hit now, the mean of the per-layer estimates, each layer priced from the energy
        // it actually met the round with (MODEL.md, BABT, Simple).

        private static int _simpleLayersFrame = -1;
        private static readonly List<KeyValuePair<ArmorComponent, float>> _simpleLayers =
            new List<KeyValuePair<ArmorComponent, float>>(4);

        private static void RecordSimpleLayer(ArmorComponent armor, float energyJ)
        {
            if (_simpleLayersFrame != Time.frameCount)
            {
                _simpleLayers.Clear();
                _simpleLayersFrame = Time.frameCount;
            }

            _simpleLayers.Add(new KeyValuePair<ArmorComponent, float>(armor, energyJ));
        }

        private static int _simpleAppliedFrame = -1;
        private static Player _simpleAppliedVictim;

        /// <summary>The established Sturdivan estimate of one layer: throughput share of the energy it met, Blunt Criterion, plateau-to-max band.</summary>
        private static float SimpleBabtHp(float energyJ, ArmorComponent armor, out float bfd,
            out float bc, out float dCm)
        {
            // energy that reached the body through the armor panel
            bfd = energyJ * (float)armor.BluntThroughput * PlateClientConfig.BabtEnergyScale.Value;

            // effective diameter = the material's spread area (steel distributes the
            // load across the whole plate + trauma pad, aramid deflects at a point),
            // but never below the caliber
            var spreadCm = PlateClientConfig.Materials.TryGetValue(
                armor.Template.ArmorMaterial, out var profile)
                ? profile.SpreadCm.Value
                : 4f;
            dCm = Mathf.Max(_shotCtx.DiameterMm / 10f, spreadCm);
            var denom = Mathf.Pow(PlateClientConfig.BodyMassKg.Value, 1f / 3f) *
                        PlateClientConfig.BabtWallCm.Value * dCm;
            bc = Mathf.Log(Mathf.Max(bfd, 1f) / denom);

            var bc1 = PlateClientConfig.BabtBc1.Value;
            var bc2 = PlateClientConfig.BabtBc2.Value;
            if (bc < bc1)
            {
                return PlateClientConfig.BabtPlateauDamage.Value; // plateau: a bruise under the plate
            }

            var t = Mathf.Clamp01((bc - bc1) / Mathf.Max(bc2 - bc1, 0.01f));
            return Mathf.Lerp(PlateClientConfig.BabtPlateauDamage.Value,
                PlateClientConfig.BabtMaxDamage.Value, t);
        }

        private static void ApplyBabt(ArmorComponent armor, ref DamageInfo damageInfo)
        {
            if (!PlateClientConfig.BabtEnabled.Value)
            {
                return; // vanilla blunt
            }

            if (_shotCtx.Frame != Time.frameCount || _shotCtx.EnergyJ <= 0f)
            {
                return; // no shot context (not a bullet path) — leave it alone
            }

            // one blunt response per hit, however many armour calls the engine makes
            if (_simpleAppliedFrame == Time.frameCount &&
                ReferenceEquals(_simpleAppliedVictim, _shotCtx.Victim))
            {
                return;
            }

            _simpleAppliedFrame = Time.frameCount;
            _simpleAppliedVictim = _shotCtx.Victim;

            float dmg, bfd, bc, dCm;
            string label;
            var layers = _simpleLayersFrame == Time.frameCount && _simpleLayers.Count > 0
                ? _simpleLayers
                : null;
            if (layers != null && layers.Count >= 2)
            {
                dmg = 0f;
                bfd = 0f;
                bc = 0f;
                dCm = 0f;
                foreach (var layer in layers)
                {
                    dmg += SimpleBabtHp(layer.Value, layer.Key, out var layerBfd, out var layerBc,
                        out var layerD);
                    bfd += layerBfd;
                    bc += layerBc;
                    dCm = layerD;
                }

                dmg /= layers.Count;
                bfd /= layers.Count;
                bc /= layers.Count;
                label = $"mean of {layers.Count} layers";
            }
            else
            {
                var energy = layers != null ? layers[0].Value : _shotCtx.EnergyJ;
                dmg = SimpleBabtHp(energy, armor, out bfd, out bc, out dCm);
                label = armor.Template.ArmorMaterial.ToString();
            }

            damageInfo.Damage = dmg;

            // below the smallest damage of a hit the blow is nothing (the floor itself is
            // applied in ApplyDamageInfoPrefix), and nothing of what a blow does follows it
            var felt = HitDamageFloor.Apply(dmg, PlateClientConfig.MinimumHitDamageHp.Value) > 0f;
            if (felt)
            {
                // the same behind-armour energy, read as a blow to the diaphragm: a
                // blocked hit winds the torso whether or not it bruised it
                if (WoundBleeding.Region(damageInfo.BodyPartColliderType) ==
                    BleedRegion.Torso)
                {
                    Blood.WindedSystem.OnTorsoImpact(_shotCtx.Victim, _shotCtx.Attacker,
                        bfd, damageInfo.HitPoint);
                }

                ApplyBabtEffects(_shotCtx.Victim, damageInfo.BodyPartColliderType, bc,
                    PlateClientConfig.BabtBc1.Value, PlateClientConfig.BabtBc2.Value,
                    part: (damageInfo.HittedBallisticCollider as BodyPartCollider)?.BodyPartType);
            }

            Overlay.HitFeed.PushHit(_shotCtx.Victim,
                $"BABT {label} bc={bc:0.00} bfd={bfd:0}J " +
                $"D={dCm:0.#}cm bt={armor.BluntThroughput:0.###} -> dmg {dmg:0.#}" +
                (felt ? "" : " (below the minimum: no effects)"));
        }

        private static int _babtFxFrame;
        private static Player _babtFxVictim;

        /// <summary>
        /// Limb hitboxes. Behind-armor trauma over one of these is soft armor on an arm
        /// or a leg: the backface deformation bruises muscle, it does not rupture
        /// anything into a cavity, so no internal bleed comes out of it. Anything not
        /// listed counts as core — an unrecognised hitbox is far likelier to be a new
        /// torso segment than a new limb.
        /// </summary>
        private static bool IsLimbZone(EBodyPartColliderType collider)
        {
            switch (collider)
            {
                case EBodyPartColliderType.LeftThigh:
                case EBodyPartColliderType.RightThigh:
                case EBodyPartColliderType.LeftCalf:
                case EBodyPartColliderType.RightCalf:
                case EBodyPartColliderType.LeftUpperArm:
                case EBodyPartColliderType.RightUpperArm:
                case EBodyPartColliderType.LeftForearm:
                case EBodyPartColliderType.RightForearm:
                    return true;
                default:
                    return false;
            }
        }

        private static void ApplyBabtEffects(Player victim, EBodyPartColliderType collider,
            float bc, float bc1, float bc2, bool deduplicateLegacyVolley = true,
            EBodyPart? part = null)
        {
            var ahc = victim?.ActiveHealthController;
            if (ahc == null)
            {
                return;
            }

            // per-volley dedup: 8 blocked pellets in one frame = a single effects bundle
            // (the "bruise" damage still applies per pellet — that is the total contusion)
            if (deduplicateLegacyVolley && Time.frameCount == _babtFxFrame &&
                ReferenceEquals(victim, _babtFxVictim))
            {
                return;
            }

            if (deduplicateLegacyVolley)
            {
                _babtFxFrame = Time.frameCount;
                _babtFxVictim = victim;
            }

            // always: pain + a short concussion ("something slammed into the plate")
            Blood.EffectUtil.Add(ahc, PatchTargets.PainEffect, EBodyPart.Chest, 12f, 1f);
            ahc.DoContusion(1.5f, bc < bc1 ? 0.5f : 1f);

            if (bc < bc1)
            {
                return; // plateau: painful but not lethal — no internal injuries
            }

            var t = Mathf.Clamp01((bc - bc1) / Mathf.Max(bc2 - bc1, 0.01f));

            // a bot struck this hard ducks, whatever its stamina did (bot behaviour)
            Bots.BotBehaviour.OnBlunt(victim, t);

            // upper half of the band: tremor
            if (t > 0.5f)
            {
                Blood.EffectUtil.Add(ahc, PatchTargets.TremorEffect, EBodyPart.Head, 8f, 1f);
            }

            // internal bleeding: probability grows toward BC2 (100% there).
            // Core zones only — a plate over the chest or a helmet transmits into a
            // cavity, an arm panel does not (TODO: an intracranial bleed is not a
            // volume problem at all — rising ICP, not hypovolemia; modelled as a drain
            // for now, see docs/MODEL.md)
            if (PlateClientConfig.BloodEnabled.Value &&
                !IsLimbZone(collider) &&
                UnityEngine.Random.value < t &&
                PlateClientConfig.BabtInternalBleedRate.Value > 0f)
            {
                Blood.PlateBloodManager.AddInternal(victim,
                    PlateClientConfig.BabtInternalBleedRate.Value,
                    Blood.EInternalBleedSource.Babt, part, collider);
            }

            // severe BABT: lung contusion — winded for a long time
            if (bc >= bc2)
            {
                ahc.AddStaminaZeroffect(20f);
            }
        }

        // --- What a projectile leaving a body is born with ---

        /// <summary>
        /// The exit state of the body collision that is spawning this projectile, for
        /// <see cref="ShotLifecyclePatches"/> to lay into the arguments the engine builds
        /// the child's trajectory table from. The body-side twin of
        /// <see cref="ObstaclePatches.TryChildLaunch"/>, and it exists for the same
        /// reason: everything written into a child AFTER it is created is overwritten
        /// out of that table on the child's first tick, so at range a bullet that had
        /// crossed a torso arrived at the next thing it hit with very nearly the speed it
        /// entered the torso with.
        ///
        /// It asks nothing the postfixes did not already ask. The exit state is a pure
        /// function of the parent's own state — mass, calibre, speed, deformable
        /// fraction, this shot's tissue draw, and the chord through the part — all of
        /// which the parent is carrying by the time it spawns anything.
        ///
        /// `massG`/`diaMm` come back as 0 for a projectile that keeps the parent's
        /// (the overpenetration child is the same bullet); a fragment is a different,
        /// smaller projectile and says so, which also gets vanilla's own trajectory drag
        /// computed from the fragment rather than from the bullet it broke off.
        /// </summary>
        internal static bool TryChildLaunch(Shot parent, out float speedMs, out float massG,
            out float diaMm)
        {
            speedMs = 0f;
            massG = 0f;
            diaMm = 0f;

            if (Off || parent == null)
            {
                return false;
            }

            try
            {
                if (!(parent.HittedBallisticCollider is BodyPartCollider bpc))
                {
                    return false; // walls are the obstacle module's, and it was asked first
                }

                var wound = AmmoDataCache.Wound;
                if (!PlateClientConfig.PhysDamageModel.Value || !(wound is { Enabled: true }))
                {
                    return false; // the fallback branches live in the postfixes, untouched
                }

                var parentMass = parent.BulletMassGram;
                var parentDia = parent.BulletDiameterMilimeters;
                if (parentMass <= 0f || parentDia <= 0f)
                {
                    return false;
                }

                // Which spawner is calling. The engine stamps the state at the top of
                // each of them, before it creates anything, so this is the one thing at
                // hand that says "an overpenetration" rather than "a fragment" — the
                // Fragments list cannot: CreateDeviatedFragment clears it AFTER the
                // spawn, so during the call it still holds the previous collision's.
                var fragmenting = parent.BulletState == Shot.EBulletState.FragmentationHit;
                if (!fragmenting && (parent.BulletState != Shot.EBulletState.DeviationHit ||
                                     !parent.IsForwardHit))
                {
                    return false; // a ricochet off a body is vanilla's, as it always was
                }

                // the same gates the postfixes hold, asked before the chord is measured
                if (fragmenting && !PlateClientConfig.FragRescale.Value)
                {
                    return false;
                }

                var v = parent._currentVelocity.magnitude;
                var x = EffectiveX(parent);
                var spread = ShotSpread.For(parent, parentDia, wound);

                // a plate collider stands in front of the body: the child it spawns is
                // in the gap, with the flesh still ahead of it. It leaves with what the
                // armour left — the body is crossed, and its exit speed drawn, on the
                // flesh collider's own collision (MODEL.md, Path through the body)
                var throughPlate = bpc is ArmorPlateCollider;
                var chord = throughPlate
                    ? 0f
                    : ChordMm(bpc, parent._hit.point, parent._currentVelocity, parentDia);

                if (!fragmenting)
                {
                    speedMs = throughPlate
                        ? v
                        : BodyExit.LaunchSpeed(parentMass, parentDia, v, x, chord,
                            spread.TissueScale, 0f, wound);
                    return true;
                }

                var n = FragmentCount(parent);
                if (n <= 0)
                {
                    return false;
                }

                BodyExit.FragmentSplit(parentMass, parentDia,
                    PlateClientConfig.FragEnergyShare.Value, n, out massG, out diaMm);
                speedMs = BodyExit.LaunchSpeed(massG, diaMm, v, x, 0.5f * chord,
                    spread.TissueScale, MinFragMassG, wound);
                return true;
            }
            catch (Exception ex)
            {
                LogError(nameof(TryChildLaunch), ex);
                return false;
            }
        }

        /// <summary>
        /// How many fragments this collision is about to spawn.
        ///
        /// Vanilla draws the count once, at the top of the spawner, and only then starts
        /// creating — so by the time the last one exists the number is a fact, and while
        /// they are being created it is not: the list grows underneath us. The draw is
        /// the engine's own function asked with the engine's own arguments, and it is
        /// pure (it takes the seed by value and keeps no state), so asking it here gives
        /// the same answer the engine got a moment ago. That the two still agree is
        /// checked where the true count is finally visible, in
        /// <see cref="FragmentBudgetPostfix"/>.
        /// </summary>
        private static int FragmentCount(Shot shot)
        {
            return EFT.Utilities.FastRndom.Int(shot.RandomSeed, shot.MinFragmentsCount,
                shot.MaxFragmentsCount - shot.MinFragmentsCount);
        }

        // --- Fragment energy budget (instead of the vanilla 0.5/MaxFragments) ---

        private static void FragmentBudgetPostfix(Shot __instance)
        {
            PatchStats.Hit(nameof(FragmentBudgetPostfix));
            if (Off || !PlateClientConfig.FragRescale.Value)
            {
                return;
            }

            try
            {
                if (!(__instance.HittedBallisticCollider is BodyPartCollider bpc) ||
                    __instance.Fragments.Count == 0)
                {
                    return;
                }

                var n = __instance.Fragments.Count;
                var share = PlateClientConfig.FragEnergyShare.Value;
                var perFragPen = __instance.PenetrationPower * share / n;

                var wound = AmmoDataCache.Wound;
                if (PlateClientConfig.PhysDamageModel.Value && wound is { Enabled: true })
                {
                    // What a fragment IS — its share of the parent's mass, the diameter
                    // that follows from it, and the speed its own channel against the
                    // remaining chord leaves it with — is handed to the spawn itself
                    // through TryChildLaunch, because the engine builds the fragment's
                    // whole trajectory there and would otherwise overwrite anything
                    // written here on its first tick. What is left for this postfix is
                    // what needs the fragment to exist.
                    var assumed = FragmentCount(__instance);
                    if (assumed != n)
                    {
                        // the launch was priced against a different batch size than the
                        // one that was actually spawned: the engine's own draw has
                        // changed shape and the split above it is no longer the split
                        LogError(nameof(FragmentBudgetPostfix), new InvalidOperationException(
                            $"fragment count drawn {assumed} but spawned {n}"));
                    }

                    // the same measurement the launch was priced against, taken again
                    // because the draw can only be handed to a fragment that exists
                    var parentDia = __instance.BulletDiameterMilimeters;
                    var halfChord = 0.5f * ChordMm(bpc, __instance._hit.point,
                        __instance._currentVelocity, parentDia);

                    foreach (var frag in __instance.Fragments)
                    {
                        // re-fragmentation is forbidden by zeroing the instance chance
                        // (anti-recursion, stateless). Pen is not set either: it is
                        // recomputed absolutely when the fragment hits.
                        frag.FragmentationChance = 0f;

                        // one body, one shot: the fragments carry the parent's draw on
                        ShotSpread.Inherit(__instance, frag, halfChord);
                    }

                    return;
                }

                // fallback (model disabled): fragments split the damage budget share equally
                var perFrag = __instance.Damage * share / n;
                foreach (var frag in __instance.Fragments)
                {
                    frag.Damage = perFrag;
                    frag.PenetrationPower = perFragPen;
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(FragmentBudgetPostfix), ex);
            }
        }

        // --- 3. Overpenetration child: speed from the log-drag model's energy balance
        // (the arithmetic lives in BodyExit, the delivery in ShotLifecyclePatches) ---

        private static void OverpenChildPostfix(Shot __instance)
        {
            PatchStats.Hit(nameof(OverpenChildPostfix));
            if (Off)
            {
                return;
            }

            try
            {
                if (!(__instance.HittedBallisticCollider is BodyPartCollider bpc))
                {
                    return; // walls — the obstacle model's
                }

                if (__instance.Fragments.Count == 0)
                {
                    return;
                }

                if (!__instance.IsForwardHit)
                {
                    // a body exit — vanilla, except that the bullet is still the crossing
                    // it was: leaving one box of a part through its back face is not
                    // leaving the part when the next box of the same part overlaps it
                    // (the abdomen's halves over the pelvis), and the chord of the entry
                    // already ran to the part's farthest exit on this line (rule 5)
                    ProjectileState.InheritContinuation(__instance,
                        __instance.Fragments[__instance.Fragments.Count - 1]);
                    return;
                }

                var child = __instance.Fragments[__instance.Fragments.Count - 1];
                var wound = AmmoDataCache.Wound;
                if (PlateClientConfig.PhysDamageModel.Value && wound is { Enabled: true })
                {
                    // The energy balance replaced the vanilla k speed of the child at the
                    // spawn itself (TryChildLaunch → ShotLifecyclePatches), because the
                    // engine builds the child's trajectory table there and overwrites its
                    // velocity out of that table on every tick afterwards — a speed
                    // written here survived until the child's first tick and no longer.
                    // Damage and pen are left alone on purpose: on the next impact the
                    // wound model computes the damage and the penetration model the pen,
                    // both from the actual speed.
                    var dia = __instance.BulletDiameterMilimeters;
                    if (__instance.BulletMassGram <= 0f || dia <= 0f)
                    {
                        return;
                    }

                    // the path this hit was measured on: for a plate, the flesh behind it
                    // — which the child has not crossed yet, so nothing comes off its
                    // neck here and the part it continues into is the flesh's, not the
                    // plate's (the back plate hangs over the pelvis)
                    var path = ResolvePath(bpc, __instance._hit.point,
                        __instance._currentVelocity, dia);
                    var throughPlate = bpc is ArmorPlateCollider;
                    var t = throughPlate ? 0f : path.ChordMm;

                    // same shot, same body, and a projectile does not un-turn: what it
                    // has already crossed comes off its neck
                    ShotSpread.Inherit(__instance, child, t);

                    // and the tissue of this part was charged in full at this entry (the
                    // chord ran to the farthest exit): a hit on another collider of the
                    // same part — the skin of the back, the overlapping pelvis — is the
                    // same wound, and the child says so (docs/MODEL.md, rule 5)
                    ProjectileState.SetContinuation(child, bpc.Player?.ProfileId,
                        (int)path.Part);

                    // and the panels decided in this collision stay decided for it
                    ProjectileState.InheritPanelsPaid(__instance, child);

                    // the speed the child was actually born with, not a second opinion
                    // about it — Speed is the argument the trajectory was built from
                    Overlay.HitFeed.PushHit(bpc.Player as Player,
                        throughPlate
                            ? $"v_out {child.Speed:0} m/s after the plate, into {path.Part}"
                            : $"v_out {child.Speed:0} m/s after {bpc.BodyPartType}");
                    return;
                }

                // fallback: the child carries the F share instead of the vanilla k
                var f = Retention(__instance);
                child.Damage = __instance.Damage * f;
                child.PenetrationPower = __instance.PenetrationPower * f;
            }
            catch (Exception ex)
            {
                LogError(nameof(OverpenChildPostfix), ex);
            }
        }

        private static float _lastErrorLogged;

        private static void LogError(string where, Exception ex)
        {
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Ballistics {where}: {ex}");
        }
    }
}
