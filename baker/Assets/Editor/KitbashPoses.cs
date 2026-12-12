// Full-body poses for a gun held in the right hand alone, one per gun type
// (data/poses.json). A pose places the reference gun: its right hand grip at `grip`,
// its barrel along `barrel`, its top toward `up`, in the character's own frame. That
// fixes the palm (the grip marker sits on it), and the right arm reaches it with a
// two-bone solve, the elbow bending toward `elbow`. Every gun of the pose's classes
// is then held by the same palm, so the body is the same for all of them.
//
// Each pose's reference gun is held in its default build, data/pose-references.json.
//
// Kitbash! / Pose Test Renders dresses the test kit and renders each pose with its
// reference gun, front and side, into data/render/poses/<pose>.png and
// <pose>_side.png. Batch: -executeMethod KitbashPoses.RenderAll

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Diz.Skinning;
using EFT.Visual;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using static KitbashConfig;
using Object = UnityEngine.Object;

public static class KitbashPoses
{
    public static string PosesPath => Path.Combine(DataDir, "poses.json");
    public static string ReferencesPath => Path.Combine(DataDir, "pose-references.json");

    public class Def
    {
        public string Name, Reference;
        /// The menu pose the hand's fingers are taken from: 0 a long gun's grip, 1 a pistol's.
        public int Hand;
        public string[] Classes;
        public Vector3 Grip, Barrel, Up, Elbow;
        /// The left arm, when posed: its palm's place and turn and an elbow point.
        /// Unposed, it hangs as the menu's empty hands leave it.
        public bool HasLeft;
        public Vector3 LeftPalm, LeftElbow;
        public Quaternion LeftRot = Quaternion.identity;
    }

    public static List<Def> Load()
    {
        var root = (JObject)JObject.Parse(File.ReadAllText(PosesPath))["poses"];
        Vector3 V(JToken t) => new Vector3((float)t[0], (float)t[1], (float)t[2]);
        Quaternion Q(JToken t) => new Quaternion((float)t[0], (float)t[1], (float)t[2], (float)t[3]);
        return root.Properties().Select(p => new Def
        {
            Name = p.Name,
            Reference = (string)p.Value["reference"],
            Hand = (int?)p.Value["hand"] ?? 0,
            Classes = p.Value["classes"].Select(c => (string)c).ToArray(),
            Grip = V(p.Value["grip"]),
            Barrel = V(p.Value["barrel"]),
            Up = V(p.Value["up"]),
            Elbow = V(p.Value["elbow"]),
            HasLeft = p.Value["left"] is JObject,
            LeftPalm = p.Value["left"] is JObject l1 ? V(l1["palm"]) : Vector3.zero,
            LeftRot = p.Value["left"] is JObject l2 ? Q(l2["rot"]) : Quaternion.identity,
            LeftElbow = p.Value["left"] is JObject l3 ? V(l3["elbow"]) : Vector3.zero,
        }).ToList();
    }

