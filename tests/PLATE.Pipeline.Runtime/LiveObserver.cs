using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using PLATE.Client;
using UnityEngine;

namespace PLATE.Pipeline.Runtime
{
    internal static class LiveObserver
    {
        private sealed class Identity { public long Generation; }
        private static readonly ConditionalWeakTable<Shot, Identity> Identities = new ConditionalWeakTable<Shot, Identity>();
        private static long _generation;
        private static long _ordinal;
        private static long _contact;
        [ThreadStatic] private static Stack<Shot> _delivery;
        [ThreadStatic] private static Stack<long> _collision;
        [ThreadStatic] private static Stack<Shot> _collisionShots;
        internal static bool Enabled;
        internal static string Scope = "raid";
        internal static RuntimeReport Report;
        private const int EventLimit = 50000;

        internal static void Install(Harmony harmony, RuntimeReport report)
        {
            Report = report;
            Patch(harmony, PatchTargets.Bullet_Create, null, nameof(CreatePost));
            Patch(harmony, PatchTargets.Bullet_Overpenetrate, null, nameof(ChildReadyPost));
            Patch(harmony, PatchTargets.Bullet_DegradeOnHit, nameof(CollisionPre), null, nameof(CollisionFinally));
            Patch(harmony, AccessTools.Method(typeof(GameWorld), "ShotDelegate"), nameof(DeliveryPre), null, nameof(DeliveryFinally));
            Patch(harmony, PatchTargets.Armor_SetPenetrationStatus, nameof(ArmorPre), nameof(ArmorPost));
            Patch(harmony, AccessTools.Method(RuntimeAccess.Type("Patches.BallisticsPatches"), "PhysicalArmorDecision"),
                nameof(PhysicalArmorPre), nameof(PhysicalArmorPost));
            var fallback = AccessTools.Method(RuntimeAccess.Type("Patches.BallisticsPatches"), "TryEvaluateBabtEstimateFallback");
            if (fallback != null) Patch(harmony, fallback, null, nameof(BabtFallbackPost));
            else Report.AbsentOptionalProbes.Add("TryEvaluateBabtEstimateFallback: absent from loaded client");
            Patch(harmony, PatchTargets.Armor_ApplyDamage, nameof(ArmorApplyPre), nameof(ArmorApplyPost));
            Patch(harmony, AccessTools.Method(typeof(ArmorComponent), "ApplyDurabilityDamage"),
                nameof(DurabilityPre), nameof(DurabilityPost));
            Patch(harmony, PatchTargets.DamageInfo_CtorFromShot, null, nameof(DamagePost));
            Patch(harmony, PatchTargets.BodyPart_IsPenetrated, null, nameof(PenetratedPost));
            Patch(harmony, PatchTargets.Player_ApplyDamageInfo, nameof(HealthPre), nameof(HealthPost), prefixPriority: Priority.Last);
            Patch(harmony, PatchTargets.Health_ApplyDamage, null, nameof(HealthReturnPost));
        }

        private static void Patch(Harmony harmony, MethodBase target, string prefix, string postfix,
            string finalizer = null, int prefixPriority = Priority.First)
        {
            if (target == null) { Report.ObserverErrors.Add("missing target for " + (prefix ?? postfix)); return; }
            HarmonyMethod Hook(string name, int priority) => name == null ? null : new HarmonyMethod(typeof(LiveObserver), name)
            {
                priority = priority,
                after = priority == Priority.Last ? new[] { PLATE.Client.Plugin.Guid } : new string[0],
            };
            try
            {
                harmony.Patch(target, Hook(prefix, prefixPriority), Hook(postfix, Priority.Last),
                    finalizer: Hook(finalizer, Priority.Last));
                Report.InstalledProbes.Add(target.DeclaringType.FullName + "." + target.Name);
            }
            catch (Exception ex) { Report.ObserverErrors.Add(target.Name + ": " + ex); }
        }

        private static void Observe(Action action)
        {
            if (!Enabled || Report == null) return;
            try { action(); }
            catch (Exception ex) { Report.ObserverErrors.Add(ex.ToString()); }
        }

