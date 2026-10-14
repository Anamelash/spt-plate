using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using UnityEngine;

namespace PLATE.Client.Overlay
{
    /// <summary>Which characters get their hitbox layout written out.</summary>
    public enum HitboxLayoutLogMode
    {
        Off,

        /// <summary>You and the first bot to spawn, once per raid.</summary>
        YouAndFirstBot,

        /// <summary>Every character as it spawns.</summary>
        EveryCharacter,
    }

    /// <summary>
    /// Writes hitbox-layout.log next to the plugin: for each chosen character, every
    /// hitbox's real shape (box sides, capsule radius and length, sphere radius — not the
    /// bounding box around it), where it sits in the character's own frame, which way it
    /// points, and how it meets the others (overlap depth or gap, and the direction). The
    /// arithmetic is <see cref="HitboxLayout"/>; this side reads the colliders and decides
    /// when.
    ///
    /// The same character is written at up to four moments, because the pose decides the
    /// layout and the point is to catch the rig unposed:
    /// <list type="bullet">
    /// <item>spawn — GameWorld.OnPersonAdd, raised by RegisterPlayer: the earliest point
    /// the character is a player in the world, before its first Update and possibly
    /// before the animator has evaluated a frame;</item>
    /// <item>first frame — the plugin's first Update that sees the character (the only
    /// one available for whoever registered before the subscription, usually you);</item>
    /// <item>settled — a second later, the pose people actually shoot;</item>
    /// <item>bind — the colliders carried back into the skinned meshes' bind pose
    /// (SkinnedMeshRenderer.bones + Mesh.bindposes), the T-pose the rig was skinned in,
    /// whatever the animator is doing. A collider not on a skinned bone is carried by
    /// its offset from the nearest skinned ancestor, measured now.</item>
    /// </list>
    /// Each dump starts with a pose line (arm and leg angles, chest tilt and twist, a
    /// T-pose verdict) and the animator's state, so the moments can be compared.
    ///
    /// Colliders are read fresh, inactive ones included (a plate slot without a plate),
    /// and not through the wound model's cache: that cache keeps the first answer for the
    /// life of the player, and an answer taken at spawn, while the rig may be inactive,
    /// would poison it.
    /// </summary>
    internal static class HitboxLayoutLog
    {
        private const string FileName = "hitbox-layout.log";

        /// <summary>How long after first sight the "settled" dump is taken, s — long
        /// enough for the animator to have posed the rig at least once.</summary>
        private const float SettleSec = 1f;

        private sealed class Track
        {
            public float FirstSeen = -1f;
            public int SpawnFrame = -1;
            public bool FirstFrameDone;
            public bool SettledDone;
            public bool BindDone;
        }

        private static readonly Dictionary<string, Track> Tracks = new Dictionary<string, Track>();
        private static string _chosenBot;
        private static GameWorld _world;
        private static string _path;

        public static void Tick(GameWorld world, float now)
        {
            if (PlateClientConfig.HitboxLayoutLog.Value == HitboxLayoutLogMode.Off || world == null)
            {
                return;
            }

            Subscribe(world);

            var players = world.AllAlivePlayersList;
            if (players == null)
            {
                return;
            }

            for (var i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (!Wanted(p, out var track))
                {
                    continue;
                }

                if (track.FirstSeen < 0f)
                {
                    track.FirstSeen = now;
                }

                // the first Update to see them, unless the spawn dump was taken this very
                // frame — then the two would be the same pose twice
                if (!track.FirstFrameDone)
                {
                    track.FirstFrameDone = true;
                    if (track.SpawnFrame != Time.frameCount)
                    {
                        Dump(p, "first frame", now - track.FirstSeen);
                        return; // one dump per frame: the pair table is not free
                    }
                }

                if (!track.BindDone)
                {
                    track.BindDone = true;
                    DumpBind(p);
                    return;
                }

                if (!track.SettledDone && now - track.FirstSeen >= SettleSec)
                {
                    track.SettledDone = true;
                    Dump(p, "settled", now - track.FirstSeen);
                    return;
                }
            }
        }

