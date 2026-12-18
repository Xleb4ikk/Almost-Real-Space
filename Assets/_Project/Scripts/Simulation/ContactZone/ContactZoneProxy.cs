// Contact zone (vertical slice).
// Builds Unity (PhysX) bodies from PartDefinition. Unity coordinates: x = north, y = up, z = east
// (rotation from (east, north, up), without mirroring). The ship's Y axis matches the site Up.
// The assembly is shifted up so the bottom of the shape matches the ship point (in game that is the vessel bottom).
// Cylinder and frustum are closed prisms: a convex MeshCollider needs triangles, not a vertex cloud.
using System.Collections.Generic;
using Galilego.Core;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Simulation.ContactZone
{
    public sealed class ContactZoneProxy : MonoBehaviour
    {
        public Vector3d CenterOfMassLocal { get; private set; }
        public Vector3d CenterOfMassVelocityLocal { get; private set; }

        /// <summary>Frame gravity in world axes — replaces the global Physics.gravity.</summary>
        public Vector3 GravityWorld { get; private set; }

        private readonly List<Rigidbody> bodies = new List<Rigidbody>();
        private readonly List<Joint> joints = new List<Joint>();

        /// <summary>Design break force per joint, parallel to <see cref="joints"/>.</summary>
        private readonly List<float> jointDesignForce = new List<float>();

        /// <summary>
        /// Speed below which the whole assembly counts as parked, m/s. A craft standing on
        /// the pad must not lose joints to gravity + PhysX solver noise: measured spikes of
        /// 0.4–5.5 MN on a 20 t stack tore it apart at rest, and the pad's own jitter is
        /// 0.07…1.1 m/s — above a 0.5 m/s threshold the lift would never engage while the
        /// craft shakes. Above this speed the design strengths are back, so a hard
        /// touchdown (gate entry is up to 60 m/s) still breaks parts.
        /// </summary>
        private const float ParkedJointSpeedMps = 2f;
        private readonly List<Mesh> partMeshes = new List<Mesh>();

        // Joint breaks: indices of CHILD parts with a broken joint; the root-island
        // mask marks which bodies still belong to the ship (the rest are debris,
        // living in the scene as PhysX physics until zone exit).
        private PartDefinition[] partDefs;
        private readonly List<int> brokenChildren = new List<int>();
        private readonly List<int> stagedCuts = new List<int>();
        private bool[] rootMask;

        // 0 — root island, 1..N — detached islands; null — no breaks, one island.
        private int[] islandOf;

        private struct DeferredPair
        {
            public Collider A;
            public Collider B;
            public int Waited;
        }

        // Newly separated islands may still interpenetrate at the joint; enabling
        // their collisions in the break frame gives a depenetration impulse that
        // changes the very break the probe measures. Enable after 2 fixed steps.
        private readonly List<DeferredPair> deferredCollisionPairs = new List<DeferredPair>();

        /// <summary>Indices of parts with broken joints (in break order).</summary>
        public IReadOnlyList<int> BrokenChildren => brokenChildren;

        public int BodyCount => bodies.Count;

        // Visual root of a part → its PhysX body (filled by the visual mirror every frame).
        private readonly Dictionary<Transform, int> visualBody = new Dictionary<Transform, int>();

        public void BindVisual(int bodyIndex, Transform visualRoot)
        {
            if (visualRoot != null)
            {
                visualBody[visualRoot] = bodyIndex;
            }
        }

        /// <summary>
        /// EXACT rigid-body velocity (world axes) of a point attached to the part whose visual is `platform`
        /// (or any child of it); platform == null — the root island body. Linear + ω×r straight from PhysX.
        /// </summary>
        public bool TryGetPointVelocity(Transform platform, Vector3 worldPoint, out Vector3 velocityWorld)
        {
            velocityWorld = Vector3.zero;
            int index = -1;
            for (Transform t = platform; t != null && index < 0; t = t.parent)
            {
                if (visualBody.TryGetValue(t, out int found))
                {
                    index = found;
                }
            }

            if (index < 0)
            {
                index = RootBodyIndex();
            }

            Rigidbody rb = BodyAt(index);
            if (rb == null)
            {
                return false;
            }

            velocityWorld = rb.GetPointVelocity(worldPoint);
            return true;
        }

        public Rigidbody BodyAt(int index)
        {
            return index >= 0 && index < bodies.Count ? bodies[index] : null;
        }

        /// <summary>Whether the body belongs to the root island (all bodies before any break).</summary>
        public bool IsRootBody(int index)
        {
            if (rootMask == null)
            {
                return index >= 0 && index < bodies.Count;
            }

            return index >= 0 && index < rootMask.Length && rootMask[index];
        }

        public void Build(IReadOnlyList<PartDefinition> parts, SiteFrame frame, Vector3d localPosition, Vector3d localVelocity, bool positionIsCom = false)
        {
            Clear();
            if (parts == null || parts.Count == 0) return;

            stagedCuts.Clear();
            islandOf = null;
            partDefs = new PartDefinition[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                partDefs[i] = parts[i];
            }

            Vector3 origin = ToUnity(localPosition);

            // Build receives the ship velocity in SITE axes (east, north, up) relative to
            // the surface. rb.linearVelocity is WORLD: rotate the local vector through
            // the site basis instead of writing the local triple into the world field.
            Vector3 velocityWorld = AstroFrame.ToSimulation(
                ContactZoneFrameMath.ZoneToWorld(
                    ContactZoneFrameMath.SiteToZone(localVelocity),
                    frame.East, frame.North, frame.Up));

            // In game the ship point is the vessel bottom (touch is detected by it), while
            // part Offset is measured from the assembly's internal origin, so T1 hangs 5.5 m
            // below. Shift the assembly so the lowest point of the shape lands on the ship point.
            float lowest = 0f;
            bool hasLowest = false;
            for (int i = 0; i < parts.Count; i++)
            {
                float low = parts[i].Offset.y - PartHalfHeight(parts[i]);
                if (!hasLowest || low < lowest)
                {
                    lowest = low;
                    hasLowest = true;
                }
            }

            Vector3 lift = new Vector3(0f, hasLowest ? -lowest : 0f, 0f);
            if (positionIsCom)
            {
                // The incoming point is the CENTER OF MASS (free 6-DOF flight): place the assembly with its COM at the point.
                Vector3 weighted = Vector3.zero;
                float total = 0f;
                for (int i = 0; i < parts.Count; i++)
                {
                    weighted += parts[i].Offset * (float)parts[i].MassKg;
                    total += (float)parts[i].MassKg;
                }

                lift = total > 0f ? -(weighted / total) : lift;
            }

            for (int i = 0; i < parts.Count; i++)
            {
                PartDefinition d = parts[i];
                var go = new GameObject("Part_" + i + "_" + d.Name);
                go.transform.SetParent(transform, false);
                // Part position relative to the ship point (the ship's Y axis is the site up).
                go.transform.localPosition = origin + d.Offset + lift;
                go.transform.localRotation = new Quaternion(d.Orientation.x, d.Orientation.y, d.Orientation.z, d.Orientation.w);

                var rb = go.AddComponent<Rigidbody>();
                rb.mass = (float)d.MassKg;
                // Gravity is applied per body by FixedUpdate below; solver counts are
                // per body too, otherwise the first and the next zone entries run on
                // different solvers (global defaults are applied at body creation only).
                rb.useGravity = false;
                rb.solverIterations = 20;
                rb.solverVelocityIterations = 4;
                rb.linearVelocity = velocityWorld;
                // CCD against tunneling, but only the root body needs ContinuousDynamic:
                // the parts are jointed to it, and speculative contacts are cheaper.
                rb.collisionDetectionMode = d.ParentIndex < 0
                    ? CollisionDetectionMode.ContinuousDynamic
                    : CollisionDetectionMode.ContinuousSpeculative;
                AddShapeCollider(go, d);
                // The flight mass model puts a part's COM at d.Offset (the shape center).
                // PhysX would otherwise derive it from the collider volume: for a frustum
                // (capsule/adapter) the centroid is off the middle, and HandoffOut jumps.
                rb.automaticCenterOfMass = false;
                rb.centerOfMass = Vector3.zero;
                // Proxy bodies are SHIP PHYSICS ONLY and carry no VesselPartCollider marker:
                // the player's support (VesselSupport) always uses the visual colliders. The
                // proxy bodies advance in FixedUpdate before the player's Update step, while
                // the visuals (the player's frame) are synced in LateUpdate — mixing them put
                // them one frame of vessel motion apart (metres per second of ascent) and the
                // player was dropped out of the cabin. The mirrored visuals move in lockstep
                // with the frame the player lives in.
                bodies.Add(rb);
            }

            // Joints: every part with ParentIndex >= 0 is attached to its parent by a
            // fixed joint. The part carries an OnJointBreak receiver (PhysX messages
            // the GameObject holding the joint), which reports the broken part index to the proxy.
            for (int i = 0; i < parts.Count; i++)
            {
                PartDefinition d = parts[i];
                if (d.ParentIndex < 0 || d.ParentIndex >= bodies.Count) continue;
                var fj = bodies[i].gameObject.AddComponent<FixedJoint>();
                fj.connectedBody = bodies[d.ParentIndex];
                fj.breakForce = (float)d.JointStrengthNewtons;
                jointDesignForce.Add((float)d.JointStrengthNewtons);
                fj.breakTorque = (float)d.BreakTorqueNm;
                fj.enableCollision = false; // adjacent parts of the same ship do not collide
                joints.Add(fj);
                bodies[i].gameObject.AddComponent<ZoneJointBreakListener>().Bind(this, i);
            }

            ApplyIslandCollisions();
        }

        /// <summary>
        /// One gravity impulse per body per physics step. The zone owns gravity instead of
        /// FlightRuntime: scenes without the flight model (the `stand` slice) would float.
        /// ForceMode.Acceleration is mass-independent, so FlightRuntime mass updates are safe.
        /// </summary>
        private void FixedUpdate()
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                Rigidbody rb = bodies[i];
                if (rb != null)
                {
                    rb.AddForce(GravityWorld, ForceMode.Acceleration);
                }
            }

            // Parked joints: lift the limit while the whole assembly is at rest (see
            // ParkedJointSpeedMps). Setting it every step also restores the design value
            // the moment the craft starts moving.
            float maxSpeedSqr = 0f;
            for (int i = 0; i < bodies.Count; i++)
            {
                Rigidbody rb = bodies[i];
                if (rb != null)
                {
                    maxSpeedSqr = Mathf.Max(maxSpeedSqr, rb.linearVelocity.sqrMagnitude);
                }
            }

            bool parked = maxSpeedSqr <= ParkedJointSpeedMps * ParkedJointSpeedMps;
            for (int j = 0; j < joints.Count && j < jointDesignForce.Count; j++)
            {
                if (joints[j] == null)
                {
                    continue;
                }

                joints[j].breakForce = parked ? 1e12f : jointDesignForce[j];
            }

            for (int i = deferredCollisionPairs.Count - 1; i >= 0; i--)
            {
                DeferredPair pair = deferredCollisionPairs[i];
                if (pair.A == null || pair.B == null)
                {
                    deferredCollisionPairs.RemoveAt(i);
                    continue;
                }

                pair.Waited++;
                // Enable only once the bounds no longer overlap: an impulse in the
                // break frame changes the very joint break being measured. The cap
                // keeps debris from staying non-colliding forever.
                bool separated = !pair.A.bounds.Intersects(pair.B.bounds);
                if (separated || pair.Waited >= 30)
                {
                    Physics.IgnoreCollision(pair.A, pair.B, false);
                    deferredCollisionPairs.RemoveAt(i);
                }
                else
                {
                    deferredCollisionPairs[i] = pair;
                }
            }
        }

        /// <summary>
        /// Lowest point of the CURRENT root island in the zone root's local up (m).
        /// After a joint break the root hull rests higher than the entry assembly, so
        /// the entry-time COM-to-bottom offset would report the ship below the terrain.
        /// </summary>
        public bool TryGetRootBottomLocal(out double bottomUp)
        {
            bottomUp = 0d;
            if (partDefs == null)
            {
                return false;
            }

            bool found = false;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!IsRootBody(i) || bodies[i] == null || i >= partDefs.Length)
                {
                    continue;
                }

                double low = bodies[i].transform.localPosition.y - PartHalfHeight(partDefs[i]);
                if (!found || low < bottomUp)
                {
                    bottomUp = low;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>Index of the root-island body (for ship orientation); −1 — none.</summary>
        public int RootBodyIndex()
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                if (IsRootBody(i) && bodies[i] != null) return i;
            }

            return -1;
        }

        /// <summary>
        /// Zone entry with arbitrary orientation (re-entry from flight): rotates the whole
        /// assembly around its center of mass by qLocal (proxy local axes) and sets the
        /// angular velocity omegaLocal (rad/s, local axes). Each body's velocity = v_com + ω×r.
        /// </summary>
        public void ApplyRigidState(Quaternion qLocal, Vector3 omegaLocal)
        {
            if (bodies.Count == 0) return;
            Vector3 c = Vector3.zero; float m = 0f; Vector3 v = Vector3.zero;
            for (int i = 0; i < bodies.Count; i++)
            {
                float mi = bodies[i].mass;
                c += bodies[i].transform.localPosition * mi;
                v += transform.InverseTransformDirection(bodies[i].linearVelocity) * mi;
                m += mi;
            }

            c /= m; v /= m;
            Vector3 omegaWorld = transform.TransformDirection(omegaLocal);
            for (int i = 0; i < bodies.Count; i++)
            {
                Transform t = bodies[i].transform;
                Vector3 r = qLocal * (t.localPosition - c);
                t.localPosition = c + r;
                t.localRotation = qLocal * t.localRotation;
                bodies[i].linearVelocity = transform.TransformDirection(v) + Vector3.Cross(omegaWorld, transform.TransformDirection(r));
                bodies[i].angularVelocity = omegaWorld;
            }

            Physics.SyncTransforms();
        }

        /// <summary>
        /// Staged/emergency separation in the zone: breaks all joints between bodies with
        /// keep[i]==true and the rest; the remaining ones form the root island (the separated
        /// ones are PhysX debris until zone exit). kickMetersPerSecond is the relative
        /// separation speed along kickDirLocal (local axes).
        /// </summary>
        public void SeverForStaging(bool[] keep, Vector3 kickDirLocal, float kickMetersPerSecond)
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                bool inKeep = i < keep.Length && keep[i];
                var fj = bodies[i] != null ? bodies[i].GetComponent<FixedJoint>() : null;
                if (fj == null || fj.connectedBody == null) continue;
                int parent = bodies.IndexOf(fj.connectedBody);
                bool parentKeep = parent >= 0 && parent < keep.Length && keep[parent];
                if (inKeep != parentKeep)
                {
                    stagedCuts.Add(i);
                    Destroy(fj);
                }
            }

            var keepSeeds = new List<int>();
            for (int i = 0; i < bodies.Count; i++)
            {
                bool inKeep = i < keep.Length && keep[i];
                if (inKeep)
                {
                    keepSeeds.Add(i);
                }
                else if (bodies[i] != null && kickMetersPerSecond != 0f)
                {
                    bodies[i].linearVelocity += transform.TransformDirection(kickDirLocal) * kickMetersPerSecond;
                }
            }

            // The physical root (ParentIndex < 0) may be the part that just flew away;
            // seed the root island from the KEPT side explicitly. Newly separated
            // islands may still touch at the joint, so defer their collisions.
            RebuildIslands(keepSeeds, deferCrossIsland: true);
        }

        /// <summary>
        /// A joint broke (part's OnJointBreak): the part and its subtree become
        /// debris — excluded from the root island's center of mass and velocity, but
        /// they stay in the scene as PhysX bodies until zone exit (Clear). Handing
        /// debris to DebrisPool is phase 7 (deferred, see the slice report).
        /// </summary>
        public void OnPartJointBreak(int partIndex, float breakForce)
        {
            if (brokenChildren.Contains(partIndex))
            {
                return;
            }

            brokenChildren.Add(partIndex);
            RebuildIslands(CurrentRootSeeds(), deferCrossIsland: true);
            Debug.Log("[ContactZone] стык разорван: деталь " + partIndex
                + " (сила " + breakForce.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " Н),"
                + " отломков-островов: " + (rootMask != null ? DetachedIslandCount() : 0)
                + ", корневых деталей: " + RootCount());
        }

        /// <summary>
        /// Recompute root/island maps from all cuts (staged + broken) and re-apply the
        /// collision filter: inside an island parts ignore each other, between islands
        /// they collide (debris must hit the ship and the ground).
        /// </summary>
        private void RebuildIslands(IReadOnlyCollection<int> rootSeeds = null, bool deferCrossIsland = false)
        {
            if (partDefs == null)
            {
                rootMask = null;
                islandOf = null;
                ApplyIslandCollisions();
                return;
            }

            ZoneIslands.SplitResult split = ZoneIslands.Split(partDefs, AllCuts(), rootSeeds);
            rootMask = new bool[bodies.Count];
            islandOf = new int[bodies.Count];
            for (int i = 0; i < split.Root.Length; i++)
            {
                int index = split.Root[i];
                if (index < 0 || index >= rootMask.Length) continue;
                rootMask[index] = true;
                islandOf[index] = 0;
            }

            for (int k = 0; k < split.Detached.Count; k++)
            {
                int[] island = split.Detached[k];
                for (int i = 0; i < island.Length; i++)
                {
                    int index = island[i];
                    if (index >= 0 && index < islandOf.Length) islandOf[index] = k + 1;
                }
            }

            ApplyIslandCollisions(deferCrossIsland);
        }

        private void ApplyIslandCollisions(bool deferCrossIsland = false)
        {
            for (int a = 0; a < bodies.Count; a++)
            {
                Collider ca = bodies[a] != null ? bodies[a].GetComponent<Collider>() : null;
                if (ca == null) continue;
                for (int b = a + 1; b < bodies.Count; b++)
                {
                    Collider cb = bodies[b] != null ? bodies[b].GetComponent<Collider>() : null;
                    if (cb == null) continue;
                    bool sameIsland = islandOf == null
                        || (a < islandOf.Length && b < islandOf.Length && islandOf[a] == islandOf[b]);
                    if (sameIsland)
                    {
                        Physics.IgnoreCollision(ca, cb, true);
                        for (int d = deferredCollisionPairs.Count - 1; d >= 0; d--)
                        {
                            DeferredPair pair = deferredCollisionPairs[d];
                            if ((pair.A == ca && pair.B == cb) || (pair.A == cb && pair.B == ca))
                            {
                                deferredCollisionPairs.RemoveAt(d);
                            }
                        }

                        continue;
                    }

                    if (deferCrossIsland)
                    {
                        bool present = false;
                        for (int d = 0; d < deferredCollisionPairs.Count; d++)
                        {
                            DeferredPair pair = deferredCollisionPairs[d];
                            if ((pair.A == ca && pair.B == cb) || (pair.A == cb && pair.B == ca))
                            {
                                present = true;
                                break;
                            }
                        }

                        if (!present)
                        {
                            deferredCollisionPairs.Add(new DeferredPair { A = ca, B = cb, Waited = 0 });
                        }

                        continue;
                    }

                    Physics.IgnoreCollision(ca, cb, false);
                }
            }
        }

        /// <summary>
        /// Seeds of the CURRENT root island: a part whose parent is not in the root
        /// (or has none). All rootMask parts must not be used: the child that just
        /// broke is still marked root, and flooding from it would make its own
        /// subtree the root.
        /// </summary>
        private List<int> CurrentRootSeeds()
        {
            if (rootMask == null || partDefs == null) return null;

            var seeds = new List<int>();
            for (int i = 0; i < partDefs.Length; i++)
            {
                if (!rootMask[i]) continue;
                int p = partDefs[i].ParentIndex;
                if (p < 0 || p >= rootMask.Length || !rootMask[p]) seeds.Add(i);
            }

            return seeds.Count > 0 ? seeds : null;
        }

        private List<int> AllCuts()
        {
            var cuts = new List<int>(stagedCuts);
            cuts.AddRange(brokenChildren);
            return cuts;
        }

        private int RootCount()
        {
            int count = 0;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (IsRootBody(i))
                {
                    count++;
                }
            }

            return count;
        }

        private int DetachedIslandCount()
        {
            if (partDefs == null)
            {
                return 0;
            }

            return ZoneIslands.Split(partDefs, AllCuts(), CurrentRootSeeds()).Detached.Count;
        }

        public void Clear()
        {
            // Detach the prism meshes from their colliders before destroying them:
            // Destroy(gameObject) is deferred to the end of the frame, and a collider
            // must not keep a reference to a destroyed mesh.
            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i] == null) continue;
                MeshCollider mc = bodies[i].GetComponent<MeshCollider>();
                if (mc != null) mc.sharedMesh = null;
            }

            for (int i = 0; i < partMeshes.Count; i++)
            {
                if (partMeshes[i] != null) Destroy(partMeshes[i]);
            }

            partMeshes.Clear();

            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i] != null) Destroy(bodies[i].gameObject);
            }

            bodies.Clear();
            visualBody.Clear();
            joints.Clear();
            jointDesignForce.Clear();
            partDefs = null;
            brokenChildren.Clear();
            stagedCuts.Clear();
            deferredCollisionPairs.Clear();
            rootMask = null;
            islandOf = null;
        }

        public void SetFrameGravity(Vector3d localGravity)
        {
            // Frame gravity in Unity axes (north, up, east), then into WORLD through
            // the zone root rotation: the zone bodies share the root's rotated axes.
            // The global Physics.gravity is not touched (see FIX-02).
            GravityWorld = transform.rotation * ToUnity(localGravity);
        }

        // Center of mass and its velocity from the current bodies (site coordinates).
        // IMPORTANT: worldCenterOfMass and linearVelocity are WORLD; convert them into
        // the zone root axes (the root rotation is arbitrary).
        public void GetCenterOfMassState(SiteFrame frame, double t, out Vector3d position, out Vector3d velocity)
        {
            if (bodies.Count == 0)
            {
                position = CenterOfMassLocal;
                velocity = CenterOfMassVelocityLocal;
                return;
            }

            Vector3 c = Vector3.zero;
            Vector3 v = Vector3.zero;
            float m = 0f;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!IsRootBody(i))
                {
                    continue; // debris is not part of the ship's center of mass
                }

                float mi = bodies[i].mass;
                c += transform.InverseTransformPoint(bodies[i].worldCenterOfMass) * mi;
                v += transform.InverseTransformDirection(bodies[i].linearVelocity) * mi;
                m += mi;
            }

            if (m <= 0f)
            {
                position = CenterOfMassLocal;
                velocity = CenterOfMassVelocityLocal;
                return;
            }

            c /= m;
            v /= m;
            CenterOfMassLocal = FromUnity(c);
            CenterOfMassVelocityLocal = FromUnity(v);
            position = CenterOfMassLocal;
            velocity = CenterOfMassVelocityLocal;
        }

        /// <summary>
        /// Center of mass of the ship's ROOT island in world (render) space, weighted
        /// by the live PhysX body masses. Debris, jettisoned stages and pieces that
        /// broke off are excluded — this is the point the marker must show.
        /// false — there are no ship bodies at all.
        /// </summary>
        public bool TryGetShipCenterOfMassWorld(out Vector3 center, out float mass)
        {
            center = Vector3.zero;
            mass = 0f;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!IsRootBody(i))
                {
                    continue;
                }

                Rigidbody body = bodies[i];
                if (body == null)
                {
                    continue;
                }

                center += body.worldCenterOfMass * body.mass;
                mass += body.mass;
            }

            if (mass <= 0f)
            {
                center = Vector3.zero;
                mass = 0f;
                return false;
            }

            center /= mass;
            return true;
        }

        // Half-height of the shape along the ship's Y axis (up): used to seat the bottom
        // of the assembly on the ship point. Respects the part orientation so a tilted
        // tank lies on its side with its radius below the axis, not half its length.
        private static float PartHalfHeight(PartDefinition d)
        {
            Quaternion q = new Quaternion(d.Orientation.x, d.Orientation.y, d.Orientation.z, d.Orientation.w);
            if (q.x == 0f && q.y == 0f && q.z == 0f)
            {
                switch (d.Shape)
                {
                    case PartShape.Box:
                    case PartShape.Cylinder:
                    case PartShape.Frustum:
                        return 0.5f * d.Dimensions.y;
                    case PartShape.Sphere:
                        return d.Dimensions.x;
                    default:
                        return 0f;
                }
            }

            Vector3 up = q * Vector3.up;
            switch (d.Shape)
            {
                case PartShape.Box:
                    return (Mathf.Abs((q * Vector3.right).y) * 0.5f * d.Dimensions.x)
                        + (Mathf.Abs(up.y) * 0.5f * d.Dimensions.y)
                        + (Mathf.Abs((q * Vector3.forward).y) * 0.5f * d.Dimensions.z);
                case PartShape.Cylinder:
                case PartShape.Frustum:
                {
                    float tilt = Mathf.Sqrt(Mathf.Max(0f, 1f - (up.y * up.y)));
                    float radius = d.Shape == PartShape.Frustum
                        ? Mathf.Max(d.Dimensions.x, d.Dimensions.z)
                        : d.Dimensions.x;
                    return (Mathf.Abs(up.y) * 0.5f * d.Dimensions.y) + (tilt * radius);
                }
                case PartShape.Sphere:
                    return d.Dimensions.x;
                default:
                    return 0f;
            }
        }

        private void AddShapeCollider(GameObject go, PartDefinition d)
        {
            if (d.InertiaOnly)
            {
                // Mass + inertia only: the exact colliders on the visual are the
                // player's floor. A 3 cm sphere keeps the body valid in PhysX
                // without walling off the part's real volume.
                var tiny = go.AddComponent<SphereCollider>();
                tiny.radius = 0.03f;
                return;
            }

            switch (d.Shape)
            {
                case PartShape.Box:
                    var box = go.AddComponent<BoxCollider>();
                    box.size = new Vector3(d.Dimensions.x, d.Dimensions.y, d.Dimensions.z);
                    break;
                case PartShape.Sphere:
                    var sphere = go.AddComponent<SphereCollider>();
                    sphere.radius = d.Dimensions.x;
                    break;
                case PartShape.Cylinder:
                    // Convex mesh prism (12 faces): PhysX has no direct cylinder.
                    var mc = go.AddComponent<MeshCollider>();
                    mc.convex = true;
                    Mesh prism = Prism(d.Dimensions.x, d.Dimensions.x, d.Dimensions.y, 12);
                    partMeshes.Add(prism);
                    mc.sharedMesh = prism;
                    break;
                case PartShape.Frustum:
                    // Tank adapter: the same prism but with different end radii.
                    var fmc = go.AddComponent<MeshCollider>();
                    fmc.convex = true;
                    Mesh frustum = Prism(d.Dimensions.x, d.Dimensions.z, d.Dimensions.y, 16);
                    partMeshes.Add(frustum);
                    fmc.sharedMesh = frustum;
                    break;
                default:
                    // Point: mass without geometry — a tiny collider so the body stays put.
                    var tiny = go.AddComponent<SphereCollider>();
                    tiny.radius = 0.05f;
                    break;
            }
        }

        // CLOSED prism: side faces + caps, the end radii may differ (frustum).
        // A convex MeshCollider needs triangles — PhysX cooking does not accept
        // a vertex cloud.
        private static Mesh Prism(float bottomRadius, float topRadius, float height, int sides)
        {
            var mesh = new Mesh();
            var verts = new Vector3[(2 * sides) + 2];
            for (int i = 0; i < sides; i++)
            {
                float a = 2f * Mathf.PI * i / sides;
                float cs = Mathf.Cos(a);
                float sn = Mathf.Sin(a);
                verts[i] = new Vector3(bottomRadius * cs, -0.5f * height, bottomRadius * sn);
                verts[sides + i] = new Vector3(topRadius * cs, 0.5f * height, topRadius * sn);
            }

            verts[2 * sides] = new Vector3(0f, -0.5f * height, 0f);
            verts[(2 * sides) + 1] = new Vector3(0f, 0.5f * height, 0f);

            var tris = new int[(sides * 2 * 3) + (sides * 2 * 3)];
            int k = 0;
            for (int i = 0; i < sides; i++)
            {
                int i2 = (i + 1) % sides;
                int b0 = i;
                int b1 = i2;
                int t0 = sides + i;
                int t1 = sides + i2;

                // Side face (two triangles, outward orientation).
                tris[k++] = b0; tris[k++] = b1; tris[k++] = t1;
                tris[k++] = b0; tris[k++] = t1; tris[k++] = t0;

                int bc = 2 * sides;
                int tc = (2 * sides) + 1;
                tris[k++] = bc; tris[k++] = b1; tris[k++] = b0;
                tris[k++] = tc; tris[k++] = t0; tris[k++] = t1;
            }

            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        // Site local axes (east, north, up) → Unity (north, up, east).
        private static Vector3 ToUnity(Vector3d v) => new Vector3((float)v.Y, (float)v.Z, (float)v.X);
        private static Vector3d FromUnity(Vector3 v) => new Vector3d(v.z, v.x, v.y);
    }
}
