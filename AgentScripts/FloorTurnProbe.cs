using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Play-mode contract for the M-07 floor hatch turn:
///   * the aimed wall quarter snaps deterministically (no banker's rounding at 45В°);
///   * each drag step turns the hatch by exactly 90В° both ways;
///   * the turn offset stays relative to the aimed quarter after the release;
///   * left drag turns the hatch to the player's right (a right drag is -angle);
///   * drag state starts even when the aimed level is blocked (red ghost);
///   * the step quantiser has hysteresis and cannot flutter around the midpoint.
///
/// unity command run_script --file AgentScripts/FloorTurnProbe.cs --entry FloorTurnProbe.Run --mode ephemeral
/// </summary>
public static class FloorTurnProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;
        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        for (int i = 0; i < 300 && (!builder.Zone.Ready || builder.Parts.Count == 0); i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never became ready";
        }

try
        {
            builder.ClearAll();
            Vector3 siteEye = builder.Zone.RenderToSite(camera.transform.position);
            float padTop = builder.Zone.PadTopYAt(new Vector2(siteEye.x, siteEye.z));
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(2.5f, 3f, false),
                new Vector3(siteEye.x, padTop, siteEye.z), -1, false);
            builder.HasSelection = true;

            float[] aims = { 0f, 30f, 44.9f, 45f, 45.1f, 135f, 225f, 270f, 315f };
            foreach (float aim in aims)
            {
                float rad = aim * Mathf.Deg2Rad;
                Vector3 siteDir = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                camera.transform.rotation = Quaternion.LookRotation(builder.Zone.transform.TransformDirection(siteDir), builder.Zone.transform.up);

                float prev = float.NaN;
                for (int turn = 0; turn < 5; turn++)
                {
                    builder.SelectedPreset = builder.DefaultPreset(PartKind.Floor);
                    FieldSet(builder, "floorTurn", turn);
                    Invoke(builder, "UpdateFloorPlacement");
                    if (!Field<bool>(builder, "ghostVisible") || !Field<bool>(builder, "ghostValid"))
                    {
                        Check("aim " + aim + " F" + turn + " ghost visible/valid", false);
                        continue;
                    }

                    float angle = Field<float>(builder, "floorCandidateAngle") * Mathf.Rad2Deg;
                    if (turn == 0)
                    {
                        Check("aim " + aim.ToString("F1") + " snaps to a quarter",
                            Mathf.Abs(Mathf.DeltaAngle(angle, Mathf.Round(angle / 90f) * 90f)) < 0.01f,
                            angle.ToString("F2"));
                    }
                    else
                    {
                        float delta = Mathf.DeltaAngle(prev, angle);
                        Check("aim " + aim.ToString("F1") + " turn " + turn + " = +90 deg",
                            Mathf.Abs(delta - 90f) < 0.01f, delta.ToString("F2"));
                    }

                    Check("aim " + aim.ToString("F1") + " F" + turn + " HUD angle matches ghost",
                        Mathf.Abs(Mathf.DeltaAngle(builder.Aim.FloorAngleDeg, angle)) < 0.05f);
                    prev = angle;
                }
            }

            // Pure quantiser: hysteresis holds around the threshold.
            Check("quantiser: 0.55 steps -> 0", Steps(0.55f, 0) == 0);
            Check("quantiser: 0.62 steps -> 1", Steps(0.62f, 0) == 1);
            Check("quantiser: 0.45 steps stays 1 after a step", Steps(0.45f, 1) == 1);
            Check("quantiser: 0.38 steps reverses to 0", Steps(0.38f, 1) == 0);
            Check("quantiser: -0.62 steps -> -1", Steps(-0.62f, 0) == -1);

            // Drag right turns the hatch to the right: the offset drops a quarter.
            Check("right drag turns clockwise (quarter 0 -> 3)",
                TurnAfterDrag(0, 1) == 3);
            Check("left drag turns counter-clockwise (quarter 3 -> 0)",
                TurnAfterDrag(3, -1) == 0);

            // Blocked level: a floor already on this level makes the ghost red, but
            // the drag still starts so the hatch can be turned before moving.
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(Vector3.right), builder.Zone.transform.up);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Floor);
            FieldSet(builder, "floorTurn", 0);
            Invoke(builder, "UpdateFloorPlacement");
            int host = Field<int>(builder, "floorCandidateHost");
            float inner = Field<float>(builder, "floorCandidateInner");
            float hole = Field<float>(builder, "floorCandidateHole");
            Vector3 pivot = Field<Vector3>(builder, "floorCandidatePivot");
            float angle0 = Field<float>(builder, "floorCandidateAngle");
            builder.AddPart(PartKind.Floor, PartCatalog.MeasureFloor(inner, hole), pivot, host, false,
                null, default, radial: true, group: 0,
                hullRingSealed: false, hullRingWindowShare: PartCatalog.HullRingWindowShareDefault,
                shelfArc: 0f, shelfDepth: 0f, shelfAngle: 0f,
                floorHole: hole, floorAngle: angle0);
            Invoke(builder, "UpdateFloorPlacement");
            Check("blocked floor ghost is visible and red",
                Field<bool>(builder, "ghostVisible") && !Field<bool>(builder, "ghostValid"));
            Invoke(builder, "TryBeginPartDrag");
            object drag = Field<object>(builder, "floorDrag");
            Check("LEFT drag still starts on a blocked floor level", drag != null);
            if (drag != null)
            {
                int baseTurn = FieldValue<int>(drag, "BaseTurn");
                Check("drag locks the aimed base quarter", baseTurn == 0, baseTurn.ToString());
            }

            Invoke(builder, "CancelPartDrag");
        }
        finally
        {
            
            builder.ClearAll();
            builder.HasSelection = false;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Engine);
        }

        Log.Append(failures == 0 ? "RESULT PASS" : "RESULT FAIL " + failures);
        return Log.ToString();
    }

    private static int Steps(float ratio, int current)
    {
        MethodInfo m = typeof(SpacecraftBuilder).GetMethod("StepWithHysteresis", BindingFlags.NonPublic | BindingFlags.Static);
        return m != null ? (int)m.Invoke(null, new object[] { ratio, current }) : int.MinValue;
    }

    private static int TurnAfterDrag(int turn, int mouseSteps)
    {
        MethodInfo m = typeof(SpacecraftBuilder).GetMethod("TurnAfterDrag", BindingFlags.NonPublic | BindingFlags.Static);
        return m != null ? (int)m.Invoke(null, new object[] { turn, mouseSteps }) : int.MinValue;
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static void FieldSet(object target, string name, object value)
    {
        target.GetType().GetField(name, Flags)?.SetValue(target, value);
    }

    private static T Field<T>(object target, string name)
    {
        return FieldValue<T>(target, name);
    }

    private static T FieldValue<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    private static void Check(string what, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "PASS " : "FAIL ").Append(what);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }
}

