using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// A copy of a game widget the mod has already dressed. <c>Instantiate</c> carries the
    /// mod's objects along — the blood rows, the ledger's boxes, legend and tooltip surfaces —
    /// but not their components' private references, which Unity does not serialize. Each of
    /// them is found by name on the next <c>Show</c> and taken as built: the blood rows then
    /// throw on their first refresh and keep what the original showed at the moment of the
    /// copy (the player's own blood under a dead bot's silhouette), the boxes and the legend
    /// throw as well. So the copy is stripped of them before it is shown, and every one is
    /// built afresh for whoever the copy shows.
    /// </summary>
    internal static class WidgetCopy
    {
        private const string Prefix = "PLATE_";

        /// <summary>Removes every object of the mod under <paramref name="root"/>, the root
        /// itself excepted. Immediately — a deferred destroy would leave them to be found by
        /// name in the same frame.</summary>
        public static void StripMod(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            var doomed = new List<GameObject>();
            Collect(root.transform, doomed);
            foreach (var go in doomed)
            {
                Object.DestroyImmediate(go);
            }

            if (doomed.Count > 0)
            {
                Plugin.Verbose($"[PLATE] Widget copy {root.name}: {doomed.Count} mod object(s) " +
                                   "from the original removed before showing");
            }
        }

        private static void Collect(Transform parent, List<GameObject> doomed)
        {
            foreach (Transform child in parent)
            {
                if (child.name.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    doomed.Add(child.gameObject); // its own children go with it
                }
                else
                {
                    Collect(child, doomed);
                }
            }
        }
    }
}