    /// The gun's own axes, with it unturned: the barrel from its grip marker toward
    /// its fireport, and up from the grip to the bore line. Null without either bone.
    public static (Vector3 barrel, Vector3 up)? GunAxes(GameObject gun, List<string> log)
    {
        var t = gun.transform;
        var parent = t.parent;
        var (p0, r0) = (t.position, t.rotation);
        t.SetParent(null, false);
        t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            var marker = BundleLoader.FindBone(t, "weapon_R_IK_marker");
            var fire = BundleLoader.FindBone(t, "fireport");
            if (marker == null || fire == null) { log.Add($"{gun.name}: no {(marker == null ? "grip marker" : "fireport")}"); return null; }
            // Every gun shares one frame: the bore along +z, the top of the gun +y (the
            // grip hangs below the bore). The fireport is logged to check it.
            var barrel = Vector3.forward;
            var up = Vector3.up;
            log.Add($"  {gun.name}: grip to muzzle {(fire.position - marker.position).normalized:F2}, grip to muzzle {(fire.position - marker.position).magnitude:F2} m, grip {marker.position:F3}");
            return (barrel, up);
        }
        finally
        {
            t.SetParent(parent, false);
            t.SetPositionAndRotation(p0, r0);
        }
    }

    /// The palm's pose for a pose definition, in world space, from the reference
    /// gun's axes and the turn of its grip marker within it.
    public static (Vector3 pos, Quaternion rot) PalmTarget(Def def, Transform character, GameObject gun,
                                                            (Vector3 barrel, Vector3 up) axes)
    {
        var t = gun.transform;
        var parent = t.parent;
        var (p0, r0) = (t.position, t.rotation);
        t.SetParent(null, false);
        t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var marker = BundleLoader.FindBone(t, "weapon_R_IK_marker");
        var markerRot = marker.rotation;   // within the unturned gun
        t.SetParent(parent, false);
        t.SetPositionAndRotation(p0, r0);

        var wantBarrel = character.TransformDirection(def.Barrel.normalized);
        var wantUp = Vector3.ProjectOnPlane(character.TransformDirection(def.Up), wantBarrel).normalized;
        var gunRot = Quaternion.LookRotation(wantBarrel, wantUp) * Quaternion.Inverse(Quaternion.LookRotation(axes.barrel, axes.up));
        return (character.TransformPoint(def.Grip), gunRot * markerRot);
    }

    static Transform Find(GameObject character, string name) =>
        character.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);

    /// The right (or left) arm's palm, in world space.
    public static Transform PalmOf(GameObject character, bool left)
    {
        var bones = character.GetComponentInChildren<PlayerBones>(true);
        return left ? bones?.LeftPalm : bones?.RightPalm;
    }

    public static string ReachRight(GameObject character, Vector3 pos, Quaternion rot, Vector3 elbowWorld) =>
        Reach(character, false, pos, rot, elbowWorld);

    /// Reaches a palm to (pos, rot): the upper arm and forearm turned in the plane
    /// toward the elbow point, then the palm set. Returns a one-line report.
    public static string Reach(GameObject character, bool left, Vector3 pos, Quaternion rot, Vector3 elbowWorld)
    {
        var side = left ? "L" : "R";
        var upper = Find(character, $"Base Human{side}Upperarm");
        var fore = Find(character, $"Base Human{side}Forearm1");
        var palm = PalmOf(character, left);
        if (upper == null || fore == null || palm == null) return $"{(left ? "left" : "right")} arm bones not found";
        Vector3 s = upper.position, e = fore.position, w = palm.position;
        float a = (e - s).magnitude, b = (w - e).magnitude;
        var toT = pos - s;
        float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
        var n = toT.normalized;
        var m = Vector3.ProjectOnPlane(elbowWorld - s, n).normalized;
        float cosA = (a * a + d * d - b * b) / (2f * a * d);
        var elbow = s + n * (a * cosA) + m * (a * Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA)));
        upper.rotation = Quaternion.FromToRotation(e - s, elbow - s) * upper.rotation;
        e = fore.position;
        w = palm.position;
        fore.rotation = Quaternion.FromToRotation(w - e, (s + n * d) - e) * fore.rotation;
        // Roll the forearm about its own length halfway toward the palm's turn, so the
        // wrist does not twist the whole way at one joint.
        var axis = (palm.position - fore.position).normalized;
        var swingTwist = TwistAbout(rot * Quaternion.Inverse(palm.rotation), axis);
        fore.rotation = Quaternion.Slerp(Quaternion.identity, swingTwist, 0.5f) * fore.rotation;
        palm.rotation = rot;
        float reach = (palm.position - pos).magnitude;
        // Skin again for the new arm.
        foreach (var r in character.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            if (r.enabled) { r.enabled = false; r.enabled = true; }
        return $"{(left ? "left" : "right")} shoulder {character.transform.InverseTransformPoint(s):F3}, arm {a:F3} + {b:F3} m, target {toT.magnitude:F3} m away, palm off by {reach * 1000f:F0} mm";
    }

    /// The part of a rotation about an axis.
    static Quaternion TwistAbout(Quaternion q, Vector3 axis)
    {
        var v = new Vector3(q.x, q.y, q.z);
        var p = Vector3.Project(v, axis);
        var t = new Quaternion(p.x, p.y, p.z, q.w);
        float len = Mathf.Sqrt(t.x * t.x + t.y * t.y + t.z * t.z + t.w * t.w);
        return len < 1e-6f ? Quaternion.identity : new Quaternion(t.x / len, t.y / len, t.z / len, t.w / len);
    }

    /// The right hand's finger turns (every bone under the palm, by name) as a menu
    /// pose closes them around a grip (weaponType 0 a long gun, 1 a pistol).
    public static Dictionary<string, Quaternion> GripFingers(GameObject character, List<string> log, int weaponType)
    {
        KitbashCharacter.Pose(character, log, weaponType);
        var palm = character.GetComponentInChildren<PlayerBones>(true).RightPalm;
        var turns = palm.GetComponentsInChildren<Transform>(true).Where(t => t != palm)
            .GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First().localRotation);
        KitbashCharacter.Pose(character, log, -1);
        return turns;
    }

    /// Closes the right hand: the grip's finger turns put back under the palm.
    public static void CloseHand(GameObject character, Dictionary<string, Quaternion> fingers)
    {
        var palm = character.GetComponentInChildren<PlayerBones>(true).RightPalm;
        foreach (var t in palm.GetComponentsInChildren<Transform>(true))
            if (t != palm && fingers.TryGetValue(t.name, out var q)) t.localRotation = q;
        foreach (var r in character.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            if (r.enabled) { r.enabled = false; r.enabled = true; }
    }

    /// A reference gun's default build (data/pose-references.json) as profile items, its
    /// root in the given slot.
    internal static JArray Preset(JObject references, string tpl, string slot)
    {
        var build = references["builds"]?[tpl]?["items"] as JArray;
        if (build == null) return null;
        var items = (JArray)build.DeepClone();
        items[0]["slotId"] = slot;
        items[0]["parentId"] = null;
        return items;
    }

    /// The dressed test character with everything a pose needs, kept while posing.
    /// Dispose before opening another: two loaders cannot hold the same bundles.
    public class Session : IDisposable
    {
        public BundleLoader Loader;
        public JObject Items, Custom, References, Slots;
        public GameObject Character;
        public Transform Palm;
        /// Finger turns by menu pose: 0 a long gun's grip, 1 a pistol's.
        public Dictionary<int, Dictionary<string, Quaternion>> Fingers;
        public readonly List<GameObject> Spawned = new List<GameObject>();
        public readonly List<string> Log = new List<string>();

        /// Dresses the menu character: the test kit, or pick's suits ({head, body, feet}) and
        /// equipment's worn items (as a profile lists them) when given.
        public static Session Open(Dictionary<string, string> pick = null, JArray equipment = null)
        {
            var (items, custom) = KitbashCharacter.ItemBase();
            var s = new Session
            {
                Items = items,
                Custom = custom,
                References = JObject.Parse(File.ReadAllText(ReferencesPath)),
                Slots = JObject.Parse(File.ReadAllText(Path.Combine(DataDir, "slots.json"))),
                Loader = new BundleLoader(BundleRoot, BundlesJson),
            };
            try
            {
                s.Loader.Skip.Clear();
                s.Loader.SkipPredicate = k => k.Contains("/audio/") || k.Contains("/effects/");
                s.Loader.AddManifest(Path.Combine(BundleRoot, "Windows.json"));
                var prefab = s.Loader.Load(KitbashCharacter.MenuPlayer)?.LoadAllAssets<GameObject>()
                    .FirstOrDefault(a => a.GetComponentInChildren<PlayerBones>(true) != null);
                if (prefab == null) throw new InvalidOperationException("no menu character");
                s.Character = Object.Instantiate(prefab);
                s.Character.name = "Character";
                s.Character.SetActive(true);
                s.Character.transform.SetPositionAndRotation(Vector3.zero, KitbashCharacter.IconTurn);
                foreach (var r in s.Character.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                KitbashCharacter.Pose(s.Character, s.Log, -1);
                var skeleton = s.Character.GetComponentsInChildren<Skeleton>(true).OrderByDescending(x => x.Bones.Count).First();
                foreach (var part in new[] { "body", "feet", "head" })
                {
                    var id = pick != null && pick.TryGetValue(part, out var own) ? own : KitbashCharacter.Defaults[part];
                    var key = (string)s.Custom[id]?["_props"]?["Prefab"]?["path"];
                    if (key == null) { s.Log.Add($"{part} {id}: no prefab"); continue; }
                    var asset = s.Loader.Load(key)?.LoadAllAssets<GameObject>()
                        .FirstOrDefault(x => x.GetComponentInChildren<LoddedSkin>(true) != null);
                    if (asset == null) continue;
                    var suit = Object.Instantiate(asset, s.Character.transform, false);
                    suit.SetActive(true);
                    s.Spawned.Add(suit);
                    KitbashCharacter.Dress(suit, skeleton, s.Log);
                }
                equipment = equipment ?? JArray.Parse(KitbashCharacter.DefaultEquipment);
                var body = pick != null && pick.TryGetValue("body", out var b) ? b : KitbashCharacter.Defaults["body"];
                var worn = KitbashCharacter.Equip(s.Loader, s.Character, skeleton, s.Items, s.Slots, equipment, s.Spawned, s.Log, body);
                bool integrated = (bool?)s.Custom[body]?["_props"]?["IntegratedArmorVest"] == true;
                KitbashCharacter.Variants(s.Character, s.Items, worn, integrated, s.Log);
                s.Palm = s.Character.GetComponentInChildren<PlayerBones>(true).RightPalm;
                s.Fingers = new[] { 0, 1 }.ToDictionary(t => t, t => GripFingers(s.Character, s.Log, t));
                return s;
            }
            catch { s.Dispose(); throw; }
        }

        /// The pose's reference gun, its default build, not yet in the hand.
        public GameObject SpawnGun(Def def)
        {
            var gunItems = Preset(References, def.Reference, "FirstPrimaryWeapon");
            if (gunItems == null) { Log.Add($"{def.Name}: no preset for {def.Reference}"); return null; }
            var gun = KitbashCharacter.SpawnTree(Loader, Items, Slots, gunItems, (string)gunItems[0]["_id"], Log);
            if (gun == null) { Log.Add($"{def.Name}: {def.Reference} not loaded"); return null; }
            gun.name = "Gun";
            foreach (var g in gun.GetComponentsInChildren<LODGroup>(false)) g.ForceLOD(0);
            return gun;
        }

        /// Poses the character for def and puts the gun in its hand. Returns the reach report.
        public string Apply(Def def, GameObject gun)
        {
            var axes = GunAxes(gun, Log);
            if (axes == null) return "no gun axes";
            KitbashCharacter.Pose(Character, Log, -1);
            var (pos, rot) = PalmTarget(def, Character.transform, gun, axes.Value);
            var reach = ReachRight(Character, pos, rot, Character.transform.TransformPoint(def.Elbow));
            CloseHand(Character, Fingers.TryGetValue(def.Hand, out var f) ? f : Fingers[0]);
            if (def.HasLeft)
            {
                var c = Character.transform;
                reach += "; " + Reach(Character, true, c.TransformPoint(def.LeftPalm), c.rotation * def.LeftRot, c.TransformPoint(def.LeftElbow));
            }
            KitbashCharacter.InHand(gun, Palm);
            return reach;
        }

        public void Dispose()
        {
            foreach (var x in Spawned) if (x != null) Object.DestroyImmediate(x);
            Spawned.Clear();
            if (Character != null) Object.DestroyImmediate(Character);
            Loader?.Dispose();
            Loader = null;
        }
    }

    /// Writes one pose's grip, barrel, up and elbow back to data/poses.json, keeping
    /// everything else in the file.
    public static void SavePose(Def def)
    {
        var file = JObject.Parse(File.ReadAllText(PosesPath));
        var e = (JObject)file["poses"][def.Name];
        JArray V(Vector3 v) => new JArray(Math.Round(v.x, 3), Math.Round(v.y, 3), Math.Round(v.z, 3));
        e["grip"] = V(def.Grip);
        e["barrel"] = V(def.Barrel.normalized);
        e["up"] = V(def.Up.normalized);
        e["elbow"] = V(def.Elbow);
        if (def.HasLeft)
            e["left"] = new JObject
            {
                ["palm"] = V(def.LeftPalm),
                ["rot"] = new JArray(Math.Round(def.LeftRot.x, 4), Math.Round(def.LeftRot.y, 4), Math.Round(def.LeftRot.z, 4), Math.Round(def.LeftRot.w, 4)),
                ["elbow"] = V(def.LeftElbow),
            };
        else e.Remove("left");
        File.WriteAllText(PosesPath, file.ToString(Newtonsoft.Json.Formatting.Indented) + "\n");
    }

    /// What the hands bake and the compositor need to put a gun in the hand: each
    /// pose's palm in the full body's frame (the character turned to the camera, feet
    /// at the origin), and each gun's grip marker in its model's own frame (the frame
    /// its sprites are drawn in). Writes data/hand-grips.json.
    [MenuItem("Kitbash!/Measure Hand Grips")]
    public static void MeasureGrips()
    {
        var defs = Load();
        var outp = new JObject();
        List<string> log;
        JArray Vj(Vector3 v) => new JArray(Math.Round(v.x, 6), Math.Round(v.y, 6), Math.Round(v.z, 6));
        JArray Qj(Quaternion q) => new JArray(Math.Round(q.x, 7), Math.Round(q.y, 7), Math.Round(q.z, 7), Math.Round(q.w, 7));
        using (var session = Session.Open())
        {
            log = session.Log;
            var poses = new JObject();
            var byClass = new Dictionary<string, string>();
            foreach (var def in defs)
            {
                foreach (var c in def.Classes) byClass[c] = def.Name;
                var gun = session.SpawnGun(def);
                if (gun == null) continue;
                try
                {
                    session.Character.transform.SetPositionAndRotation(Vector3.zero, KitbashCharacter.IconTurn);
                    log.Add($"{def.Name}: {session.Apply(def, gun)}");
                    poses[def.Name] = new JObject
                    {
                        ["classes"] = new JArray(def.Classes),
                        ["palm"] = new JObject { ["p"] = Vj(session.Palm.position), ["q"] = Qj(session.Palm.rotation) },
                    };
                }
                finally { Object.DestroyImmediate(gun); }
            }
            outp["poses"] = poses;

            var weapons = new JObject();
            foreach (var p in session.Slots.Properties().Where(p => (bool?)p.Value["isWeapon"] == true))
            {
                var tpl = p.Name;
                var cls = (string)session.Items[tpl]?["_props"]?["weapClass"];
                if (cls == null || !byClass.TryGetValue(cls, out var pose)) { log.Add($"{tpl}: class {cls} has no pose"); continue; }
                var ids = p.Value["slots"].Select(x => (string)x["id"]).ToList();
                var item = session.Loader.LoadItem((string)p.Value["prefab"], ids);
                if (!item.Ok) { log.Add($"{tpl}: no model"); continue; }
                var m = item.Model.transform;
                var marker = BundleLoader.FindBone(m, "weapon_R_IK_marker");
                if (marker == null) { log.Add($"{tpl} {item.ModelName}: no grip marker"); continue; }
                weapons[tpl] = new JObject
                {
                    ["name"] = (string)session.Items[tpl]?["_name"],
                    ["model"] = item.ModelName,
                    ["pose"] = pose,
                    ["marker"] = new JObject
                    {
                        ["p"] = Vj(m.InverseTransformPoint(marker.position)),
                        ["q"] = Qj(Quaternion.Inverse(m.rotation) * marker.rotation),
                    },
                };
                if (session.Loader.LoadedCount > 250) session.Loader.UnloadExcept(new[] { KitbashCharacter.MenuPlayer });
            }
            outp["weapons"] = weapons;
        }
        var path = Path.Combine(DataDir, "hand-grips.json");
        File.WriteAllText(path, outp.ToString(Newtonsoft.Json.Formatting.Indented) + "\n");
        Debug.Log($"Kitbash! hand grips -> {path}\n" + string.Join("\n", log.Where(l => !l.StartsWith("  ")).Take(200)));
    }

    [MenuItem("Kitbash!/Pose Test Renders")]
    public static void RenderAll()
    {
        var defs = Load();
        var outDir = Path.Combine(DataDir, "render", "poses");
        Directory.CreateDirectory(outDir);
        List<string> log;
        using (var session = Session.Open())
        using (var rig = new KitbashRig())
        {
            log = session.Log;
            var character = session.Character;
            try
            {
                foreach (var l in rig.Lights) l.enabled = l.name != "Fill Light";
                foreach (var def in defs)
                {
                    EditorUtility.DisplayProgressBar("Kitbash! poses", def.Name, 0.5f);
                    var gun = session.SpawnGun(def);
                    if (gun == null) continue;
                    try
                    {
                        character.transform.SetPositionAndRotation(Vector3.zero, KitbashCharacter.IconTurn);
                        log.Add($"{def.Name} ({session.Items[def.Reference]?["_name"]}): {session.Apply(def, gun)}");
                        foreach (var (turn, file) in new[] { (KitbashCharacter.IconTurn, def.Name), (KitbashCharacter.IconTurn * Quaternion.Euler(0f, -90f, 0f), def.Name + "_side") })
                        {
                            character.transform.rotation = turn;
                            var fb = KitbashRig.RendererBounds(character, r => !r.enabled);
                            float ppu = KitbashCharacter.FullPpu * 2;
                            int w = Mathf.CeilToInt(fb.size.x * ppu) + 8, h = Mathf.CeilToInt(fb.size.y * ppu) + 8;
                            KitbashCharacter.Save(KitbashCharacter.CropToAlpha(
                                KitbashCharacter.Shoot(rig, new Vector2(fb.center.x, fb.center.y), h / ppu / 2f, w, h), 4),
                                Path.Combine(outDir, file + ".png"));
                        }
                    }
                    finally { Object.DestroyImmediate(gun); }
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
        }
        File.WriteAllText(Path.Combine(outDir, "log.txt"), string.Join("\n", log));
        Debug.Log("Kitbash! pose test renders -> " + outDir + "\n" + string.Join("\n", log.Where(l => !l.StartsWith("  ")).Take(100)));
    }
}