        private static Shot Delivering => _delivery != null && _delivery.Count > 0 ? _delivery.Peek() : null;
        private static Shot Current => Delivering ?? (_collisionShots != null && _collisionShots.Count > 0 ? _collisionShots.Peek() : null);
        private static long Contact => _collision != null && _collision.Count > 0 ? _collision.Peek() : 0;

        private static PipelineEvent Event(string kind, Shot shot, BodyPartCollider body = null)
        {
            body = body ?? shot?.HittedBallisticCollider as BodyPartCollider;
            return new PipelineEvent
            {
                Ordinal = ++_ordinal, Contact = Contact, Frame = Time.frameCount, Kind = kind, Scope = Scope,
                Out = State(shot), Victim = body?.Player?.ProfileId,
                Part = body?.BodyPartType.ToString(), ColliderType = body?.BodyPartColliderType.ToString(),
                ColliderId = body == null ? null : body.GetInstanceID().ToString(),
                Plate = body is ArmorPlateCollider, Forward = shot?.IsForwardHit ?? false,
                Avoid = shot?.AvoidAdditionalDamage ?? false, Hit = shot == null ? null : Vec(shot.HitPoint),
            };
        }

        private static void Add(PipelineEvent e)
        {
            if (Report.Events.Count < EventLimit) Report.Events.Add(e);
            else Report.DroppedEvents++;
        }

        internal static ProjectileSnapshot State(Shot shot)
        {
            if (shot == null) return null;
            if (!Identities.TryGetValue(shot, out var id))
            {
                id = new Identity { Generation = ++_generation };
                Identities.Add(shot, id);
            }
            var parent = shot.Parent != null && Identities.TryGetValue(shot.Parent, out var pid) ? pid.Generation : 0;
            var x = SnapshotX(shot);
            var yawArgs = new object[] { shot, 0f };
            var hasYaw = (bool)RuntimeAccess.Call("Ballistics.ProjectileState", "TryGetYaw", yawArgs);
            return new ProjectileSnapshot
            {
                Generation = id.Generation, ParentGeneration = parent, Seed = shot.RandomSeed,
                MassG = shot.BulletMassGram, DiameterMm = shot.BulletDiameterMilimeters,
                Speed = shot._currentVelocity.magnitude, X = x, Yaw = hasYaw ? Convert.ToDouble(yawArgs[1]) : 0,
                Position = Vec(shot.CurrentPosition), Direction = Vec(shot._currentVelocity.normalized),
                State = shot.BulletState.ToString(), BlockedBy = shot.BlockedBy?.ToString(),
                DeflectedBy = shot.DeflectedBy?.ToString(),
            };
        }

        private static double[] Vec(Vector3 v) => new double[] { v.x, v.y, v.z };

        private static double SnapshotX(Shot shot)
        {
            // Never trigger AmmoDataCache.EnsureLoaded/HTTP from an observation.
            var owner = RuntimeAccess.Field("Patches.BallisticsPatches", "_xOvrShot");
            var frame = RuntimeAccess.Field("Patches.BallisticsPatches", "_xOvrFrame");
            if (ReferenceEquals(owner, shot) && frame is int f && f == Time.frameCount)
                return Convert.ToDouble(RuntimeAccess.Field("Patches.BallisticsPatches", "_xOvrValue"));
            var depth = 0;
            for (var s = shot; s != null && depth++ < 128; s = s.Parent)
            {
                var args = new object[] { s, 0f };
                if ((bool)RuntimeAccess.Call("Ballistics.ProjectileState", "TryGetX", args))
                    return Convert.ToDouble(args[1]);
            }
            var data = RuntimeAccess.Field("Ballistics.AmmoDataCache", "_data") as System.Collections.IDictionary;
            var key = shot.Ammo?.TemplateId.ToString();
            if (data != null && key != null && data.Contains(key) && data[key] != null)
                return Convert.ToDouble(data[key].GetType().GetProperty("X").GetValue(data[key]));
            return double.NaN; // Missing evidence is never replaced with a fabricated X.
        }

