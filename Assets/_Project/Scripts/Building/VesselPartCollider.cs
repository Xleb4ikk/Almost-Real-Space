using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Vessel part collider marker: the VISUALS of placed parts carry it, and the
    /// player support (VesselSupport) treats their colliders as the ship. Contact-zone
    /// proxy bodies carry no marker — they are ship physics only; the player always
    /// walks on the mirrored visual colliders, which move at the same instant as the
    /// player's frame (proxy bodies advance a frame ahead of it in Update).
    /// </summary>
    public sealed class VesselPartCollider : MonoBehaviour
    {
    }
}
