// First-person hands: a top's hands model (a customization template with BodyPart
// Hands, linked from its suite's _props.Hands) on the game's empty hands rig, seen
// from the first-person camera.
//
// The rig is weapon_empty_hands.generated (weapons/empty hands/
// weapon_empty_hands_container): its root stands for the ribcage and carries both
// collarbones, Camera_animated and Weapon_root. A hands model is a LoddedSkin whose
// bone paths run from the pelvis to the ribcage and on down the arms, so each path is
// looked up under the rig root by what follows "Base HumanRibcage/".
//
// Poses come from the rig's LOOK state (empty_hands_look, the hands inspected), sampled
// with AnimationClip.SampleAnimation where the clip holds still: the palms toward the eye
// from 0.5 to 1.0 s, the backs of the hands from 1.5 to 2.0 s. The IDLE state's hands
// rest below the screen.
//   back   at BackTime
//   palms  at PalmsTime
//
// The camera is the game's hip eye: PlayerSpring.CameraOffset (0.04, 0.04, 0.05) in the
// rig root's frame, turned as Camera_animated rests in the idle clip times the body's
// camera bone and the camera's own offset (90 degrees about X). The game's own field of
// view (50) is wide, and its screen cuts the hands at the wrists, hiding the cuffs that
// tell tops apart; shown whole, the arms toward the edges stretch. So the camera keeps
// that direction but steps back along it (Back, 0.5 m), a longer lens, and the frame (an
// off-centre frustum) fits the hands and forearms (every palm, digit and forearm bone
// from Forearm2 down) in both poses, with Margin around them: one frame for every top,
// OutW pixels wide.
// The arms model runs up to the collarbones, which sit behind the game's eye and would
// fill the frame from back here; a clipping plane would slice the near forearm. So each
// pose collapses each arm's collarbone and upper arm to a point at its elbow (scaled
// to nothing there), the forearm and hand left where the clip put them: the sleeves end
// at the elbows, out of frame.
//
// Lit by the icon rig's three lights turned with the camera (the fill too, at 0.6, which
// the full-body renders leave off) and a flat grey ambient (0.45), both brighter than
// those renders: the hands fill the picture, so the black ambient there leaves them dull.
// The open scene's own lights go off for the bake. Alpha from rendering over black and
// over white.
//
// Bake Hands (all): every customization template with BodyPart Hands in the item base,
// to sprites/fp-hands/<id>_<pose>.png, each the whole frame (every picture the same size,
// the arms in the same place), and data/hands.manifest.json:
//   {version, gameVersion, size: [w, h], poses: [back, palms],
//    hands: {id: {name, bundle}}, failed: {id: reason}}
// then `python -m kitbash.character pack hands` turns them into WebP.
// Bake Hands Preview: the two tops in Preview, to data/render/hands/<name>_<pose>.png.
//
// A top's own model in place of hands (most bot and boss tops have no Hands of their
// own: the game never shows a bot in first person): the third-person top (a customization
// template with BodyPart Body) is skinned to the same human skeleton, so its forearms and
// hands land where a hands model's would. It also skins the pelvis, spine, ribcage, neck
// and sometimes the head, which the rig hasn't, and the ribcage would put the torso at the
// eye. So a top binds to the rig's arm chain only (collarbone down, found by the collarbone
// in its path: the infected's reduced skeleton has no ribcage; a bone the rig lacks takes
// its nearest ancestor there), and every other bone to a sink: one point scaled to nothing,
// SinkBack behind the camera, so the torso vanishes and a triangle stretched from the
// shoulder toward it runs out of the frame, away from the hands.
// Some tops' materials are set up for being seen from afar (Killa's: _SpecVals and
// _DefVals (1.0, 0.2), where hands models have (1.1, 2.0)), which washes bare skin out
// close up; a top whose _SpecVals.y is under 1 is drawn with a copy of its material that
// has the hands' values. Others (the cultists', already (1.1, 2.0)) keep their own, which
// the hands' _DefVals would darken.
// Bake Hands (all) also bakes, after the hands, every top the full body bake has
// (data/character-full.manifest.json) that no suite pairs with a Hands, under the top's own
// id, marked "from": "top" in the manifest. The pairs are the suites' Body and Hands in the
// item base; a base without them (an items.json from before they were kept) skips this.
// Bake Hands Preview (tops): the tops in PreviewTops, to data/render/hands-tops/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Diz.Skinning;
using EFT.Visual;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using static KitbashConfig;
using Object = UnityEngine.Object;