        public static void RaidEnd()
        {
            if (_world != null)
            {
                try
                {
                    _world.OnPersonAdd -= OnPersonAdd;
                }
                catch
                {
                    // the world is being torn down — nothing to detach from
                }
            }

            _world = null;
            Tracks.Clear();
            _chosenBot = null;
        }

        private static void Subscribe(GameWorld world)
        {
            if (ReferenceEquals(world, _world))
            {
                return;
            }

            RaidEnd();
            _world = world;
            world.OnPersonAdd += OnPersonAdd;
            Plugin.Log.LogInfo("[PLATE] Hitbox layout: listening for spawns (GameWorld.OnPersonAdd)");
        }

        private static void OnPersonAdd(IPlayer iPlayer)
        {
            try
            {
                if (PlateClientConfig.HitboxLayoutLog.Value == HitboxLayoutLogMode.Off ||
                    !(iPlayer is Player p) || !Wanted(p, out var track) || track.SpawnFrame >= 0)
                {
                    return;
                }

                track.SpawnFrame = Time.frameCount;
                track.FirstSeen = Time.time;
                Dump(p, "spawn", 0f);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Hitbox layout spawn dump failed: {ex}");
            }
        }

        /// <summary>Whether this character is one the mode asks for; creates its track.</summary>
        private static bool Wanted(Player p, out Track track)
        {
            track = null;
            var id = p?.ProfileId;
            if (id == null)
            {
                return false;
            }

            if (!Tracks.TryGetValue(id, out track))
            {
                if (PlateClientConfig.HitboxLayoutLog.Value == HitboxLayoutLogMode.YouAndFirstBot &&
                    !p.IsYourPlayer)
                {
                    if (_chosenBot != null)
                    {
                        return false;
                    }

                    _chosenBot = id;
                }

                track = new Track();
                Tracks[id] = track;
            }

            return !(track.FirstFrameDone && track.BindDone && track.SettledDone);
        }

        // ------------------------------------------------------------------ dumps

        private static void Dump(Player p, string moment, float sinceFirstSeen)
        {
            Write(p, moment, sinceFirstSeen, t => t.localToWorldMatrix, null);
        }

        /// <summary>Bones the bind-pose body frame is read from: up = pelvis → head,
        /// right = left hip → right hip. Skinned bones on every EFT rig seen so far.</summary>
        private const string PelvisBone = "Base HumanPelvis";

        private const string HeadBone = "Base HumanHead";
        private const string LeftHipBone = "Base HumanLThigh1";
        private const string RightHipBone = "Base HumanRThigh1";

