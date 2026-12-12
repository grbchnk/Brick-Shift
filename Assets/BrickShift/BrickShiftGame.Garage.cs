using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        internal bool SelectingWorkshopWithPad => workshopPadActive && padMenu == WorkshopPadMenu.Workshop;

        bool UpdateGarage(Keyboard keyboard)
        {
            if (!hud.GarageOpen) return false;
            pendingWorkshopClick = false;
            pointerDraggingPart = false;
            hud.RefreshGarageThumbnail();
            Gamepad pad = Gamepad.current;
            if (keyboard?.escapeKey.wasPressedThisFrame == true || pad?.buttonEast.wasPressedThisFrame == true)
            {
                SetPadMenu(WorkshopPadMenu.Build);
                return true;
            }

            Vector2 navigation = pad?.dpad.ReadValue() ?? Vector2.zero;
            if (pad != null && navigation == Vector2.zero) navigation = pad.leftStick.ReadValue();
            bool confirm = pad?.buttonSouth.wasPressedThisFrame == true;
            if (confirm || navigation.sqrMagnitude >= .24f)
            {
                if (padMenu != WorkshopPadMenu.Presets) SetPadMenu(WorkshopPadMenu.Presets);
                workshopPadActive = true;
                ButtonMenu(confirm, PadStep(navigation));
            }
            else PadStep(Vector2.zero);
            return true;
        }
    }
}
