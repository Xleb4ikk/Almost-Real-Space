// Read-only: where the ring girder's end sits relative to the hatch coaming.
//
// The girder's bottom flange is the only submesh-1 geometry between the deck
// underside and the coaming's lip, so its minimum |z| on the mouth side IS the
// girder's end. It must land INSIDE the coaming's band (h - 4 mm … h + 75 mm),
// not beside it.
using System.Text;
using Galilego.Spacecraft;
using UnityEngine;

public static class GirderGapProbe
{
    private const float CoamingWidth = 0.075f;
    private const float CoamingInner = 0.004f;
    private const float GirderEndBury = 0.030f;

    public static string Measure()
    {
        var sb = new StringBuilder();
        ProceduralFloor[] floors = Object.FindObjectsByType<ProceduralFloor>(
            FindObjectsInactive.Include);
        sb.Append("floors=").Append(floors.Length).Append('\n');

        for (int i = 0; i < floors.Length; i++)
        {
            ProceduralFloor f = floors[i];
            FloorShape s = f.Shape;
            float outer = s.OuterRadius;
            float h = s.HoleRadius;
            Mesh mesh = f.GetComponent<MeshFilter>().sharedMesh;
            if (mesh == null)
            {
                continue;
            }

            Vector3[] v = mesh.vertices;
            int[] frame = mesh.GetTriangles(FloorMesh.SubFrame);
            float endZ = float.MaxValue;
            float endX = 0f;
            int count = 0;
            for (int k = 0; k < frame.Length; k++)
            {
                Vector3 p = v[frame[k]];
                float r = Mathf.Sqrt((p.x * p.x) + (p.z * p.z));
                // Bottom-flange slab only (the beam flanges stop above it).
                if (p.y > -0.1800f || p.y < -0.1970f || r < outer - 0.20f || r > outer - 0.004f)
                {
                    continue;
                }

                if (p.x <= 0f || p.z <= 0f)
                {
                    continue;
                }

                count++;
                if (p.z < endZ)
                {
                    endZ = p.z;
                    endX = p.x;
                }
            }

            float lipOuter = h + CoamingWidth;
            float lipInner = h - CoamingInner;
            sb.Append("[").Append(i).Append("] ").Append(f.name)
                .Append(" R=").Append(f.Radius.ToString("F3"))
                .Append(" hole=").Append(h.ToString("F3"))
                .Append('\n');
            if (count == 0)
            {
                sb.Append("  no girder flange vertices found\n");
                continue;
            }

            sb.Append("  girderEnd z=").Append(endZ.ToString("F4"))
                .Append(" x=").Append(endX.ToString("F4"))
                .Append(" verts=").Append(count)
                .Append('\n');
            sb.Append("  coaming band z=").Append(lipInner.ToString("F4"))
                .Append("..").Append(lipOuter.ToString("F4"))
                .Append("  insideBand=").Append(endZ > lipInner && endZ < lipOuter)
                .Append("  toOuterFace=").Append((lipOuter - endZ).ToString("F4")).Append("m")
                .Append("  toOpening=").Append((endZ - lipInner).ToString("F4")).Append("m")
                .Append('\n');
            sb.Append("  radialEndWouldBe z=").Append((h + CoamingWidth + 0.012f).ToString("F4"))
                .Append("  chordTarget=").Append((h + CoamingWidth - GirderEndBury).ToString("F4"))
                .Append('\n');
        }

        return sb.ToString();
    }
}
