using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        Texture2D hueTexture, colorTexture;
        RectTransform hueMarker, colorMarker;
        Button transparencyButton, applyCustomColor;
        InputField paintCode;
        Image customSwatch;
        float hue, saturation, brightness;
        Color32 pickedColor;
        bool colorChanged;
        bool SelectionTransparent => game.SelectedParts.All(part => SelectionPaint(part).a < 1);

        internal bool EditingPaintCode => paintCode.isFocused;

        void CreateColorPicker()
        {
            colorTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            hueTexture = new Texture2D(1, 7, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i <= 6; i++) hueTexture.SetPixel(0, i, Color.HSVToRGB(i / 6f, 1, 1));
            hueTexture.Apply();
            colorMarker = PickerArea("Насыщенность и яркость", 12, 226, colorTexture, point =>
            {
                saturation = point.x;
                brightness = point.y;
                PickFromSpectrum();
            });
            hueMarker = PickerArea("Оттенок", 248, 24, hueTexture, point =>
            {
                hue = point.y;
                PickFromSpectrum();
            });
            customSwatch = Block(paintPalette, "Образец", TopLeft, 12, -266, 37, 43, Color.white).GetComponent<Image>();
            paintCode = GarageField(paintPalette, "HEX", "#RRGGBB", 55, -266, 104, 7);
            paintCode.textComponent.fontSize = 15;
            paintCode.onValueChanged.AddListener(EditHex);
            transparencyButton = Action(paintPalette, "Прозрачность", TopLeft, 165, -266, 107, 43, () =>
            {
                game.PaintPart(null, transparent: !SelectionTransparent);
            }, 13);
            BindHover(transparencyButton.gameObject, "Изменить прозрачность");
            applyCustomColor = Action(paintPalette, "Применить", TopLeft, 142, -325, 130, 34, () =>
            {
                ClosePaintPalette();
                if (colorChanged) game.PaintPart(null, pickedColor);
            }, 15);
            Tint(applyCustomColor, WorkshopPalette.Gold);
        }

        RectTransform PickerArea(string name, float x, float width, Texture2D texture, Action<Vector2> pick)
        {
            var image = Picture(paintPalette, name, TopLeft, x, -140, width, 112);
            image.texture = texture;
            image.raycastTarget = true;
            // Endpoints are texel centers, keeping the gradient linear edge to edge.
            image.uvRect = new Rect(.5f / texture.width, .5f / texture.height,
                1 - 1f / texture.width, 1 - 1f / texture.height);
            var trigger = image.gameObject.AddComponent<EventTrigger>();
            foreach (var type in new[] { EventTriggerType.PointerDown, EventTriggerType.Drag })
            {
                var entry = new EventTrigger.Entry { eventID = type };
                entry.callback.AddListener(data =>
                {
                    var pointer = (PointerEventData)data;
                    if (pointer.button != PointerEventData.InputButton.Left) return;
                    var area = image.rectTransform;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(area, pointer.position,
                        pointer.pressEventCamera, out Vector2 local);
                    pick(Rect.PointToNormalized(area.rect, local));
                });
                trigger.triggers.Add(entry);
            }
            bool strip = texture == hueTexture;
            var marker = Block(image.rectTransform, "Маркер", BottomLeft, 0, 0, strip ? 30 : 12,
                strip ? 6 : 12, WorkshopPalette.Ink);
            marker.pivot = Vector2.one * .5f;
            marker.GetComponent<Image>().raycastTarget = false;
            Block(marker, "Обводка", TopLeft, 2, -2, strip ? 26 : 8, strip ? 2 : 8, Color.white)
                .GetComponent<Image>().raycastTarget = false;
            return marker;
        }

        void ResetColorPicker()
        {
            pickedColor = SelectionPaint(game.Selected);
            Color.RGBToHSV(pickedColor, out hue, out saturation, out brightness);
            colorChanged = false;
            RefreshSpectrum(true);
        }

        void RefreshTransparency()
        {
            bool enabled = SelectionTransparent;
            Tint(transparencyButton, enabled ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            transparencyButton.GetComponentInChildren<Text>().text = enabled ? "Прозрачный" : "Непрозрачный";
            customSwatch.color = WithAlpha(pickedColor, enabled ? .5f : 1);
        }

        void EditHex(string code)
        {
            if (code.StartsWith("#", StringComparison.Ordinal)) code = code[1..];
            bool valid = ColorUtility.TryParseHtmlString("#" + code, out Color color) && code.Length == 6;
            applyCustomColor.interactable = valid;
            paintCode.textComponent.color = valid ? WorkshopPalette.Ink : WorkshopPalette.Error;
            if (!valid) return;
            pickedColor = color;
            colorChanged = true;
            Color.RGBToHSV(color, out hue, out saturation, out brightness);
            RefreshSpectrum(false);
        }

        void PickFromSpectrum()
        {
            pickedColor = Color.HSVToRGB(hue, saturation, brightness);
            colorChanged = true;
            RefreshSpectrum(true);
        }

        void RefreshSpectrum(bool updateText)
        {
            if (updateText)
            {
                paintCode.SetTextWithoutNotify("#" + ColorUtility.ToHtmlStringRGB(pickedColor));
                paintCode.textComponent.color = WorkshopPalette.Ink;
                applyCustomColor.interactable = true;
            }
            colorTexture.SetPixel(0, 0, Color.black);
            colorTexture.SetPixel(1, 0, Color.black);
            colorTexture.SetPixel(0, 1, Color.white);
            colorTexture.SetPixel(1, 1, Color.HSVToRGB(hue, 1, 1));
            colorTexture.Apply();
            colorMarker.anchoredPosition = new Vector2(saturation * 226, brightness * 112);
            hueMarker.anchoredPosition = new Vector2(12, hue * 112);
            RefreshTransparency();
        }
    }
}
