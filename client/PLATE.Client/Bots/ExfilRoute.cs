using System;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace PLATE.Client.Bots
{
    /// <summary>An exit a bot can use, and how far it is to walk there.</summary>
    internal struct ExfilTarget
    {
        public Vector3 Point;
        public float PathM;
        public float WaitSec;
        public string Name;
    }

    /// <summary>
    /// The nearest exit a bleeding bot can actually leave through. Not the game's bot exits
    /// (<c>AIExfiltrationPoint</c>): those exist only for PMCs and not on every map, and a scav
    /// never uses one. These are the player exits — a PMC's by its entry point, a scav's from
    /// the scav list — present on the map and asking nothing of whoever walks in: no key, no
    /// paid car, no item. Nearest by path, not by line: a bot bleeding out does not have the
    /// time to learn that the exit behind the wall is three hundred metres around.
    /// </summary>
    internal static class ExfilRoute
    {
        public static bool TryNearest(BotOwner owner, out ExfilTarget target)
        {
            target = default;
            var controller = ExfilController();
            var player = owner?.GetPlayer;
            if (controller == null || player == null)
            {
                return false;
            }

            ExfiltrationPoint[] points;
            try
            {
                points = player.Side == EPlayerSide.Savage
                    ? controller.ScavExfiltrationPoints
                    : controller.EligiblePoints(player.Profile);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot exfil: exits not read: {ex.Message}");
                return false;
            }

            if (points == null)
            {
                return false;
            }

            var from = owner.Position;
            var best = float.PositiveInfinity;
            var path = new NavMeshPath();
            foreach (var point in points)
            {
                if (point == null || !Usable(point))
                {
                    continue;
                }

                var at = point.transform.position;
                if (!NavMesh.SamplePosition(at, out var hit, NavSampleM, NavMesh.AllAreas))
                {
                    continue;
                }

                if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                {
                    continue;
                }

                var length = Length(path);
                if (length < best)
                {
                    best = length;
                    target = new ExfilTarget
                    {
                        Point = hit.position,
                        PathM = length,
                        WaitSec = point.Settings?.ExfiltrationTime ?? 0f,
                        Name = point.Settings?.Name ?? point.name,
                    };
                }
            }

            return !float.IsInfinity(best);
        }

        /// <summary>How far from an exit's own position the navmesh is searched for a point
        /// to walk to, m — exits sit on trigger volumes, not always on the walkable surface.</summary>
        private const float NavSampleM = 5f;

        private static ExfiltrationController ExfilController()
        {
            try
            {
                return ExfiltrationController.Instance;
            }
            catch
            {
                return null; // no world
            }
        }

        /// <summary>Present on this map, and asking nothing of whoever walks in.</summary>
        private static bool Usable(ExfiltrationPoint point)
        {
            if (point.Status == EExfiltrationStatus.NotPresent)
            {
                return false;
            }

            if (point.Requirements == null)
            {
                return true;
            }

            foreach (var requirement in point.Requirements)
            {
                if (requirement != null && requirement.Requirement != ERequirementState.None)
                {
                    return false;
                }
            }

            return true;
        }

        private static float Length(NavMeshPath path)
        {
            var corners = path.corners;
            var length = 0f;
            for (var i = 1; i < corners.Length; i++)
            {
                length += Vector3.Distance(corners[i - 1], corners[i]);
            }

            return length;
        }
    }
}