public static class KitbashHandsBake
{
    const string RigBundle = "assets/content/weapons/empty hands/weapon_empty_hands_container.bundle";
    const string RigName = "weapon_empty_hands.generated";
    const string RibcagePath = "Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage";
    const string IdleClip = "empty_hands_idle", LookClip = "empty_hands_look";
    static readonly Vector3 CameraOffset = new Vector3(0.04f, 0.04f, 0.05f);
    static readonly Quaternion CameraBone = Quaternion.Euler(90f, 0f, 0f);
    const float Back = 0.5f;
    const float Fill = 0.6f, Ambient = 0.45f;
    const float Near = 0.05f, Far = 4f, Margin = 0.08f;
    const int OutW = 1920;
    const int SS = 2;
    const int UnloadEvery = 20;   // hands bundles between unloads
    // The frame: its edges as tangents in the camera's frame (x right, y up), and height.
    static float _left, _right, _bottom, _top;
    static int _outH;
    const float BackTime = 1.75f, PalmsTime = 0.75f;
    static readonly (string name, float time)[] Poses = { ("back", BackTime), ("palms", PalmsTime) };

    // The preview's two tops: QILO Topographic Green and Killa's.
    static readonly (string name, string bundle)[] Preview =
    {
        ("qilo_topographic_green", "assets/content/hands/hands_arena_hawaii_nofract/hands_arena_hawaii_nofract_green.skin.bundle"),
        ("killa", "assets/content/hands/wild/hands_boss_killa.bundle"),
    };

    // The tops preview: four boss and bot tops with no hands of their own, and Killa's top
    // to set beside his real hands in the preview above.
    static readonly (string name, string bundle)[] PreviewTops =
    {
        ("tagilla", "assets/content/characters/character/prefabs/top_boss_tagilla.bundle"),
        ("sanitar", "assets/content/characters/character/prefabs/top_boss_sanitar.bundle"),
        ("bd_operator_02", "assets/content/characters/character/prefabs/top_bd_operator_02.bundle"),
        ("cultist_02", "assets/content/characters/character/prefabs/top_cultist_02.bundle"),
        ("killa_top", "assets/content/characters/character/prefabs/top_boss_killa.bundle"),
    };
    const float SinkBack = 2f;

    [MenuItem("Kitbash!/Bake Hands Preview")]
    public static void BakePreview()
    {
        var outDir = Path.Combine(DataDir, "render", "hands");
        var log = new List<string>();
        Bake(Preview, outDir, log, null);
        File.WriteAllLines(Path.Combine(outDir, "log.txt"), log);
        Debug.Log($"Kitbash! hands preview: {outDir}\n{string.Join("\n", log)}");
    }

    [MenuItem("Kitbash!/Bake Hands Preview (tops)")]
    public static void BakePreviewTops()
    {
        var outDir = Path.Combine(DataDir, "render", "hands-tops");
        var log = new List<string>();
        Bake(PreviewTops, outDir, log, null, fromTop: true);
        File.WriteAllLines(Path.Combine(outDir, "log.txt"), log);
        Debug.Log($"Kitbash! hands preview (tops): {outDir}\n{string.Join("\n", log)}");
    }

    // The values of a hands model's material (the hands bake's own, Killa's), given to a top
    // whose material is set up for afar.
    static readonly Vector4 HandsSpecVals = new Vector4(1.1f, 2f, 0f, 0f), HandsDefVals = new Vector4(0.6f, 0.7f, 0f, 0f);

    /// Gives a top's material set up for afar a hands model's specular values; true when it
    /// changed it.
    static bool CloseUp(Material m)
    {
        if (!m.HasProperty("_SpecVals") || m.GetVector("_SpecVals").y >= 1f) return false;
        m.SetVector("_SpecVals", HandsSpecVals);
        if (m.HasProperty("_DefVals")) m.SetVector("_DefVals", HandsDefVals);
        return true;
    }

