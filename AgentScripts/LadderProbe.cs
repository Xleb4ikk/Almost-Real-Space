using System.Collections.Generic;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// M-10 ladder probe: builds the three mount cases side by side (exterior on a
/// ring+tank chain, interior on the ring bore over a floor hatch, hung from the
/// rim of an M-06 deck) and checks the placement rules on a synthetic draft.
///
/// unity command run_script --file AgentScripts/LadderProbe.cs --entry LadderProbe.Show
/// unity command run_script --file AgentScripts/LadderProbe.cs --entry LadderProbe.Rules
/// unity command run_script --file AgentScripts/LadderProbe.cs --entry "LadderProbe.Shot(0)"
/// unity command run_script --file AgentScripts/LadderProbe.cs --entry LadderProbe.Close
/// </summary>
public static class LadderProbe
{
    private static readonly StringBuilder Log = new StringBuilder();
    private static GameObject root;
    private static GameObject cam;

    /// <summary>Studio layer: hidden from the main camera, the shot renders it alone.</summary>
    private const int StudioLayer = 31;

    // Demo layout (local to the probe root).
    private const float ExteriorX = 0f;
    private const float DeckX = 5f;
    private const float PortraitX = -5f;

    public static string Show()
    {
        Close();
        PartCatalog.EnsureHullRingMaterials();
        PartCatalog.EnsureLadderMaterials();

        root = new GameObject("LadderProbeDemo");
        Camera main = Camera.main;
        Vector3 anchor = main != null ? main.transform.position : Vector3.zero;
        root.transform.position = anchor + new Vector3(0f, 30f, 0f);
        root.transform.rotation = Quaternion.identity;
        // ─── A: exterior ladder over a tank → separator → ring chain ──────
        float r = 1.2f;
        Tank(root.transform, r, 2.4f, new Vector3(ExteriorX, 0f, 0f));
        Separator(root.transform, r, new Vector3(ExteriorX, 2.4f, 0f));
        ProceduralHullRing ringA = Ring(root.transform, PartCatalog.MeasureHullRing(r, 2.4f, false),
            new Vector3(ExteriorX, 2.44f, 0f));
        float ringTop = 2.44f + 2.4f;
        Floor(root.transform, 1.172f, 0.36f, 0f, new Vector3(ExteriorX, ringTop - 0.2f, 0f));

        var mazeExt = new LadderMountInfo(LadderMount.Exterior, 2, ExteriorX, 0f, r, r, 0f,
            ringTop - 0.2f, 0f, -1);
        Ladder(root.transform, mazeExt, 0.6f);

        var mazeInt = new LadderMountInfo(LadderMount.Interior, 2, ExteriorX, 0f, 1.172f, 1.172f,
            0f, ringTop - 0.2f, 2.44f, -1);
        Ladder(root.transform, mazeInt, 2.5f);

        // ─── B: ladder hung from the rim of a full M-06 deck ──────────────
        ProceduralHullRing ringB = Ring(root.transform, PartCatalog.MeasureHullRing(1.5f, 2.6f, false),
            new Vector3(DeckX, 0f, 0f));
        Floor(root.transform, 1.372f, 0.36f, 0.6f, new Vector3(DeckX, 0.12f, 0f));
        Shelf(root.transform, 1.372f, 0.55f, 1.4f, new Vector3(DeckX, 1.4f, 0f));

        float rim = 1.372f - 0.55f;
        var mazeDeck = new LadderMountInfo(LadderMount.DeckEdge, 1, DeckX, 0f, rim, 1.372f, 1.0f,
            1.4f, 0.12f, 2);
        Ladder(root.transform, mazeDeck, 0.12f);

        // ─── C: portrait ladder on a bare ring wall ──────────────────────
        Ring(root.transform, PartCatalog.MeasureHullRing(1.5f, 3.2f, false),
            new Vector3(PortraitX, 0f, 0f));
        var mazePortrait = new LadderMountInfo(LadderMount.Exterior, 0, PortraitX, 0f, 1.5f, 1.5f,
            0f, 1.8f, 0f, -1);
        Ladder(root.transform, mazePortrait, 0.2f);

        SetLayerRecursive(root, StudioLayer);
        EnsureStudio();
        Shot(0);

        // ─── Geometry report of the portrait ladder ──────────────────────
        Log.Clear();
        var shape = new LadderShape(3.0f, LadderMesh.GrabHeight, 1.5f, LadderMount.Exterior);
        LadderLayout layout = LadderMesh.Layout(shape);
        float pitchMin = float.MaxValue;
        float pitchMax = 0f;
        for (int i = 1; i < layout.Rungs.Length; i++)
        {
            float d = Mathf.Abs(layout.Rungs[i - 1] - layout.Rungs[i]);
            pitchMin = Mathf.Min(pitchMin, d);
            pitchMax = Mathf.Max(pitchMax, d);
        }

        Log.AppendLine("rungs=" + layout.Rungs.Length
            + " pitch=" + layout.Pitch.ToString("F4")
            + " spacing spread=" + (pitchMax - pitchMin).ToString("F6") + " m");
        Log.AppendLine("width=" + (2f * LadderMesh.HalfWidth).ToString("F3")
            + " m (expected " + (2f * LadderMesh.HalfWidth).ToString("F3") + ")"
            + " frontZ=" + LadderMesh.FrontZ.ToString("F3")
            + " standoff=" + LadderMesh.Standoff.ToString("F2"));
        Log.AppendLine("wall plate z: exterior " + LadderMesh.WallZ(shape, LadderMesh.RailHalfSpan).ToString("F4")
            + ", interior " + LadderMesh.WallZ(new LadderShape(3f, 0.8f, 1.5f, LadderMount.Interior),
                LadderMesh.RailHalfSpan).ToString("F4"));

        int ringVerts = 0;
        foreach (ProceduralLadder l in root.GetComponentsInChildren<ProceduralLadder>())
        {
            MeshFilter filter = l.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                Mesh mesh = filter.sharedMesh;
                ringVerts += mesh.vertexCount;
                Bounds b = mesh.bounds;
                Log.AppendLine(l.name + " mount=" + l.Mount + " L=" + l.Length.ToString("F2")
                    + " verts=" + mesh.vertexCount + " submeshes=" + mesh.subMeshCount
                    + " bounds centre x=" + b.center.x.ToString("F4")
                    + " size=" + b.size.ToString("F3"));
            }
        }

