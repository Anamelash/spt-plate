using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.GameRandoms;
using EFT.InventoryLogic;
using UnityEngine;

namespace PLATE.Pipeline.Runtime
{
    internal sealed class GameRig : IDisposable
    {
        private readonly GameObject _root;
        private readonly List<Shot> _owned = new List<Shot>();
        internal readonly BodyPartCollider Surface;
        internal readonly BoxCollider Box;
        internal readonly Vector3 Entry;
        internal readonly float Depth;
        internal readonly Vector3 Direction;
        internal readonly Ammo Ammo;

        internal GameRig(bool plate, float depth, float angleDegrees = 0f,
            EBodyPartColliderType type = EBodyPartColliderType.RibcageUp)
        {
            if (Singleton<GameWorld>.Instance == null)
                throw new InvalidOperationException("A running offline GameWorld is required.");
            Depth = depth;
            _root = new GameObject("PLATE pipeline test rig");
            // Far from raid actors. Shots here are never added to the world's calculator.
            _root.transform.position = new Vector3(8000f, 8000f, 8000f);
            var hitLayer = LayerMask.NameToLayer("HitCollider");
            if (hitLayer < 0) throw new InvalidOperationException("The EFT HitCollider layer is missing.");
            _root.layer = hitLayer;
            Box = _root.AddComponent<BoxCollider>();
            Box.size = new Vector3(2f, 2f, depth);
            Surface = plate ? (BodyPartCollider)_root.AddComponent<ArmorPlateCollider>() :
                _root.AddComponent<BodyPartCollider>();
            Surface.Collider = Box;
            Surface.TransformCached = _root.transform;
            Surface.ColliderTransformCached = _root.transform;
            Surface.BodyPartType = EBodyPart.Chest;
            Surface.BodyPartColliderType = type;
            if (Surface is ArmorPlateCollider plateSurface)
                plateSurface.ArmorPlateColliderType = EArmorPlateCollider.Plate_Granit_SAPI_chest;
            Surface.TypeOfMaterial = MaterialType.Body;
            Surface.PenetrationLevel = 0;
            Surface.PenetrationChance = 1;
            Surface.penetrationDamageMod = 1;
            Surface.TrajectoryDeviation = 0;
            Surface.TrajectoryDeviationChance = 0;
            Direction = Quaternion.Euler(0, angleDegrees, 0) * Vector3.forward;
            Entry = _root.transform.position - Vector3.forward * (depth / 2f);
            Physics.SyncTransforms();
            Ammo = new Ammo("a00000000000000000000001", new AmmoTemplate
            {
                _id = "b00000000000000000000001",
                BulletMassGram = 9.5f,
                BulletDiameterMilimeters = 7.85f,
                InitialSpeed = 803f,
                AmmoLifeTimeSec = 13f,
                BallisticCoeficient = 0.4f,
                Damage = 100,
                PenetrationPower = 60,
                ArmorDamage = 50,
                ShowBullet = false,
            });
        }

        internal Shot Create(float speed = 803f, int seed = 123, Shot parent = null,
            Vector3? origin = null, float mass = 9.5f, float diameter = 7.85f)
        {
            var shot = Shot.Create(Ammo, 0, seed, origin ?? Entry, Direction,
                speed, speed, mass, diameter, 100, 60, 1, 0, 0, 1,
                4, 5, Surface, new PrecalculatedRandoms(512, 0), 0.4f,
                null, null, 0, parent);
            _owned.Add(shot);
            return shot;
        }

        internal Shot Impact(float speed = 803f)
        {
            var shot = Create(speed);
            var ray = new Ray(Entry - Direction * 0.02f, Direction);
            Check.That(Box.Raycast(ray, out var hit, 1f), "fixture ray must enter its box");
            shot._hit = hit;
            shot.HittedBallisticCollider = Surface;
            shot.IsForwardHit = true;
            shot._currentVelocity = Direction * speed;
            shot.vector3_2 = Direction;
            RuntimeAccess.SetState(shot, 0.2f, 0f);
            return shot;
        }

        internal Shot FireThroughCalculator(float speed, float delta)
        {
            var shot = Create(speed, origin: Entry - Direction * 0.02f);
            RuntimeAccess.SetState(shot, 0.2f, 0f);
            // The actual calculator executes Tick -> native CheckCollision ->
            // HandleCollision -> CreateFragments -> GameWorld.ShotDelegate.
            // There is no replacement bridge, armor walk, health receiver or callback.
            var calculator = BallisticsCalculator.Create(_root, 123,
                Comfort.Common.Singleton<GameWorld>.Instance.ShotDelegate, showDebug: false);
            calculator.Shoot(shot);
            calculator.UpdateShots(delta);
            foreach (var s in calculator.Shots)
                if (!_owned.Contains(s)) _owned.Add(s);
            calculator.Shots.Clear();
            return shot;
        }

        // Independent geometry oracle: analytic ray/AABB intersection in collider-local
        // coordinates. This does not call ResolvePath/ChordMm/OriginFor from production.
        internal Vector3 Exit(Vector3 entry, Vector3 direction)
        {
            var local = Box.transform.InverseTransformPoint(entry) - Box.center;
            var dir = Box.transform.InverseTransformVector(direction.normalized);
            var half = Box.size * 0.5f;
            var far = double.PositiveInfinity;
            for (var axis = 0; axis < 3; axis++)
            {
                if (Math.Abs(dir[axis]) < 1e-8) continue;
                var plane = dir[axis] > 0 ? half[axis] : -half[axis];
                var t = (plane - local[axis]) / dir[axis];
                if (t > 1e-6) far = Math.Min(far, t);
            }
            Check.That(!double.IsInfinity(far), "fixture has no forward exit");
            return entry + direction.normalized * (float)far;
        }

        internal double Channel(float speed, float mass = 9.5f, float diameter = 7.85f)
        {
            var p = RuntimeAccess.Field("Ballistics.AmmoDataCache", "_wound");
            if (p == null) throw new InvalidOperationException("PLATE wound data has not loaded.");
            double Value(string name) => Convert.ToDouble(p.GetType().GetProperty(name).GetValue(p));
            var stop = Math.Max(Value("GelStopVelocity"), 1);
            if (speed <= stop) return 0;
            return Math.Max(1, Value("GelDepthK") * mass / (Math.PI * diameter * diameter / 4) *
                Math.Log(speed / stop) * (1 - Value("ExpansionDepthFactor") * 0.2));
        }

        internal float ExitSpeed(float speed, float pathMm)
        {
            var l = Channel(speed);
            if (l <= pathMm) return 0;
            var p = RuntimeAccess.Field("Ballistics.AmmoDataCache", "_wound");
            var stop = Convert.ToDouble(p.GetType().GetProperty("GelStopVelocity").GetValue(p));
            return (float)(speed * Math.Exp(-pathMm * Math.Log(speed / stop) / l));
        }

        public void Dispose()
        {
            var tree = new HashSet<Shot>();
            void Visit(Shot s)
            {
                if (s == null || !tree.Add(s)) return;
                foreach (var child in s.Fragments) Visit(child);
            }
            foreach (var shot in _owned) Visit(shot);
            foreach (var shot in tree) Shot.Release(shot);
            UnityEngine.Object.DestroyImmediate(_root);
        }
    }
}
