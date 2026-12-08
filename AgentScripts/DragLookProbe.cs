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

            // 3. Builder plumbing: the hold follows the drag state exactly.
            if (builder != null)
            {
                Type stateType = typeof(SpacecraftBuilder).GetNestedType("ShelfAimState", BindingFlags.NonPublic);
                FieldInfo aimField = typeof(SpacecraftBuilder).GetField("shelfAim", Flags);
                MethodInfo sync = typeof(SpacecraftBuilder).GetMethod("SyncDragLook", Flags);
                object stub = stateType != null ? Activator.CreateInstance(stateType, true) : null;
                if (aimField != null && stub != null && sync != null)
                {
                    object previous = aimField.GetValue(builder);
                    aimField.SetValue(builder, stub);
                    sync.Invoke(builder, null);
                    sb.Append(" dragHeld=").Append(FirstPersonCamera.LookHeld);
                    aimField.SetValue(builder, previous);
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
    /// The real gesture: start the shelf drag through the builder, hold the right
    /// mouse button for a few frames and check that the view stays frozen for the
    /// whole drag, then that releasing the button commits and unfreezes it.
    /// </summary>
    public static async Task<string> RunGesture()
    {
        var sb = new System.Text.StringBuilder();
        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Mouse mouse = Mouse.current;
        if (cam == null || builder == null || builder.Zone == null || mouse == null)
        {
            return "no camera/builder/zone/mouse";
        }

        FirstPersonCamera.LookState saved = cam.CaptureLookState();
        CursorLockMode previousLock = Cursor.lockState;
        bool previousVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        try
        {
            builder.ClearAll();
            Vector3 basePoint = builder.Zone.VesselSpawnLocal;
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 1f, false),
                basePoint, -1, false);

            Vector3 siteEye = basePoint + new Vector3(0f, 0.5f, 0f);
            cam.transform.position = builder.Zone.SiteToRender(siteEye);
            cam.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(new Vector3(1f, 0f, 0.2f).normalized),
                builder.Zone.transform.up);

            builder.SelectedPreset = builder.DefaultPreset(PartKind.Shelf);
            builder.HasSelection = true;
            Invoke(builder, "UpdateShelfPlacement");
            Invoke(builder, "BeginShelfAim");
            Invoke(builder, "SyncDragLook");
            sb.Append("aimStarted=").Append(Field<object>(builder, "shelfAim") != null);
            sb.Append(" heldAtStart=").Append(FirstPersonCamera.LookHeld);

            SetRightButton(true);
            await Frames(1);                 // the drag runs its first real frame
            Quaternion dragStart = cam.transform.rotation;
            await Frames(5);                 // deltas keep coming: the view must not move
            sb.Append(" turning=").Append(Quaternion.Angle(dragStart, cam.transform.rotation).ToString("F3"));
            sb.Append(" stillHeld=").Append(FirstPersonCamera.LookHeld);
            sb.Append(" dragAlive=").Append(Field<object>(builder, "shelfAim") != null);

            SetRightButton(false);
            await Frames(2);
            sb.Append(" afterRelease=").Append(FirstPersonCamera.LookHeld);
            sb.Append(" placed=").Append(builder.Parts.Count == 2);
            sb.Append(" aimCleared=").Append(Field<object>(builder, "shelfAim") == null);

            builder.ClearAll();
            cam.RestoreLookState(saved);
            await Frames(1);
        }
        finally
        {
            SetRightButton(false);
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
        }

        return sb.ToString();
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
}