    [MenuItem("Kitbash!/Bake Hands (all)")]
    public static void BakeAll()
    {
        var (_, custom) = KitbashCharacter.ItemBase();
        string Prefab(JProperty p) => (string)p.Value["_props"]?["Prefab"]?["path"];
        var targets = custom.Properties()
            .Where(p => (string)p.Value["_props"]?["BodyPart"] == "Hands" && !string.IsNullOrEmpty(Prefab(p)))
            .Select(p => (p.Name, Prefab(p)))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();
        var outDir = Path.Combine(SpritesDir, "fp-hands");
        if (Directory.Exists(outDir)) foreach (var f in Directory.GetFiles(outDir)) File.Delete(f);
        var log = new List<string>();
        var failed = new JObject();
        var done = Bake(targets, outDir, log, failed);
        var hands = new JObject();
        foreach (var (id, key) in targets)
            if (done.Contains(id)) hands[id] = new JObject { ["name"] = (string)custom[id]["_name"], ["bundle"] = key };

        // then the tops the full body bake has that no suite pairs with hands baked above
        var fullManifest = Path.Combine(DataDir, "character-full.manifest.json");
        var linked = custom.Properties().Any(p => p.Value["_props"]?["Hands"] != null);
        var drawn = linked && File.Exists(fullManifest)
            ? new HashSet<string>(((JObject)JObject.Parse(File.ReadAllText(fullManifest))["bodies"]).Properties().Select(p => p.Name))
            : new HashSet<string>();
        if (!linked) log.Add("== no suite links in the item base (delete data/items.json, git pull, rerun scripts/update_items.py): tops skipped");
        else if (drawn.Count == 0) log.Add("== no full body bake (data/character-full.manifest.json): tops skipped");
        var paired = new HashSet<string>(custom.Properties()
            .Where(p => hands.ContainsKey((string)p.Value["_props"]?["Hands"] ?? ""))
            .Select(p => (string)p.Value["_props"]?["Body"]).Where(b => b != null));
        var tops = custom.Properties()
            .Where(p => drawn.Contains(p.Name) && !paired.Contains(p.Name) && !string.IsNullOrEmpty(Prefab(p)))
            .Select(p => (p.Name, Prefab(p)))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();
        log.Add($"== {tops.Length} tops with no hands of their own, of {drawn.Count} the full body bake has");
        var doneTops = Bake(tops, outDir, log, failed, fromTop: true);
        foreach (var (id, key) in tops)
            if (doneTops.Contains(id))
                hands[id] = new JObject { ["name"] = (string)custom[id]["_name"], ["bundle"] = key, ["from"] = "top" };

        var manifest = new JObject
        {
            ["version"] = 1,
            ["gameVersion"] = GameVersion(),
            ["size"] = new JArray(OutW, _outH),
            ["poses"] = new JArray(Poses.Select(p => p.name)),
            ["hands"] = hands,
            ["failed"] = failed,
        };
        File.WriteAllText(Path.Combine(DataDir, "hands.manifest.json"), manifest.ToString(Formatting.Indented) + "\n");
        Directory.CreateDirectory(Path.Combine(DataDir, "render"));
        File.WriteAllLines(Path.Combine(DataDir, "render", "hands-all.log.txt"), log);
        Debug.Log($"Kitbash! hands: {done.Count} of {targets.Length} hands and {doneTops.Count} of {tops.Length} tops baked, " +
                  $"{failed.Count} failed -> {outDir}\n" + string.Join("\n", log.Take(200)));
    }

