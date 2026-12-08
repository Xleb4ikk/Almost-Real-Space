using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Measures the real size of a hull ring and the references the player judges it by.
/// Edit-mode probe: run with script run --file AgentScripts/ScaleProbe.cs --entry ScaleProbe.Run
/// </summary>
public static class ScaleProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();

        // 1. Raw mesh geometry at the two sizes in question.
        MeasureMesh(sb, 1.5f);
        MeasureMesh(sb, 2.5f);
        MeasureMesh(sb, 5.0f);

        // 2. A live component (what the builder instantiates).
        var go = new GameObject("ScaleProbeRing");
        go.transform.position = Vector3.zero;
        var ring = go.AddComponent<ProceduralHullRing>();
        ring.Radius = 2.5f;          // Ø 5 m as the size editor writes it
        ring.Height = 1f;
        ring.Windows = 0;
        ring.Sealed = false;
        ring.Rebuild();
        var renderer = go.GetComponent<Renderer>();
        sb.Append("component R=2.5  renderer size = ").Append(renderer != null ? renderer.bounds.size.ToString("F3") : "null")
          .Append("  localScale = ").AppendLine(go.transform.lossyScale.ToString("F3"));

        // Collider ring (player collision) — its outer span is the physical part.
        sb.AppendLine("wall thickness = " + PartCatalog.HullRingWallThickness(PartKind.HullRing).ToString("F3") + " m");

        Object.DestroyImmediate(go);

        // 3. The player's own scale (what "5 m" is compared against).
        var cam = Object.FindAnyObjectByType<Galilego.Universe.FirstPersonCamera>();
        if (cam != null)
        {
            Camera c = cam.GetComponent<Camera>();
            sb.Append("player eye height = ").Append(cam.EyeHeightMeters.ToString("F2"))
              .Append(" m, crouch = ").Append(cam.CrouchEyeMeters.ToString("F2"))
              .Append(" m, fov = ").Append(c != null ? c.fieldOfView.ToString("F1") : "?").AppendLine(" deg");
        }
        else
        {
            sb.AppendLine("player camera: not in the scene (edit mode) — eye 1.30 m / capsule " +
                          Galilego.Simulation.Player.PlayerSurfaceController.CapsuleHeight.ToString("F2") + " m");
        }

        var pc = Object.FindAnyObjectByType<Galilego.Universe.SimulationRunner>();
        if (pc != null)
        {
            sb.Append("runner object scale = ").AppendLine(pc.transform.lossyScale.ToString("F3"));
        }

        // 4. The pad and site: are THEY at metre scale?
        var zone = Object.FindAnyObjectByType<LaunchPadZone>();
        if (zone != null)
        {
            sb.Append("pad zone scale = ").AppendLine(zone.transform.lossyScale.ToString("F3"));
            Transform root = zone.transform;
            for (int i = 0; i < 6 && root.parent != null; i++)
            {
                root = root.parent;
                sb.Append("  parent '").Append(root.name).Append("' scale = ")
                  .AppendLine(root.lossyScale.ToString("F3"));
            }

            if (zone.Polygon != null && zone.Polygon.Count > 2)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                for (int i = 0; i < zone.Polygon.Count; i++)
                {
                    Vector2 p = zone.Polygon[i];
                    minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                    minZ = Mathf.Min(minZ, p.y); maxZ = Mathf.Max(maxZ, p.y);
                }

                sb.Append("pad footprint = ").Append((maxX - minX).ToString("F1")).Append(" x ")
                  .Append((maxZ - minZ).ToString("F1")).AppendLine(" m");
            }
        }
        else
        {
            sb.AppendLine("pad zone: not in the scene");
        }

        // 5. The capsule: the one part that is a known real-world size (Orion Ø 5 m).
        if (PartCatalog.Capsule != null)
        {
            var m = PartCatalog.Capsule.Metrics;
            sb.Append("capsule (Orion) measured: Ø = ").Append((m.Radius * 2f).ToString("F2"))
              .Append(" m, height = ").Append(m.Height.ToString("F2")).AppendLine(" m");
            sb.Append("capsule prefab root scale = ")
              .AppendLine(PartCatalog.Capsule.Prefab != null ? PartCatalog.Capsule.Prefab.transform.lossyScale.ToString("F3") : "null");
        }
        else
        {
            sb.AppendLine("capsule template: not registered");
        }

        Debug.Log("[ScaleProbe]\n" + sb);
        return sb.ToString();
    }

    private static void MeasureMesh(StringBuilder sb, float radius)
    {
        var mesh = new Mesh { name = "ScaleProbe" };
        HullRingMesh.Fill(mesh, new HullRingShape
        {
            Radius = radius,
            Height = 1f,
            OuterSkin = 0.016f,
            Cavity = HullRingMesh.StandardCavity,
            InnerLiner = 0.016f,
            FlangeHeight = 0.075f,
            FlangeOverhang = 0.008f,
            Segments = 120,
            BoltCount = 32,
            Windows = 0,
            WindowsShare = HullRingMesh.DefaultWindowsShare,
            Sealed = false,
            JoinBottom = false,
            JoinTop = false,
            MetersPerTile = 0.5f,
        });
        sb.Append("mesh R=").Append(radius.ToString("F2"))
          .Append("  size = ").Append(mesh.bounds.size.ToString("F3"))
          .Append("  (skin Ø = ").Append((radius * 2f).ToString("F2"))
          .Append(", bore Ø = ").Append(((radius - 0.128f) * 2f).ToString("F2"))
          .AppendLine(")");
        Object.DestroyImmediate(mesh);
    }
}