        /// <summary>
        /// The same colliders carried into the skinned meshes' bind pose.
        ///
        /// Each renderer's bindposes describe its bones in that mesh's own space — the
        /// authoring tool's axes and units, not the character's (the first raid showed
        /// the body lying along −Z, and the calves, which only the trousers mesh skins,
        /// a tenth of their size). So the meshes are not mixed by world transform: the
        /// renderer with the most bones sets the space, every other renderer is aligned
        /// into it through a bone the two share (the skeleton was skinned once, in one
        /// pose, so one shared bone fixes the whole mesh), and the character's frame is
        /// then read off the skeleton itself — pelvis, head and hips — with the floor put
        /// under the lowest hitbox.
        /// </summary>
        private static void DumpBind(Player p)
        {
            var perMesh = new List<(string name, Dictionary<Transform, Matrix4x4> bones)>();
            var report = new List<string>();
            foreach (var smr in p.gameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                try
                {
                    var bones = smr.bones;
                    var poses = smr.sharedMesh != null ? smr.sharedMesh.bindposes : null;
                    if (bones == null || poses == null || poses.Length != bones.Length || bones.Length == 0)
                    {
                        report.Add($"{smr.name}: bones {bones?.Length ?? 0} / bindposes {poses?.Length ?? 0}");
                        continue;
                    }

                    var map = new Dictionary<Transform, Matrix4x4>();
                    for (var i = 0; i < bones.Length; i++)
                    {
                        if (bones[i] != null && !map.ContainsKey(bones[i]))
                        {
                            // bindpose = bone.worldToLocal · mesh.localToWorld at skinning
                            // time, so its inverse is the bone in the mesh's own space
                            map[bones[i]] = poses[i].inverse;
                        }
                    }

                    perMesh.Add((smr.name, map));
                }
                catch (Exception ex)
                {
                    report.Add($"{smr.name}: {ex.GetType().Name} {ex.Message}");
                }
            }

            if (perMesh.Count == 0)
            {
                Append(new List<string> { "", $"===== BIND {Who(p)}: not available =====",
                    "bind pose source: " + (report.Count == 0 ? "no SkinnedMeshRenderer" : string.Join("; ", report)) });
                return;
            }

            // the reference mesh sets the space; the rest join through a shared bone
            perMesh.Sort((a, b) => b.bones.Count.CompareTo(a.bones.Count));
            var bind = new Dictionary<Transform, Matrix4x4>(perMesh[0].bones);
            report.Add($"{perMesh[0].name}: {perMesh[0].bones.Count} bones, reference space");
            var pending = perMesh.Skip(1).ToList();
            var progress = true;
            while (progress && pending.Count > 0)
            {
                progress = false;
                foreach (var mesh in pending.ToList())
                {
                    var shared = mesh.bones.Keys.FirstOrDefault(bind.ContainsKey);
                    if (shared == null)
                    {
                        continue;
                    }

                    var align = bind[shared] * mesh.bones[shared].inverse;
                    var added = 0;
                    foreach (var kv in mesh.bones)
                    {
                        if (!bind.ContainsKey(kv.Key))
                        {
                            bind[kv.Key] = align * kv.Value;
                            added++;
                        }
                    }

                    report.Add($"{mesh.name}: {mesh.bones.Count} bones, aligned through '{shared.name}', {added} new");
                    pending.Remove(mesh);
                    progress = true;
                }
            }

            foreach (var mesh in pending)
            {
                report.Add($"{mesh.name}: {mesh.bones.Count} bones, NO shared bone — left out");
            }

            var header = new List<string> { "bind pose source: " + string.Join("; ", report) };

            // the character's frame, read off the skeleton in bind space
            Vector3? Landmark(string name)
            {
                var kv = bind.FirstOrDefault(b => b.Key.name == name);
                return kv.Key != null ? kv.Value.GetColumn(3) : (Vector3?)null;
            }

            var pelvis = Landmark(PelvisBone);
            var head = Landmark(HeadBone);
            var lHip = Landmark(LeftHipBone);
            var rHip = Landmark(RightHipBone);
            BodyFrame? frame = null;
            if (pelvis.HasValue && head.HasValue && lHip.HasValue && rHip.HasValue &&
                BodyFrame.FromLandmarks(pelvis.Value, head.Value, lHip.Value, rHip.Value, out var f))
            {
                frame = f;
                header.Add($"bind frame: up = {PelvisBone} -> {HeadBone} ({(head.Value - pelvis.Value).magnitude * BodyFrame.MmPerM:0} mm), " +
                           $"right = {LeftHipBone} -> {RightHipBone} ({(rHip.Value - lHip.Value).magnitude * BodyFrame.MmPerM:0} mm); " +
                           "origin at the floor under the lowest hitbox");
            }
            else
            {
                header.Add("bind frame: landmark bones not found (" +
                           $"pelvis {pelvis.HasValue}, head {head.HasValue}, hips {lHip.HasValue}/{rHip.HasValue}) — " +
                           "coordinates are in the reference mesh's own space");
            }

            var carried = new Dictionary<Transform, string>();
            Write(p, "bind", 0f, t =>
            {
                // nearest skinned ancestor (the collider's own transform first)
                var b = t;
                var levels = 0;
                while (b != null && !bind.ContainsKey(b))
                {
                    b = b.parent;
                    levels++;
                }

                if (b == null)
                {
                    carried[t] = "no skinned ancestor — current pose";
                    return t.localToWorldMatrix;
                }

                carried[t] = levels == 0
                    ? "on a skinned bone"
                    : $"carried from skinned bone '{b.name}' {levels} level(s) up";
                return bind[b] * (b.worldToLocalMatrix * t.localToWorldMatrix);
            }, header, carried, frame);
        }