    /// Bakes each target's hands in every pose to outDir/<name>_<pose>.png; returns the
    /// names baked. failed (when given) gets the reason for each one that wasn't. fromTop:
    /// the targets are third-person tops, bound to the arm chain and the sink.
    static HashSet<string> Bake((string name, string bundle)[] targets, string outDir, List<string> log, JObject failed,
        bool fromTop = false)
    {
        Directory.CreateDirectory(outDir);
        var done = new HashSet<string>();
        using (var loader = new BundleLoader(BundleRoot, BundlesJson))
        using (var rig = new KitbashRig())
        {
            loader.Skip.Clear();
            loader.SkipPredicate = k => k.Contains("/audio/") || k.Contains("/effects/");
            loader.AddManifest(Path.Combine(BundleRoot, "Windows.json"));
            GameObject hands = null, suit = null, sink = null;
            var copies = new List<Material>();
            var stray = new List<Light>();
            try
            {
                EditorUtility.DisplayProgressBar("Kitbash! hands", "rig", 0f);
                var assets = loader.Load(RigBundle)?.LoadAllAssets<GameObject>() ?? new GameObject[0];
                var wp = assets.Select(g => g.GetComponentInChildren<WeaponPrefab>(true)).FirstOrDefault(w => w != null);
                var prefab = assets.FirstOrDefault(g => g.name == RigName) ?? wp?._objectInstance;
                if (prefab == null)
                {
                    Debug.LogError($"no {RigName} in {RigBundle}; it has: {string.Join(", ", assets.Select(g => g.name))}");
                    return done;
                }
                hands = Object.Instantiate(prefab);
                hands.name = RigName;
                hands.SetActive(true);
                // The game gives the rig its controller at runtime (WeaponPrefab's
                // _originalAnimatorController); the prefab's own animator has none.
                var anim = hands.GetComponentInChildren<Animator>(true);
                var clips = new List<AnimationClip>();
                if (wp?._originalAnimatorController != null) clips.AddRange(wp._originalAnimatorController.animationClips);
                if (anim?.runtimeAnimatorController != null) clips.AddRange(anim.runtimeAnimatorController.animationClips);
                var source = $"controller {wp?._originalAnimatorController?.name ?? "none"}";
                if (!clips.Any(c => c.name == IdleClip) || !clips.Any(c => c.name == LookClip))
                {
                    // Else any clip of those names in the bundles the rig loaded.
                    foreach (var k in loader.LoadedKeys.Where(k => k.Contains("/weapons/")).ToList())
                        clips.AddRange(loader.Load(k).LoadAllAssets<AnimationClip>()
                            .Where(c => c.name == IdleClip || c.name == LookClip));
                    source += ", then the loaded bundles";
                }
                var idle = clips.FirstOrDefault(c => c.name == IdleClip);
                var lookClip = clips.FirstOrDefault(c => c.name == LookClip);
                if (idle == null || lookClip == null)
                {
                    Debug.LogError($"clips missing ({source}); found: {string.Join(", ", clips.Select(c => c.name).Distinct())}; " +
                                   $"bundles: {string.Join(", ", loader.LoadedKeys)}");
                    return done;
                }
                log.Add($"clips from {source}");
                // Sampled by hand: the animator would pull the bones back to its own state.
                if (anim != null) anim.enabled = false;
                // The clips' paths start at the rig root (Camera_animated, Weapon_root, the collarbones).
                var root = hands.transform.Find("Camera_animated") != null ? hands.transform
                    : anim != null ? anim.transform : hands.transform;
                var skeleton = BuildSkeleton(root);
                log.Add($"rig {RigName}: {skeleton.Bones.Count} bones; clips {IdleClip} {idle.length:F3} s, {LookClip} {lookClip.length:F3} s");

                // The camera: the game's eye from the idle pose, stepped Back, the same for every pose.
                idle.SampleAnimation(root.gameObject, 0f);
                var camAnimated = root.Find("Camera_animated");
                var cam = rig.Cam;
                cam.orthographic = false;
                cam.nearClipPlane = Near;
                cam.farClipPlane = Far;
                var camRot = root.rotation * (camAnimated != null ? camAnimated.localRotation : Quaternion.identity) * CameraBone;
                cam.transform.SetPositionAndRotation(root.TransformPoint(CameraOffset) - camRot * Vector3.forward * Back, camRot);
                FitFrame(cam.transform, root, lookClip, log);
                log.Add($"camera at {cam.transform.position:F4}, forward {cam.transform.forward:F3}, up {cam.transform.up:F3}" +
                        (camAnimated == null ? " (no Camera_animated)" : ""));

                // Only the rig lights the hands: the open scene's own lights (a new scene's
                // default Directional Light casts shadows) go off for the bake.
                stray = Object.FindObjectsByType<Light>().Where(l => l.enabled && !rig.Lights.Contains(l)).ToList();
                foreach (var l in stray) l.enabled = false;
                if (stray.Count > 0) log.Add($"scene lights off for the bake: {string.Join(", ", stray.Select(l => l.name))}");
                foreach (var l in rig.Lights)
                {
                    l.transform.rotation = cam.transform.rotation * l.transform.localRotation;
                    l.enabled = true;
                }
                SetLighting(rig, Fill, Ambient);

                // A top's skeleton: the rig's arm chains, and the sink for the rest (filled in
                // per top, by the paths it names).
                Skeleton tops = null;
                Dictionary<string, Transform> arms = null;
                if (fromTop)
                {
                    sink = new GameObject("Kitbash hands sink");
                    sink.transform.SetPositionAndRotation(cam.transform.position - cam.transform.forward * SinkBack, Quaternion.identity);
                    sink.transform.localScale = Vector3.one * 1e-4f;
                    tops = sink.AddComponent<Skeleton>();
                    foreach (var kv in skeleton.Bones)
                        if (kv.Key.Contains("Collarbone")) tops.Bones[kv.Key] = kv.Value;
                    // the rig's arm bones by name (each side's are named apart: Base HumanLPalm)
                    arms = tops.Bones.Values.GroupBy(t => t.name).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
                }

                for (int i = 0; i < targets.Length; i++)
                {
                    var (name, key) = targets[i];
                    if (EditorUtility.DisplayCancelableProgressBar("Kitbash! hands", $"{i + 1}/{targets.Length} {name}", (float)i / targets.Length))
                        break;
                    try
                    {
                        var asset = loader.Load(key)?.LoadAllAssets<GameObject>()
                            .FirstOrDefault(a => a.GetComponentInChildren<LoddedSkin>(true) != null);
                        if (asset == null) { Fail(name, $"no LoddedSkin in {key}"); continue; }
                        suit = Object.Instantiate(asset, hands.transform, false);
                        suit.SetActive(true);
                        var tally = new int[3];
                        var sunk = new HashSet<string>();
                        foreach (var lodded in suit.GetComponentsInChildren<LoddedSkin>(true))
                        {
                            if (fromTop) MapTop(lodded._lods, tops, arms, sink.transform, sunk);
                            KitbashCharacter.BindLods(name, lodded._lods, fromTop ? tops : skeleton, tally, log);
                        }
                        // the bare top, not the cut it wears under a vest or armor
                        if (fromTop)
                            foreach (var torso in suit.GetComponentsInChildren<TorsoSkin>(true))
                                if (torso._skin?._skinnedMeshRenderer != null && torso._base != null)
                                    torso._skin._skinnedMeshRenderer.sharedMesh = torso._base;
                        if (fromTop) log.Add($"  {name}: {sunk.Count} bones to the sink: {string.Join(", ", sunk.Select(p => p.Substring(p.LastIndexOf('/') + 1)).Distinct().Take(40))}");
                        foreach (var g in suit.GetComponentsInChildren<LODGroup>(true)) g.ForceLOD(0);
                        if (tally[0] == 0 || tally[2] > 0) { Fail(name, $"{tally[0]} skins, {tally[2]} bones missing"); continue; }
                        if (fromTop)
                        {
                            var close = new List<string>();
                            copies.AddRange(Tweak(suit, m => { if (CloseUp(m)) close.Add(m.name); }));
                            if (close.Count > 0) log.Add($"  {name}: close-up specular for {string.Join(", ", close)}");
                        }
                        foreach (var (pose, t) in Poses)
                        {
                            lookClip.SampleAnimation(root.gameObject, t);
                            var undo = CollapseUpperArms(root);
                            try { Shoot(rig, suit, Path.Combine(outDir, $"{name}_{pose}.png")); }
                            finally { undo(); }
                        }
                        done.Add(name);
                        log.Add($"{name}: {tally[0]} skins, {tally[1]} bones");
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        Fail(name, e.Message);
                    }
                    finally
                    {
                        if (suit != null) Object.DestroyImmediate(suit);
                        suit = null;
                        foreach (var m in copies) if (m != null) Object.DestroyImmediate(m);
                        copies.Clear();
                    }
                    if ((i + 1) % UnloadEvery == 0) loader.UnloadExcept(new[] { RigBundle, "shaders", "cubemaps" });
                }
            }
            finally
            {
                if (suit != null) Object.DestroyImmediate(suit);
                if (hands != null) Object.DestroyImmediate(hands);
                if (sink != null) Object.DestroyImmediate(sink);
                foreach (var l in stray) if (l != null) l.enabled = true;
                EditorUtility.ClearProgressBar();
            }
        }
        return done;

        void Fail(string name, string why)
        {
            log.Add($"{name}: FAILED, {why}");
            if (failed != null) failed[name] = why;
        }
    }

