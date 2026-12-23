using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PunchAR.Hand3D;

// Menu "punchAR > Build Main Scene": builds Assets/Scenes/Main.unity from code by combining
//   Thảo: gameplay, level, HUD, audio, auto-play (SandboxThaoBuilder.BuildGameplay)
//   Duy:  HandTrackingRig prefab, wired to the scene's UdpReceiver (same settings as SandboxDuyBuilder)
//   Thái: WebcamBackground (webcam image sent by Python on UDP 5006)
// Re-run any time to rebuild the scene from scratch.
public static class MainSceneBuilder
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string RigPrefabPath = "Assets/_Project/Hands/Prefabs/HandTrackingRig.prefab";

    [MenuItem("punchAR/Build Main Scene")]
    public static void Build()
    {
        if (System.IO.File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Main", $"{ScenePath} already exists. Rebuild it from scratch?", "Rebuild", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        BuildScene();
    }

    // Without the prompts; replaces the open scene.
    public static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- Thảo: gameplay, HUD, audio, environment, camera ----
        SandboxThaoBuilder.BuildGameplay();
        var receiver = Object.FindFirstObjectByType<UdpReceiver>();

        // ---- Duy: 3D hands ----
        var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefabPath);
        if (rigPrefab == null)
        {
            Debug.LogError($"[MainSceneBuilder] HandTrackingRig prefab not found at {RigPrefabPath}");
        }
        else
        {
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
            rig.name = "HandTrackingRig";
            rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var provider = rig.GetComponent<UdpHandProvider>();
            if (provider != null)
            {
                var so = new SerializedObject(provider);
                so.FindProperty("udpReceiver").objectReferenceValue = receiver;
                so.ApplyModifiedProperties();
            }

            var vis = rig.GetComponent<Hand3DVisualizer>();
            if (vis != null)
            {
                var so = new SerializedObject(vis);
                so.FindProperty("useCameraViewportMapping").boolValue = false;
                so.FindProperty("playWidth").floatValue = 1.8f;
                so.FindProperty("playHeight").floatValue = 1.2f;
                so.FindProperty("centerY").floatValue = 1.3f;
                so.FindProperty("hitPlaneZ").floatValue = 2.0f;
                so.FindProperty("enableManualCurlTest").boolValue = false;
                so.FindProperty("hideHandsWhenLost").boolValue = true;
                so.ApplyModifiedProperties();
                vis.AutoMapBlenderBones();
            }

            // The debug drawings cover the game and the menu: start hidden.
            // F1 = panel, F2 = skeleton on the webcam window, F3 = skeleton on the 3D hands.
            var overlay = rig.GetComponent<Hand3DDebugOverlay>();
            if (overlay != null)
            {
                var so = new SerializedObject(overlay);
                so.FindProperty("showHud").boolValue = false;
                so.FindProperty("showWebcamSkeleton2D").boolValue = false;
                so.FindProperty("showVirtualHandSkeleton").boolValue = false;
                so.ApplyModifiedProperties();
            }
        }

        // ---- Thái: webcam image (default: small window, bottom-right) ----
        new GameObject("WebcamBackground").AddComponent<WebcamBackground>();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[MainSceneBuilder] Built {ScenePath}: gameplay + HUD + 3D hands + webcam.");
    }
}