        Log.Append("total ladder verts=" + ringVerts + " ringTop=" + ringTop.ToString("F2"));
        Debug.Log("[LadderProbe]\n" + Log);
        return Log.ToString();
    }

    /// <summary>Frame the camera: 0 = the three stacks, 1 = exterior closeup, 2 = deck edge.</summary>
    public static string Shot(int index)
    {
        if (root == null)
        {
            root = GameObject.Find("LadderProbeDemo");
        }

        if (root == null)
        {
            return "no demo — run Show first";
        }

        if (cam != null)
        {
            Object.DestroyImmediate(cam);
            cam = null;
        }

        // Ephemeral run_script assemblies do not share statics: find the camera of
        // a previous shot by name instead of leaving it in the scene.
        GameObject stale = GameObject.Find("LadderProbeCam");
        while (stale != null)
        {
            Object.DestroyImmediate(stale);
            stale = GameObject.Find("LadderProbeCam");
        }

        Vector3 pos;
        Vector3 target;
        float fov = 45f;
        switch (index)
        {
            case 1:
                target = new Vector3(ExteriorX + 0.35f, 2.4f, 0f);
                pos = new Vector3(ExteriorX + 2.6f, 3.2f, -3.4f);
                fov = 40f;
                break;
            case 2:
                // Above the open bore looking down: the deck rim and the ladder hang.
                target = new Vector3(DeckX, 1.15f, 0f);
                pos = target + new Vector3(0.7f, 2.9f, -1.2f);
                fov = 40f;
                break;
            case 3:
                target = new Vector3(PortraitX + 0.25f, 1.4f, 0f);
                pos = new Vector3(PortraitX + 2.6f, 1.9f, -3.2f);
                fov = 38f;
                break;
            default:
                target = new Vector3(0f, 1.6f, 0f);
                pos = target + new Vector3(9f, 2.2f, -11f);
                fov = 42f;
                break;
        }

        cam = new GameObject("LadderProbeCam");
        cam.transform.SetParent(root.transform, false);
        cam.transform.localPosition = pos;
        cam.transform.localRotation = Quaternion.LookRotation((target - pos).normalized, Vector3.up);
        cam.layer = StudioLayer;
        var camera = cam.AddComponent<Camera>();
        camera.cullingMask = 1 << StudioLayer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.10f, 0.11f, 0.13f);
        camera.fieldOfView = fov;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 600f;
        camera.allowHDR = true;
        camera.useOcclusionCulling = false;
        var hd = cam.AddComponent<HDAdditionalCameraData>();
        hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        hd.backgroundColorHDR = new Color(0.10f, 0.11f, 0.13f);
        hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        hd.volumeLayerMask = (1 << StudioLayer) | (1 << 0);

        // Three-point rig on the CAMERA side (the studio lights are static objects;
        // the shot moves around the stack, so they follow the view like the builder's
        // portrait rig does). Shot coordinates are local to the probe root.
        Vector3 view = (pos - target).normalized;
        float distance = Mathf.Max(3.5f, (pos - target).magnitude);
        Transform frame = root.transform;

        // Physical lights: keep a fixed ILLUMINANCE at the subject whatever the shot
        // distance is (2.4 lx is a correct exposure at the volume's 0 EV).
        const float keyLux = 2.4f;
        float keyDistance = distance * 0.9f;
        float rimDistance = distance * 1.0f;
        float topDistance = distance * 1.0f;
        MoveLight("KeyFill", frame.TransformPoint(target + (view * keyDistance)
            + (Vector3.up * distance * 0.45f)), Lux(keyDistance, keyLux));
        MoveLight("Rim", frame.TransformPoint(target - (view * rimDistance)
            + (Vector3.up * distance * 0.35f)), Lux(rimDistance, keyLux * 0.35f));
        MoveLight("Top", frame.TransformPoint(target + (view * distance * 0.45f)
            + (Vector3.up * topDistance)), Lux(topDistance, keyLux * 0.22f));
        return "shot " + index + " at " + cam.transform.position + " -> " + target;
    }

    /// <summary>Luminous flux (lm) that gives `lux` at `distance` metres from a point light.</summary>
    private static float Lux(float distance, float lux)
    {
        return 4f * Mathf.PI * distance * distance * lux;
    }

    private static void MoveLight(string name, Vector3 worldPosition, float lumens)
    {
        GameObject go = GameObject.Find(name);
        if (go == null)
        {
            return;
        }

        go.transform.position = worldPosition;
        var light = go.GetComponent<Light>();
        if (light != null)
        {
            light.intensity = lumens;
        }
    }

    /// <summary>
    /// A three-point studio with a fixed exposure and a neutral reflection probe:
    /// the scene is at night, and a raw game camera would show a black silhouette.
    /// </summary>
    private static void EnsureStudio()
    {
        if (root == null || root.transform.Find("Studio") != null)
        {
            return;
        }

        var studio = new GameObject("Studio") { layer = StudioLayer };
        studio.transform.SetParent(root.transform, false);

        var volumeGo = new GameObject("Exposure") { layer = StudioLayer };
        volumeGo.transform.SetParent(studio.transform, false);
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var volume = volumeGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100f;
        volume.profile = profile;
        Exposure exposure = profile.Add<Exposure>(true);
        exposure.mode.value = ExposureMode.Fixed;
        exposure.fixedExposure.value = 0f;
        Tonemapping tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.value = TonemappingMode.Neutral;
        Bloom bloom = profile.Add<Bloom>(true);
        bloom.intensity.value = 0f;

        Vector3 centre = new Vector3(0f, 2.2f, 0f);
        PointLight(studio.transform, "KeyFill", centre + new Vector3(-4.5f, 4.5f, -5.5f),
            1.8e4f, 40f, new Color(1f, 0.965f, 0.92f));
        PointLight(studio.transform, "Rim", centre + new Vector3(5.5f, 3.0f, 4.5f),
            9.0e3f, 40f, new Color(0.62f, 0.76f, 1f));
        PointLight(studio.transform, "Top", centre + new Vector3(1.0f, 7.0f, -1.0f),
            5.0e3f, 40f, new Color(1f, 0.93f, 0.84f));

        var probeGo = new GameObject("Probe") { layer = StudioLayer };
        probeGo.transform.SetParent(studio.transform, false);
        probeGo.transform.localPosition = centre;
        var probe = probeGo.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        probe.resolution = 128;
        probe.size = new Vector3(200f, 200f, 200f);
        probe.cullingMask = 1 << StudioLayer;
        probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
        probe.backgroundColor = new Color(0.55f, 0.58f, 0.62f);
        probe.RenderProbe();
    }

    private static void PointLight(Transform parent, string name, Vector3 localPosition, float lumens,
        float range, Color color)
    {
        var go = new GameObject(name) { layer = StudioLayer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = range;
        light.lightUnit = LightUnit.Lumen;
        light.intensity = lumens;
        light.shadows = LightShadows.None;
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        Transform t = go.transform;
        for (int i = 0; i < t.childCount; i++)
        {
            SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }
    }

    // ─── Rules ──────────────────────────────────────────────────────────────

    /// <summary>Placement rules on a synthetic draft (no scene). Returns PASS/FAIL lines.</summary>
    public static string Rules()
    {
        var sb = new StringBuilder();
        int fail = 0;

        const float r = 1.5f;
        float bore = r - PartCatalog.HullRingWallThickness(PartKind.HullRing);

        // ─── 1. Exterior on a tank → separator → ring chain ────────────────
        var chain = new List<PlacedPart>
        {
            new PlacedPart
            {
                Kind = PartKind.FuelTank, Pivot = Vector3.zero,
                Metrics = PartCatalog.Measure(PartKind.FuelTank, r, 3f, null),
            },
            new PlacedPart
            {
                Kind = PartKind.Separator, Pivot = new Vector3(0f, 3f, 0f),
                Metrics = PartCatalog.Measure(PartKind.Separator, r, 0f, null),
            },
            new PlacedPart
            {
                Kind = PartKind.HullRing, Pivot = new Vector3(0f, 3.04f, 0f),
                Metrics = PartCatalog.MeasureHullRing(r, 2.56f, false),
            },
        };

        bool ext = LadderRules.TryClassify(chain, 2, new Vector3(r, 4.0f, 0f),
            out LadderMountInfo extMount, out string extReason);
        Check(sb, ref fail, "exterior classifies", ext, extReason);
        if (ext)
        {
            Check(sb, ref fail, "exterior mode/radius",
                extMount.Mode == LadderMount.Exterior && Mathf.Abs(extMount.Radius - r) < 1e-3f, null);
            Check(sb, ref fail, "exterior chain = tank bottom",
                Mathf.Abs(extMount.BottomLimit - 0f) < 1e-3f,
                extMount.BottomLimit.ToString("F3"));
            Check(sb, ref fail, "exterior path clear", LadderRules.CheckPath(chain, extMount, 0.6f,
                LadderMesh.GrabHeight, out string extPath), extPath);
        }

        // ─── 2. Interior: the landing snaps to the floor and turns onto the hatch
        var cabin = new List<PlacedPart>
        {
            new PlacedPart
            {
                Kind = PartKind.HullRing, Pivot = new Vector3(0f, 0f, 0f),
                Metrics = PartCatalog.MeasureHullRing(r, 6f, false),
            },
            new PlacedPart
            {
                Kind = PartKind.Floor, Pivot = new Vector3(0f, 4.8f, 0f),
                Metrics = PartCatalog.MeasureFloor(bore, 0.36f), FloorHole = 0.36f, FloorAngle = 0f,
            },
        };
        Vector3 angled = new Vector3(bore * Mathf.Cos(0.2f), 4.75f, bore * Mathf.Sin(0.2f));
        bool inn = LadderRules.TryClassify(cabin, 0, angled, out LadderMountInfo innMount,
            out string innReason);
        Check(sb, ref fail, "interior classifies", inn, innReason);
        if (inn)
        {
            Check(sb, ref fail, "interior mode", innMount.Mode == LadderMount.Interior, null);
            Check(sb, ref fail, "interior landing snaps to the floor",
                Mathf.Abs(innMount.TopY - 4.8f) < 1e-3f, innMount.TopY.ToString("F3"));
            Check(sb, ref fail, "interior turns onto the hatch",
                Mathf.Abs(Mathf.DeltaAngle(innMount.Angle * Mathf.Rad2Deg, 0f)) < 1e-3f,
                (innMount.Angle * Mathf.Rad2Deg).ToString("F2"));
            Check(sb, ref fail, "interior path clear through the hatch",
                LadderRules.CheckPath(cabin, innMount, 2.5f, LadderMesh.GrabHeight, out string innPath),
                innPath);
        }

        // ─── 3. The foot snaps onto a deck that is solid under the rails ────
        var lowDeck = new List<PlacedPart>
        {
            new PlacedPart
            {
                Kind = PartKind.HullRing, Pivot = Vector3.zero,
                Metrics = PartCatalog.MeasureHullRing(r, 5f, false),
            },
            new PlacedPart
            {
                Kind = PartKind.Floor, Pivot = new Vector3(0f, 3.2f, 0f),
                Metrics = PartCatalog.MeasureFloor(bore, 0.36f), FloorHole = 0.36f,
                FloorAngle = Mathf.PI * 0.5f,
                Rotation = Quaternion.Euler(0f, -90f, 0f),
            },
        };
        bool low = LadderRules.TryClassify(lowDeck, 0, new Vector3(bore, 4.6f, 0f),
            out LadderMountInfo lowMount, out string lowReason);
        Check(sb, ref fail, "interior over a rotated hatch classifies", low, lowReason);
        if (low)
        {
            Check(sb, ref fail, "foot snaps to the solid deck",
                Mathf.Abs(LadderRules.SnapFoot(lowDeck, lowMount, 3.15f) - 3.2f) < 1e-3f,
                LadderRules.SnapFoot(lowDeck, lowMount, 3.15f).ToString("F3"));
        }

        // ─── 4. Deck edge: hung from the shelf rim, foot on the deck below ──
        var deckParts = new List<PlacedPart>
        {
            new PlacedPart
            {
                Kind = PartKind.HullRing, Pivot = Vector3.zero,
                Metrics = PartCatalog.MeasureHullRing(r, 5.6f, false),
            },
            new PlacedPart
            {
                Kind = PartKind.Shelf, Pivot = new Vector3(0f, 4.2f, 0f),
                Metrics = PartCatalog.MeasureShelf(bore, 2f * Mathf.PI * bore, 0.5f),
                ShelfArc = 2f * Mathf.PI * bore, ShelfDepth = 0.5f, ShelfAngle = 0f,
            },
            new PlacedPart
            {
                Kind = PartKind.Floor, Pivot = new Vector3(0f, 3.2f, 0f),
                Metrics = PartCatalog.MeasureFloor(bore, 0.36f), FloorHole = 0.36f,
                FloorAngle = Mathf.PI * 0.5f,
                Rotation = Quaternion.Euler(0f, -90f, 0f),
            },
        };
        float rim = bore - 0.5f;
        bool deck = LadderRules.TryClassify(deckParts, 1, new Vector3(rim, 4.2f, 0f),
            out LadderMountInfo deckMount, out string deckReason);
        Check(sb, ref fail, "deck edge classifies", deck, deckReason);
        if (deck)
        {
            Check(sb, ref fail, "deck edge radius = rim",
                Mathf.Abs(deckMount.Radius - rim) < 1e-3f, deckMount.Radius.ToString("F3"));
            Check(sb, ref fail, "deck edge hangs into the hole",
                deckMount.ClimberDirection.x < -0.9f, deckMount.ClimberDirection.ToString("F3"));
            Check(sb, ref fail, "deck edge foot snaps to the floor",
                Mathf.Abs(LadderRules.SnapFoot(deckParts, deckMount, 3.15f) - 3.2f) < 1e-3f,
                LadderRules.SnapFoot(deckParts, deckMount, 3.15f).ToString("F3"));
        }

        // ─── 4. Two ladders side by side: only real rail overlap blocks ─────
        var ringOnly = new List<PlacedPart>
        {
            new PlacedPart
            {
                Kind = PartKind.HullRing, Pivot = Vector3.zero,
                Metrics = PartCatalog.MeasureHullRing(r, 6f, false),
            },
        };
        var withLadder = new List<PlacedPart>(ringOnly)
        {
            new PlacedPart
            {
                Kind = PartKind.Ladder, Pivot = new Vector3(r, 4f, 0f),
                Metrics = PartCatalog.MeasureLadder(2f, LadderMesh.GrabHeight, r, LadderMount.Exterior),
                Rotation = Quaternion.LookRotation(Vector3.right, Vector3.up),
            },
        };
        bool same = LadderRules.TryClassify(ringOnly, 0, new Vector3(r, 4f, 0f),
            out LadderMountInfo sameMount, out _);
        Check(sb, ref fail, "a ladder over another is refused",
            same && !LadderRules.CheckPath(withLadder, sameMount, 2f, LadderMesh.GrabHeight, out _),
            null);
        float thirty = Mathf.PI / 6f;
        bool beside = LadderRules.TryClassify(ringOnly, 0,
            new Vector3(r * Mathf.Cos(thirty), 4f, r * Mathf.Sin(thirty)),
            out LadderMountInfo besideMount, out string besideReason);
        string besidePath = null;
        bool besideFree = beside && LadderRules.CheckPath(withLadder, besideMount, 2f,
            LadderMesh.GrabHeight, out besidePath);
        Check(sb, ref fail, "30° round the ring is free", besideFree,
            besideReason ?? besidePath);

        // ─── 5. A ladder that does not pass a hatch is refused ─────────────
        if (inn)
        {
            var blocked = new List<PlacedPart>(cabin)
            {
                new PlacedPart
                {
                    Kind = PartKind.Floor, Pivot = new Vector3(0f, 3.4f, 0f),
                    Metrics = PartCatalog.MeasureFloor(bore, 0.36f), FloorHole = 0.36f,
                    FloorAngle = Mathf.PI,          // hatch opposite the ladder
                    Rotation = Quaternion.Euler(0f, 180f, 0f),
                },
            };
            Check(sb, ref fail, "a floor under the landing blocks the ladder",
                !LadderRules.CheckPath(blocked, innMount, 2.5f, LadderMesh.GrabHeight, out _), null);
        }

        // ─── 6. Surfaces a ladder must never stand on ──────────────────────
        CheckReject(sb, ref fail, "engine", PartKind.Engine,
            PartCatalog.Measure(PartKind.Engine, 0f, 0f, null), new Vector3(0.9f, 0.5f, 0f));
        CheckReject(sb, ref fail, "capsule", PartKind.Capsule,
            PartCatalog.Measure(PartKind.Capsule, 0f, 0f, null), new Vector3(2.5f, 1.5f, 0f));
        CheckReject(sb, ref fail, "fairing", PartKind.Fairing,
            PartCatalog.Measure(PartKind.Fairing, 1.5f, 0f, null), new Vector3(1.5f, 0.1f, 0f));
        CheckReject(sb, ref fail, "cone tank", PartKind.FuelTank,
            PartCatalog.Measure(PartKind.FuelTank, TankForm.Cone, 1.5f, 0.8f, 3f, null),
            new Vector3(1.5f, 1.5f, 0f));
        CheckReject(sb, ref fail, "floor top", PartKind.Floor,
            PartCatalog.MeasureFloor(bore, 0.36f), new Vector3(1.0f, 0f, 0f));

        sb.Append(fail == 0 ? "RESULT PASS" : "RESULT FAIL " + fail);
        Debug.Log("[LadderProbe.Rules]\n" + sb);
        return sb.ToString();
    }

    private static void CheckReject(StringBuilder sb, ref int fail, string what, PartKind kind,
        PartMetrics metrics, Vector3 hit)
    {
        var parts = new List<PlacedPart>
        {
            new PlacedPart { Kind = kind, Pivot = Vector3.zero, Metrics = metrics },
        };
        bool ok = !LadderRules.TryClassify(parts, 0, hit, out _, out string reason)
            && !string.IsNullOrEmpty(reason);
        Check(sb, ref fail, what + " refused", ok, reason);
    }

    private static void Check(StringBuilder sb, ref int fail, string what, bool ok, string detail)
    {
        if (!ok)
        {
            fail++;
        }

        sb.Append(ok ? "PASS " : "FAIL ").Append(what);
        if (!string.IsNullOrEmpty(detail))
        {
            sb.Append("  [").Append(detail).Append(']');
        }

        sb.AppendLine();
    }

    // ─── Demo parts ─────────────────────────────────────────────────────────

    private static void Ladder(Transform parent, LadderMountInfo mount, float footY)
    {
        float below = Mathf.Max(LadderMesh.MinBelow, mount.TopY - footY);
        PartMetrics metrics = PartCatalog.MeasureLadder(below, LadderMesh.GrabHeight,
            mount.Radius, mount.Mode);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.Ladder, metrics, null, PartCatalog.HullRingHullMaterial,
            PartCatalog.HullRingPrimerMaterial, PartCatalog.HullRingSolderMaterial, parent,
            withCollider: false, ladderMode: (int)mount.Mode);
        visual.Root.transform.localPosition = mount.Pivot;
        visual.Root.transform.localRotation = mount.Rotation;
    }

    private static ProceduralHullRing Ring(Transform parent, PartMetrics metrics, Vector3 local)
    {
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.HullRing, metrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, parent,
            withCollider: false, hullRingSealed: true);
        visual.Root.transform.localPosition = local;
        return visual.Root.GetComponent<ProceduralHullRing>();
    }

    private static void Tank(Transform parent, float radius, float height, Vector3 local)
    {
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.FuelTank, PartCatalog.Measure(PartKind.FuelTank, radius, height, null), null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial, null, parent,
            withCollider: false);
        visual.Root.transform.localPosition = local;
    }

    private static void Separator(Transform parent, float radius, Vector3 local)
    {
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.Separator, PartCatalog.Measure(PartKind.Separator, radius, 0f, null), null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSteelMaterial, parent, withCollider: false);
        visual.Root.transform.localPosition = local;
    }

    private static void Floor(Transform parent, float bore, float hole, float angle, Vector3 local)
    {
        PartMetrics metrics = PartCatalog.MeasureFloor(bore, hole);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.Floor, metrics, null, PartCatalog.HullRingHullMaterial,
            PartCatalog.HullRingPrimerMaterial, null, parent, withCollider: false,
            floorHole: hole);
        visual.Root.transform.localPosition = local;
        visual.Root.transform.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
    }

    private static void Shelf(Transform parent, float bore, float depth, float y, Vector3 local)
    {
        float arc = 2f * Mathf.PI * bore;
        PartMetrics metrics = PartCatalog.MeasureShelf(bore, arc, depth);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.Shelf, metrics, null, PartCatalog.HullRingHullMaterial,
            PartCatalog.HullRingPrimerMaterial, null, parent, withCollider: false,
            shelfArc: arc, shelfDepth: depth);
        visual.Root.transform.localPosition = local;
    }

    public static string Close()
    {
        if (cam != null)
        {
            Object.DestroyImmediate(cam);
            cam = null;
        }

        GameObject found = root != null ? root : GameObject.Find("LadderProbeDemo");        root = null;
        if (found != null)
        {
            Object.DestroyImmediate(found);
            return "closed";
        }

        return "nothing";
    }
}