    /// The rig's bones by the paths a hands skin names them: the ribcage's path, then
    /// the path under the rig root.
    static Skeleton BuildSkeleton(Transform root)
    {
        var skeleton = root.gameObject.AddComponent<Skeleton>();
        skeleton.Bones[RibcagePath] = root;
        void Walk(Transform t, string path)
        {
            foreach (Transform c in t)
            {
                var p = path + "/" + c.name;
                skeleton.Bones[p] = c;
                Walk(c, p);
            }
        }
        Walk(root, RibcagePath);
        return skeleton;
    }

    /// Maps every bone path a top's skins name onto the tops skeleton: an arm bone (its
    /// collarbone or one under it, however the path runs above it: the infected's skeleton
    /// has no ribcage) to the rig's own, else to the rig's arm bone of that name (the
    /// infected's chains skip links: their palm hangs from Forearm1, the rig's from
    /// Forearm3), else to its nearest ancestor the rig has; anything else to the sink. By
    /// name before by ancestor: a skin draws each bone's vertices by that bone's own bind
    /// pose, so a palm bound to the forearm would be drawn at the elbow. sunk gets the
    /// paths that went to the sink.
    static void MapTop(AbstractSkin[] lods, Skeleton tops, Dictionary<string, Transform> arms, Transform sink, HashSet<string> sunk)
    {
        void Map(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (tops.Bones.TryGetValue(path, out var known)) { if (known == sink) sunk.Add(path); return; }
            Transform found = null;
            int at = Math.Max(path.IndexOf("Base HumanLCollarbone", StringComparison.Ordinal),
                              path.IndexOf("Base HumanRCollarbone", StringComparison.Ordinal));
            if (at >= 0)
            {
                var key = RibcagePath + "/" + path.Substring(at);
                if (!tops.Bones.TryGetValue(key, out found)) arms.TryGetValue(key.Substring(key.LastIndexOf('/') + 1), out found);
                while (found == null && key.Contains("Collarbone"))
                {
                    if (!tops.Bones.TryGetValue(key, out found)) key = key.Substring(0, key.LastIndexOf('/'));
                }
            }
            if (found == null) { found = sink; sunk.Add(path); }
            tops.Bones[path] = found;
        }
        foreach (var lod in lods ?? new AbstractSkin[0])
        {
            var skin = KitbashCharacter.Inner(lod);
            if (skin == null) continue;
            foreach (var p in skin._bonePaths ?? new string[0]) Map(p);
            Map(skin._rootBonePath);
        }
    }

