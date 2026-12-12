using UnityEngine;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        bool pendingWorkshopClick;
        int pressedPartId;
        Vector2 workshopPressPoint;
        bool pointerDraggingPart;
        Vector3 pointerDragFocus;
        int[] selectionBeforePointerDrag;
        internal bool DraggingPart => pointerDraggingPart;

        void StartPointerDrag(Vector2 point, bool leftHeld, bool leftReleased)
        {
            if (!pendingWorkshopClick || pressedPartId == 0 || (!leftHeld && !leftReleased)) return;
            float threshold = Mathf.Clamp(Screen.height * .0075f, 5, 12);
            if ((point - workshopPressPoint).sqrMagnitude < threshold * threshold) return;
            pendingWorkshopClick = false;
            int[] previousSelection = selectionIds.ToArray();
            if (!selectionIds.Contains(pressedPartId)) SetSelection(pressedPartId);
            if (!CanMoveSelection) return;
            selectionBeforePointerDrag = previousSelection;
            pointerDragFocus = orbitCenter;
            pointerDraggingPart = true;
            PickUpPart();
        }

        void HandleWorkshopClick(int hitId, Vector2 point, bool leftDown, bool leftReleased, bool shift)
        {
            if (pointerDraggingPart)
            {
                if (leftReleased && !PlaceHeld(repeat: shift)) CancelHeld();
                return;
            }
            if (held != null)
            {
                if (leftDown && !PlaceHeld(repeat: shift))
                    hud.SetStatus(held.IsWheel ? "Подведите колесо к свободному краю оси." :
                        "Наведите деталь на свободное совместимое крепление.", true);
                return;
            }
            if (leftDown)
            {
                if (shift)
                {
                    if (hitId != 0) SetSelection(hitId, toggle: true);
                    return;
                }
                pendingWorkshopClick = true;
                pressedPartId = hitId;
                workshopPressPoint = point;
            }
            if (!leftReleased || !pendingWorkshopClick) return;
            pendingWorkshopClick = false;
            if (pressedPartId != 0 && selectionIds.Contains(pressedPartId)) PickUpPart();
            else SetSelection(pressedPartId);
        }
    }
}
