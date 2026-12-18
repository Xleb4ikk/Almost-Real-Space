using Galilego.Simulation.ContactZone;
using UnityEngine;

namespace Galilego.Simulation.Player
{
    /// <summary>
    /// Support — the contact zone's terrain patch collider, queried in render space. Used only
    /// in cabin mode (the player lives in a vessel's frame and cannot ask the analytic terrain,
    /// which speaks the site frame): a player stepping out of a landed capsule finds the ground
    /// here. Floor only; the composite does not sweep or ceiling-test the terrain slot.
    /// </summary>
    public sealed class TerrainPatchSupport : MeshSupportBase
    {
        /// <summary>Support id of the patch (below the building ids, so it never counts as a vessel).</summary>
        public const int SourceId = 50;

        protected override bool IsSupportCollider(Collider collider)
        {
            // Only the patch's OWN MeshCollider is terrain. The contact-zone proxy bodies are
            // children of the same ContactZone object that carries TerrainPatch, so
            // GetComponentInParent<TerrainPatch>() matched every proxy part collider too: the
            // solid cap/tank prisms then read as "terrain" (id 50) one frame ahead of the
            // visual frame, the cabin detached under thrust and the player fell out of the
            // rocket. GetComponent (same GameObject) accepts the patch and nothing else.
            return collider != null && collider.GetComponent<TerrainPatch>() != null;
        }

        protected override int SourceIdFor(Collider collider)
        {
            return SourceId;
        }
    }
}
