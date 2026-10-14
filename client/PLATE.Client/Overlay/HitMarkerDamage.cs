using System;
using System.Collections.Generic;
using System.Globalization;

namespace PLATE.Client.Overlay
{
    /// <summary>One synchronous ApplyShot scope; nested shots restore their parent.</summary>
    internal sealed class HitMarkerDamage
    {
        [ThreadStatic] private static HitMarkerDamage _current;
        private readonly HitMarkerDamage _previous;
        private readonly object _victim;
        private readonly object _collider;
        private float _armorLoss;
        private List<VictimLedger.ArmourLayer> _layers;
        private HitReader _armorReadBy;

        private HitMarkerDamage(object victim, object collider)
        {
            _previous = _current;
            _victim = victim;
            _collider = collider;
        }

        internal static HitMarkerDamage Begin(object victim, object collider)
        {
            var scope = new HitMarkerDamage(victim, collider);
            _current = scope;
            return scope;
        }

        internal void End() => _current = _previous;

        /// <summary>
        /// One piece of armour the shot went into, and what it lost. <paramref name="slot"/>
        /// is where the piece sits ("Front_plate", "Soft_armor_left"); a piece met twice in
        /// one shot is one layer. A piece that lost nothing is still recorded — a free stop
        /// is still the armour's.
        /// </summary>
        internal static void RecordArmor(object collider, float before, float after,
            string slot = null)
        {
            if (_current == null || !ReferenceEquals(_current._collider, collider)) return;
            var loss = Positive(before - after);
            _current._armorLoss += loss;

            if (_current._layers == null)
            {
                _current._layers = new List<VictimLedger.ArmourLayer>();
            }

            for (var i = 0; i < _current._layers.Count; i++)
            {
                if (_current._layers[i].Slot == slot)
                {
                    var layer = _current._layers[i];
                    layer.Loss += loss;
                    _current._layers[i] = layer;
                    return;
                }
            }

            _current._layers.Add(new VictimLedger.ArmourLayer { Slot = slot, Loss = loss });
        }

        /// <summary>The marker's read: the overlay's, as it always was.</summary>
        internal static float ConsumeArmor(object victim, object collider) =>
            ConsumeArmor(victim, collider, HitReader.Overlay, out _);

        internal static float ConsumeArmor(object victim, object collider, HitReader reader) =>
            ConsumeArmor(victim, collider, reader, out _);

        /// <summary>
        /// The durability this hit cost across the armour stack, once per reader: the
        /// marker and the ledger each get the whole figure, and neither gets it twice.
        /// <paramref name="layers"/> is the same per piece of armour, outermost first; null
        /// when the shot met none.
        /// </summary>
        internal static float ConsumeArmor(object victim, object collider, HitReader reader,
            out List<VictimLedger.ArmourLayer> layers)
        {
            layers = null;
            if (_current == null || !ReferenceEquals(_current._victim, victim) ||
                !ReferenceEquals(_current._collider, collider) ||
                (_current._armorReadBy & reader) != 0) return 0;
            _current._armorReadBy |= reader;
            layers = _current._layers != null
                ? new List<VictimLedger.ArmourLayer>(_current._layers)
                : null;
            return _current._armorLoss;
        }

        /// <summary>
        /// Health.ApplyDamage returns actual total HP loss, including overflow.
        /// Allocate that total proportionally between the wound/BABT inputs; this
        /// displays the health result rather than uncapped requested damage.
        /// Armor durability points are independent of HP and are never added to it.
        /// </summary>
        internal static string Label(float applied, bool blocked, bool hasBreakdown,
            float wound, float babt, float armor)
        {
            applied = Positive(applied);
            var total = (double)Positive(wound) + Positive(babt);
            var blunt = hasBreakdown && total > 0
                ? (float)(applied * (Positive(babt) / total))
                : blocked ? applied : 0;
            return string.Format(CultureInfo.InvariantCulture, "F:{0:0.#} B:{1:0.#} A:{2:0.#}",
                applied - blunt, blunt, Positive(armor));
        }

        private static float Positive(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0 : Math.Max(0, value);
    }
}
