// Rebuild every placed M-07 floor (and its placement ghost) from the current FloorMesh.
using Galilego.Spacecraft;
using UnityEngine;

public static class FloorRebuildAll
{
    public static string Run()
    {
        ProceduralFloor[] floors = Object.FindObjectsByType<ProceduralFloor>(
            FindObjectsInactive.Include);
        for (int i = 0; i < floors.Length; i++)
        {
            floors[i].Rebuild();
        }

        return "rebuilt " + floors.Length + " floor(s)";
    }
}
