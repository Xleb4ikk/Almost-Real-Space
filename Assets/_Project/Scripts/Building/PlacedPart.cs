using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>Part kind in the build catalog.</summary>
    public enum PartKind
    {
        Engine = 0,
        FuelTank = 1,
        Separator = 2,
        Capsule = 3,
        RcsBlock = 4,

        /// <summary>Fairing base plate; the shell (PlacedPart.Fairing) is built on top of it.</summary>
        Fairing = 5,

        /// <summary>
        /// M-05 double-wall hull ring: a stack segment. A ring attached to another
        /// ring takes that ring's diameter and cannot change it — a hull stack
        /// stays one tube; anywhere else the slot's manual diameter applies.
        /// </summary>
        HullRing = 6,

        /// <summary>
        /// M-05W glazed hull ring: the same stack segment as HullRing, with two
        /// 54° window apertures cut through the outer skin (glass or blank panels).
        /// </summary>
        HullRingWindow = 7,

        /// <summary>
        /// M-06 arc shelf: a procedural annular sector mounted on the inner wall
        /// of an installed hull ring. Not a stack node; it takes the host ring's
        /// bore radius and can span from a short work ledge to a complete deck
        /// ring with a central service hole.
        /// </summary>
        Shelf = 8,

        /// <summary>
        /// M-07 floor plate: a circular deck that fills the hull ring's bore, with
        /// a keyhole hatch at the wall. The hatch rotates around the ring (where
        /// the player aims) and its round head is sized by the vertical drag.
        /// </summary>
        Floor = 9,

        /// <summary>
        /// M-08 hull cap: a flat bolted lid that closes the free top end of a
        /// stack. A universal stack part (the part below is the parent); on a
        /// hull ring it takes the ring's diameter, on any other top its top
        /// radius. Nothing closes the ring automatically at launch: the player
        /// installs the cap themselves.
        /// </summary>
        HullCap = 10,

        /// <summary>
        /// M-09 operator chair: interior furniture standing on the deck of a hull
        /// ring with a global (site-axis) yaw — its facing does not depend on
        /// where around the ring it stands. It is the imported Operator_Chair
        /// model (1 unit = 1 m, pivot on the floor under the pedestal), not a
        /// stack node.
        /// </summary>
        Chair = 11,

        /// <summary>
        /// M-10 ladder: stands on a cylinder (skin of a ring/separator/tank, ring
        /// bore) or hangs from the hole rim of an M-06 deck. The first click sets
        /// the landing, the held drag pulls the foot down to the floor. Not a stack
        /// node; the part rotation points the climber side away from the wall.
        /// </summary>
        Ladder = 12,

        /// <summary>
        /// M-12 wall television: a thin flat panel bent to the inner wall of a hull
        /// ring (metal sectors only — never over glazing). Shows the ship data
        /// screen by default; empty-hand RMB in build mode toggles it to the
        /// navigation screen. Not a stack node.
        /// </summary>
        Tv = 13,

        /// <summary>
        /// M-13 flight joystick: the imported Joystick_Lever control stand on a
        /// deck inside a hull ring, with a global yaw like the M-09 chair. In
        /// flight it steers the ship's attitude: hold RMB on it to move the lever
        /// with the crosshair, or sit in a chair and press Alt to bind six keys
        /// around the lever (pitch ±, yaw ±, roll ±). Not a stack node.
        /// </summary>
        Joystick = 14,

        /// <summary>
        /// M-11 top porthole: a universal lid like the M-08 (stack part, the part below is the
        /// parent, the plate takes the top radius) with an armoured glass dome in the centre.
        /// The left drag changes only the glass DIAMETER; the dome height follows it (no separate height setting). The glass radius
        /// is stored in PlacedPart.FloorHole (blueprints and history already save that field).
        /// </summary>
        Porthole = 15
    }

    /// <summary>
    /// Fuel tank form: a straight cylinder or a truncated cone (an adapter tank
    /// between stages of different diameters: one radius at the bottom, another
    /// at the top, straight generatrix).
    /// </summary>
    public enum TankForm
    {
        Cylinder = 0,
        Cone = 1
    }

    /// <summary>
    /// Part preset for a panel slot: kind and sizes. Sizes are stored PER SLOT,
    /// not globally per kind: the panel can hold tanks of different forms and
    /// diameters (e.g. a 2.5 m cylinder and a 5→2.5 m cone) and place them in
    /// turn without reconfiguring sizes.
    /// </summary>
    public struct PartPreset
    {
        public PartKind Kind;

        /// <summary>Tank form (irrelevant for other parts).</summary>
        public TankForm Form;

        /// <summary>Tank — bottom radius; separator, hull ring — radius; irrelevant for the engine.</summary>
        public float Radius;

        /// <summary>Tank top radius (equal to Radius — cylinder).</summary>
        public float TopRadius;

        /// <summary>Tank length, m.</summary>
        public float Height;

        /// <summary>Tank load: components and their volume fractions (null for other parts).</summary>
        public PropellantLoad Load;

        /// <summary>Engine (Id from EngineSpecs; irrelevant for other parts, null — default).</summary>
        public string EngineId;

        /// <summary>
        /// Hull ring: the diameter was set by hand in the size editor. It is used
        /// only when the ring is NOT attached to another hull ring: a ring on a
        /// ring takes the host's diameter and must not override it (the stack
        /// stays one tube). Re-pick the part from the inventory for a fresh preset.
        /// </summary>
        public bool DiameterSet;

        /// <summary>
        /// Ring size for a radial part (RCS block): how many blocks are placed evenly
        /// around the host part at once, 1/2/3/4/6/8. X grows it, Z shrinks it.
        /// Irrelevant for other parts.
        /// </summary>
        public int Count;
    }

    /// <summary>
    /// Part sizes and physics for this instance (radii/height are set by the
    /// player for the tank and separator; for the engine they come from the model
    /// bounds). All heights are relative to the part PIVOT along the site Y axis
    /// (zenith). Tank pivot — bottom, separator — ring middle, engine — bottom of
    /// the bounds on the axis center.
    /// </summary>
    public readonly struct PartMetrics
    {
        /// <summary>Bottom radius of the body of revolution, m (tank: bottom radius).</summary>
        public readonly float Radius;

        /// <summary>
        /// Top radius of the body of revolution, m. Equal to Radius — cylindrical
        /// part; different — truncated cone (for the separator and engine always
        /// equal to the bottom one: their shape is not conical).
        /// </summary>
        public readonly float TopRadius;

        /// <summary>Full height of the shape along the axis, m.</summary>
        public readonly float Height;

        /// <summary>Center of the shape relative to the pivot, m.</summary>
        public readonly float Center;

        /// <summary>Bottom of the shape relative to the pivot, m.</summary>
        public readonly float Bottom;

        /// <summary>Top of the shape relative to the pivot, m.</summary>
        public readonly float Top;

        public readonly double MassKg;
        public readonly double JointStrengthNewtons;
        public readonly double BreakTorqueNm;

        /// <summary>Dry mass (metal + insulation) without propellant, kg.</summary>
        public readonly double DryMassKg;

        /// <summary>Propellant mass in the tank, kg (0 for other parts).</summary>
        public readonly double PropellantMassKg;

        /// <summary>Internal volume of the shape, m³ (0 for other parts).</summary>
        public readonly double VolumeM3;

        /// <summary>Tank load (components and their volume fractions; null for other parts).</summary>
        public readonly PropellantLoad Load;

        public PartMetrics(float radius, float topRadius, float height, float center, float bottom, float top,
            double massKg, double jointStrengthNewtons, double breakTorqueNm)
            : this(radius, topRadius, height, center, bottom, top, massKg, jointStrengthNewtons, breakTorqueNm,
                massKg, 0d, 0d, null)
        {
        }

        public PartMetrics(float radius, float topRadius, float height, float center, float bottom, float top,
            double massKg, double jointStrengthNewtons, double breakTorqueNm,
            double dryMassKg, double propellantMassKg, double volumeM3, PropellantLoad load)
        {
            Radius = radius;
            TopRadius = topRadius > 0.01f ? topRadius : radius;
            Height = height;
            Center = center;
            Bottom = bottom;
            Top = top;
            MassKg = massKg;
            JointStrengthNewtons = jointStrengthNewtons;
            BreakTorqueNm = breakTorqueNm;
            DryMassKg = dryMassKg;
            PropellantMassKg = propellantMassKg;
            VolumeM3 = volumeM3;
            Load = load;
        }
    }

    /// <summary>
    /// A part placed by the player: kind, sizes, pivot position in SITE AXES
    /// (x — north, y — zenith, z — east), snap parent and node occupancy
    /// (only one part may sit on a node). Metrics are cached on placement:
    /// size parameters are frozen at placement time.
    /// </summary>
    public sealed class PlacedPart
    {
        public PartKind Kind;

        /// <summary>Tank form at placement time (irrelevant for other parts).</summary>
        public TankForm Form;

        public float SizeA;
        public float SizeB;

        /// <summary>
        /// Engine spec at placement time (null for other parts):
        /// part name for physics, propellant pair and characteristics.
        /// </summary>
        public EngineSpec EngineSpec;

        /// <summary>Tank top radius at placement time (equal to SizeA — cylinder).</summary>
        public float SizeTop;

        public PartMetrics Metrics;
        public Vector3 Pivot;
        public int ParentIndex = -1;

        /// <summary>
        /// Part frame rotation in the ship/site frame: radial parts (RCS blocks) sit
        /// with +Z along the hull normal; stack parts keep the identity.
        /// </summary>
        public Quaternion Rotation = Quaternion.identity;

        /// <summary>
        /// Extra physics body centre offset in the part frame, m, on top of Metrics.Center:
        /// a radial part's body is not centred on its hull contact pivot. Zero — the centre
        /// is Metrics.Center above the pivot.
        /// </summary>
        public Vector3 PhysicsCenterLocal;

        /// <summary>
        /// Group id: parts placed together (one RCS ring) are removed together.
        /// 0 — a standalone part.
        /// </summary>
        public int Group;

        /// <summary>
        /// Radial part (mounted on a host's side): not a stack node (nothing snaps
        /// to it) and ignored by the stack overlap tests.
        /// </summary>
        public bool Radial;

        /// <summary>How the part is docked: true — by its bottom onto the parent's TOP.</summary>
        public bool ParentOnTop;

        /// <summary>Fairing shell (PartKind.Fairing only; null for other parts).</summary>
        public FairingShell Fairing;

        /// <summary>
        /// Hull ring (PartKind.HullRing / HullRingWindow): true — the ring is
        /// closed. M-05: the inner liner panels are installed (cavity sealed);
        /// M-05W: the liner is welded over the METAL sectors only — the two
        /// windows stay glazed. false — open cavity (M-05W still glazed).
        /// </summary>
        public bool Sealed;

        /// <summary>
        /// Glazed ring only: share of the circumference the two windows take
        /// (0.1–0.9, frames included; 0.30 = the default 2 × 54°). Set on an
        /// installed ring with the empty-hand left drag. 0 on a plain ring.
        /// </summary>
        public float WindowShare;

        /// <summary>
        /// Shelf only: arc length measured along the host ring's inner wall, m.
        /// 2π × Metrics.Radius is the complete ring.
        /// </summary>
        public float ShelfArc;

        /// <summary>Shelf only: radial depth from the wall toward the axis, m.</summary>
        public float ShelfDepth;

        /// <summary>
        /// Shelf only: centre angle of the arc in the site frame, radians
        /// (atan2(z, x) around the host ring's axis). The part rotation carries
        /// the same angle; this field is what saves/history use.
        /// </summary>
        public float ShelfAngle;

        /// <summary>Floor only: radius of the round head of the keyhole hatch, m.</summary>
        public float FloorHole;

        /// <summary>
        /// Floor only: angle of the hatch centre in the site frame, radians. The
        /// part rotation carries the same angle; this field is what saves/history use.
        /// </summary>
        public float FloorAngle;

        /// <summary>
        /// Ladder only: what it stands on (LadderMount as int: 0 outer skin, 1 ring
        /// bore, 2 deck-hole rim). Length, wall radius and the grab height live in
        /// the part metrics (Height, Radius, Top); the rotation carries the facing.
        /// </summary>
        public int LadderMode;

        /// <summary>
        /// Television only: what the screen shows. 0 — ship data tablet (default),
        /// 1 — navigation map. Toggled by an empty-hand RMB on the placed TV in
        /// build mode; kept in blueprints, launch history and undo/redo.
        /// </summary>
        public int TvMode;

        /// <summary>Something already sits on the top node.</summary>
        public bool TopOccupied;

        /// <summary>Something already sits on the bottom node.</summary>
        public bool BottomOccupied;

        /// <summary>Part visual: lives under the ship transform, can turn red
        /// (aimed deletion) and restore its original materials.</summary>
        public PartCatalog.PartVisual Visual;
    }
}
