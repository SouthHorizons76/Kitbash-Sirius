// Poses by hand in the scene view. Load a pose: the dressed test character appears
// with the pose's reference gun in its right hand, and two handles:
//
//   Gun handle     where the gun is: move it (W) to place the grip, rotate it (E) to
//                  turn the gun. Its blue arrow is the barrel, its green arrow the top
//                  of the gun.
//   Elbow handle   a point the right elbow bends toward.
//
// With "Pose the left arm" on, two more: the Left hand handle (move and rotate the
// hand itself) and the Left elbow handle. Off, the left arm hangs as the menu leaves
// it.
//
// The right arm reaches for the gun handle as it moves and the hand stays closed on
// the grip. Save writes the pose to data/poses.json; Render saves, closes the scene
// and makes the test renders (data/render/poses).
// Menu: Kitbash! / Pose Editor

using System.Linq;
using UnityEditor;
using UnityEngine;

public class KitbashPoseEditor : EditorWindow
{
    KitbashPoses.Session _session;
    KitbashPoses.Def _def;
    GameObject _gun, _gunHandle, _elbowHandle, _leftHandle, _leftElbowHandle;
    bool _leftOn, _lastLeftOn;
    Vector3 _lastLeft, _lastLeftElbow;
    Quaternion _lastLeftRot;
    int _pick;
    string _status = "";
    Vector3 _lastGunPos, _lastElbow;
    Quaternion _lastGunRot;

    [MenuItem("Kitbash!/Pose Editor")]
    static void Open() => GetWindow<KitbashPoseEditor>("Kitbash! poses");

    void OnEnable()
    {
        AssemblyReloadEvents.beforeAssemblyReload += Unload;
        EditorApplication.update += Follow;
    }

    void OnDisable()
    {
        AssemblyReloadEvents.beforeAssemblyReload -= Unload;
        EditorApplication.update -= Follow;
        Unload();
    }

