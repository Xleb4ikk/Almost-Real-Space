using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// World-space placement feedback for the build mode: a pulsing "socket"
    /// collar around the node a part is about to be connected to, or a
    /// footprint ring on the slab under a free placement.
    ///
    /// Geometry is OPAQUE and emissive on purpose. Runtime transparent HDRP
    /// materials do not render their colour in this project (see
    /// SpacecraftBuilder.CreateOverlayMaterial), so a translucent disc would
    /// simply disappear; a thin glowing torus survives every lighting setup
    /// and reads as a socket without covering the part behind it.
    ///
    /// Everything lives under the launch-site transform: all positions and
    /// radii are site-local, so the site's axes (which are not world axes on
    /// the tilted pad) need no extra conversion.
    /// </summary>
    internal sealed class BuilderFeedback
    {
        private const int ArcCount = 4;
        private const float ArcSpanDegrees = 70f;
        private const int ArcSegments = 14;
        private const int TubeSegments = 6;
        private const float TubeRadius = 0.045f;

        private Transform parent;
        private GameObject socket;
        private GameObject ground;
        private MeshRenderer socketRenderer;
        private MeshRenderer groundRenderer;
        private Mesh mesh;

        private Material socketOk;
        private Material socketBad;
        private Material groundFree;
        private Material groundBad;

        public void Ensure(Transform site)
        {
            if (site == null)
            {
                return;
            }

            if (parent == site && socket != null && ground != null)
            {
                return;
            }

            Release();
            parent = site;

            if (mesh == null)
            {
                mesh = CreateCollarMesh();
            }

            BuildMaterials();

            socket = CreateRing("Build Socket", socketOk);
            socketRenderer = socket.GetComponent<MeshRenderer>();
            ground = CreateRing("Build Footprint", groundFree);
            groundRenderer = ground.GetComponent<MeshRenderer>();
            Hide();
        }

        /// <summary>Connection collar at the target node (site-local point), square to the node axis.</summary>
        public void ShowSocket(Vector3 localNode, Vector3 axis, float nodeRadius, bool valid, float time)
        {
            if (socket == null)
            {
                return;
            }

            Vector3 normal = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.up;
            float radius = Mathf.Clamp(nodeRadius, 0.25f, 6f);
            float pulse = valid ? 1f + (0.025f * Mathf.Sin(time * 6f)) : 1f;
            socket.transform.localPosition = localNode + (normal * 0.012f);
            socket.transform.localRotation =
                Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, time * 22f, 0f);
            socket.transform.localScale = Vector3.one * (radius * 1.06f * pulse);
            socketRenderer.sharedMaterial = valid ? socketOk : socketBad;
            socket.SetActive(true);
            if (ground != null)
            {
                ground.SetActive(false);
            }
        }

        /// <summary>Footprint ring on the slab under a free (not connected) placement.</summary>
        public void ShowGround(Vector3 localPoint, float radius, bool valid, float time)
        {
            if (ground == null)
            {
                return;
            }

            radius = Mathf.Clamp(radius, 0.25f, 6f);
            ground.transform.localPosition = localPoint + (Vector3.up * 0.012f);
            ground.transform.localRotation = Quaternion.Euler(0f, -time * 10f, 0f);
            ground.transform.localScale = Vector3.one * (radius * 1.08f);
            groundRenderer.sharedMaterial = valid ? groundFree : groundBad;
            ground.SetActive(true);
            if (socket != null)
            {
                socket.SetActive(false);
            }
        }

        public void Hide()
        {
            if (socket != null)
            {
                socket.SetActive(false);
            }

            if (ground != null)
            {
                ground.SetActive(false);
            }
        }

        public void Release()
        {
            if (socket != null)
            {
                Object.Destroy(socket);
                socket = null;
                socketRenderer = null;
            }

            if (ground != null)
            {
                Object.Destroy(ground);
                ground = null;
                groundRenderer = null;
            }

            DestroyMaterial(ref socketOk);
            DestroyMaterial(ref socketBad);
            DestroyMaterial(ref groundFree);
            DestroyMaterial(ref groundBad);

            if (mesh != null)
            {
                Object.Destroy(mesh);
                mesh = null;
            }

            parent = null;
        }

        // ─── Construction ────────────────────────────────────────────────────

        private GameObject CreateRing(string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            go.SetActive(false);
            return go;
        }

        private void BuildMaterials()
        {
            if (socketOk != null)
            {
                return;
            }

            socketOk = CreateGlowMaterial(new Color(0.35f, 1f, 0.62f), "Build Socket OK");
            socketBad = CreateGlowMaterial(new Color(1f, 0.30f, 0.24f), "Build Socket Blocked");
            groundFree = CreateGlowMaterial(new Color(0.38f, 0.70f, 1f), "Build Footprint Free");
            groundBad = CreateGlowMaterial(new Color(1f, 0.30f, 0.24f), "Build Footprint Blocked");
        }

        private static Material CreateGlowMaterial(Color color, string name)
        {
            // Unlit keeps the ring's colour exactly: the emissive HDRP/Lit path
            // tone-maps a bright thin tube to white, which reads as a generic
            // highlight instead of a green joint socket.
            Shader shader = Shader.Find("HDRP/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("HDRP/Lit");
            }

            if (shader == null)
            {
                return null;
            }

            var material = new Material(shader) { name = name };
            var tint = new Color(color.r, color.g, color.b, 1f);
            if (material.HasProperty("_UnlitColor"))
            {
                material.SetColor("_UnlitColor", tint);
            }

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", new Color(color.r * 0.40f, color.g * 0.40f, color.b * 0.40f, 1f));
            }

            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", new Color(color.r * 0.85f, color.g * 0.85f, color.b * 0.85f, 1f));
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", 0.55f);
            }

            return material;
        }

        private static void DestroyMaterial(ref Material material)
        {
            if (material != null)
            {
                Object.Destroy(material);
                material = null;
            }
        }

        /// <summary>
        /// A collar made of four torus arcs with gaps between them — it reads
        /// as a mechanical socket rather than a flat drawn circle, and the
        /// gaps make the slow rotation visible.
        /// </summary>
        private static Mesh CreateCollarMesh()
        {
            var vertices = new List<Vector3>((ArcCount * (ArcSegments + 1) * (TubeSegments + 1)));
            var normals = new List<Vector3>(vertices.Capacity);
            var triangles = new List<int>(ArcCount * ArcSegments * TubeSegments * 6);

            float arcSpan = ArcSpanDegrees * Mathf.Deg2Rad;
            float arcStep = (Mathf.PI * 2f) / ArcCount;

            for (int arc = 0; arc < ArcCount; arc++)
            {
                float start = arc * arcStep;
                int baseIndex = vertices.Count;

                for (int i = 0; i <= ArcSegments; i++)
                {
                    float a = start + (arcSpan * i / ArcSegments);
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);

                    for (int j = 0; j <= TubeSegments; j++)
                    {
                        float t = (Mathf.PI * 2f) * j / TubeSegments;
                        float ct = Mathf.Cos(t);
                        float st = Mathf.Sin(t);
                        float ringRadius = 1f + (TubeRadius * ct);
                        vertices.Add(new Vector3(ringRadius * ca, TubeRadius * st, ringRadius * sa));
                        normals.Add(new Vector3(ct * ca, st, ct * sa));
                    }
                }

                for (int i = 0; i < ArcSegments; i++)
                {
                    for (int j = 0; j < TubeSegments; j++)
                    {
                        int a0 = baseIndex + (i * (TubeSegments + 1)) + j;
                        int a1 = a0 + 1;
                        int b0 = a0 + (TubeSegments + 1);
                        int b1 = b0 + 1;

                        // Winding: +tube then +arc gives the outward normal.
                        triangles.Add(a0);
                        triangles.Add(a1);
                        triangles.Add(b0);
                        triangles.Add(a1);
                        triangles.Add(b1);
                        triangles.Add(b0);
                    }
                }
            }

            var generated = new Mesh { name = "Build Socket Collar" };
            generated.SetVertices(vertices);
            generated.SetNormals(normals);
            generated.SetTriangles(triangles, 0);
            generated.RecalculateBounds();
            return generated;
        }
    }
}
