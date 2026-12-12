using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        Button padFocusedButton, padGarageButton, padClearButton, padCatalogColor;
        RectTransform padFocusFrame;

        internal bool PadPaintOpen => paintPalette.gameObject.activeSelf;
        internal bool PadPresetsOpen => GarageOpen;
        internal void ClosePadPresets() => CloseGarage();

        internal void StepPadCategory(int direction) =>
            ShowCategory((PartCategory)(((int)category + direction + tabs.Length) % tabs.Length));

        internal Button[] PadButtons(WorkshopPadMenu mode, out int columns)
        {
            columns = 1;
            switch (mode)
            {
                case WorkshopPadMenu.Catalog:
                    if (category == PartCategory.Modules) return moduleCards.Select(c => c.Button).ToArray();
                    columns = 3;
                    return CatalogOrder(category).Select(kind => cards[kind]).ToArray();
                case WorkshopPadMenu.Part:
                    columns = 12;
                    return partActions.GetComponentsInChildren<Button>()
                        .Concat(partProperties.GetComponentsInChildren<Button>())
                        .Where(button => button.interactable).ToArray();
                case WorkshopPadMenu.Paint:
                    columns = 7;
                    return PaintColors.Select(color => paintButtons[color.Paint]).Append(transparencyButton)
                        .Append(padCatalogColor).Append(applyCustomColor).ToArray();
                case WorkshopPadMenu.Workshop:
                    return new[] { start, rampStart, strengthStart, optionsButton, padGarageButton, undo, redo, symmetry, padClearButton }
                        .Where(button => button.interactable && button.gameObject.activeInHierarchy).ToArray();
                case WorkshopPadMenu.Presets:
                    return GarageButtons();
                default:
                    return Array.Empty<Button>();
            }
        }

        void CreatePadFocus()
        {
            padFocusFrame = MakeRect(root, "Gamepad focus", TopLeft, 0, 0, 0, 0);
            for (int i = 0; i < 4; i++)
            {
                var edge = MakeRect(padFocusFrame, "Focus edge", TopLeft, 0, 0, 0, 0);
                var line = edge.gameObject.AddComponent<Image>();
                line.color = WorkshopPalette.Gold;
                line.raycastTarget = false;
                bool horizontal = i < 2;
                float side = i % 2;
                edge.pivot = new Vector2(side, side);
                edge.anchorMin = horizontal ? new Vector2(0, side) : new Vector2(side, 0);
                edge.anchorMax = horizontal ? new Vector2(1, side) : new Vector2(side, 1);
                edge.sizeDelta = horizontal ? new Vector2(0, 3) : new Vector2(3, 0);
            }
            padFocusFrame.gameObject.SetActive(false);
        }

        internal void FocusPadButton(Button button, bool catalog)
        {
            if (padFocusedButton != button && catalog && button != null)
            {
                float offset = -((RectTransform)button.transform).anchoredPosition.y;
                float visible = scroll.viewport.rect.height;
                float extent = Mathf.Max(0, contents.rect.height - visible);
                float top = contents.anchoredPosition.y;
                if (extent > 0)
                {
                    if (offset < top) top = offset;
                    else if (offset + CardHeight > top + visible) top = offset + CardHeight - visible;
                    scroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(top / extent);
                }
            }
            if (GarageOpen && button != null) ScrollGarageTo(button);
            padFocusedButton = button;
            UpdatePadFocus();
        }

        internal void UpdatePadFocus()
        {
            bool visible = !OptionsVisible && padFocusedButton != null &&
                padFocusedButton.gameObject.activeInHierarchy && game.Runner == null;
            padFocusFrame.gameObject.SetActive(visible);
            if (!visible) return;
            padFocusFrame.SetAsLastSibling();
            var rect = (RectTransform)padFocusedButton.transform;
            Vector3 upper = rect.TransformPoint(new Vector3(rect.rect.xMin, rect.rect.yMax));
            padFocusFrame.anchoredPosition = CanvasPoint(RectTransformUtility.WorldToScreenPoint(null, upper));
            padFocusFrame.sizeDelta = rect.rect.size;
        }

        internal void ShowPadStatus(WorkshopPadMenu mode, bool holding, bool selected)
        {
            string focus = padFocusedButton != null ? padFocusedButton.gameObject.name : "";
            string message = mode switch
            {
                WorkshopPadMenu.Catalog => "L1 / R1 — категории   ·   ✕ — взять   ·   ○ — к сборке",
                WorkshopPadMenu.Part or WorkshopPadMenu.Paint or WorkshopPadMenu.Workshop or WorkshopPadMenu.Presets =>
                    $"✕ — {focus}   ·   ○ — назад",
                _ => holding ? "Крестовина — крепление   ·   ✕ — поставить   ·   ○ — вернуть   ·   L1 / R1 — повернуть / перевернуть" :
                    selected ? "Крестовина — детали   ·   ✕ — переместить   ·   △ — свойства и действия   ·   □ — каталог" :
                    "Крестовина — детали   ·   □ — каталог   ·   Options — режимы   ·   Правый стик / L2 и R2 — камера"
            };
            SetStatus(message, false);
        }
    }
}
