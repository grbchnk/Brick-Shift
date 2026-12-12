using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        Vector3 orbitDestination, orbitOrigin;
        float orbitStarted;
        const float FocusDuration = .42f;

        readonly DriveChaseCamera driveCamera = new();
        float driveZoom = 1;
        bool driveMouseDrag;

        void UpdateWorkshopFocus(bool immediate)
        {
            if (pointerDraggingPart)
            {
                orbitCenter = orbitOrigin = orbitDestination = pointerDragFocus;
                return;
            }
            Vector3 destination = pickedSelection != null ? pickedBounds.center :
                assembly.Find(heldSourceId)?.Bounds.center ??
                (SelectionCount > 0 ? SelectionBounds().center : AssemblyBounds().center);
            if (immediate)
            {
                orbitCenter = orbitOrigin = orbitDestination = destination;
                return;
            }
            if (destination != orbitDestination)
            {
                orbitOrigin = orbitCenter;
                orbitDestination = destination;
                orbitStarted = Time.unscaledTime;
            }
            float t = Mathf.Clamp01((Time.unscaledTime - orbitStarted) / FocusDuration);
            // Cubic Bézier with the two interior control points at the endpoints.
            float eased = t * t * (3 - 2 * t);
            orbitCenter = Vector3.LerpUnclamped(orbitOrigin, orbitDestination, eased);
        }

        Bounds AssemblyBounds()
        {
            if (assembly.Parts.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);
            Bounds bounds = assembly.Parts[0].Bounds;
            foreach (VehiclePart part in assembly.Parts) bounds.Encapsulate(part.Bounds);
            return bounds;
        }

        void ReadDriveCamera()
        {
            float dt = Time.unscaledDeltaTime;
            Vector2 look = GamePreferences.CameraMotion(Gamepad.current?.rightStick.ReadValue() ?? Vector2.zero);
            look *= new Vector2(155 * dt, -105 * dt);
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                bool heldOrbit = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
                bool overHud = hud.Covers(mouse.position.ReadValue());
                if (!heldOrbit) driveMouseDrag = false;
                else if (!overHud && (mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame))
                    driveMouseDrag = true;
                if (driveMouseDrag)
                {
                    Vector2 delta = GamePreferences.CameraMotion(mouse.delta.ReadValue()) * .24f;
                    look += new Vector2(delta.x, -delta.y);
                }
                if (!overHud)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    driveZoom = Mathf.Clamp(driveZoom * Mathf.Pow(.87f, WheelNotches(scroll)), .67f, 1.65f);
                }
            }
            driveCamera.Orbit(look, driveMouseDrag);
        }

        void UpdateDriveCamera(bool immediate)
        {
            TestVehicle.ReadDrivingInput(out float throttle, out _, out _, out _);
            driveCamera.Update(view, runner, track, looseParts, throttle, runner.SteeringInput, driveZoom,
                Time.unscaledDeltaTime, immediate);
        }

        static float WheelNotches(float scroll) => Mathf.Clamp(Mathf.Abs(scroll) >= 12 ? scroll / 120 : scroll, -6, 6);
    }
}
