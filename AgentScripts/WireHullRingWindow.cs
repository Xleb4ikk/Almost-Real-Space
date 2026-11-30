using System.Linq;
using Galilego.Building;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Wire the authored M-05W model into the SpacecraftBuilder of the open game
/// scene and save it. Refuses to touch a scene while in Play mode.
/// unity command run_script --file AgentScripts/WireHullRingWindow.cs --entry WireHullRingWindow.Run
/// </summary>
public static class WireHullRingWindow
{
    private const string ModelPath = "Assets/_Project/Models/Parts/HullRingWindow/HullRingWindow.fbx";

    public static int Run()
    {
        Scene active = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[Wire] Editor is in Play mode — stop Play and re-run.");
            return 1;
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab == null)
        {
            Debug.LogError("[Wire] model not found: " + ModelPath);
            return 2;
        }

        SpacecraftBuilder builder = Object.FindObjectsByType<SpacecraftBuilder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
        if (builder == null)
        {
            Debug.LogError("[Wire] no SpacecraftBuilder in loaded scenes (" + active.path + ").");
            return 3;
        }

        builder.HullRingWindowPrefab = prefab;
        EditorUtility.SetDirty(builder);
        Scene scene = builder.gameObject.scene;
        EditorSceneManager.MarkSceneDirty(scene);
        bool saved = EditorSceneManager.SaveScene(scene);

        Debug.Log("[Wire] scene=" + scene.path + " builder=" + builder.name
            + " model=" + prefab.name + " saved=" + saved);
        return 4;
    }
}
