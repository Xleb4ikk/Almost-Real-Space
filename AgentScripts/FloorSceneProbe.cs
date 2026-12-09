using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Builds a temporary lit ring + M-07 floor above the pad for a Play-mode shot.
/// It does not touch the builder's draft. Run Cleanup afterwards.
/// </summary>
public static class FloorSceneProbe
{
    private static GameObject demoRoot;

    public static string Build()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            return "no builder";
        }

        Cleanup();
        Camera main = Camera.main;
        Vector3 basePos;
        if (main != null)
        {
            Vector3 forward = Vector3.ProjectOnPlane(main.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = Vector3.forward;
            }

            basePos = main.transform.position + (forward.normalized * 10f) + (Vector3.up * 2.5f);
        }
        else if (builder.ShipTransform != null)
        {
            basePos = builder.ShipTransform.position + (Vector3.up * 30f);
        }
        else
        {
            basePos = Vector3.up * 30f;
        }

        demoRoot = new GameObject("FloorDemo");
        demoRoot.transform.position = basePos;

        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, false);
        PartCatalog.PartVisual ring = PartCatalog.CreateVisual(
            PartKind.HullRing, ringMetrics, null,
            builder.TankSideMaterial, builder.TankCapMaterial, builder.SeparatorMaterial,
            demoRoot.transform, withCollider: false);
        if (ring == null || ring.Root == null)
        {
            return "ring visual failed";
        }

        float bore = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
        PartMetrics floorMetrics = PartCatalog.MeasureFloor(bore, 0.36f);
        PartCatalog.PartVisual floor = PartCatalog.CreateVisual(
            PartKind.Floor, floorMetrics, null,
            builder.TankSideMaterial, builder.TankCapMaterial, builder.SeparatorMaterial,
            demoRoot.transform, withCollider: true, floorHole: 0.36f);
        if (floor == null || floor.Root == null)
        {
            return "floor visual failed";
        }

        floor.Root.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        floor.Root.transform.localRotation = Quaternion.identity;

        // Interior fill: the ring is open to the sky, but the deck needs a readable
        // key from above and a cool rim so the hatch trim is not a black hole.
        PointLight("FloorDemoKey", basePos + new Vector3(1.4f, 3.0f, 1.8f), 9000f,
            new Color(1f, 0.95f, 0.86f));
        PointLight("FloorDemoFill", basePos + new Vector3(-2.0f, 2.2f, -1.4f), 4500f,
            new Color(0.62f, 0.76f, 1f));

        var cameraGo = new GameObject("FloorDemoCamera");
        cameraGo.transform.SetParent(demoRoot.transform, false);
        cameraGo.transform.localPosition = new Vector3(1.55f, 2.55f, 1.95f);
        cameraGo.transform.LookAt(demoRoot.transform.TransformPoint(new Vector3(0f, 0.45f, 0f)),
            Vector3.up);
        var camera = cameraGo.AddComponent<Camera>();
        camera.fieldOfView = 58f;
        camera.nearClipPlane = 0.03f;
        camera.farClipPlane = 4000f;
        camera.depth = 100f;
        camera.clearFlags = CameraClearFlags.Skybox;
        cameraGo.AddComponent<HDAdditionalCameraData>();

        Physics.SyncTransforms();
        float c = bore - (FloorMesh.SlotReach * 0.36f);
        int hatchHits = CountFloorHits(basePos + new Vector3(c, 3f, 0f), Vector3.down);
        int deckHits = CountFloorHits(basePos + new Vector3(-0.55f, 3f, 0f), Vector3.down);
        return "demo at " + basePos + " camera=FloorDemoCamera"
            + " floorColliders=" + floor.Root.GetComponentsInChildren<Collider>(true).Length
            + " hatchRayHits=" + hatchHits + " deckRayHits=" + deckHits
            + " bounds=" + floor.Root.GetComponent<Renderer>().bounds.size;
    }

    public static string Cleanup()
    {
        if (demoRoot == null)
        {
            demoRoot = GameObject.Find("FloorDemo");
        }

        if (demoRoot != null)
        {
            Object.Destroy(demoRoot);
            demoRoot = null;
            return "destroyed";
        }

        return "nothing";
    }

    private static void PointLight(string name, Vector3 position, float lumens, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(demoRoot.transform, false);
        go.transform.position = position;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = 12f;
        light.lightUnit = LightUnit.Lumen;
        light.intensity = lumens;
        light.shadows = LightShadows.None;
    }

    private static int CountFloorHits(Vector3 origin, Vector3 direction)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, 4f);
        int count = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider != null && hits[i].collider.name.StartsWith("FloorDeck"))
            {
                count++;
            }
        }

        return count;
    }
}
