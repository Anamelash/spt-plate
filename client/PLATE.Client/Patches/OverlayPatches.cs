using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// Hit data collection. Read-only — game formulas are not changed.
    /// Every handler starts with a check of the live OverlayEnabled toggle: the module
    /// can be turned off via F12 right in raid (to A/B-test frame hitches). The capture
    /// hooks (<see cref="ApplyCapture"/>) are shared with the hit ledger and stand down
    /// only when neither is on.
    /// </summary>
    internal static class OverlayPatches
    {
        /// <summary>
        /// What a hit looked like on arrival — the projectile's energy and speed, and the
        /// armour durability it cost — collected for whoever reads it: the overlay, the
        /// hit ledger, or both. Applied when either is enabled at startup and gated at
        /// runtime on either being on, so turning the overlay off in F12 does not leave the
        /// ledger recording hits without their numbers.
        /// </summary>
        public static void ApplyCapture(Harmony harmony)
        {
            PatchSafe(harmony, PatchTargets.Armor_ApplyDamage, nameof(ArmorApplyDamagePostfix),
                prefixName: nameof(ArmorApplyDamagePrefix));
            PatchSafe(harmony, PatchTargets.Bullet_DegradeOnHit, nameof(BulletDegradePostfix),
                prefixName: nameof(BulletDegradePrefix));
        }

        public static void Apply(Harmony harmony)
        {
            PatchSafe(harmony, PatchTargets.Health_ApplyDamage, nameof(HealthApplyDamagePostfix));

            // Obstacles, on the same method and deliberately as its own hook: it runs
            // after CreateFragments, so it sees what the engine actually decided —
            // the bullet state, the child and its speed — which the gate prefixes
            // upstream cannot, because the child does not exist yet when they run.
            PatchSafe(harmony, PatchTargets.Bullet_DegradeOnHit, nameof(ObstacleHitPostfix));
            PatchSafe(harmony, PatchTargets.Bullet_Overpenetrate, nameof(BulletOverpenPostfix));
            PatchSafe(harmony, PatchTargets.Bullet_Fragment, nameof(BulletFragmentPostfix));

            // Health events via direct postfixes: the vanilla EffectAddedEvent in 0.16.9
            // is dead (nobody invokes it), and subscribing to Died/PartDestroyed did not fire
            PatchSafe(harmony, PatchTargets.Health_Kill, nameof(KillPostfix));
            PatchSafe(harmony, PatchTargets.Health_DestroyBodyPart, nameof(DestroyBodyPartPostfix));
            PatchSafe(harmony, PatchTargets.Health_DoBleed, nameof(DoBleedPostfix));
            PatchSafe(harmony, PatchTargets.Health_DoFracture, nameof(DoFracturePostfix));
        }

        // --- Health events (death, part destruction, bleedings, fractures) ---

        private static readonly System.Collections.Generic.HashSet<string> DeathLogged =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>Per-raid state reset (called by OverlayHud at raid end).</summary>
        public static void ResetRaidState()
        {
            DeathLogged.Clear();
        }

        private static void KillPostfix(ActiveHealthController __instance, EDamageType damageType)
        {
            PatchStats.Hit($"overlay:{nameof(KillPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var victim = __instance.Player;
                if (victim == null || !OverlayHud.PassesFightFilter(victim.ProfileId, null))
                {
                    return;
                }

                // the game calls Kill twice — log the death once
                if (!DeathLogged.Add(victim.ProfileId))
                {
                    return;
                }

                HitFeed.PushFloat(victim.ProfileId, victim.Position + Vector3.up * 1.6f,
                    $"DEAD ({damageType})", new Color(0.9f, 0.15f, 0.15f));
                HitFeed.PushPanel($"{OverlayHud.NameOf(victim)} DIED ({damageType})");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(KillPostfix), ex);
            }
        }

        private static void DestroyBodyPartPostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, EDamageType damageType)
        {
            PatchStats.Hit($"overlay:{nameof(DestroyBodyPartPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var victim = __instance.Player;
                if (victim == null || !OverlayHud.PassesFightFilter(victim.ProfileId, null))
                {
                    return;
                }

                HitFeed.PushFloat(victim.ProfileId, victim.Position + Vector3.up * 1.6f,
                    $"DESTROYED {bodyPart}", new Color(1f, 0.6f, 0.1f));
                HitFeed.PushPanel($"{OverlayHud.NameOf(victim)} part destroyed: {bodyPart} ({damageType})");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(DestroyBodyPartPostfix), ex);
            }
        }

        private static void DoBleedPostfix(ActiveHealthController __instance,
            bool isHeavy, EBodyPart bodyPart)
        {
            PatchStats.Hit($"overlay:{nameof(DoBleedPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var victim = __instance.Player;
                if (victim == null || !OverlayHud.PassesFightFilter(victim.ProfileId, null))
                {
                    return;
                }

                var name = isHeavy ? "HeavyBleeding" : "LightBleeding";
                HitFeed.PushFloat(victim.ProfileId, victim.Position + Vector3.up * 1.75f,
                    $"+{name} {bodyPart}", new Color(1f, 0.45f, 0.35f));
                HitFeed.PushPanel($"{OverlayHud.NameOf(victim)} +{name} {bodyPart}");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(DoBleedPostfix), ex);
            }
        }

        private static void DoFracturePostfix(ActiveHealthController __instance, EBodyPart bodyPart)
        {
            PatchStats.Hit($"overlay:{nameof(DoFracturePostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var victim = __instance.Player;
                if (victim == null || !OverlayHud.PassesFightFilter(victim.ProfileId, null))
                {
                    return;
                }

                HitFeed.PushFloat(victim.ProfileId, victim.Position + Vector3.up * 1.75f,
                    $"+Fracture {bodyPart}", new Color(1f, 0.45f, 0.35f));
                HitFeed.PushPanel($"{OverlayHud.NameOf(victim)} +Fracture {bodyPart}");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(DoFracturePostfix), ex);
            }
        }

        private static void PatchSafe(Harmony harmony, MethodBase target, string postfixName,
            string prefixName = null)
        {
            if (target == null)
            {
                PatchStats.MarkFailed(null, $"overlay:{postfixName}", "target not resolved");
                Plugin.Log.LogError($"[PLATE] Overlay: target for {postfixName} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: prefixName == null
                        ? null
                        : new HarmonyMethod(typeof(OverlayPatches), prefixName),
                    postfix: new HarmonyMethod(typeof(OverlayPatches), postfixName));
                PatchStats.Track(harmony, target, $"overlay:{postfixName}");
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, $"overlay:{postfixName}", ex.Message);
                Plugin.Log.LogError($"[PLATE] Overlay: failed to patch {target.Name}: {ex.Message}");
            }
        }

        private static bool Off => !PlateClientConfig.OverlayEnabled.Value;

        /// <summary>The hit ledger is a second reader of what the capture hooks collect.</summary>
        private static bool LedgerOn => PlateClientConfig.CorpseHealthTab.Value;

        /// <summary>
        /// Which projectile this is, for the journal and for stitching an impact to the
        /// damage it caused.
        ///
        /// The same serial the obstacle journal uses, and for the same reason: this used
        /// to be built from `RandomSeed`, which looks like an identity and is not one —
        /// a primary shot draws it from a range of 512, so the pellets of one volley
        /// share it routinely. A label that collides is a nuisance; a STITCH that
        /// collides attributes one bullet's damage to another, which is worse, and this
        /// value is what ties `BulletImpact` to `ApplyDamage`.
        /// </summary>
        private static string ChainOf(Shot shot)
        {
            return HitFeed.ShotId(shot);
        }

        /// <summary>
        /// Far enough up a projectile's ancestry to cover any real chain — a bullet through
        /// a body, a wall and a body again is a handful of links — and short enough that a
        /// chain the pool had tangled could not hold the frame.
        /// </summary>
        private const int MaxAncestry = 64;

        /// <summary>
        /// Which projectile of the shot reached this body. A piece of anything that broke up
        /// on the way is a fragment, however far down the chain; the same bullet coming out
        /// of another part of this same body is "through"; anything else — including a
        /// bullet that crossed a wall or bounced first — is the bullet arriving.
        /// </summary>
        internal static HitRole RoleOf(Shot shot, IPlayer victim)
        {
            var s = shot;
            for (var i = 0; i < MaxAncestry && s?.Parent != null; i++, s = s.Parent)
            {
                if (s.Parent.BulletState == Shot.EBulletState.FragmentationHit)
                {
                    return HitRole.Fragment;
                }
            }

            var parent = shot.Parent;
            return parent != null && parent.BulletState == Shot.EBulletState.DeviationHit &&
                   parent.HittedBallisticCollider is BodyPartCollider body &&
                   ReferenceEquals(body.Player, victim)
                ? HitRole.Through
                : HitRole.Bullet;
        }

        private static string FlagsOf(Shot shot)
        {
            var f = "";
            if (shot.AvoidAdditionalDamage)
            {
                f += "AVOID ";
            }

            if (shot.DelayedDamage)
            {
                f += "DELAY ";
            }

            return f;
        }

        // --- Final body-part damage (player and bots) ---

        private static void HealthApplyDamagePostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, float damage, DamageInfo damageInfo, float __result)
        {
            PatchStats.Hit($"overlay:{nameof(HealthApplyDamagePostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var victim = __instance.Player;
                if (victim == null)
                {
                    return;
                }

                var aggressorId = damageInfo.Player?.iPlayer?.ProfileId;
                if (!OverlayHud.PassesFightFilter(victim.ProfileId, aggressorId))
                {
                    return;
                }

                // chronic ticks (bleedings, dehydration etc.) are spam:
                // 7 lines per tick with a destroyed part. Log only in verbose.
                var dtName = damageInfo.DamageType.ToString();
                if (!PlateClientConfig.VerboseLog.Value && VictimLedger.IsChronic(dtName))
                {
                    return;
                }

                // The return value is actual total health loss. Zero is a real
                // result (e.g. rejected damage), not a missing-value sentinel.
                var applied = Mathf.Max(0f, __result);
                var blocked = damageInfo.BlockedBy.HasValue;
                var tag = blocked ? "BLUNT" : dtName;
                var hasBabtBreakdown = BallisticsPatches.TryGetActiveBabtBreakdown(
                    victim as Player, damageInfo, out var woundHp, out var babtHp);
                if (hasBabtBreakdown)
                {
                    tag += " BABT";
                }

                var extra = "";
                if (HitFeed.TryConsumeImpact(victim.ProfileId, HitReader.Overlay, out var imp))
                {
                    extra = $" {imp.ChainId} {imp.Flags}{imp.EnergyJ:0}J {imp.SpeedMs:0}m/s pen{imp.PenPower:0.#}";
                    if (!string.IsNullOrEmpty(imp.Tag))
                    {
                        tag += " " + imp.Tag;
                    }
                }

                var hpAfter = "";
                try
                {
                    var hp = __instance.GetBodyPartHealth(bodyPart, false);
                    hpAfter = $" hp {hp.Current:0.#}/{hp.Maximum:0}";
                }
                catch
                {
                    // not critical
                }

                if (!victim.IsYourPlayer)
                {
                    var color = blocked ? new Color(0.75f, 0.75f, 0.75f) : Color.white;
                    HitFeed.PushFloat(victim.ProfileId, victim.Position + Vector3.up * 1.9f,
                        $"-{applied:0.#} {bodyPart} [{tag}]", color);
                }

                HitFeed.PushPanel(
                    $"{OverlayHud.NameOf(victim)} {bodyPart} -{applied:0.#} (raw {damageInfo.Damage:0.#})" +
                    $"{hpAfter} [{tag}]{extra}");

                // A marker where the bullet actually landed. Filtered hard on "I fired
                // it" rather than through PassesFightFilter: the tool is specified as
                // the player's own shots, and its filter must not move when someone
                // turns off "Only my fights" to watch a bot fight.
                //
                // F/B share the actual health loss in proportion to their input
                // contributions. Extended can supply both on a penetrating hit.
                // A is separate: actual durability loss across the armor stack.
                if (PlateClientConfig.MarkersEnabled.Value &&
                    LocalPlayerRef.IsShooter(aggressorId))
                {
                    // hung on the bone the bullet actually hit, so it travels with the
                    // body: a marker left at the world point a target has since walked
                    // away from is evidence about nothing. The bone comes from the
                    // ballistics side — the damage event knows the victim and the number
                    // but not where on the rig it landed.
                    HitMarkers.Add(damageInfo.HitPoint, damageInfo.Direction,
                        HitMarkerDamage.Label(applied, blocked, hasBabtBreakdown,
                            woundHp, babtHp, HitMarkerDamage.ConsumeArmor(victim,
                                damageInfo.HittedBallisticCollider)),
                        blocked ? HitMarkers.BodyBlocked : HitMarkers.BodyPenetrated,
                        BallisticsPatches.HitBoneThisFrame);
                }
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(HealthApplyDamagePostfix), ex);
            }
        }

        // --- Armor: how much it shaved off, penetrated or not ---

        private struct ArmorOverlayState
        {
            public float Damage;
            public float Durability;
        }

        private static void ArmorApplyDamagePrefix(ArmorComponent __instance,
            ref DamageInfo damageInfo, out ArmorOverlayState __state)
        {
            __state = new ArmorOverlayState
            {
                Damage = damageInfo.Damage,
                Durability = __instance.Repairable.Durability,
            };
        }

        [HarmonyPriority(Priority.Last)]
        private static void ArmorApplyDamagePostfix(ArmorComponent __instance,
            ref DamageInfo damageInfo, ArmorOverlayState __state, float __result)
        {
            PatchStats.Hit($"overlay:{nameof(ArmorApplyDamagePostfix)}");
            if (Off && !LedgerOn)
            {
                return;
            }

            try
            {
                // Runs after physical durability correction, not the vanilla loss. The slot
                // the piece sits in says which plate or pack it was (the ledger's F/B/L/R).
                HitMarkerDamage.RecordArmor(damageInfo.HittedBallisticCollider,
                    __state.Durability, __instance.Repairable.Durability,
                    __instance.Item?.CurrentAddress?.Container?.ID);
                if (Off)
                {
                    return; // the panel line is the overlay's own
                }

                var aggressorId = damageInfo.Player?.iPlayer?.ProfileId;
                if (!OverlayHud.PassesFightFilter(null, aggressorId))
                {
                    return;
                }

                var status = damageInfo.BlockedBy.HasValue ? "BLOCK" : "PEN";
                HitFeed.PushPanel(
                    $"  armor c{__instance.ArmorClass} [{status}] dmg {__state.Damage:0.#} -> {damageInfo.Damage:0.#} " +
                    $"(ret {__result:0.#}) dura {__instance.Repairable.Durability:0.#}/" +
                    $"{__instance.Repairable.MaxDurability:0.#}");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(ArmorApplyDamagePostfix), ex);
            }
        }

        // --- Bullet level: energy at impact, overpenetration, fragmentation ---

        // The state on arrival, taken before HandleCollision: the armour decision inside it
        // rewrites the round's mass and speed (what is left after the plate), and a postfix
        // reading them afterwards booked a .408 that met a plate at 1095 m/s as 287 J.
        private static Shot _arrivalShot;
        private static int _arrivalFrame = -1;
        private static float _arrivalSpeedMs;
        private static float _arrivalMassGram;

        private static void BulletDegradePrefix(Shot __instance)
        {
            PatchStats.Hit($"overlay:{nameof(BulletDegradePrefix)}");
            try
            {
                _arrivalShot = __instance;
                _arrivalFrame = Time.frameCount;
                _arrivalSpeedMs = __instance._currentVelocity.magnitude;
                _arrivalMassGram = __instance.BulletMassGram;
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(BulletDegradePrefix), ex);
            }
        }

        private static void BulletDegradePostfix(Shot __instance)
        {
            PatchStats.Hit($"overlay:{nameof(BulletDegradePostfix)}");
            NoteLagArrival(__instance);
            if (Off && !LedgerOn)
            {
                return;
            }

            try
            {
                var bpc = __instance.HittedBallisticCollider as BodyPartCollider;
                var victimId = bpc?.Player?.ProfileId;
                if (victimId == null)
                {
                    return;
                }

                // the fight filter is the overlay's: the ledger records everyone, so with
                // it on the impact is kept whoever fired, and the overlay applies its
                // filter again where it reads
                if (!LedgerOn &&
                    !OverlayHud.PassesFightFilter(victimId, __instance.PlayerProfileID))
                {
                    return;
                }

                var arrived = ReferenceEquals(_arrivalShot, __instance) && _arrivalFrame == Time.frameCount;
                var v = arrived ? _arrivalSpeedMs : __instance._currentVelocity.magnitude;
                var massGram = arrived ? _arrivalMassGram : __instance.BulletMassGram;
                var e = 0.5f * (massGram / 1000f) * v * v;
                HitFeed.RememberImpact(victimId, new HitFeed.BulletImpact
                {
                    EnergyJ = e,
                    SpeedMs = v,
                    PenPower = __instance.PenetrationPower,
                    ChainId = ChainOf(__instance),
                    Flags = FlagsOf(__instance),
                    Tag = "",
                    Role = RoleOf(__instance, bpc.Player),
                    Pellets = (__instance.Ammo?.Template as AmmoTemplate)?.ProjectileCount ?? 1,
                });
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(BulletDegradePostfix), ex);
            }
        }

        /// <summary>
        /// The damage lag's half of the arrival: the energy the projectile brought to the
        /// body — before armour, so a stop and a pierce of the same round lag alike — and
        /// its draw of the delay. Not gated on the overlay or the ledger: the lag is a
        /// mechanic, not an instrument.
        /// </summary>
        private static void NoteLagArrival(Shot shot)
        {
            try
            {
                var victimId = (shot.HittedBallisticCollider as BodyPartCollider)?.Player?.ProfileId;
                if (victimId == null)
                {
                    return;
                }

                var arrived = ReferenceEquals(_arrivalShot, shot) && _arrivalFrame == Time.frameCount;
                var v = arrived ? _arrivalSpeedMs : shot._currentVelocity.magnitude;
                var massGram = arrived ? _arrivalMassGram : shot.BulletMassGram;

                // the shot's own stream, mixed twice so it is not the draw the barrier
                // model already takes from the once-mixed seed
                var u = shot.Randoms.GetRandomFloat(
                    EFT.Utilities.FastRndom.RandomizeInt(EFT.Utilities.FastRndom.RandomizeInt(shot.RandomSeed)));
                Blood.DamageLagSystem.NoteArrival(victimId, 0.5f * (massGram / 1000f) * v * v, u);
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(NoteLagArrival), ex);
            }
        }

        /// <summary>
        /// Everything the player's shots meet that is not a person: one journal line and
        /// one world marker per interaction, penetration, stop and bounce alike.
        ///
        /// Deliberately not gated on the obstacle module. Its whole value during the
        /// module's own smoke test is that the same instrument reads the vanilla tract
        /// and the modelled one, so "before" and "after" are the same measurement.
        ///
        /// A postfix on HandleCollision runs after CreateFragments, which is what makes
        /// the outgoing state readable at all: the child exists, the bullet state is
        /// final, and the obstacle model's verdict for this collision is still on its
        /// slot.
        /// </summary>
        private static void ObstacleHitPostfix(Shot __instance)
        {
            PatchStats.Hit($"overlay:{nameof(ObstacleHitPostfix)}");
            var mode = PlateClientConfig.ObstacleLog.Value;
            var wantSurvey = mode == ObstacleLogMode.Aggregated;

            // Neither obstacle journal answers to the overlay's own live toggle. The
            // survey never did, on the argument that turning the overlay off mid-walk to
            // save frames must not silently stop a measurement — and the per-hit line
            // did, for no reason anyone wrote down. The raid that found it produced 1 142
            // model lines and ZERO engine lines, so the one comparison the two channels
            // exist for ("what the model decided" against "what the game then did") could
            // not be made at all.
            var wantLine = mode == ObstacleLogMode.EveryHit;
            if (Off && !wantSurvey && !wantLine)
            {
                return;
            }

            try
            {
                var collider = __instance.HittedBallisticCollider;
                if (collider == null || collider is BodyPartCollider)
                {
                    return; // bodies have their own marker, on the damage event
                }

                if (!LocalPlayerRef.IsShooter(__instance.PlayerProfileID))
                {
                    return; // the spec is the player's own shots, and a firefight is loud
                }

                // The far face of a crossing the model already charged. Both instruments
                // fire on every COLLISION, and without this they report a free exit as a
                // second, full-price crossing: two markers six centimetres apart, both
                // labelled with the whole thickness, and n=8 on a door four shots went
                // through.
                var freeExit = ObstaclePatches.FreeExitThisHit(__instance, collider);

                if (wantSurvey)
                {
                    var got = ObstaclePatches.TryMeasureThicknessMm(__instance, out var chord);
                    ObstacleSurvey.Note(
                        Singleton<GameWorld>.Instance?.LocationId ?? "?",
                        NameOfObject(collider),
                        ParentChain(collider),
                        ObstaclePatches.MaterialOf(collider),
                        collider.PenetrationLevel,
                        chord, __instance._hitCosDirectionToNormal, got,
                        Time.time, freeExit);
                }

                var wantMarker = !Off && PlateClientConfig.MarkersEnabled.Value;
                if (!wantMarker && !wantLine)
                {
                    return;
                }

                var state = __instance.BulletState.ToString();
                var stopped = state == nameof(Shot.EBulletState.StopHit);
                var ricochet = state == nameof(Shot.EBulletState.RicochetHit);

                var vIn = __instance._currentVelocity.magnitude;
                var dirIn = __instance._currentVelocity.sqrMagnitude > 1e-8f
                    ? __instance._currentVelocity.normalized
                    : __instance.Direction;

                var child = __instance.Fragments.Count > 0
                    ? __instance.Fragments[__instance.Fragments.Count - 1]
                    : null;

                float? vOut = null;
                float? devDeg = null;
                if (child != null)
                {
                    vOut = child._currentVelocity.magnitude;
                    if (child._currentVelocity.sqrMagnitude > 1e-8f)
                    {
                        devDeg = Vector3.Angle(dirIn, child._currentVelocity.normalized);
                    }
                }

                if (wantLine)
                {
                    // into the obstacle file, next to the model's own line for the same
                    // collision and never into the event journals: walls were most of
                    // those by volume and the event journal is about what happens to
                    // bodies. Sitting in the same file is also what makes the two
                    // readings of one collision comparable at a glance.
                    ObstacleSurvey.LogLine(WallJournal.Line(
                        ObstaclePatches.MaterialOf(collider),
                        NameOfObject(collider),
                        collider.PenetrationLevel,
                        collider.PenetrationChance,
                        collider.RicochetChance,
                        collider.FragmentationChance,
                        BallisticsPatches.AmmoLabel(__instance),
                        vIn, vOut, devDeg,
                        WallJournal.EffectOf(state, ObstaclePatches.DeformedThisHit(__instance)),
                        !stopped && !ricochet,
                        ParentChain(collider), HitFeed.ShotId(__instance), freeExit));
                }

                if (wantMarker)
                {
                    // What it was and how much of it there was. The verdict is already in
                    // the colour — green through, red stopped, yellow bounced — so
                    // spelling it out again in the label wastes the one line of text the
                    // marker gets. What the colour cannot say is the number the whole
                    // decision rests on: the thickness the model charged for, which for a
                    // shell is its wall and NOT the chord through the object. Showing the
                    // chord there reads as a contradiction — 900 mm of tyre with a hole
                    // through it — and the marker is meant to explain the verdict.
                    var text = ObstaclePatches.MaterialOf(collider);
                    if (freeExit)
                    {
                        // no thickness at all here, because none was charged: the label
                        // used to repeat the entry face's figure and read as a second
                        // full-price crossing of the same wall. One letter rather than a
                        // word — the marker gets one line, and this one has to be
                        // readable next to a neighbour that does carry a number
                        text += " F";
                    }
                    else if (ObstaclePatches.TryThicknessUsedMm(__instance, collider, out var mm,
                                 out var measured))
                    {
                        // where it came from, in one character: the book and the scene
                        // disagreeing is the thing being debugged
                        text += $" {mm:0.#}mm{(measured ? "" : "*")}";
                    }

                    var color = freeExit
                        ? HitMarkers.WallFreeExit
                        : ricochet
                            ? HitMarkers.WallRicochet
                            : stopped
                                ? HitMarkers.WallStopped
                                : HitMarkers.WallPenetrated;
                    HitMarkers.Add(__instance.HitPoint, dirIn, text, color);
                }
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(ObstacleHitPostfix), ex);
            }
        }

        /// <summary>
        /// Which object in the scene this was. The whole point of the journal is that a
        /// collider carries whatever numbers its designer gave it, so the line has to
        /// say which door on which map produced them.
        /// </summary>
        private static string NameOfObject(BallisticCollider collider)
        {
            try
            {
                return collider.gameObject != null ? collider.gameObject.name : "?";
            }
            catch
            {
                return "?";
            }
        }

        /// <summary>
        /// The collider's ancestry, immediate parent first, two levels. Needed because
        /// half the maps name the collider itself nothing at all — Factory writes
        /// `Cistern_01_A_BALLISTIC_metalthick`, Shoreline writes `metal` — and the
        /// prop's real name then lives a transform or two up. Two levels rather than
        /// one for the same reason: the immediate parent is often a grouping node
        /// ("Colliders"), and the name after it is the one the survey is for.
        /// </summary>
        private static string ParentChain(BallisticCollider collider)
        {
            try
            {
                var t = collider.transform != null ? collider.transform.parent : null;
                if (t == null)
                {
                    return "-";
                }

                var chain = t.name;
                if (t.parent != null)
                {
                    chain += "/" + t.parent.name;
                }

                return chain;
            }
            catch
            {
                return "-";
            }
        }

        private static void BulletOverpenPostfix(Shot __instance)
        {
            PatchStats.Hit($"overlay:{nameof(BulletOverpenPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var bpc = __instance.HittedBallisticCollider as BodyPartCollider;
                var victimId = bpc?.Player?.ProfileId;
                if (victimId == null ||
                    !OverlayHud.PassesFightFilter(victimId, __instance.PlayerProfileID))
                {
                    return;
                }

                var child = __instance.Fragments.Count > 0
                    ? __instance.Fragments[__instance.Fragments.Count - 1]
                    : null;
                var k = child != null && __instance.Damage > 0.01f
                    ? child.Damage / __instance.Damage
                    : 0f;
                HitFeed.AmendImpactTag(victimId, $"OVERPEN k={k:0.00}");
                HitFeed.PushPanel(
                    $"  overpen {ChainOf(__instance)} {bpc.BodyPartType} " +
                    $"{(__instance.IsForwardHit ? "fwd" : "back")} k={k:0.00} " +
                    $"(dmg {__instance.Damage:0.#} -> {child?.Damage ?? 0f:0.#}) {FlagsOf(__instance)}");
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(BulletOverpenPostfix), ex);
            }
        }

        private static void BulletFragmentPostfix(Shot __instance)
        {
            PatchStats.Hit($"overlay:{nameof(BulletFragmentPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var bpc = __instance.HittedBallisticCollider as BodyPartCollider;
                var victimId = bpc?.Player?.ProfileId;
                if (victimId == null ||
                    !OverlayHud.PassesFightFilter(victimId, __instance.PlayerProfileID))
                {
                    return;
                }

                var n = __instance.Fragments.Count;
                if (n > 0)
                {
                    HitFeed.AmendImpactTag(victimId, $"FRAG x{n}");
                    HitFeed.PushPanel(
                        $"  fragmentation {ChainOf(__instance)} {bpc.BodyPartType} x{n}");
                }
            }
            catch (Exception ex)
            {
                LogPatchError(nameof(BulletFragmentPostfix), ex);
            }
        }

        private static float _lastErrorLogged;

        private static void LogPatchError(string where, Exception ex)
        {
            // avoid spamming the log if something is systemically broken
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Overlay {where}: {ex}");
        }
    }
}