        /// <param name="frameOverride">A frame not taken from the root transform (the bind
        /// pose's); its origin is the pelvis and is moved to the floor here.</param>
        private static void Write(Player p, string moment, float sinceFirstSeen,
            Func<Transform, Matrix4x4> pose, List<string> extraHeader,
            Dictionary<Transform, string> carried = null, BodyFrame? frameOverride = null)
        {
            var t0 = PerfTrace.Begin();
            try
            {
                // the same root the organ zones read up and right from (Anatomy)
                var root = p.gameObject.transform;
                var frame = frameOverride ?? new BodyFrame(root.position, root.right, root.up, root.forward);
                var all = p.gameObject.GetComponentsInChildren<BodyPartCollider>(true);
                var skipped = new List<string>();

                List<Hitbox> ReadAll(BodyFrame fr)
                {
                    var list = new List<Hitbox>();
                    skipped.Clear();
                    foreach (var bpc in all)
                    {
                        var h = Read(bpc, fr, pose, out var why);
                        if (h == null)
                        {
                            skipped.Add($"{bpc?.BodyPartColliderType}: {why}");
                            continue;
                        }

                        if (carried != null && carried.TryGetValue(bpc.Collider.transform, out var how))
                        {
                            h.Notes.Insert(0, "bind: " + how);
                        }

                        list.Add(h);
                    }

                    return list;
                }

                var boxes = ReadAll(frame);
                if (frameOverride.HasValue)
                {
                    // a skeleton-derived frame starts at the pelvis; put the feet at zero
                    // so the heights read like every other dump's
                    frame = frame.WithFloorAt(HitboxLayout.FloorMm(boxes));
                    boxes = ReadAll(frame);
                }

                var lines = new List<string>
                {
                    "",
                    $"===== {moment.ToUpperInvariant()} {DateTime.Now:HH:mm:ss.fff} frame {Time.frameCount} " +
                    $"(+{sinceFirstSeen:0.00} s after first sight) {Who(p)} =====",
                    $"root {root.position:F2} m, facing {root.eulerAngles.y:0}°, " +
                    $"go active {p.gameObject.activeInHierarchy}, " +
                    $"pose level {SafePoseLevel(p)}, simplified skeleton {p.UsedSimplifiedSkeleton}, " +
                    $"{boxes.Count(h => h.Active)} active + {boxes.Count(h => !h.Active)} inactive hitboxes",
                    Animators(p),
                    "frame: character's own — origin at the root (feet), X right, Y up, Z forward; mm. " +
                    "Sizes are the shapes themselves; span = the shape's own extent along each body axis; " +
                    "overlap = shortest move that separates the two, gap = surface to surface; " +
                    "'lies toward' = from this hitbox to the other; local = offset from the parent bone.",
                };
                if (extraHeader != null)
                {
                    lines.AddRange(extraHeader);
                }

                lines.AddRange(HitboxLayout.Describe(boxes));
                foreach (var s in skipped)
                {
                    lines.Add("skipped " + s);
                }

                Append(lines);
                Plugin.Log.LogInfo($"[PLATE] Hitbox layout ({moment}): {Who(p)} -> {FileName} " +
                                   $"({boxes.Count} hitboxes, {skipped.Count} skipped)");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Hitbox layout dump ({moment}) failed: {ex}");
            }
            finally
            {
                PerfTrace.End("hitbox.layout", t0);
            }
        }

