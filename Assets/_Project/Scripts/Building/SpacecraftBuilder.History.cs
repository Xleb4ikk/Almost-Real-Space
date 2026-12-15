using System.Collections.Generic;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Undo/redo for the draft.
    ///
    /// The draft is a small list of player-made parts, so history is snapshot
    /// based instead of command based: before a frame that CHANGED the draft is
    /// allowed to become "stable", the previous snapshot is pushed. This covers
    /// placements, aimed deletions, RCS rings placed as a group, fairing
    /// sections, hull-ring sealing and "clear the pad" with one mechanism and
    /// without every mutation site having to remember to record an action.
    ///
    /// Restore destroys the part visuals and rebuilds them from the snapshot:
    /// parts are few (tens), this only happens on an explicit undo, and it
    /// keeps parent indices, node occupancy and fairing shells exactly as they
    /// were — no per-part inverse bookkeeping.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private const int HistoryLimit = 64;

        private sealed class DraftSnapshot
        {
            public PartSnapshot[] Parts;
        }

        private sealed class PartSnapshot
        {
            public PartKind Kind;
            public TankForm Form;
            public float SizeA;
            public float SizeB;
            public float SizeTop;
            public PartMetrics Metrics;
            public Vector3 Pivot;
            public Quaternion Rotation;
            public Vector3 PhysicsCenterLocal;
            public int ParentIndex;
            public bool ParentOnTop;
            public bool Radial;
            public int Group;
            public bool Sealed;
            public float WindowShare;
            public float ShelfArc;
            public float ShelfDepth;
            public float ShelfAngle;
            public float FloorHole;
            public float FloorAngle;
            public int LadderMode;
            public int TvMode;
            public bool TopOccupied;
            public bool BottomOccupied;
            public string EngineId;
            public FairingShell Fairing;
        }

        private readonly List<DraftSnapshot> undoStack = new List<DraftSnapshot>();
        private readonly List<DraftSnapshot> redoStack = new List<DraftSnapshot>();
        private DraftSnapshot stableSnapshot;
        private int stableHash;
        private bool hasStableSnapshot;
        private bool restoring;

        /// <summary>There is a previous draft state to return to.</summary>
        public bool CanUndo => undoStack.Count > 0;

        /// <summary>There is an undone state to reapply.</summary>
        public bool CanRedo => redoStack.Count > 0;

        /// <summary>Undo the last draft change (Ctrl+Z in build mode).</summary>
        public void Undo()
        {
            if (PhysicsOn)
            {
                return;
            }

            // Dragging the shape of the part in hand is a gesture, not a draft
            // change: Ctrl+Z cancels the drag exactly like it did before history.
            if (hullRingDrag != null || shelfDrag != null || floorDrag != null
                || hullRingGlassDrag != null || stackShapeDrag != null || rotateDrag != null)
            {
                CancelPartDrag();
                return;
            }

            if (ladderAim != null)
            {
                CancelLadderAim();
                return;
            }

            if (undoStack.Count == 0)
            {
                return;
            }

            int resumeFairing = fairingBuild != null ? fairingBuild.PartIndex : -1;
            DraftSnapshot target = undoStack[undoStack.Count - 1];
            undoStack.RemoveAt(undoStack.Count - 1);
            redoStack.Add(CaptureSnapshot());
            RestoreSnapshot(target);

            // Undoing a fairing section keeps the shell editor open: restoring
            // the snapshot must not drop the player out of the section flow.
            if (resumeFairing >= 0 && resumeFairing < parts.Count
                && parts[resumeFairing].Kind == PartKind.Fairing)
            {
                fairingBuild = new FairingBuildState { PartIndex = resumeFairing };
                SetFairingProximity(parts[resumeFairing], false);
            }
        }

        /// <summary>Redo the last undone change (Ctrl+Y in build mode).</summary>
        public void Redo()
        {
            if (PhysicsOn || redoStack.Count == 0)
            {
                return;
            }

            DraftSnapshot target = redoStack[redoStack.Count - 1];
            redoStack.RemoveAt(redoStack.Count - 1);
            undoStack.Add(CaptureSnapshot());
            RestoreSnapshot(target);
        }

        /// <summary>Forget history (called when the draft becomes a flying vessel).</summary>
        private void ClearHistory()
        {
            undoStack.Clear();
            redoStack.Clear();
            stableSnapshot = null;
            hasStableSnapshot = false;
        }

        /// <summary>
        /// Called once per build frame, before input is handled. A snapshot is
        /// pushed only when the draft's signature changed since the previous
        /// frame, so a whole RCS ring or a "clear all" is one undo step.
        /// </summary>
        private void HistoryTick()
        {
            if (restoring || PhysicsOn)
            {
                return;
            }

            int hash = DraftHash();
            if (!hasStableSnapshot)
            {
                stableSnapshot = CaptureSnapshot();
                stableHash = hash;
                hasStableSnapshot = true;
                return;
            }

            if (hash == stableHash)
            {
                return;
            }

            undoStack.Add(stableSnapshot);
            if (undoStack.Count > HistoryLimit)
            {
                undoStack.RemoveAt(0);
            }

            redoStack.Clear();
            stableSnapshot = CaptureSnapshot();
            stableHash = hash;
        }

        // ─── Snapshot / restore ─────────────────────────────────────────────

        private DraftSnapshot CaptureSnapshot()
        {
            var snapshot = new DraftSnapshot { Parts = new PartSnapshot[parts.Count] };
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                snapshot.Parts[i] = new PartSnapshot
                {
                    Kind = p.Kind,
                    Form = p.Form,
                    SizeA = p.SizeA,
                    SizeB = p.SizeB,
                    SizeTop = p.SizeTop,
                    Metrics = p.Metrics,
                    Pivot = p.Pivot,
                    Rotation = p.Rotation,
                    PhysicsCenterLocal = p.PhysicsCenterLocal,
                    ParentIndex = p.ParentIndex,
                    ParentOnTop = p.ParentOnTop,
                    Radial = p.Radial,
                    Group = p.Group,
                    Sealed = p.Sealed,
                    WindowShare = p.WindowShare,
                    ShelfArc = p.ShelfArc,
                    ShelfDepth = p.ShelfDepth,
                    ShelfAngle = p.ShelfAngle,
                    FloorHole = p.FloorHole,
                    FloorAngle = p.FloorAngle,
                    LadderMode = p.LadderMode,
                    TvMode = p.TvMode,
                    TopOccupied = p.TopOccupied,
                    BottomOccupied = p.BottomOccupied,
                    EngineId = p.EngineSpec != null ? p.EngineSpec.Id : null,
                    Fairing = p.Fairing != null ? p.Fairing.Clone() : null,
                };
            }

            return snapshot;
        }

        private void RestoreSnapshot(DraftSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            restoring = true;
            try
            {
                // Drop transient interaction state first: it may point at parts
                // that are about to be destroyed, and a stale ghost would keep
                // drawing over the restored draft.
                ClearDeleteHighlight();
                ClearSelection();
                HideGhost();
                CancelPartDrag();
                CancelLadderAim();
                fairingBuild = null;
                fairingContinueTarget = -1;
                HideFairingSectionGhost();
                rcsPlacedAim = false;
                rcsAimValid = false;

                for (int i = 0; i < parts.Count; i++)
                {
                    StandUpIfSeatedIn(parts[i]);
                    if (parts[i].Visual != null && parts[i].Visual.Root != null)
                    {
                        Destroy(parts[i].Visual.Root);
                    }
                }

                parts.Clear();

                for (int i = 0; i < snapshot.Parts.Length; i++)
                {
                    PartSnapshot s = snapshot.Parts[i];
                    PlacedPart part = AddPart(
                        s.Kind, s.Metrics, s.Pivot, s.ParentIndex, s.ParentOnTop,
                        EngineFor(s.EngineId), s.Rotation, s.Radial, s.Group, s.Sealed,
                        s.WindowShare, s.ShelfArc, s.ShelfDepth, s.ShelfAngle,
                        s.FloorHole, s.FloorAngle, s.LadderMode, s.TvMode);
                    if (part == null)
                    {
                        continue;
                    }

                    part.Form = s.Form;
                    part.SizeA = s.SizeA;
                    part.SizeB = s.SizeB;
                    part.SizeTop = s.SizeTop;
                    part.Metrics = s.Metrics;
                    part.PhysicsCenterLocal = s.PhysicsCenterLocal;
                    part.TopOccupied = s.TopOccupied;
                    part.BottomOccupied = s.BottomOccupied;

                    if (s.Fairing != null)
                    {
                        part.Fairing = s.Fairing.Clone();
                        RefreshFairingPart(part);
                    }
                }

                RefreshVisualLocals();
            }
            finally
            {
                restoring = false;
            }

            stableSnapshot = snapshot;
            stableHash = DraftHash();
            hasStableSnapshot = true;
        }

        /// <summary>
        /// Cheap change detector: every field that a snapshot restores and that
        /// can change in build mode. Float hashes are fine here — a collision
        /// only merges two undo steps, it cannot corrupt the draft.
        /// </summary>
        private int DraftHash()
        {
            int hash = 17 + parts.Count;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                hash = (hash * 31) + (int)p.Kind;
                hash = (hash * 31) + (int)p.Form;
                hash = (hash * 31) + p.Pivot.GetHashCode();
                hash = (hash * 31) + p.Rotation.GetHashCode();
                hash = (hash * 31) + p.Metrics.Radius.GetHashCode();
                hash = (hash * 31) + p.Metrics.TopRadius.GetHashCode();
                hash = (hash * 31) + p.Metrics.Height.GetHashCode();
                hash = (hash * 31) + p.ParentIndex;
                hash = (hash * 31) + (p.ParentOnTop ? 1 : 0);
                hash = (hash * 31) + (p.Radial ? 2 : 0);
                hash = (hash * 31) + (p.TopOccupied ? 4 : 0);
                hash = (hash * 31) + (p.BottomOccupied ? 8 : 0);
                hash = (hash * 31) + (p.Sealed ? 16 : 0);
                hash = (hash * 31) + Mathf.RoundToInt(p.WindowShare * 1000f);
                hash = (hash * 31) + Mathf.RoundToInt(p.ShelfArc * 1000f);
                hash = (hash * 31) + Mathf.RoundToInt(p.ShelfDepth * 1000f);
                hash = (hash * 31) + Mathf.RoundToInt(p.ShelfAngle * 10000f);
                hash = (hash * 31) + Mathf.RoundToInt(p.FloorHole * 10000f);
                hash = (hash * 31) + Mathf.RoundToInt(p.FloorAngle * 10000f);
                hash = (hash * 31) + p.LadderMode;
                hash = (hash * 31) + p.TvMode;
                hash = (hash * 31) + p.Group;
                hash = (hash * 31) + (p.EngineSpec != null ? p.EngineSpec.Id.GetHashCode() : 0);
                if (p.Fairing != null)
                {
                    hash = (hash * 31) + p.Fairing.Petals;
                    hash = (hash * 31) + (int)p.Fairing.End;
                    hash = (hash * 31) + p.Fairing.Rings.Count;
                    for (int r = 0; r < p.Fairing.Rings.Count; r++)
                    {
                        hash = (hash * 31) + p.Fairing.Rings[r].Radius.GetHashCode();
                        hash = (hash * 31) + p.Fairing.Rings[r].Y.GetHashCode();
                    }
                }
            }

            return hash;
        }
    }
}
