using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        static readonly Vector3[] worldAxes = { Vector3.right, Vector3.up, Vector3.forward };
        readonly List<PartConnection> previewLinks = new();
        readonly List<Vector3> previewPoints = new();
        Vector2 lastSnapPointer;
        bool axisDragging;
        int dragIndex;
        Vector3 dragOrigin, dragOffset;
        Vector2 dragStart, dragDirection;
        float lastTravel;
        internal bool DraggingAxis => axisDragging;

        void RefreshContacts(VehiclePart pose)
        {
            previewPoints.Clear();
            if (pose == null || assembly.Parts.Count == 0) return;
            assembly.PreviewConnections(pose, heldGroup, previewLinks);
            foreach (var link in previewLinks)
            {
                if (fadedParts.ContainsKey(link.PartA)) continue;
                previewPoints.Add(assembly.Find(link.PartA).WorldMount(link.MountA).Position);
                if (previewPoints.Count == 32) break;
            }
        }

        void DrawPositionTools()
        {
            hud.DrawContacts(view, previewPoints);
            bool show = axisDragging || (held == null && CanMoveSelection && jointDrag == null && !drawingBox);
            hud.ShowArrows(show);
            if (!show) return;
            Vector3 center = axisDragging ? dragOrigin + dragOffset : SelectionBounds().center;
            Vector3 screen = view.WorldToScreenPoint(center);
            for (int i = 0; i < 3; i++)
            {
                Vector2 direction = view.WorldToScreenPoint(center + worldAxes[i] * .01f) - screen;
                float alignment = Mathf.Abs(Vector3.Dot(view.transform.forward, worldAxes[i]));
                hud.PositionArrow(i, screen, direction.normalized, screen.z > view.nearClipPlane &&
                    alignment < .987f && (!axisDragging || i == dragIndex));
            }
        }

        bool StartAxisDrag(Vector2 pointer)
        {
            dragIndex = hud.ArrowAt(pointer);
            if (dragIndex < 0) return false;
            dragOrigin = SelectionBounds().center;
            dragDirection = (Vector2)(view.WorldToScreenPoint(dragOrigin + worldAxes[dragIndex] * .01f) -
                view.WorldToScreenPoint(dragOrigin));
            dragDirection.Normalize();
            dragStart = pointer;
            dragOffset = Vector3.zero;
            lastTravel = float.NaN;
            axisDragging = true;
            PickUpPart();
            return true;
        }

        // Closest point of a viewing ray to the selected world axis.
        float AxisParameter(Vector2 screen)
        {
            Ray ray = view.ScreenPointToRay(screen);
            Vector3 axis = worldAxes[dragIndex];
            float dot = Vector3.Dot(ray.direction, axis);
            return Vector3.Dot(ray.origin - dragOrigin, axis - dot * ray.direction) / Mathf.Max(.001f, 1 - dot * dot);
        }

        void UpdateAxisDrag(Mouse mouse, Keyboard keyboard)
        {
            if (mouse == null || keyboard?.escapeKey.wasPressedThisFrame == true || mouse.rightButton.wasPressedThisFrame ||
                (!mouse.leftButton.isPressed && !mouse.leftButton.wasReleasedThisFrame))
            {
                axisDragging = false;
                CancelHeld();
                return;
            }
            Vector2 origin = view.WorldToScreenPoint(dragOrigin);
            float pixels = Vector2.Dot(mouse.position.ReadValue() - dragStart, dragDirection);
            float travel = AxisParameter(origin + pixels * dragDirection);
            PreviewAxis(travel);
            if (!mouse.leftButton.wasReleasedThisFrame) return;
            axisDragging = false;
            if (dragOffset == Vector3.zero || !PlaceHeld()) CancelHeld();
        }

        void PreviewAxis(float travel)
        {
            float step = dragIndex == 1 ? PartSpec.Plate : PartSpec.Stud * .5f;
            float distance = Mathf.Round(Mathf.Clamp(travel, -66, 66) / step) * step;
            if (distance == lastTravel) return;
            lastTravel = distance;
            dragOffset = worldAxes[dragIndex] * distance;
            var pose = held.At(held.Position + dragOffset, held.Rotation);
            bool valid = assembly.CanPlace(pose, heldGroup, mirrorX);
            ShowSnap(valid ? pose : null, pose);
            if (valid && assembly.Parts.Count != 0 && previewPoints.Count == 0) ShowSnap(null, pose);
        }
    }
}
