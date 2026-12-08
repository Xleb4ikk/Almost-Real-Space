using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Diagnoses the shelf mount ray.</summary>
public static class ShelfMountProbe
{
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

        Vector3 ro = builder.Zone.RenderToSite(camera.transform.position);
        Vector3 rd = builder.Zone.transform.InverseTransformDirection(camera.transform.forward);
        PlacedPart ring = builder.Parts[0];
        Vector3 bc = ring.Pivot + new Vector3(0f, ring.Metrics.Bottom, 0f);
        float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);
        bool hit = BuildMath.RayHollowCylinder(ro, rd, bc, ring.Metrics.Radius, inner,
            ring.Metrics.Height, out float t);
        Vector3 hp = ro + (rd * t);
        float rho = Mathf.Sqrt(((hp.x - bc.x) * (hp.x - bc.x)) + ((hp.z - bc.z) * (hp.z - bc.z)));

        var sb = new System.Text.StringBuilder();
        sb.Append("eyeSite=").Append(ro).Append(" base=").Append(basePoint);
        sb.Append(" dir=").Append(rd);
        sb.Append(" ringPivot=").Append(ring.Pivot);
        sb.Append(" baseCenter=").Append(bc);
        sb.Append(" hit=").Append(hit).Append(" t=").Append(t.ToString("F2"));
        sb.Append(" hp=").Append(hp).Append(" rho=").Append(rho.ToString("F3"));
        sb.Append(" inner=").Append(inner.ToString("F3"));
        sb.Append(" camera=").Append(camera.name);

        camera.transform.position = previousPosition;
        camera.transform.rotation = previousRotation;
        builder.ClearAll();
        return sb.ToString();
    }
}
