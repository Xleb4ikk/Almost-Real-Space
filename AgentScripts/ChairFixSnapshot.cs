using Galilego.Building;
using UnityEngine;

/// <summary>Save the live draft as a blueprint before a Play-mode stop.</summary>
public static class ChairFixSnapshot
{
    public static string Save()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            return "no builder";
        }

        ShipBlueprint blueprint = builder.CaptureBlueprint("Перед фиксом кресла", null);
        bool saved = BlueprintStore.Save(blueprint);
        return "saved=" + saved + " name=" + blueprint.Name + " parts=" + blueprint.Parts.Length;
    }
}
