using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    internal enum WorkshopPadMenu { Build, Catalog, Part, Paint, Workshop, Presets }

    public sealed partial class BrickShiftGame
    {
        WorkshopPadMenu padMenu;
        bool workshopPadActive;
        int padMenuIndex;
        Vector2Int padPreviousDirection;
        float padRepeatAt;
        float workshopPadLastInput;
        VehiclePart padHeld, padSnap;
        int padTurn;
        readonly List<VehiclePart> padPlacements = new();
        readonly HashSet<(Vector3Int Position, Quaternion Rotation)> padPositions = new();
        Vector3 padPlacementFocus;
        bool padSnapDirty = true;

        bool UpdateWorkshopPad()
        {
            Gamepad pad = Gamepad.current;
            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            bool desktopAction = keyboard?.anyKey.wasPressedThisFrame == true ||
                (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame ||
                mouse.middleButton.wasPressedThisFrame || mouse.scroll.ReadValue().sqrMagnitude > 0));
            bool desktopMotion = mouse != null && mouse.delta.ReadValue().sqrMagnitude > 1 &&
                Time.unscaledTime - workshopPadLastInput > .4f;
            Vector2 look = pad?.rightStick.ReadValue() ?? Vector2.zero;
            Vector2 navigation = pad?.dpad.ReadValue() ?? Vector2.zero;
            if (pad != null && navigation == Vector2.zero) navigation = pad.leftStick.ReadValue();
            float zoom = pad == null ? 0 : pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
            bool pressed = pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
                pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame ||
                pad.startButton.wasPressedThisFrame || pad.leftShoulder.wasPressedThisFrame ||
                pad.rightShoulder.wasPressedThisFrame || pad.leftStickButton.wasPressedThisFrame);
            bool padInput = pressed || navigation.sqrMagnitude >= .24f || look.sqrMagnitude >= .03f || Mathf.Abs(zoom) >= .02f;
            if (padInput) workshopPadLastInput = Time.unscaledTime;

            if (pad == null || (!padInput && (desktopAction || desktopMotion)))
            {
                if (workshopPadActive)
                {
                    workshopPadActive = false;
                    SetPadMenu(WorkshopPadMenu.Build);
                    hud.Refresh();
                    InvalidateSnap();
                }
                return false;
            }

            if (!workshopPadActive && !padInput) return false;

            workshopPadActive = true;
            if (pad.startButton.wasPressedThisFrame)
                SetPadMenu(padMenu == WorkshopPadMenu.Workshop ? WorkshopPadMenu.Build : WorkshopPadMenu.Workshop);
            else if (pad.buttonWest.wasPressedThisFrame)
                SetPadMenu(padMenu == WorkshopPadMenu.Catalog ? WorkshopPadMenu.Build : WorkshopPadMenu.Catalog);
            else if (pad.buttonNorth.wasPressedThisFrame && held == null && Selected != null)
                SetPadMenu(padMenu == WorkshopPadMenu.Part ? WorkshopPadMenu.Build : WorkshopPadMenu.Part);
            else if (pad.buttonEast.wasPressedThisFrame && padMenu != WorkshopPadMenu.Build)
            {
                SetPadMenu(padMenu == WorkshopPadMenu.Paint ? WorkshopPadMenu.Part :
                    padMenu == WorkshopPadMenu.Presets ? WorkshopPadMenu.Workshop : WorkshopPadMenu.Build);
                hud.ShowPadStatus(padMenu, held != null, Selected != null);
                return true;
            }

            float dt = Time.unscaledDeltaTime;
            look = GamePreferences.CameraMotion(look);
            if (look != Vector2.zero) changingView = false;
            yaw += look.x * 140 * dt;
            if (look.y != 0) pitch = Mathf.Clamp(pitch - look.y * 105 * dt, -90, 90);
            zoomGoal = Mathf.Clamp(zoomGoal * Mathf.Exp(-zoom * 1.65f * dt), 1.1f, 66);
            if (pad.leftStickButton.wasPressedThisFrame) FitCamera();
            UpdateCamera(false);

            Vector2Int step = PadStep(navigation);
            if (padMenu != WorkshopPadMenu.Build)
            {
                NavigatePadMenu(pad, step);
                if (runner == null) hud.ShowPadStatus(padMenu, held != null, Selected != null);
                return true;
            }

            if (held != null)
            {
                if (pad.leftShoulder.wasPressedThisFrame) ChangeHeldTurn(1);
                if (pad.rightShoulder.wasPressedThisFrame) FlipPart();
                UpdatePadPlacement(step);
                if (pad.buttonEast.wasPressedThisFrame) CancelHeld();
                else if (pad.buttonSouth.wasPressedThisFrame)
                {
                    if (snapped != null) PlaceHeld();
                    else
                    {
                        hud.SetStatus("Нет свободного совместимого крепления.", true);
                        return true;
                    }
                }
            }
            else if (pad.buttonEast.wasPressedThisFrame)
                SelectWorkshopPart(null);
            else if (step != Vector2Int.zero)
                SelectWorkshopPart(FindPadPart(step));
            else if (pad.buttonSouth.wasPressedThisFrame)
            {
                if (Selected == null) SelectWorkshopPart(FindPadPart(Vector2Int.zero));
                else
                {
                    padPlacementFocus = Selected.Bounds.center;
                    PickUpPart();
                }
            }
            else if (Selected != null)
            {
                if (pad.leftShoulder.wasPressedThisFrame) RotatePart();
                if (pad.rightShoulder.wasPressedThisFrame) FlipPart();
            }
            hud.ShowPadStatus(padMenu, held != null, Selected != null);
            return true;
        }

        void SetPadMenu(WorkshopPadMenu menu)
        {
            if (menu != WorkshopPadMenu.Paint) hud.ClosePaintPalette();
            if (menu != WorkshopPadMenu.Presets) hud.ClosePadPresets();
            padMenu = menu;
            padMenuIndex = 0;
            hud.FocusPadButton(null, false);
        }

        void NavigatePadMenu(Gamepad pad, Vector2Int step)
        {
            if (padMenu == WorkshopPadMenu.Catalog)
            {
                if (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame)
                {
                    hud.StepPadCategory(pad.leftShoulder.wasPressedThisFrame ? -1 : 1);
                    padMenuIndex = 0;
                }
            }

            ButtonMenu(pad.buttonSouth.wasPressedThisFrame, step);
        }

        void ButtonMenu(bool confirm, Vector2Int step)
        {
            var buttons = hud.PadButtons(padMenu, out int columns);
            if (buttons.Length == 0)
            {
                SetPadMenu(WorkshopPadMenu.Build);
                return;
            }
            int previous = Mathf.Clamp(padMenuIndex, 0, buttons.Length - 1);
            int next = previous;
            if (step.y != 0)
                next = Mathf.Clamp(next - step.y * columns, 0, buttons.Length - 1);
            else if (step.x != 0)
                next = (next + step.x + buttons.Length) % buttons.Length;
            padMenuIndex = next;
            bool catalog = padMenu == WorkshopPadMenu.Catalog;
            hud.FocusPadButton(buttons[next], catalog);
            if (!confirm) return;

            WorkshopPadMenu source = padMenu;
            padPlacementFocus = Selected?.Bounds.center ?? orbitCenter;
            buttons[next].onClick.Invoke();
            if (hud.PadPaintOpen) SetPadMenu(WorkshopPadMenu.Paint);
            else if (hud.PadPresetsOpen) SetPadMenu(WorkshopPadMenu.Presets);
            else if (source == WorkshopPadMenu.Paint && Selected != null) SetPadMenu(WorkshopPadMenu.Part);
            else if (source != WorkshopPadMenu.Part || held != null || Selected == null)
                SetPadMenu(WorkshopPadMenu.Build);
        }

        Vector2Int PadStep(Vector2 direction)
        {
            Vector2Int step = direction.sqrMagnitude < .24f ? Vector2Int.zero :
                Mathf.Abs(direction.x) > Mathf.Abs(direction.y) ?
                    new Vector2Int(direction.x > 0 ? 1 : -1, 0) : new Vector2Int(0, direction.y > 0 ? 1 : -1);
            float now = Time.unscaledTime;
            if (step != padPreviousDirection)
            {
                padPreviousDirection = step;
                padRepeatAt = now + .34f;
                return step;
            }
            if (now < padRepeatAt || step == Vector2Int.zero) return Vector2Int.zero;
            padRepeatAt = now + .12f;
            return step;
        }

        void SelectWorkshopPart(VehiclePart part)
        {
            SetSelection(part?.Id ?? 0);
        }

        readonly List<VehiclePart> visiblePadParts = new();
        VehiclePart FindPadPart(Vector2Int step)
        {
            VehiclePart current = Selected;
            visiblePadParts.Clear();
            foreach (var part in assembly.Parts)
                if (!fadedParts.ContainsKey(part.Id)) visiblePadParts.Add(part);
            int index = PickProjected(visiblePadParts, current, step, orbitCenter);
            return index < 0 ? current : visiblePadParts[index];
        }

        int PickProjected(IReadOnlyList<VehiclePart> choices, VehiclePart current, Vector2Int step, Vector3 focus)
        {
            Vector3 screen = view.WorldToScreenPoint(current?.Bounds.center ?? focus);
            Vector2 direction = step;
            float best = float.PositiveInfinity;
            int result = -1;
            int currentIndex = -1;
            for (int i = 0; i < choices.Count; i++)
            {
                VehiclePart item = choices[i];
                if (item == current) { currentIndex = i; continue; }
                Vector3 point = view.WorldToScreenPoint(item.Bounds.center);
                if (point.z <= 0) continue;
                Vector2 delta = point - screen;
                float along = Vector2.Dot(delta, direction);
                if (step != Vector2Int.zero && along < 1) continue;
                float score = delta.magnitude;
                if (step != Vector2Int.zero) score *= 1 + 2 * (1 - along / Mathf.Max(score, 1));
                if (score >= best) continue;
                best = score;
                result = i;
            }
            if (result < 0 && currentIndex >= 0 && choices.Count > 1)
            {
                int offset = step.x + step.y;
                result = (currentIndex + offset + choices.Count) % choices.Count;
            }
            return result;
        }

        void UpdatePadPlacement(Vector2Int step)
        {
            if (padSnapDirty || padHeld != held || padTurn != heldTurn)
            {
                Vector3 focus = held == padHeld && padSnap != null ? padSnap.Bounds.center : padPlacementFocus;
                padHeld = held;
                padTurn = heldTurn;
                padSnapDirty = false;
                padPlacements.Clear();
                padPositions.Clear();
                if (assembly.Parts.Count == 0)
                {
                    var first = held.At(heldGroup == null ? Vector3.zero : held.Position, HeldOrientation());
                    if (assembly.CanPlace(first, heldGroup, mirrorX)) padPlacements.Add(first);
                }
                foreach (VehiclePart target in assembly.Parts)
                {
                    if (fadedParts.ContainsKey(target.Id)) continue;
                    for (int i = 0; i < target.Spec.Mounts.Count; i++)
                    foreach (var (candidate, _) in SnapHeldAt(target.Id, i, target.WorldMount(i)))
                    {
                        var key = (Vector3Int.RoundToInt(candidate.Position * 2000), candidate.Rotation);
                        if (padPositions.Contains(key) || !assembly.CanPlace(candidate, heldGroup, mirrorX)) continue;
                        padPositions.Add(key);
                        padPlacements.Add(candidate);
                    }
                }
                int index = PickProjected(padPlacements, null, Vector2Int.zero, focus);
                padSnap = index < 0 ? null : padPlacements[index];
            }
            if (step != Vector2Int.zero)
            {
                int index = PickProjected(padPlacements, padSnap, step, padPlacementFocus);
                if (index >= 0) padSnap = padPlacements[index];
            }
            ShowSnap(padSnap, padSnap == null ? HoldingPose(view.ViewportPointToRay(new Vector3(.5f, .5f))) : null);
        }

        void UpdateRunPad()
        {
            Gamepad pad = Gamepad.current;
            if (pad == null) return;
            if (pad.startButton.wasPressedThisFrame)
                ReturnToBench();
            else if (pad.buttonNorth.wasPressedThisFrame)
                ResetRun();
            else if (!StrengthMode && !RampMode && pad.buttonWest.wasPressedThisFrame)
                RestartRunHere();
            else if (StrengthMode && !aimingStrike)
                UpdateStrengthPad(pad);
        }

        void UpdateStrengthPad(Gamepad pad)
        {
            float dt = Time.unscaledDeltaTime;
            Vector2 look = GamePreferences.CameraMotion(pad.rightStick.ReadValue());
            strengthYaw += look.x * 140 * dt;
            strengthPitch = Mathf.Clamp(strengthPitch - look.y * 105 * dt, -80, 80);
            float zoom = pad.leftTrigger.ReadValue() - pad.rightTrigger.ReadValue();
            strengthDistance = Mathf.Clamp(strengthDistance * Mathf.Exp(zoom * dt * 1.5f), 1.1f, 66);
            Vector2Int step = PadStep(pad.dpad.ReadValue());
            if (step.x != 0 && assembly.Parts.Count != 0)
            {
                int index = 0;
                while (index < assembly.Parts.Count && assembly.Parts[index].Id != strikePart) index++;
                if (index == assembly.Parts.Count) index = step.x > 0 ? -1 : 0;
                VehiclePart part = assembly.Parts[(index + step.x + assembly.Parts.Count) % assembly.Parts.Count];
                strikePart = part.Id;
                strikeKind = part.Kind;
                strikePoint = part.Spec.Bounds.center;
                showStrikeUntil = 0;
                hud.RefreshStrength(true);
            }
            if (step.y != 0)
            {
                float factor = SimulationScale.Active.ForceFactor;
                hud.SetStrikeParameters(Mathf.Clamp(hud.StrikeForce + step.y * factor, .01f * factor, 500 * factor),
                    hud.StrikeDirection);
            }
            if (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame)
            {
                float angle = pad.leftShoulder.wasPressedThisFrame ? -45 : 45;
                hud.SetStrikeDirection(Quaternion.AngleAxis(angle, Vector3.up) * hud.StrikeDirection);
            }
            if (pad.buttonWest.wasPressedThisFrame) hud.DropAtSettings();
            if (pad.buttonSouth.wasPressedThisFrame && StrikeTarget != null)
                FireStrengthStrike(hud.StrikeForce, hud.StrikeDirection, ArrowLength(hud.StrikeForce));
            if (step != Vector2Int.zero || look.sqrMagnitude > .025f || Mathf.Abs(zoom) > .02f ||
                pad.buttonSouth.wasPressedThisFrame || pad.buttonWest.wasPressedThisFrame)
                hud.SetStatus("← / → — цель   ·   ↑ / ↓ — сила   ·   L1 / R1 — угол   ·   ✕ — удар   ·   □ — сброс", false);
        }
    }
}
