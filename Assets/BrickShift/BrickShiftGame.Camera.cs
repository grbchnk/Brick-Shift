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

        float zoomGoal = 8.5f;
        Vector3 zoomShift, zoomTarget;
        int animationFrame = -1;
        float startYaw, startPitch, endYaw, endPitch, viewStarted;
        bool changingView, parallelView;

        internal void OrientView(float horizontal, float vertical)
        {
            startYaw = yaw;
            startPitch = pitch;
            endYaw = horizontal;
            endPitch = vertical;
            viewStarted = Time.unscaledTime;
            changingView = true;
        }

        internal void SwitchProjection()
        {
            parallelView = !parallelView;
            InvalidateSnap();
        }

        void ZoomAt(Vector2 point, float steps)
        {
            if (steps == 0) return;
            float next = Mathf.Clamp(zoomGoal * Mathf.Pow(.78f, Mathf.Clamp(steps, -6, 6)), 1.1f, 66);
            Ray ray = view.ScreenPointToRay(point);
            Vector3 center = orbitCenter + zoomShift;
            Vector3 anchor = Physics.Raycast(ray, out var hit, view.farClipPlane) && pickIds.ContainsKey(hit.collider)
                ? hit.point : view.ScreenToWorldPoint(new Vector3(point.x, point.y, orbitDistance));
            Vector3 offset = anchor - center;
            if (parallelView) offset = Vector3.ProjectOnPlane(offset, view.transform.forward);
            zoomTarget = zoomShift + offset * (1 - next / orbitDistance);
            zoomGoal = next;
        }

        void AnimateView(bool immediate)
        {
            if (animationFrame == Time.frameCount && !immediate) return;
            animationFrame = Time.frameCount;
            if (drawingBox || jointDrag != null || axisDragging) return;
            if (changingView)
            {
                float t = Mathf.SmoothStep(0, 1, (Time.unscaledTime - viewStarted) / .32f);
                yaw = Mathf.LerpAngle(startYaw, endYaw, t);
                pitch = Mathf.Lerp(startPitch, endPitch, t);
                if (t >= 1) changingView = false;
            }
            float blend = immediate ? 1 : 1 - Mathf.Exp(-17 * Time.unscaledDeltaTime);
            orbitDistance = Mathf.Lerp(orbitDistance, zoomGoal, blend);
            zoomShift = Vector3.Lerp(zoomShift, zoomTarget, blend);
            if (Mathf.Abs(orbitDistance - zoomGoal) < .0005f) orbitDistance = zoomGoal;
            if ((zoomTarget - zoomShift).sqrMagnitude < 1e-8f) zoomShift = zoomTarget;
        }

        void UpdateWorkshopFocus(bool immediate)
        {
            if (jointDrag != null || drawingBox || axisDragging) return;
            if (pointerDraggingPart)
            {
                orbitCenter = orbitOrigin = orbitDestination = pointerDragFocus;
                return;
            }
            Vector3 destination = beforePickup != null ? pickedBounds.center :
                assembly.Find(heldSourceId)?.Bounds.center ??
                (SelectionCount > 0 ? SelectionBounds().center : AssemblyBounds().center);
            if (immediate)
            {
                orbitCenter = orbitOrigin = orbitDestination = destination;
                return;
            }
            if (destination != orbitDestination)
            {
                zoomTarget = Vector3.zero;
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
