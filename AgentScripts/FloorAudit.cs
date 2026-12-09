using System.Text;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Read-only audit of every M-07 floor in the open scene: the safety stripe's
/// side of the cut, collider coverage against the visual keyhole, and the
/// hatch-edge error of the collision grid. Run with script run, no domain reload.
/// </summary>
public static class FloorAudit
{
    public static string Run()
    {
        var sb = new StringBuilder();
        ProceduralFloor[] floors = Object.FindObjectsByType<ProceduralFloor>(
            FindObjectsInactive.Include);
        sb.Append("floors=").Append(floors.Length).Append('\n');
        for (int i = 0; i < floors.Length; i++)
        {
            ProceduralFloor f = floors[i];
            AuditingFloor(sb, f, i);
        }

        return sb.ToString();
    }

    private static void AuditingFloor(StringBuilder sb, ProceduralFloor f, int index)
    {
        Transform t = f.transform;
        var shape = f.Shape;
        float h = shape.HoleRadius;
        float c = shape.HoleCenterRadius;
        float outer = shape.OuterRadius;
        Collider[] cols = f.GetComponentsInChildren<Collider>(true);

        sb.Append("[").Append(index).Append("] ").Append(f.name);
        sb.Append(" active=").Append(f.gameObject.activeInHierarchy);
        sb.Append(" R=").Append(f.Radius.ToString("F3"));
        sb.Append(" hole=").Append(f.HoleRadius.ToString("F3"));
        sb.Append(" t=").Append(f.Thickness.ToString("F3"));
        sb.Append(" colliders=").Append(cols.Length);
        sb.Append(" pos=").Append(t.position);
        sb.Append('\n');

        // Safety stripe side: submesh 2 triangles at deck level (y >= -0.002).
        var mesh = f.GetComponent<MeshFilter>().sharedMesh;
        if (mesh != null)
        {
            Vector3[] verts = mesh.vertices;
            int[] safety = mesh.GetTriangles(FloorMesh.SubSafety);
            int inside = 0;
            int outside = 0;
            int below = 0;
            float minOut = float.MaxValue;
            float maxOut = float.MinValue;
            for (int i = 0; i < safety.Length; i++)
            {
                Vector3 v = verts[safety[i]];
                if (v.y < -0.002f)
                {
                    below++;
                    continue;
                }

                float d = OutsideDistance(v.x, v.z, c, h);
                if (d > 0f)
                {
                    outside++;
                    minOut = Mathf.Min(minOut, d);
                }
                else
                {
                    inside++;
                }

                maxOut = Mathf.Max(maxOut, d);
            }

            sb.Append("  safetyTopVerts: insideCut=").Append(inside)
                .Append(" onDeck=").Append(outside)
                .Append(" onWall/under=").Append(below)
                .Append(" minOut=").Append(minOut.ToString("F3"))
                .Append(" maxOut=").Append(maxOut.ToString("F3"))
                .Append('\n');
        }

        // Collider coverage over the visual plate, in the floor frame.
        float step = 0.02f;
        int visual = 0;
        int covered = 0;
        int nearCut = 0;
        int gaps = 0;
        int cutCells = 0;
        int cutCovered = 0;
        float worstLedge = 0f;
        Vector3 worstAt = Vector3.zero;
        int rings = Mathf.CeilToInt(outer / step);
        for (int ix = -rings; ix <= rings; ix++)
        {
            for (int iz = -rings; iz <= rings; iz++)
            {
                float x = ix * step;
                float z = iz * step;
                float r2 = (x * x) + (z * z);
                if (r2 > outer * outer)
                {
                    continue;
                }

                bool inCut = InsideCut(x, z, c, h);
                Vector3 local = new Vector3(x, 0f, z);
                Vector3 world = t.TransformPoint(local);
                bool has = false;
                for (int i = 0; i < cols.Length; i++)
                {
                    if (!(cols[i] is BoxCollider box) || !box.enabled || !box.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 p = box.transform.InverseTransformPoint(world);
                    Vector3 half = box.size * 0.5f;
                    if (Mathf.Abs(p.x) <= half.x && Mathf.Abs(p.y) <= half.y + 0.01f
                        && Mathf.Abs(p.z) <= half.z)
                    {
                        has = true;
                        break;
                    }
                }

                if (inCut)
                {
                    cutCells++;
                    if (has)
                    {
                        cutCovered++;
                    }

                    continue;
                }

                // The collider edge deliberately stops under the 50 mm trim;
                // that strip is not a ledge, it is the toe board.
                if (OutsideDistance(x, z, c, h) <= 0.052f)
                {
                    nearCut++;
                    continue;
                }

                visual++;
                if (has)
                {
                    covered++;
                }
                else
                {
                    gaps++;
                    float d = OutsideDistance(x, z, c, h);
                    if (d > worstLedge)
                    {
                        worstLedge = d;
                        worstAt = local;
                    }
                }
            }
        }

        sb.Append("  colliderCoverage: deckSamples=").Append(visual)
            .Append(" covered=").Append(covered)
            .Append(" missing=").Append(visual - covered)
            .Append(" (").Append(((visual - covered) * 100f / Mathf.Max(1, visual)).ToString("F1")).Append("%)")
            .Append(" gaps=").Append(gaps)
            .Append(" trimBand=").Append(nearCut)
            .Append(" worstGap=").Append(worstLedge.ToString("F3")).Append("m")
            .Append(" at=").Append(worstAt)
            .Append('\n');
        sb.Append("  hatchCoverage: cutSamples=").Append(cutCells)
            .Append(" covered=").Append(cutCovered)
            .Append('\n');
    }

    /// <summary>Signed distance: positive on the deck, negative inside the keyhole.</summary>
    private static float OutsideDistance(float x, float z, float c, float h)
    {
        // Round head.
        float dx = x - c;
        float head = Mathf.Sqrt((dx * dx) + (z * z)) - h;
        // Straight slot: half-space x >= c intersected with |z| <= h.
        float slot = Mathf.Max(c - x, Mathf.Abs(z) - h);
        return Mathf.Min(head, slot);
    }

    private static bool InsideCut(float x, float z, float c, float h)
    {
        if (x >= c && Mathf.Abs(z) <= h)
        {
            return true;
        }

        float dx = x - c;
        return ((dx * dx) + (z * z)) <= (h * h);
    }
}
