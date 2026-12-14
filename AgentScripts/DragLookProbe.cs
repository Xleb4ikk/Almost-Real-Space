using System;
using System.Reflection;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Play-mode probe for "the view holds still while a part is sized".
///
/// Injects a real mouse delta through the Input System and checks that the
/// camera ignores it while <see cref="FirstPersonCamera.LookHeld"/> is up and
/// turns once it is released (so the injection itself is proven), then checks
/// that the builder's drag state takes and releases the hold (SyncDragLook).
///
/// Run while PLAYING: the entry point spans frames, so it must not be called
/// from edit mode.
/// </summary>
public static class DragLookProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

    public static async Task<string> Run()
    {
        var sb = new System.Text.StringBuilder();
        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Mouse mouse = Mouse.current;
        sb.Append("cam=").Append(cam != null).Append(" builder=").Append(builder != null)
            .Append(" mouse=").Append(mouse != null);
        if (cam == null || mouse == null)
        {
            return sb.Append(" — no camera/mouse").ToString();
        }

        sb.Append(" startHeld=").Append(FirstPersonCamera.LookHeld);
        sb.Append(" startCursor=").Append(Cursor.lockState);

        FirstPersonCamera.LookState saved = cam.CaptureLookState();
        CursorLockMode previousLock = Cursor.lockState;
        bool previousVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        try
        {
            await Frames(2);

            // 1. Held: the same delta that sizes a part must not turn the view.
            FirstPersonCamera.HoldLook("DragLookProbe");
            await Frames(1);
            Quaternion heldStart = cam.transform.rotation;
            await Frames(6);
            float heldTurn = Quaternion.Angle(heldStart, cam.transform.rotation);
            bool heldFlag = FirstPersonCamera.LookHeld;
            FirstPersonCamera.ReleaseLook("DragLookProbe");

            // 2. Released: the injection is alive, so 0° above is the hold, not a dead mouse.
            Quaternion freeStart = cam.transform.rotation;
            await Frames(6);
            float freeTurn = Quaternion.Angle(freeStart, cam.transform.rotation);

            sb.Append(" held=").Append(heldFlag);
            sb.Append(" heldTurn=").Append(heldTurn.ToString("F3"));
            sb.Append(" freeTurn=").Append(freeTurn.ToString("F3"));
            sb.Append(" afterRelease=").Append(FirstPersonCamera.LookHeld);

            // 3. Builder plumbing: the hold follows the drag state EXACTLY, and
            //    only while the left button is down (the release must give the
            //    view back even though the shape stays).
            if (builder != null)
            {
                Type stateType = typeof(SpacecraftBuilder).GetNestedType("ShelfDragState", BindingFlags.NonPublic);
                FieldInfo dragField = typeof(SpacecraftBuilder).GetField("shelfDrag", Flags);
                MethodInfo sync = typeof(SpacecraftBuilder).GetMethod("SyncDragLook", Flags);
                object stub = stateType != null ? Activator.CreateInstance(stateType, true) : null;
                if (dragField != null && stub != null && sync != null)
                {
                    object previous = dragField.GetValue(builder);
                    dragField.SetValue(builder, stub);
                    sync.Invoke(builder, null);
                    sb.Append(" stubDragHeld=").Append(FirstPersonCamera.LookHeld);
                    dragField.SetValue(builder, previous);
                    sync.Invoke(builder, null);
                    sb.Append(" dragReleased=").Append(!FirstPersonCamera.LookHeld);
                }
                else
                {
                    sb.Append(" drag=MISSING");
                }
            }

            cam.RestoreLookState(saved);
            await Frames(1);
        }
        finally
        {
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Why the injection behaves the way it does: reports focus, cursor lock, the
    /// device's own right button / delta and the look change per frame.
    /// </summary>
    public static async Task<string> Diag()
    {
        var sb = new System.Text.StringBuilder();
        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        Mouse mouse = Mouse.current;
        if (cam == null || mouse == null)
        {
            return "no camera/mouse";
        }

        sb.Append("focus=").Append(Application.isFocused);
        sb.Append(" lock=").Append(Cursor.lockState);
        sb.Append(" held=").Append(FirstPersonCamera.LookHeld);
        Quaternion start = cam.transform.rotation;
        for (int i = 0; i < 4; i++)
        {
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(30f, 0f));
            InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState
            {
                position = mouse.position.ReadValue(),
                delta = Vector2.zero,
                buttons = 2,
            });
            await Task.Delay(32);
            sb.Append(" |f").Append(i)
                .Append(" lock=").Append(Cursor.lockState)
                .Append(" rmb=").Append(Mouse.current.rightButton.isPressed)
                .Append(" d=").Append(Mouse.current.delta.ReadValue().x.ToString("F1"))
                .Append(" turn=").Append(Quaternion.Angle(start, cam.transform.rotation).ToString("F2"));
        }

        InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState
        {
            position = mouse.position.ReadValue(),
        });
        return sb.ToString();
    }

    /// <summary>Advance N frames with a hard mouse delta queued through the Input System.</summary>
    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(30f, 0f));
            }

            await Task.Delay(32);
        }

        Mouse current = Mouse.current;
        if (current != null)
        {
            InputSystem.QueueDeltaStateEvent(current.delta, Vector2.zero);
        }
    }

    /// <summary>
    /// The builder side of the gesture (the real button cannot be injected while
    /// the Editor window is unfocused — the Input System resets the devices):
    /// the LEFT press starts the drag, the release closes it, keeps the shape and
    /// places nothing, and the view hold follows the button. The full install
    /// path is in BuildShapeProbe.
    /// </summary>
    public static Task<string> RunGesture()
    {
        var sb = new System.Text.StringBuilder();
        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (cam == null || builder == null || builder.Zone == null || camera == null)
        {
            return Task.FromResult("no camera/builder/zone");
        }

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        FirstPersonCamera.LookState saved = cam.CaptureLookState();

        builder.ClearAll();
        Vector3 siteEye = builder.Zone.RenderToSite(camera.transform.position);
        float padTop = builder.Zone.PadTopYAt(new Vector2(siteEye.x, siteEye.z));
        builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(2.5f, 3f, false),
            new Vector3(siteEye.x, padTop, siteEye.z), -1, false);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(new Vector3(1f, 0f, 0f)),
            builder.Zone.transform.up);

        builder.SelectedPreset = builder.DefaultPreset(PartKind.Shelf);
        builder.HasSelection = true;
        Invoke(builder, "UpdateShelfPlacement");

        float arc0 = Field<float>(builder, "shelfCandidateArc");
        Invoke(builder, "TryBeginPartDrag");
        sb.Append("dragStarted=").Append(Field<object>(builder, "shelfDrag") != null);
        sb.Append(" heldWithoutButton=").Append(FirstPersonCamera.LookHeld);

        FieldSet(builder, "shelfPendingArc", arc0 + 0.3f);
        Invoke(builder, "UpdatePartDrag");          // the button is up: the release
        sb.Append(" dragClosed=").Append(Field<object>(builder, "shelfDrag") == null);
        sb.Append(" keptShape=")
            .Append(Mathf.Abs(Field<float>(builder, "shelfPendingArc") - (arc0 + 0.3f)) < 1e-3f);
        sb.Append(" placed=").Append(builder.Parts.Count == 1);
        Invoke(builder, "SyncDragLook");
        sb.Append(" heldAfterRelease=").Append(FirstPersonCamera.LookHeld);

        builder.ClearAll();
        builder.HasSelection = false;
        camera.transform.position = previousPosition;
        camera.transform.rotation = previousRotation;
        cam.RestoreLookState(saved);
        return Task.FromResult(sb.ToString());
    }

    /// <summary>Queue a full mouse state with only the right button changed.</summary>
    private static void SetRightButton(bool down)
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
        {
            return;
        }

        var state = new UnityEngine.InputSystem.LowLevel.MouseState
        {
            position = mouse.position.ReadValue(),
            delta = Vector2.zero,
            buttons = down ? (ushort)2 : (ushort)0,
        };
        InputSystem.QueueStateEvent(mouse, state);
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    private static void FieldSet(object target, string name, object value)
    {
        target.GetType().GetField(name, Flags)?.SetValue(target, value);
    }
}