    void OnGUI()
    {
        var defs = KitbashPoses.Load();
        var names = defs.Select(d => d.Name).ToArray();
        _pick = Mathf.Clamp(_pick, 0, names.Length - 1);
        _pick = EditorGUILayout.Popup("Pose", _pick, names);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(_session == null ? "Load" : "Load (discards unsaved)")) LoadPose(defs[_pick]);
            GUI.enabled = _session != null;
            if (GUILayout.Button("Save")) Save();
            if (GUILayout.Button("Render all"))
            {
                Save();
                Unload();
                KitbashPoses.RenderAll();
                _status = "Rendered to data/render/poses";
            }
            if (GUILayout.Button("Close")) Unload();
            GUI.enabled = true;
        }
        if (_session != null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select gun handle")) Selection.activeGameObject = _gunHandle;
                if (GUILayout.Button("Select elbow handle")) Selection.activeGameObject = _elbowHandle;
            }
            _leftOn = EditorGUILayout.ToggleLeft("Pose the left arm", _leftOn);
            GUI.enabled = _leftOn;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select left hand handle")) Selection.activeGameObject = _leftHandle;
                if (GUILayout.Button("Select left elbow handle")) Selection.activeGameObject = _leftElbowHandle;
            }
            GUI.enabled = true;
            EditorGUILayout.HelpBox(
                "Gun handle: move (W) to place the grip, rotate (E) to turn the gun. Blue arrow = barrel, " +
                "green arrow = top of the gun. Elbow handle: the elbow bends toward it. The right arm follows. " +
                "Left hand handle: move and rotate the left hand itself.",
                MessageType.Info);
        }
        if (_status.Length > 0) EditorGUILayout.LabelField(_status, EditorStyles.wordWrappedLabel);
    }

    void LoadPose(KitbashPoses.Def def)
    {
        Unload();
        try
        {
            EditorUtility.DisplayProgressBar("Kitbash! poses", "dressing the character", 0.3f);
            _session = KitbashPoses.Session.Open();
            _def = def;
            _gun = _session.SpawnGun(def);
            if (_gun == null) { _status = $"{def.Reference}: no gun"; Unload(); return; }
            var c = _session.Character.transform;
            _gunHandle = new GameObject("Gun handle (move W, rotate E)");
            _gunHandle.transform.SetPositionAndRotation(c.TransformPoint(def.Grip),
                Quaternion.LookRotation(c.TransformDirection(def.Barrel.normalized),
                    Vector3.ProjectOnPlane(c.TransformDirection(def.Up), c.TransformDirection(def.Barrel)).normalized));
            _elbowHandle = new GameObject("Elbow handle (move W)");
            _elbowHandle.transform.position = c.TransformPoint(def.Elbow);
            // The left handles start where the left hand hangs now, unless the pose has it.
            KitbashCharacter.Pose(_session.Character, _session.Log, -1);
            var lp = KitbashPoses.PalmOf(_session.Character, true);
            _leftHandle = new GameObject("Left hand handle (move W, rotate E)");
            _leftHandle.transform.SetPositionAndRotation(def.HasLeft ? c.TransformPoint(def.LeftPalm) : lp.position,
                def.HasLeft ? c.rotation * def.LeftRot : lp.rotation);
            _leftElbowHandle = new GameObject("Left elbow handle (move W)");
            _leftElbowHandle.transform.position = c.TransformPoint(def.HasLeft ? def.LeftElbow : new Vector3(-0.45f, 1.15f, -0.2f));
            _leftOn = def.HasLeft;
            foreach (var h in new[] { _gunHandle, _elbowHandle, _leftHandle, _leftElbowHandle }) h.hideFlags = HideFlags.DontSave;
            _lastGunPos = Vector3.positiveInfinity;
            Follow();
            Selection.activeGameObject = _gunHandle;
            Tools.current = Tool.Move;
            Tools.pivotRotation = PivotRotation.Local;
            SceneView.lastActiveSceneView?.Frame(new Bounds(c.position + Vector3.up, Vector3.one * 2.2f), false);
        }
        catch (System.Exception e) { _status = e.Message; Unload(); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    /// Re-poses whenever a handle moved.
    void Follow()
    {
        if (_session == null || _gunHandle == null || _elbowHandle == null || _gun == null
            || _leftHandle == null || _leftElbowHandle == null) return;
        var g = _gunHandle.transform;
        var l = _leftHandle.transform;
        if (g.position == _lastGunPos && g.rotation == _lastGunRot && _elbowHandle.transform.position == _lastElbow
            && _leftOn == _lastLeftOn && l.position == _lastLeft && l.rotation == _lastLeftRot
            && _leftElbowHandle.transform.position == _lastLeftElbow) return;
        _lastGunPos = g.position;
        _lastGunRot = g.rotation;
        _lastElbow = _elbowHandle.transform.position;
        _lastLeftOn = _leftOn;
        _lastLeft = l.position;
        _lastLeftRot = l.rotation;
        _lastLeftElbow = _leftElbowHandle.transform.position;
        ReadHandles();
        _status = $"{_def.Name}: {_session.Apply(_def, _gun)}";
        Repaint();
        SceneView.RepaintAll();
    }

    void ReadHandles()
    {
        var c = _session.Character.transform;
        var g = _gunHandle.transform;
        _def.Grip = c.InverseTransformPoint(g.position);
        _def.Barrel = c.InverseTransformDirection(g.forward);
        _def.Up = c.InverseTransformDirection(g.up);
        _def.Elbow = c.InverseTransformPoint(_elbowHandle.transform.position);
        _def.HasLeft = _leftOn;
        _def.LeftPalm = c.InverseTransformPoint(_leftHandle.transform.position);
        _def.LeftRot = Quaternion.Inverse(c.rotation) * _leftHandle.transform.rotation;
        _def.LeftElbow = c.InverseTransformPoint(_leftElbowHandle.transform.position);
    }

    void Save()
    {
        if (_session == null) return;
        ReadHandles();
        KitbashPoses.SavePose(_def);
        _status = $"{_def.Name} saved to data/poses.json";
    }

    void Unload()
    {
        if (_gun != null) DestroyImmediate(_gun);
        if (_gunHandle != null) DestroyImmediate(_gunHandle);
        if (_elbowHandle != null) DestroyImmediate(_elbowHandle);
        if (_leftHandle != null) DestroyImmediate(_leftHandle);
        if (_leftElbowHandle != null) DestroyImmediate(_leftElbowHandle);
        _session?.Dispose();
        _session = null;
        _gun = _gunHandle = _elbowHandle = _leftHandle = _leftElbowHandle = null;
    }
}
