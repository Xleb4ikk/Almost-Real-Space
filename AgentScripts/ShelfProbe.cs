using System.IO;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Renders the M-06 shelf through the inventory preview studio.</summary>
public static class ShelfProbe
{
    public static string Run()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            return "no builder";
        }

        BuilderUI ui = Object.FindAnyObjectByType<BuilderUI>();
        if (ui == null)
        {
            return "no builder UI";
        }

        System.Type uiType = typeof(BuilderUI);
        FieldInfo previewField = uiType.GetField("preview",
            BindingFlags.NonPublic | BindingFlags.Instance);
        object preview = previewField != null ? previewField.GetValue(ui) : null;
        if (preview == null)
        {
            return "no preview";
        }

        System.Type previewType = preview.GetType();
        MethodInfo capture = previewType.GetMethod("CaptureIcon",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (capture == null)
        {
            return "no capture";
        }

        PartMetrics metrics = PartCatalog.MeasureShelf(1.372f, 2f, 0.872f);
        object textureObject = capture.Invoke(preview, new object[]
        {
            PartKind.Shelf, metrics, null,
            builder.TankSideMaterial, builder.TankCapMaterial, builder.SeparatorMaterial,
            false, true,
        });
        Texture2D texture = textureObject as Texture2D;
        if (texture == null)
        {
            return "no texture";
        }

        Directory.CreateDirectory(@"C:\tmp");
        File.WriteAllBytes(@"C:\tmp\shelf_preview.png", texture.EncodeToPNG());
        return "saved " + texture.width + "x" + texture.height;
    }
}
