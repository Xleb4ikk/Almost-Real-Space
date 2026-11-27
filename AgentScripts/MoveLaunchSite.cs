using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Galilego.Universe;

// Move the whole starting site (VAB + launch pad + road) and its terrain pad to the
// chosen point. The site's content is local; SurfaceSite lat/lon moves all of it.
//   unity command run_script --file AgentScripts/MoveLaunchSite.cs --entry MoveLaunchSite.Run
public static class MoveLaunchSite
{
    // From the in-game debug overlay: Terra, 6°21'56.4"S 241°52'14.0"E, 478.17 m above sea.
    const double NewLat = -6.365674;
    const double NewLon = 241.870544;
    const double NewGroundMeters = 478.170;

    public static string Run()
    {
        var sb = new StringBuilder();

        SurfaceSite site = null;
        foreach (SurfaceSite candidate in UnityEngine.Object.FindObjectsByType<SurfaceSite>(
                     FindObjectsInactive.Include))
        {
            if (candidate.BodyName == "Terra" || (candidate.Body != null && candidate.Body.name == "Terra"))
            {
                site = candidate;
                break;
            }
        }

        if (site == null)
        {
            return "NO SurfaceSite on Terra";
        }

        site.LatitudeDegrees = NewLat;
        site.LongitudeDegrees = NewLon;
        site.SnapToTerrain = true;
        site.BodyName = "Terra";
        EditorUtility.SetDirty(site);
        site.Refresh();
        sb.Append("site=").Append(site.name).Append(" -> ")
            .Append(NewLat.ToString("F6")).Append(',').Append(NewLon.ToString("F6"));

        GameObject terra = GameObject.Find("Terra");
        BodyAuthoring authoring = terra != null ? terra.GetComponent<BodyAuthoring>() : null;
        if (authoring != null && authoring.TerrainPads != null && authoring.TerrainPads.Count > 0)
        {
            TerrainModifier pad = authoring.TerrainPads[0];
            double oldLat = pad.LatitudeDegrees;
            double oldLon = pad.LongitudeDegrees;
            pad.LatitudeDegrees = NewLat;
            pad.LongitudeDegrees = NewLon;
            pad.TargetHeightMeters = NewGroundMeters;
            authoring.TerrainPads[0] = pad;
            EditorUtility.SetDirty(authoring);
            sb.Append(" | pad ").Append(oldLat.ToString("F3")).Append(',')
                .Append(oldLon.ToString("F3")).Append(" -> ")
                .Append(NewLat.ToString("F3")).Append(',').Append(NewLon.ToString("F3"))
                .Append(" target ").Append(NewGroundMeters.ToString("F2"));
            // The editor surface cache was built with the old pad table; drop it so the
            // site resolves the new ground and the road rebuilds on the new pad.
            SurfaceSceneSystem.Invalidate();
            site.Refresh();
        }
        else
        {
            sb.Append(" | NO Terra TerrainPads");
        }

        SurfaceFrame frame = UnityEngine.Object.FindAnyObjectByType<SurfaceFrame>();
        if (frame != null)
        {
            frame.BodyName = "Terra";
            frame.LatitudeDegrees = NewLat;
            frame.LongitudeDegrees = NewLon;
            EditorUtility.SetDirty(frame);
            frame.Refresh();
            sb.Append(" | frame -> ").Append(NewLat.ToString("F3")).Append(',')
                .Append(NewLon.ToString("F3"));
        }

        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner != null)
        {
            runner.SpawnLatitudeDegrees = NewLat;
            runner.SpawnLongitudeDegrees = NewLon;
            EditorUtility.SetDirty(runner);
            sb.Append(" | spawn=").Append(runner.SpawnBodyName)
                .Append(" onSurface=").Append(runner.SpawnOnSurface)
                .Append(" byCoords=").Append(runner.SpawnByCoordinates);
        }

        EditorSceneManager.MarkSceneDirty(site.gameObject.scene);
        bool saved = EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
        sb.Append(" | saved=").Append(saved);
        return sb.ToString();
    }
}