        private static Hitbox Read(BodyPartCollider bpc, BodyFrame frame,
            Func<Transform, Matrix4x4> pose, out string why)
        {
            why = null;
            var c = bpc?.Collider;
            if (c == null)
            {
                why = "no collider";
                return null;
            }

            var t = c.transform;
            var m = pose(t);
            var ax = m.MultiplyVector(Vector3.right);
            var ay = m.MultiplyVector(Vector3.up);
            var az = m.MultiplyVector(Vector3.forward);

            Hitbox h;
            switch (c)
            {
                case BoxCollider b:
                    h = HitboxLayout.Box(frame, m.MultiplyPoint3x4(b.center), ax, ay, az, b.size);
                    break;
                case CapsuleCollider cap:
                    h = HitboxLayout.Capsule(frame, m.MultiplyPoint3x4(cap.center), ax, ay, az,
                        cap.radius, cap.height, cap.direction);
                    break;
                case SphereCollider s:
                    h = HitboxLayout.Sphere(frame, m.MultiplyPoint3x4(s.center), ax, ay, az, s.radius);
                    break;
                default:
                    why = c.GetType().Name + " is not a primitive";
                    return null;
            }

            h.Name = bpc.BodyPartColliderType.ToString();
            h.Part = bpc.BodyPartType.ToString();
            h.Class = bpc.GetType().Name;
            if (bpc is ArmorPlateCollider apc)
            {
                h.Plate = apc.ArmorPlateColliderType.ToString();
            }

            h.Active = c.enabled && c.gameObject.activeInHierarchy;
            h.Bone = t.name + (t.parent != null ? " < " + t.parent.name : "");

            var flags = "";
            if (!c.enabled)
            {
                flags += " DISABLED";
            }

            if (!c.gameObject.activeInHierarchy)
            {
                flags += " INACTIVE";
            }

            if (c.isTrigger)
            {
                flags += " trigger";
            }

            if (!ReferenceEquals(bpc.gameObject, c.gameObject))
            {
                flags += $" component-on={bpc.gameObject.name}";
            }

            flags += " layer=" + LayerMask.LayerToName(c.gameObject.layer);
            h.Flags = flags;

            // the collider against its own bone: a constant offset here means the hitbox
            // rides the bone rigidly; the path says which bone chain moves it
            var lp = t.localPosition * BodyFrame.MmPerM;
            var lr = t.localEulerAngles;
            var ls = t.lossyScale;
            h.Notes.Add($"local pos ({lp.x:+0;-0},{lp.y:+0;-0},{lp.z:+0;-0}) mm, " +
                        $"rot ({lr.x:0},{lr.y:0},{lr.z:0})°, lossy scale ({ls.x:0.###},{ls.y:0.###},{ls.z:0.###}); " +
                        "path " + PathOf(t));
            return h;
        }

        private static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (var x = t; x != null && names.Count < 12; x = x.parent)
            {
                names.Add(x.name);
            }

            names.Reverse();
            return string.Join("/", names);
        }

        private static string Animators(Player p)
        {
            try
            {
                var anims = p.gameObject.GetComponentsInChildren<Animator>(true);
                if (anims.Length == 0)
                {
                    return "animators: none";
                }

                return "animators: " + string.Join("; ", anims.Select(a =>
                    $"{a.name} enabled={a.enabled} activeAndEnabled={a.isActiveAndEnabled} " +
                    $"initialized={a.isInitialized} playables={a.hasBoundPlayables} " +
                    $"controller={(a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "none")} " +
                    $"culling={a.cullingMode}"));
            }
            catch (Exception ex)
            {
                return "animators: " + ex.Message;
            }
        }

        private static string SafePoseLevel(Player p)
        {
            try
            {
                return p.PoseLevel.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            }
            catch
            {
                return "n/a"; // MovementContext not built yet at spawn
            }
        }

        private static string Who(Player p)
        {
            string role;
            try
            {
                role = p.IsYourPlayer ? "you" : p.Profile?.Info?.Settings?.Role.ToString() ?? "?";
            }
            catch
            {
                role = "?";
            }

            string side;
            try
            {
                side = p.Side.ToString();
            }
            catch
            {
                side = "?";
            }

            return $"{p.Profile?.Nickname ?? "?"} ({role}, {side})";
        }

        private static void Append(List<string> lines)
        {
            File.AppendAllLines(Path(), lines);
        }

        private static string Path()
        {
            if (_path != null)
            {
                return _path;
            }

            var dir = System.IO.Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(dir))
            {
                dir = System.IO.Path.Combine(BepInEx.Paths.PluginPath, "PLATE");
            }

            Directory.CreateDirectory(dir);
            _path = System.IO.Path.Combine(dir, FileName);
            File.AppendAllText(_path,
                $"{Environment.NewLine}##### session {DateTime.Now:yyyy-MM-dd HH:mm:ss} (PLATE {Plugin.Version}) #####" +
                Environment.NewLine);
            return _path;
        }
    }
}
