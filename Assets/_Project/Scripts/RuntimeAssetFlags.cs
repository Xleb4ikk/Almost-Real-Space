using UnityEngine;

namespace Galilego
{
    /// <summary>
    /// Hide flags for assets generated at runtime (materials, meshes, textures,
    /// preview rigs). In Play mode the default flags are used so Unity destroys
    /// the generated objects when Play mode ends. DontSave objects survive exiting
    /// Play mode in the Editor, and every new Play session creates another copy
    /// (observed as duplicated FloorDeck/PartIcon textures and part meshes after
    /// several runs). Outside Play mode DontSave is kept so Editor setup tools
    /// never serialize a generated asset into the scene or as an asset.
    /// </summary>
    public static class RuntimeAssetFlags
    {
        /// <summary>Generated asset (material, mesh, texture, RenderTexture, profile).</summary>
        public static HideFlags Generated => Application.isPlaying ? HideFlags.None : HideFlags.DontSave;

        /// <summary>Generated helper GameObject: hidden in the hierarchy and cleaned on Play exit.</summary>
        public static HideFlags GeneratedHidden => Application.isPlaying ? HideFlags.HideInHierarchy : HideFlags.HideAndDontSave;
    }
}