        private static void CreatePost(Shot __result, Shot parent)
        {
            Observe(() =>
            {
                Identities.Remove(__result);
                Identities.Add(__result, new Identity { Generation = ++_generation });
                var e = Event("create", __result, parent?.HittedBallisticCollider as BodyPartCollider);
                e.In = State(parent);
                if (__result.TrajectoryInfo != null)
                {
                    e.TableSpeed = __result.TrajectoryInfo.zeroPoint.velocity.magnitude;
                    e.TableMassG = __result.TrajectoryInfo.bulletMassKg * 1000;
                    e.TableDiameterMm = __result.TrajectoryInfo.bulletDiameterM * 1000;
                }
                if (parent?.HittedBallisticCollider is ArmorPlateCollider plate &&
                    parent.BulletState == Shot.EBulletState.DeviationHit && plate.Collider is BoxCollider box)
                {
                    var entry = box.transform.InverseTransformPoint(parent.HitPoint) - box.center;
                    var dir = box.transform.InverseTransformVector(__result.Direction.normalized);
                    var half = box.size * 0.5f;
                    var exitDistance = float.PositiveInfinity;
                    for (var axis = 0; axis < 3; axis++)
                    {
                        if (Math.Abs(dir[axis]) < 1e-8) continue;
                        var t = ((dir[axis] > 0 ? half[axis] : -half[axis]) - entry[axis]) / dir[axis];
                        if (t > 1e-6) exitDistance = Math.Min(exitDistance, t);
                    }
                    if (!float.IsInfinity(exitDistance))
                        e.ExpectedPlateOrigin = Vec(parent.HitPoint + __result.Direction.normalized * (exitDistance + 0.002f));
                }
                Add(e);
            });
        }

        private static void CollisionPre(Shot __instance, out bool __state)
        {
            __state = Enabled;
            if (!__state) return;
            (_collision ?? (_collision = new Stack<long>())).Push(++_contact);
            (_collisionShots ?? (_collisionShots = new Stack<Shot>())).Push(__instance);
        }

        private static void ChildReadyPost(Shot __instance)
        {
            Observe(() =>
            {
                if (__instance.Fragments.Count == 0) return;
                var child = __instance.Fragments[__instance.Fragments.Count - 1];
                var body = __instance.HittedBallisticCollider as BodyPartCollider;
                var e = Event("child-ready", child, body);
                e.In = State(__instance);
                if (body?.Player != null)
                    e.Continuation = (bool)RuntimeAccess.Call("Ballistics.ProjectileState", "IsContinuationOf",
                        child, body.Player.ProfileId, (int)body.BodyPartType);
                Add(e);
            });
        }

        private static void CollisionFinally(Shot __instance, bool __state)
        {
            if (!__state) return;
            Observe(() => Add(Event("collision", __instance)));
            if (_collision != null && _collision.Count > 0) _collision.Pop();
            if (_collisionShots != null && _collisionShots.Count > 0) _collisionShots.Pop();
        }

        private static void DeliveryPre(Shot shotResult, out bool __state)
        {
            __state = Enabled;
            if (!__state) return;
            (_delivery ?? (_delivery = new Stack<Shot>())).Push(shotResult);
            Observe(() => Add(Event("dispatch", shotResult)));
        }

        private static void DeliveryFinally(bool __state)
        {
            if (__state && _delivery != null && _delivery.Count > 0) _delivery.Pop();
        }

        private static void ArmorPre(ArmorComponent __instance, Shot shot, out PipelineEvent __state)
        {
            CaptureArmor(__instance, shot, "armor-gate", out __state);
        }

        private static void PhysicalArmorPre(ArmorComponent armor, Shot shot, out PipelineEvent __state)
        {
            CaptureArmor(armor, shot, "armor-decision", out __state);
        }

        private static void CaptureArmor(ArmorComponent __instance, Shot shot, string kind, out PipelineEvent __state)
        {
            PipelineEvent state = null;
            Observe(() =>
            {
                state = Event(kind, shot);
                state.In = State(shot);
                state.Item = __instance.Item.Id.ToString();
                state.Template = __instance.Item.TemplateId.ToString();
                state.ArmorMaterial = __instance.Template.ArmorMaterial.ToString();
                state.PlateMask = __instance.ArmorPlateCollidersMask != 0;
                state.DurabilityBefore = __instance.Repairable.Durability;
            });
            __state = state;
        }

