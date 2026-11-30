using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// M-05W — остеклённое кольцо корпуса: та же деталь, что и M-05
    /// (ProceduralHullRing), но в наружной обшивке прорезаны два окна по 54°,
    /// закрытые стеклом. Геометрия — авторская модель Blender
    /// (Models/Parts/HullRingWindow), масштабируется под радиус узла-хоста и
    /// высоту из прицела: тот же контракт размеров, что у процедурного M-05.
    ///
    /// Запайка работает ровно как у M-05 и НЕ трогает стекло: Sealed = true —
    /// на металлических секторах установлены панели внутреннего лайнера
    /// (полость 106 мм закрыта); Sealed = false — лайнера нет, видна открытая
    /// полость. Остекление в обоих состояниях остаётся остеклением.
    ///
    /// Ось — локальный Y, низ кольца в начале координат (как у M-05).
    /// </summary>
    [ExecuteAlways]
    public sealed class HullRingWindowVisual : MonoBehaviour
    {
        [Header("Кольцо")]
        [Min(0.20f)] public float Radius = 2.50f;
        [Min(0.10f)] public float Height = 1.00f;

        [Tooltip("Панели лайнера на металлических секторах (тождественно Sealed у M-05). Стекло не трогает.")]
        public bool Sealed;

        [Header("Модель")]
        [Tooltip("Авторская модель Blender (HullRingWindow.fbx).")]
        public GameObject Model;

        [Tooltip("Радиус модели в её собственных единицах — база масштаба.")]
        public float ModelRadius = 2.5095f;

        [Tooltip("Высота модели в её собственных единицах — база масштаба.")]
        public float ModelHeight = 1.01f;

        [Tooltip("Смещение центра модели по XZ (модель мерится автоматически).")]
        public Vector3 ModelCenter;

        [Tooltip("Низ модели по Y (модель мерится автоматически).")]
        public float ModelBottom;

        [Header("Материалы")]
        public Material HullMaterial;
        public Material PrimerMaterial;
        public Material LinerMaterial;
        public Material SolderMaterial;
        public Material SteelMaterial;
        public Material BracketMaterial;
        public Material GlassMaterial;
        public Material GasketMaterial;
        public Material RecessMaterial;
        public Material StencilMaterial;
        public Material IndicatorMaterial;

        /// <summary>Радиус внутренней поверхности лайнера, м.</summary>
        public float InnerRadius
        {
            get { return Mathf.Max(0.05f, Radius - 0.138f); }
        }

        /// <summary>Полная толщина стены модели, м (обшивка 16 + полость 106 + лайнер 16).</summary>
        public float WallThickness
        {
            get { return 0.138f; }
        }

        private GameObject instance;
        private readonly List<Renderer> linerPanels = new List<Renderer>();
        private readonly List<Renderer> glassPanels = new List<Renderer>();

        private void OnEnable()
        {
            Ensure();
            Rebuild();
        }

        private void OnValidate()
        {
            Ensure();
            Rebuild();
        }

        private void Ensure()
        {
            if (instance == null && transform.childCount > 0)
            {
                // A saved prefab/instance already carries the model.
                instance = transform.GetChild(0).gameObject;
            }
        }

        /// <summary>Перестроить: масштаб под размеры детали и состояние запайки.</summary>
        public void Rebuild()
        {
            EnsureInstance();
            if (instance == null)
            {
                return;
            }

            float radial = Mathf.Max(0.05f, ModelRadius);
            float sxz = Mathf.Max(0.05f, Radius) / radial;
            float sy = Mathf.Max(0.05f, Height) / Mathf.Max(0.05f, ModelHeight);
            instance.transform.localScale = new Vector3(sxz, sy, sxz);
            instance.transform.localPosition = new Vector3(
                -ModelCenter.x * sxz, -ModelBottom * sy, -ModelCenter.z * sxz);

            ApplyMaterials();
            SetSealed(Sealed);
        }

        /// <summary>Панели лайнера на металлических секторах (стекло всегда на месте).</summary>
        public void SetSealed(bool sealedRing)
        {
            Sealed = sealedRing;
            for (int i = 0; i < linerPanels.Count; i++)
            {
                if (linerPanels[i] != null)
                {
                    linerPanels[i].enabled = sealedRing;
                }
            }
        }

        private void EnsureInstance()
        {
            if (instance != null || Model == null)
            {
                return;
            }

            instance = Instantiate(Model, transform);
            instance.name = "M-05W Model";
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localScale = Vector3.one;

            ApplyMaterials();
            CollectPanels();
        }

        private void ApplyMaterials()
        {
            if (instance == null)
            {
                return;
            }

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                bool changed = false;
                for (int m = 0; m < materials.Length; m++)
                {
                    Material mapped = Map(materials[m]);
                    if (mapped != null && mapped != materials[m])
                    {
                        materials[m] = mapped;
                        changed = true;
                    }
                }

                if (changed)
                {
                    renderers[i].sharedMaterials = materials;
                }
            }
        }

        /// <summary>Имя материала Blender → общий материал партии (HDRP).</summary>
        private Material Map(Material source)
        {
            string name = source != null ? source.name.ToLowerInvariant() : string.Empty;

            if (name.Contains("glass"))
            {
                return GlassMaterial != null ? GlassMaterial : LinerMaterial;
            }

            if (name.Contains("rubber") || name.Contains("gasket"))
            {
                return GasketMaterial != null ? GasketMaterial : LinerMaterial;
            }

            if (name.Contains("solder"))
            {
                return SolderMaterial;
            }

            if (name.Contains("steel bracket"))
            {
                return BracketMaterial != null ? BracketMaterial : SteelMaterial;
            }

            if (name.Contains("dark steel") || name.Contains("joint ring"))
            {
                return SteelMaterial;
            }

            if (name.Contains("liner"))
            {
                return LinerMaterial;
            }

            if (name.Contains("primer"))
            {
                return PrimerMaterial;
            }

            if (name.Contains("recess"))
            {
                return RecessMaterial != null ? RecessMaterial : PrimerMaterial;
            }

            if (name.Contains("stencil amber"))
            {
                return IndicatorMaterial != null ? IndicatorMaterial : SteelMaterial;
            }

            if (name.Contains("stencil"))
            {
                return StencilMaterial != null ? StencilMaterial : SteelMaterial;
            }

            return HullMaterial;
        }

        /// <summary>Собрать панели лайнера (liner_*, linerband_*, lineseam_*) и стёкла.</summary>
        private void CollectPanels()
        {
            linerPanels.Clear();
            glassPanels.Clear();
            if (instance == null)
            {
                return;
            }

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                {
                    continue;
                }

                string name = renderer.name.ToLowerInvariant();
                if (name.Contains("glass"))
                {
                    glassPanels.Add(renderer);
                }
                else if (name.Contains("liner"))
                {
                    // Panels, their solder bands and the vertical seams are one
                    // assembly: the M-05 welds/removes the whole liner.
                    linerPanels.Add(renderer);
                }
            }
        }
    }
}
