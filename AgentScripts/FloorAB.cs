// Live A/B for the rim shimmer: hide the bolt submesh, then restore.
using UnityEngine;

public static class FloorAB
{
    private static GameObject Find()
    {
        return GameObject.Find("Ship/Пол корпуса M-07");
    }

    public static string HideBolts()
    {
        GameObject go = Find();
        if (go == null)
        {
            return "no floor";
        }

        var mf = go.GetComponent<MeshFilter>();
        Mesh src = mf.sharedMesh;
        Mesh copy = Object.Instantiate(src);
        copy.name = src.name + "_nobolts";
        copy.SetTriangles(new int[0], 3);
        mf.sharedMesh = copy;
        return "bolts hidden: verts=" + copy.vertexCount + " submeshes=" + copy.subMeshCount;
    }

    public static string Restore()
    {
        GameObject go = Find();
        if (go == null)
        {
            return "no floor";
        }

        var pf = go.GetComponent<Galilego.Spacecraft.ProceduralFloor>();
        var mf = go.GetComponent<MeshFilter>();
        var mesh = new Mesh { hideFlags = HideFlags.DontSave, name = "Floor_M07_restore" };
        Galilego.Spacecraft.FloorMesh.Fill(mesh, pf.Shape);
        mf.sharedMesh = mesh;
        return "restored: verts=" + mesh.vertexCount + " submeshes=" + mesh.subMeshCount;
    }

    /// <summary>Hide the painted cut wall to test it against the trim's outer face.</summary>
    public static string HideWall()
    {
        GameObject go = Find();
        if (go == null)
        {
            return "no floor";
        }

        var mf = go.GetComponent<MeshFilter>();
        Mesh src = mf.sharedMesh;
        Mesh copy = Object.Instantiate(src);
        copy.name = src.name + "_nowall";
        copy.SetTriangles(new int[0], 2);
        mf.sharedMesh = copy;
        return "wall hidden";
    }

    /// <summary>Try countersunk trim screws without recompiling: sink the raised heads.</summary>
    public static string FlushTest()
    {
        GameObject go = Find();
        if (go == null)
        {
            return "no floor";
        }

        var pf = go.GetComponent<Galilego.Spacecraft.ProceduralFloor>();
        var mf = go.GetComponent<MeshFilter>();
        var mesh = new Mesh { hideFlags = HideFlags.DontSave, name = "Floor_M07_flush" };
        Galilego.Spacecraft.FloorMesh.Fill(mesh, pf.Shape);
        Vector3[] v = mesh.vertices;
        int[] bolts = mesh.GetTriangles(3);
        var seen = new System.Collections.Generic.HashSet<int>();
        float outer = pf.Shape.OuterRadius;
        int moved = 0;
        for (int i = 0; i < bolts.Length; i++)
        {
            int at = bolts[i];
            if (!seen.Add(at))
            {
                continue;
            }

            float r = new Vector2(v[at].x, v[at].z).magnitude;
            if (v[at].y > 0.01f && r > outer - 0.08f)
            {
                v[at].y -= 0.0029f;
                moved++;
            }
        }

        mesh.vertices = v;
        mesh.RecalculateBounds();
        mf.sharedMesh = mesh;
        return "flush test: moved=" + moved + " bolts=" + bolts.Length + " verts=" + mesh.vertexCount;
    }
}
