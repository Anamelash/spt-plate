using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using EFT;
using EFT.HealthSystem;
using HarmonyLib;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// The ledger, handed to the game's own health widget in the shape it already knows.
    ///
    /// The widget draws hit icons per body part from a <see cref="DamageHistory"/>: it
    /// groups consecutive hits from one source into one line, keeps the lethal hit on a
    /// separate icon, and shows the legend. Building that history from the ledger gets
    /// all of it — sprites, grouping, legend — for nothing; the numbers the game leaves
    /// out of the tooltip are put back separately (see HealthTabExtrasPatches).
    ///
    /// Its own file rather than a method on the ledger: the ledger stays free of game
    /// types and testable at a desk, and this half is tested against the real assemblies.
    /// </summary>
    internal static class CorpseDamageHistory
    {
        /// <summary>
        /// The victim's hits as the game's history. Every real body part gets a list, an
        /// empty one if nothing hit it — the game fills the dictionary up front for its own
        /// histories, and the widget looks each part up in it.
        ///
        /// The lethal hit goes into its part's list as well as into the lethal slot, as in
        /// the game's own record: the widget only reaches the lethal icon through a part
        /// whose list is not empty, so a killing shot that was the only hit on its part
        /// would otherwise draw no icon at all.
        /// </summary>
        public static DamageHistory Build(string victimId)
        {
            var history = Empty();
            foreach (var part in HealthHelper.RealBodyParts)
            {
                history.BodyParts[part] = new List<DamageStats>();
            }

            foreach (var hit in VictimLedger.HitsOf(victimId))
            {
                if (VictimLedger.IsHeal(hit) || !TryPart(hit.Part, out var part) ||
                    !history.BodyParts.TryGetValue(part, out var list))
                {
                    continue;
                }

                var stats = new DamageStats((EDamageType)hit.DamageType, hit.AppliedHp, null,
                    hit.Blocked, string.IsNullOrEmpty(hit.SourceId) ? null : hit.SourceId);
                list.Add(stats);

                if (hit.Lethal)
                {
                    // a copy, as the game's own record holds a separate object: the
                    // widget groups the part's list in place and must not fold the
                    // lethal slot into it
                    history.LethalDamagePart = part;
                    history.LethalDamage = stats.Clone();
                }
            }

            return history;
        }

        /// <summary>
        /// An empty history, made without its constructor. The only constructor copies a
        /// descriptor through <c>KeyValuePair.Deconstruct</c>, which the game's runtime has
        /// and the desktop CLR the tests run on does not — the whole constructor fails to
        /// compile there, so a history built through it could never be checked against
        /// the real assemblies. The three public fields are the whole object; a test pins
        /// that list, so a field added by a game update is noticed instead of left null.
        /// </summary>
        private static DamageHistory Empty()
        {
            var history = (DamageHistory)FormatterServices.GetUninitializedObject(
                typeof(DamageHistory));
            BodyPartsField.SetValue(history, new Dictionary<EBodyPart, List<DamageStats>>());
            history.LethalDamagePart = EBodyPart.Common;
            history.LethalDamage = null;
            return history;
        }

        /// <summary>Read-only on the type; set once, on an object nobody else has seen yet.</summary>
        private static readonly FieldInfo BodyPartsField =
            AccessTools.Field(typeof(DamageHistory), nameof(DamageHistory.BodyParts));

        /// <summary>Whether there is anything worth handing the widget.</summary>
        public static bool HasAny(string victimId)
        {
            return VictimLedger.HitsOf(victimId).Count > 0;
        }

        private static bool TryPart(string name, out EBodyPart part)
        {
            part = EBodyPart.Common;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            try
            {
                part = (EBodyPart)Enum.Parse(typeof(EBodyPart), name);
                return part != EBodyPart.Common;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
