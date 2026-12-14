using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Exercises the private shelf aim/commit path analytically.</summary>
public static class ShelfAimProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

    public static string Run()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/camera";
        }

        builder.ClearAll();
        Vector3 basePoint = builder.Zone.VesselSpawnLocal;
        builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 1f, false),
            basePoint, -1, false);

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        Vector3 siteEye = basePoint + new Vector3(0f, 0.5f, 0f);
        camera.transform.position = builder.Zone.SiteToRender(siteEye);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(new Vector3(1f, 0f, 0.2f).normalized),
            builder.Zone.transform.up);

        var sb = new System.Text.StringBuilder();
        builder.SelectedPreset = builder.DefaultPreset(PartKind.Shelf);
        builder.HasSelection = true;
        MethodInfo update = builder.GetType().GetMethod("UpdateShelfPlacement", Flags);
        MethodInfo find = builder.GetType().GetMethod("TryFindShelfMount", Flags);
        sb.Append("updateFound=").Append(update != null);
        sb.Append(" findFound=").Append(find != null);
        update?.Invoke(builder, null);
        sb.Append(" aimVisible=").Append(Field<bool>(builder, "ghostVisible"));
        sb.Append(" valid=").Append(Field<bool>(builder, "ghostValid"));
        sb.Append(" host=").Append(Field<int>(builder, "shelfCandidateHost"));
        sb.Append(" angle=").Append(Field<float>(builder, "shelfCandidateAngle").ToString("F2"));
        sb.Append(" arc=").Append(Field<float>(builder, "shelfCandidateArc").ToString("F2"));
        sb.Append(" depth=").Append(Field<float>(builder, "shelfCandidateDepth").ToString("F2"));

        Invoke(builder, "TryBeginPartDrag");
        object drag = Field<object>(builder, "shelfDrag");
        sb.Append(" drag=").Append(drag != null);
        Invoke(builder, "PlaceGhostedPart");
        sb.Append(" parts=").Append(builder.Parts.Count);
        if (builder.Parts.Count == 2)
        {
            PlacedPart shelf = builder.Parts[1];
            sb.Append(" kind=").Append(shelf.Kind);
            sb.Append(" parent=").Append(shelf.ParentIndex);
            sb.Append(" storeArc=").Append(shelf.ShelfArc.ToString("F2"));
            sb.Append(" storeDepth=").Append(shelf.ShelfDepth.ToString("F2"));
            sb.Append(" storeAngle=").Append(shelf.ShelfAngle.ToString("F2"));
            sb.Append(" pivotY=").Append(shelf.Pivot.y.ToString("F2"));
            sb.Append(" colliders=").Append(shelf.Visual.Root.GetComponentsInChildren<Collider>(true).Length);
        }

        camera.transform.position = previousPosition;
        camera.transform.rotation = previousRotation;
        builder.HasSelection = false;
        builder.ClearAll();
        return sb.ToString();
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }
}
