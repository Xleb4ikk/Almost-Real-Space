using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Real environment reflection for a glazed hull ring (M-05W).
    ///
    /// A pane is not a texture: it is a clear dielectric with a 4 % Fresnel
    /// reflectance that grows to a mirror at grazing angles, and the image on it
    /// is the room it stands in. The HDRP Lit BSDF supplies the Fresnel/GGX part;
    /// this component supplies the image — a realtime cube probe at the ring
    /// centre, which is the local space of the pane (liner, consoles, the window
    /// apertures and the sky/terrain seen through them).
    ///
    /// The probe is rendered ON DEMAND, not every frame: HDRP renders it when the
    /// camera can see its influence and a script asks for it. It is asked for at
    /// <see cref="UpdateSeconds"/> only while the player is in or near the ring,
    /// so a parked ship costs nothing and a lit, moving cabin stays current. The
    /// six cube faces are time-sliced one per frame: the full update is 7–10 ms
    /// on the pad scene, spread into six 1–2 ms frames instead of one hitch.
    ///
    /// The influence box doubles as the parallax proxy
    /// (<see cref="HDProbe.useInfluenceVolumeAsProxyVolume"/>), so the reflected
    /// liner is projected at the wall it really is, not at infinity.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ProceduralHullRing))]
    public sealed class HullRingCabinReflection : MonoBehaviour
    {
        [Tooltip("How often the cubemap is refreshed while the player is near, s. " +
                 "The cabin itself is static; only the sun and the view through the " +
                 "opposite windows change, so 1 Hz is plenty and keeps the probe off " +
                 "the frame budget.")]
        [Min(0.1f)] public float UpdateSeconds = 1f;

        [Tooltip("Distance from the ring centre at which the probe is kept fresh, m. " +
                 "Covers the cabin and the next ring; beyond it the last cubemap is " +
                 "kept and no GPU work is done.")]
        [Min(1f)] public float NearMeters = 12f;

        /// <summary>Cube face size. The liners and consoles are large, smooth shapes;
        /// 256 already resolves a 2.5 m cabin to ~1 cm per texel.</summary>
        public const int ProbeResolution = 256;

        private ProceduralHullRing ring;
        private GameObject probeRoot;
        private ReflectionProbe probe;
        private HDAdditionalReflectionData probeData;
        private Camera view;
        private float nextRequest;
        private bool wasNear;

        private void Awake()
        {
            ring = GetComponent<ProceduralHullRing>();
        }

        private void OnEnable()
        {
            EnsureProbe();
            // The builder disables/re-enables a part visual while it moves the
            // draft around; the probe child must come back with it.
            if (probeRoot != null)
            {
                probeRoot.SetActive(true);
            }

            RequestUpdate();
        }

        private void OnDisable()
        {
            if (probeRoot != null)
            {
                probeRoot.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (probeRoot != null)
            {
                Destroy(probeRoot);
                probeRoot = null;
                probe = null;
                probeData = null;
            }
        }

        private void LateUpdate()
        {
            if (probeRoot == null || view == null && !ResolveView())
            {
                return;
            }

            Vector3 centre = probeRoot.transform.position;
            Vector3 eye = view.transform.position;
            bool near = (eye - centre).sqrMagnitude <= NearMeters * NearMeters;
            if (!near)
            {
                wasNear = false;
                return;
            }

            // Coming back into range: the cubemap may be minutes old (the sun has
            // moved), so do not wait for the rolling timer.
            if (!wasNear)
            {
                wasNear = true;
                RequestUpdate();
                return;
            }

            if (Time.unscaledTime >= nextRequest)
            {
                RequestUpdate();
            }
        }

        /// <summary>Ask HDRP for one cubemap render on the next frame the probe is
        /// seen by the camera. OnDemand mode is exactly this handshake.</summary>
        public void RequestUpdate()
        {
            nextRequest = Time.unscaledTime + Mathf.Max(0.1f, UpdateSeconds);
            if (probeData != null)
            {
                probeData.RequestRenderNextUpdate();
            }
            else if (probe != null)
            {
                probe.RenderProbe();
            }
        }

        private bool ResolveView()
        {
            view = Camera.main;
            return view != null;
        }

        private void EnsureProbe()
        {
            if (probeRoot != null || ring == null || !ring.HasWindows)
            {
                return;
            }

            // Cube centre: the middle of the glazed band, on the ring axis. The
            // cabin liner is ~Radius away in every direction, which is the near
            // field the pane reflects.
            probeRoot = new GameObject("CabinReflection");
            probeRoot.transform.SetParent(transform, false);
            probeRoot.transform.localPosition = new Vector3(0f, ring.Height * 0.5f, 0f);
            probeRoot.layer = gameObject.layer;

            float diameter = ring.Radius * 2f;
            probe = probeRoot.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            // Six faces at 256² cost 7–10 ms together (measured on the pad scene:
            // ~11 M triangles), which is a one-frame hitch if rendered at once.
            // One face per frame spreads the same work into six ~1–2 ms bumps.
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = ProbeResolution;
            probe.hdr = true;
            probe.nearClipPlane = 0.05f;
            probe.farClipPlane = 3000f;
            probe.size = new Vector3(diameter, ring.Height, diameter);
            probe.intensity = 1f;
            probe.importance = 1;
            // Legacy flags still read by the HDRP probe migration; the HDRP data
            // below is what actually drives the capture.
            probe.boxProjection = true;
            probe.cullingMask = ~(1 << 31);        // never the hangar preview rig
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;

            probeData = probeRoot.AddComponent<HDAdditionalReflectionData>();
            probeData.mode = ProbeSettings.Mode.Realtime;
            probeData.realtimeMode = ProbeSettings.RealtimeMode.OnDemand;
            probeData.timeSlicing = true;
            // cubeResolution has no public setter: the raw settings struct is the
            // supported way to pick the face size on a code-created probe.
            probeData.settingsRaw.cubeResolution.@override =
                CubeReflectionResolution.CubeReflectionResolution256;
            probeData.importance = 1;
            probeData.weight = 1f;
            // Only the glazing renderer carries this rendering layer (see
            // ProceduralHullRing.GlassLightLayer); the hull stays on the default
            // layer and keeps the sky reflection. HDRP needs Light Layers in the
            // HDRP asset and the camera frame settings; both are on.
            probeData.lightLayers =
                (UnityEngine.Rendering.HighDefinition.RenderingLayerMask)
                (1u << ProceduralHullRing.GlassLightLayer);

            // The influence box is the cabin, used both as the probe's influence
            // and as its parallax proxy: the liner is R − 138 mm, the panes are
            // R − 124 mm and R − 11 mm, so a box a little outside the ring holds
            // every pane and projects the reflected wall at the wall. The hull
            // is not filtered by the box but by the light layer above.
            float influenceHalf = Mathf.Max(0.05f, ring.Radius + 0.02f);
            float influenceHeight = Mathf.Max(0.05f, ring.Height + 0.04f);
            InfluenceVolume influence = probeData.influenceVolume;
            influence.shape = InfluenceShape.Box;
            influence.boxSize = new Vector3(influenceHalf * 2f, influenceHeight, influenceHalf * 2f);
            influence.boxBlendDistancePositive = new Vector3(0.01f, 0.01f, 0.01f);
            influence.boxBlendDistanceNegative = new Vector3(0.01f, 0.01f, 0.01f);
            // The public setter is internal in HDRP; the raw settings struct is
            // the supported route for a probe created at runtime.
            probeData.settingsRaw.proxySettings.useInfluenceVolumeAsProxyVolume = true;
        }
    }
}