    /// Puts a tweaked copy of every material on the suit's renderers (the bundle's own are
    /// never changed) and returns the copies, for destroying with the suit.
    static List<Material> Tweak(GameObject suit, Action<Material> tweak)
    {
        var copies = new Dictionary<Material, Material>();
        foreach (var r in suit.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                if (!copies.TryGetValue(mats[i], out var copy))
                {
                    copy = new Material(mats[i]);
                    tweak(copy);
                    copies[mats[i]] = copy;
                }
                mats[i] = copy;
            }
            r.sharedMaterials = mats;
        }
        return copies.Values.ToList();
    }

    /// The rig's lights for the hands: key and hair as the icons have them, the fill at
    /// fill, and a flat grey ambient (the rig puts the scene's own back when it goes).
    static void SetLighting(KitbashRig rig, float fill, float ambient)
    {
        foreach (var l in rig.Lights)
            if (l.name == "Fill Light") { l.enabled = fill > 0f; l.intensity = fill; }
        var grey = new Color(ambient, ambient, ambient);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = grey;
        // In edit mode setting the colour does not regenerate the probe.
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.AddAmbientLight(grey);
        RenderSettings.ambientProbe = sh;
    }

    /// Collapses each arm's collarbone and upper arm (and what they skin) to a point at
    /// the elbow, leaving the forearm and hand where they are: the collarbone moves to the
    /// elbow at scale Collapse, the upper arm onto it, and the forearm takes the scale back.
    /// Rotations are untouched, so every bone from the forearm down keeps its world pose.
    /// Returns what puts them back.
    static Action CollapseUpperArms(Transform root)
    {
        const float Collapse = 1e-4f;
        var undo = new List<Action>();
        foreach (var side in new[] { "L", "R" })
        {
            var collar = root.Find($"Base Human{side}Collarbone");
            var upper = collar?.Find($"Base Human{side}Upperarm");
            var fore = upper?.Find($"Base Human{side}Forearm1");
            if (fore == null) continue;
            var saved = new[] { collar, upper, fore }.Select(b => (b, b.localPosition, b.localScale)).ToList();
            undo.Add(() => { foreach (var (b, p, sc) in saved) { b.localPosition = p; b.localScale = sc; } });
            var elbow = fore.position;
            collar.position = elbow;
            collar.localScale = Vector3.one * Collapse;
            upper.localPosition = Vector3.zero;
            fore.localPosition = Vector3.zero;
            fore.localScale = Vector3.one / Collapse;
        }
        return () => { foreach (var u in undo) u(); };
    }

    /// Fits the frame around the hands and forearms in both poses.
    static void FitFrame(Transform cam, Transform root, AnimationClip clip, List<string> log)
    {
        float l = float.MaxValue, r = float.MinValue, b = float.MaxValue, t = float.MinValue;
        var bones = root.GetComponentsInChildren<Transform>(true).Where(x =>
            x.name.Contains("Palm") || x.name.Contains("Digit") || x.name.EndsWith("Forearm2") || x.name.EndsWith("Forearm3")).ToList();
        foreach (var time in new[] { BackTime, PalmsTime })
        {
            clip.SampleAnimation(root.gameObject, time);
            foreach (var x in bones)
            {
                var p = cam.InverseTransformPoint(x.position);
                if (p.z <= Near) continue;
                l = Mathf.Min(l, p.x / p.z); r = Mathf.Max(r, p.x / p.z);
                b = Mathf.Min(b, p.y / p.z); t = Mathf.Max(t, p.y / p.z);
            }
        }
        float mx = (r - l) * Margin, my = (t - b) * Margin;
        _left = l - mx; _right = r + mx; _bottom = b - my; _top = t + my;
        _outH = Mathf.RoundToInt(OutW * (_top - _bottom) / (_right - _left));
        log.Add($"frame: {bones.Count} bones, tangents x {_left:F3} to {_right:F3}, y {_bottom:F3} to {_top:F3}, " +
                $"{OutW} x {_outH}, about {2f * Mathf.Atan(Mathf.Max(_top - _bottom, _right - _left) / 2f) * Mathf.Rad2Deg:F1} degrees across");
    }

    /// Renders the frame over black and over white and saves its straight-alpha pixels
    /// (the whole frame) to path.
    static void Shoot(KitbashRig rig, GameObject suit, string path)
    {
        // Re-skin now, for the new pose.
        foreach (var r in suit.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            if (r.enabled) { r.enabled = false; r.enabled = true; }
        int oh = _outH, W = OutW;
        int w = W * SS, h = oh * SS;
        var cam = rig.Cam;
        var proj = Matrix4x4.Frustum(_left * Near, _right * Near, _bottom * Near, _top * Near, Near, Far);
        var bg = cam.backgroundColor;
        var black = Render(cam, proj, w, h, new Color(0f, 0f, 0f, 0f));
        var white = Render(cam, proj, w, h, new Color(1f, 1f, 1f, 0f));
        cam.backgroundColor = bg;
        var pb = black.GetPixels32();
        var pw = white.GetPixels32();
        Object.DestroyImmediate(black);
        Object.DestroyImmediate(white);
        var px = new Color32[W * oh];
        for (int y = 0; y < oh; y++)
            for (int x = 0; x < W; x++)
            {
                float r = 0, g = 0, b = 0, a = 0;
                for (int dy = 0; dy < SS; dy++)
                    for (int dx = 0; dx < SS; dx++)
                    {
                        int i = (y * SS + dy) * w + x * SS + dx;
                        var k = pb[i];
                        var wh = pw[i];
                        float d = ((wh.r - k.r) + (wh.g - k.g) + (wh.b - k.b)) / (3f * 255f);
                        r += k.r; g += k.g; b += k.b; a += Mathf.Clamp01(1f - d);
                    }
                float n = SS * SS;
                a /= n;
                px[y * W + x] = a > 0f ? (Color32)new Color(r / n / 255f / a, g / n / 255f / a, b / n / 255f / a, a) : new Color32();
            }
        var tex = new Texture2D(W, oh, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        KitbashCharacter.Save(tex, path);
    }

    /// One render at 8x MSAA through the given projection, read back (rows bottom-up).
    static Texture2D Render(Camera cam, Matrix4x4 proj, int w, int h, Color background)
    {
        var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 8);
        var resolved = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        cam.backgroundColor = background;
        cam.targetTexture = rt;
        cam.aspect = (float)w / h;
        cam.projectionMatrix = proj;
        cam.Render();
        cam.ResetProjectionMatrix();
        Graphics.Blit(rt, resolved);
        var prev = RenderTexture.active;
        RenderTexture.active = resolved;
        var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        cam.targetTexture = null;
        RenderTexture.ReleaseTemporary(rt);
        RenderTexture.ReleaseTemporary(resolved);
        return tex;
    }
}