        private static void ArmorPost(ArmorComponent __instance, Shot shot, PipelineEvent __state)
        {
            if (__state == null) return;
            Observe(() =>
            {
                __state.Out = State(shot);
                __state.DurabilityAfter = __instance.Repairable.Durability;
                Add(__state);
            });
        }

        private static void PhysicalArmorPost(ArmorComponent armor, Shot shot, PipelineEvent __state)
        {
            ArmorPost(armor, shot, __state);
        }

        private static void BabtFallbackPost(object[] __args, bool __result)
        {
            if (!__result || Delivering == null) return;
            Observe(() =>
            {
                var e = Event("babt-fallback", Delivering);
                e.BabtMode = (RuntimeAccess.Field("PlateClientConfig", "BabtMode") as BepInEx.Configuration.ConfigEntryBase)?.BoxedValue.ToString();
                e.BabtOutcome = "TRANSFER_ESTIMATE_FALLBACK";
                foreach (var arg in __args)
                {
                    if (arg == null || arg.GetType().Name != "PendingBabtInjury") continue;
                    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    e.Blunt = Convert.ToDouble(arg.GetType().GetField("DamageHp", flags).GetValue(arg));
                    e.BodyWorkJ = Convert.ToDouble(arg.GetType().GetField("BodyWorkJ", flags).GetValue(arg));
                }
                Add(e);
            });
        }

        private static void ArmorApplyPre(ArmorComponent __instance, out PipelineEvent __state)
        {
            PipelineEvent state = null;
            if (Delivering != null) Observe(() =>
            {
                state = Event("armor-apply", Delivering);
                state.Item = __instance.Item.Id.ToString();
                state.DurabilityBefore = __instance.Repairable.Durability;
            });
            __state = state;
        }

        private static void ArmorApplyPost(ArmorComponent __instance, PipelineEvent __state)
        {
            if (__state == null) return;
            Observe(() => { __state.DurabilityAfter = __instance.Repairable.Durability; Add(__state); });
        }

        private static void DurabilityPre(ArmorComponent __instance, out PipelineEvent __state)
        {
            PipelineEvent state = null;
            if (Current != null) Observe(() =>
            {
                state = Event("armor-durability", Current);
                state.Item = __instance.Item.Id.ToString();
                state.DurabilityBefore = __instance.Repairable.Durability;
            });
            __state = state;
        }

        private static void DurabilityPost(ArmorComponent __instance, PipelineEvent __state)
        {
            if (__state == null) return;
            Observe(() => { __state.DurabilityAfter = __instance.Repairable.Durability; Add(__state); });
        }

        private static void DamagePost(DamageInfo __instance, Shot shot)
        {
            Observe(() => { var e = Event("damage-ctor", shot); e.Damage = __instance.Damage; Add(e); });
        }

        private static void PenetratedPost(BodyPartCollider __instance, Shot shot, bool __result)
        {
            Observe(() => { var e = Event("body-gate", shot, __instance); e.Penetrated = __result; Add(e); });
        }

        private static void HealthPre(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, out PipelineEvent __state)
        {
            PipelineEvent state = null;
            if (Delivering != null) Observe(() =>
            {
                state = Event("health-delivery", Delivering);
                state.Victim = __instance.ProfileId;
                state.Part = bodyPartType.ToString();
                state.Damage = damageInfo.Damage;
                state.HealthBefore = __instance.HealthController.GetBodyPartHealth(bodyPartType, false).Current;
                var args = new object[] { __instance, damageInfo, 0f, 0f };
                if ((bool)RuntimeAccess.Call("Patches.BallisticsPatches", "TryGetActiveBabtBreakdown", args))
                {
                    state.Wound = Convert.ToDouble(args[2]);
                    state.Blunt = Convert.ToDouble(args[3]);
                }
            });
            __state = state;
        }

        private static void HealthPost(Player __instance, EBodyPart bodyPartType, PipelineEvent __state)
        {
            if (__state == null) return;
            Observe(() =>
            {
                __state.HealthAfter = __instance.HealthController.GetBodyPartHealth(bodyPartType, false).Current;
                Add(__state);
            });
        }

        private static void HealthReturnPost(float __result)
        {
            if (Delivering == null) return;
            Observe(() => { var e = Event("health-return", Delivering); e.HealthReturn = __result; Add(e); });
        }
    }
}
