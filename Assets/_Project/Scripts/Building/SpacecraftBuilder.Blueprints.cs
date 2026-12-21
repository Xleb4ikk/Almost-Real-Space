using System;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Blueprint save/load for the draft. Capture copies the frozen per-part data
    /// (the same fields undo restores); Apply rebuilds the draft through AddPart in
    /// one call, so the HistoryTick snapshot sees the whole load as one undo step.
    ///
    /// Nothing here touches the visual style: the window and the preview live in
    /// BuilderUI.Blueprints.cs / BlueprintPreview.cs.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        /// <summary>Hard cap: a corrupt file must not spawn an unbounded rig.</summary>
        public const int MaxBlueprintParts = 400;

        private const float MinPartExtent = 0.01f;
        private const float MaxPartExtent = 100f;

        /// <summary>True when the draft can be replaced by a saved rocket (build mode only).</summary>
        public bool CanApplyBlueprint
        {
            get { return !PhysicsOn; }
        }

        /// <summary>
        /// Copy the current draft into a blueprint. Pass the selected blueprint to
        /// keep its id and creation time (overwrite); null creates a new one.
        /// </summary>
        public ShipBlueprint CaptureBlueprint(string name, ShipBlueprint existing = null)
        {
            var bp = new ShipBlueprint
            {
                Version = ShipBlueprint.CurrentVersion,
                Id = existing != null && !string.IsNullOrEmpty(existing.Id)
                    ? existing.Id
                    : Guid.NewGuid().ToString("N"),
                Name = CleanBlueprintName(name),
                CreatedUtcTicks = existing != null && existing.CreatedUtcTicks != 0L
                    ? existing.CreatedUtcTicks
                    : DateTime.UtcNow.Ticks,
                SavedUtcTicks = DateTime.UtcNow.Ticks,
                Parts = new BlueprintPart[parts.Count],
            };

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                PartMetrics m = p.Metrics;
                var dto = new BlueprintPart
                {
                    Kind = (int)p.Kind,
                    Form = (int)p.Form,
                    SizeA = p.SizeA,
                    SizeB = p.SizeB,
                    SizeTop = p.SizeTop,
                    Radius = m.Radius,
                    TopRadius = m.TopRadius,
                    Height = m.Height,
                    Center = m.Center,
                    Bottom = m.Bottom,
                    Top = m.Top,
                    MassKg = m.MassKg,
                    JointStrengthN = m.JointStrengthNewtons,
                    BreakTorqueNm = m.BreakTorqueNm,
                    DryMassKg = m.DryMassKg,
                    PropellantMassKg = m.PropellantMassKg,
                    VolumeM3 = m.VolumeM3,
                    LoadId = m.Load != null ? m.Load.Id : null,
                    Px = p.Pivot.x,
                    Py = p.Pivot.y,
                    Pz = p.Pivot.z,
                    Qx = p.Rotation.x,
                    Qy = p.Rotation.y,
                    Qz = p.Rotation.z,
                    Qw = p.Rotation.w,
                    PhysX = p.PhysicsCenterLocal.x,
                    PhysY = p.PhysicsCenterLocal.y,
                    PhysZ = p.PhysicsCenterLocal.z,
                    Parent = p.ParentIndex,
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
                    HasFairing = p.Fairing != null,
                    FairingPetals = p.Fairing != null ? p.Fairing.Petals : 0,
                    FairingEnd = p.Fairing != null ? (int)p.Fairing.End : 0,
                };

                if (p.Fairing != null)
                {
                    dto.FairingRings = new BlueprintRing[p.Fairing.Rings.Count];
                    for (int r = 0; r < p.Fairing.Rings.Count; r++)
                    {
                        dto.FairingRings[r] = new BlueprintRing
                        {
                            Radius = p.Fairing.Rings[r].Radius,
                            Y = p.Fairing.Rings[r].Y,
                        };
                    }
                }

                bp.Parts[i] = dto;
            }

            return bp;
        }

        /// <summary>
        /// Replace the draft with a saved rocket. Returns true when at least one
        /// part was rebuilt. The old draft is gone — the caller may undo it.
        /// </summary>
        public bool ApplyBlueprint(ShipBlueprint bp)
        {
            if (bp == null || bp.Parts == null || PhysicsOn)
            {
                return false;
            }

            ClearAll();

            int count = Mathf.Min(bp.Parts.Length, MaxBlueprintParts);
            var map = new int[count];
            for (int i = 0; i < count; i++)
            {
                map[i] = -1;
            }

            int nextGroup = nextPartGroup;
            int added = 0;
            for (int i = 0; i < count; i++)
            {
                BlueprintPart d = bp.Parts[i];
                if (!IsPlausiblePart(d))
                {
                    continue;
                }

                PartKind kind = (PartKind)d.Kind;
                var metrics = new PartMetrics(
                    d.Radius, d.TopRadius, d.Height, d.Center, d.Bottom, d.Top,
                    d.MassKg, d.JointStrengthN, d.BreakTorqueNm,
                    d.DryMassKg, d.PropellantMassKg, d.VolumeM3,
                    kind == PartKind.FuelTank ? PropellantLoads.Get(d.LoadId) : null);

                PartCatalog.EngineTemplate engine = kind == PartKind.Engine ? EngineFor(d.EngineId) : null;
                int parent = d.Parent >= 0 && d.Parent < i ? map[d.Parent] : -1;
                Quaternion rotation = NormalizeRotation(d.Qx, d.Qy, d.Qz, d.Qw);
                float windowShare = kind == PartKind.HullRingWindow
                    ? Mathf.Clamp(d.WindowShare, PartCatalog.HullRingWindowShareMin, PartCatalog.HullRingWindowShareMax)
                    : 0f;
                float shelfArc = kind == PartKind.Shelf ? Mathf.Max(0f, d.ShelfArc) : 0f;
                float shelfDepth = kind == PartKind.Shelf ? Mathf.Max(0f, d.ShelfDepth) : 0f;
                float shelfAngle = kind == PartKind.Shelf ? d.ShelfAngle : 0f;
                float floorHole = kind == PartKind.Floor || kind == PartKind.Porthole ? d.FloorHole : 0f;
                float floorAngle = kind == PartKind.Floor || kind == PartKind.Porthole ? d.FloorAngle : 0f;
                int ladderMode = kind == PartKind.Ladder ? Mathf.Clamp(d.LadderMode, 0, 2) : 0;
                int tvMode = kind == PartKind.Tv ? Mathf.Clamp(d.TvMode, 0, 1) : 0;

                PlacedPart part = AddPart(
                    kind, metrics, new Vector3(d.Px, d.Py, d.Pz), parent, d.ParentOnTop,
                    engine, rotation, d.Radial, Mathf.Max(0, d.Group), d.Sealed, windowShare,
                    shelfArc, shelfDepth, shelfAngle, floorHole, floorAngle, ladderMode, tvMode);

                if (part == null)
                {
                    continue;
                }

                part.Form = (TankForm)d.Form;
                part.SizeA = d.SizeA;
                part.SizeB = d.SizeB;
                part.SizeTop = d.SizeTop;
                part.TopOccupied = d.TopOccupied;
                part.BottomOccupied = d.BottomOccupied;
                part.PhysicsCenterLocal = new Vector3(d.PhysX, d.PhysY, d.PhysZ);
                part.Group = Mathf.Max(0, d.Group);
                if (part.Group >= nextGroup)
                {
                    nextGroup = part.Group + 1;
                }

                if (d.HasFairing)
                {
                    var shell = new FairingShell
                    {
                        Petals = FairingShell.ClampPetals(d.FairingPetals),
                        End = (FairingEnd)Mathf.Clamp(d.FairingEnd, 0, 2),
                    };

                    if (d.FairingRings != null)
                    {
                        int rings = Mathf.Min(d.FairingRings.Length, FairingShell.MaxRings);
                        for (int r = 0; r < rings; r++)
                        {
                            BlueprintRing ring = d.FairingRings[r];
                            if (ring == null || !IsFinite(ring.Radius) || !IsFinite(ring.Y))
                            {
                                continue;
                            }

                            shell.Rings.Add(new FairingRing(
                                Mathf.Clamp(ring.Radius, 0f, FairingShell.MaxRadiusM),
                                Mathf.Clamp(ring.Y, 0f, FairingShell.MaxHeightM)));
                        }
                    }

                    if (shell.Rings.Count > 0)
                    {
                        part.Fairing = shell;
                        RefreshFairingPart(part);
                    }
                }

                map[i] = added;
                added++;
            }

            nextPartGroup = nextGroup;
            RefreshVisualLocals();
            RefreshHullRingJoins();
            return added > 0;
        }

        // ─── Validation ─────────────────────────────────────────────────────

        internal static bool IsPlausiblePart(BlueprintPart d)
        {
            if (d == null)
            {
                return false;
            }

            if (d.Kind < (int)PartKind.Engine || d.Kind > (int)PartKind.Porthole)
            {
                return false;
            }

            return IsFinite(d.Px) && IsFinite(d.Py) && IsFinite(d.Pz)
                && IsFinite(d.Qx) && IsFinite(d.Qy) && IsFinite(d.Qz) && IsFinite(d.Qw)
                && IsFinite(d.PhysX) && IsFinite(d.PhysY) && IsFinite(d.PhysZ)
                && IsFinite(d.SizeA) && IsFinite(d.SizeB) && IsFinite(d.SizeTop)
                && IsFinite(d.Radius) && IsFinite(d.TopRadius) && IsFinite(d.Height)
                && IsFinite(d.Center) && IsFinite(d.Bottom) && IsFinite(d.Top)
                && IsFinite(d.MassKg) && IsFinite(d.JointStrengthN) && IsFinite(d.BreakTorqueNm)
                && IsFinite(d.DryMassKg) && IsFinite(d.PropellantMassKg) && IsFinite(d.VolumeM3)
                && IsFinite(d.FloorHole) && IsFinite(d.FloorAngle)
                && d.Radius >= MinPartExtent && d.Radius <= MaxPartExtent
                && d.Height >= MinPartExtent && d.Height <= MaxPartExtent
                && d.TopRadius >= 0f && d.TopRadius <= MaxPartExtent
                && d.MassKg >= 0d && d.DryMassKg >= 0d && d.PropellantMassKg >= 0d;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static Quaternion NormalizeRotation(float x, float y, float z, float w)
        {
            float length = Mathf.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
            if (length < 1e-4f)
            {
                return Quaternion.identity;
            }

            return new Quaternion(x / length, y / length, z / length, w / length);
        }

        /// <summary>
        /// The undo hash is the draft's change detector; the autosave uses the same
        /// signature so it never writes while a part is being dragged.
        /// </summary>
        internal int DraftHashForBlueprints()
        {
            return DraftHash();
        }

        /// <summary>
        /// Write one launch snapshot unless the newest one already shows this exact
        /// design. Called at the instant physics is switched on, after the launch
        /// welds, so a second launch of an untouched rocket hashes the same.
        /// </summary>
        public void SaveLaunchSnapshot()
        {
            if (parts.Count == 0)
            {
                return;
            }

            int hash = DraftHashForBlueprints();
            if (BlueprintStore.HasSnapshot(hash))
            {
                return;
            }

            ShipBlueprint bp = CaptureBlueprint("Автосейв", null);
            bp.Name = BlueprintStore.SnapshotName(DateTime.Now);
            bp.Folder = null;
            bp.LaunchSnapshot = true;
            bp.DraftHash = hash;
            BlueprintStore.SaveSnapshot(bp);
        }

        /// <summary>One line, no control characters, at most 48 characters.</summary>
        public static string CleanBlueprintName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "Ракета";
            }

            string trimmed = name.Trim();
            var builder = new System.Text.StringBuilder(trimmed.Length);
            bool space = false;
            for (int i = 0; i < trimmed.Length && builder.Length < 48; i++)
            {
                char c = trimmed[i];
                bool allowed = !char.IsControl(c) && c != '/' && c != '\\' && c != ':' && c != '*' && c != '"'
                    && c != '<' && c != '>' && c != '|' && c != '?';
                if (!allowed)
                {
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    if (!space && builder.Length > 0)
                    {
                        builder.Append(' ');
                        space = true;
                    }

                    continue;
                }

                builder.Append(c);
                space = false;
            }

            string cleaned = builder.ToString().Trim();
            return cleaned.Length > 0 ? cleaned : "Ракета";
        }
    }
}
