using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        RectTransform visibilityBar, slicePanel, marquee;
        Button layersButton, restoreButton, exitIsolation, sliceDirection, sliceStep;
        Text sliceReadout, hiddenCount;
        Slider sliceSlider;
        bool syncingSlice;
        Image[] marqueeEdges;

        void CreateVisibilityControls()
        {
            visibilityBar = MakeRect(root, "Workshop visibility", TopLeft, SidebarWidth + 16, -HeaderHeight - 12, 0, 36);
            layersButton = Action(visibilityBar, "Слои", TopLeft, 0, 0, 96, 36, () =>
            {
                slicePanel.gameObject.SetActive(!slicePanel.gameObject.activeSelf);
                RefreshVisibilityControls();
            }, 15);
            AddIcon(layersButton, ToolIcon.Layers, 9, -8, 20);
            layersButton.GetComponentInChildren<Text>().rectTransform.anchoredPosition = new Vector2(10, 0);
            BindHover(layersButton.gameObject, "Послойный просмотр");
            exitIsolation = Action(visibilityBar, "Выйти из изоляции", TopLeft, 102, 0, 165, 36, game.ToggleIsolation, 14);
            Tint(exitIsolation, WorkshopPalette.Gold);
            BindHover(exitIsolation.gameObject, "Вернуть прежний вид  /");
            restoreButton = Action(visibilityBar, "Показать всё", TopLeft, 102, 0, 138, 36, game.ShowAllParts, 14);
            BindHover(restoreButton.gameObject, "Сбросить видимость  Alt + H");

            slicePanel = Block(visibilityBar, "Layers", TopLeft, 0, -42, 138, 330, WorkshopPalette.Panel);
            sliceDirection = Action(slicePanel, "", TopLeft, 8, -8, 122, 32, game.ToggleSliceDirection, 14);
            BindHover(sliceDirection.gameObject, "Сменить сторону среза");
            sliceReadout = Label(slicePanel, "", TopLeft, 6, -45, 126, 23, 15, WorkshopPalette.Ink, TextAnchor.MiddleCenter, true);

            var control = Block(slicePanel, "Cut height", TopLeft, 16, -76, 46, 170, WorkshopPalette.Tile);
            var track = Block(control, "Guide", TopLeft, 21, -10, 4, 150, WorkshopPalette.Line, true);
            track.GetComponent<Image>().raycastTarget = false;
            var fill = Block(track, "Height", TopLeft, 0, 0, 0, 0, WorkshopPalette.Gold, true);
            fill.GetComponent<Image>().raycastTarget = false;
            var area = MakeRect(control, "Travel", TopLeft, 5, -10, 36, 150);
            var handle = Block(area, "Grip", TopLeft, 0, 0, 0, 16, WorkshopPalette.Ink);
            handle.pivot = new Vector2(.5f, .5f);
            handle.anchoredPosition = Vector2.zero;
            sliceSlider = control.gameObject.AddComponent<Slider>();
            sliceSlider.direction = Slider.Direction.BottomToTop;
            sliceSlider.navigation = new Navigation { mode = Navigation.Mode.None };
            sliceSlider.handleRect = handle;
            sliceSlider.fillRect = fill;
            sliceSlider.targetGraphic = handle.GetComponent<Image>();
            sliceSlider.onValueChanged.AddListener(value =>
            {
                if (!syncingSlice) game.SetSlice(value);
            });
            var up = Action(slicePanel, "+", TopLeft, 74, -76, 48, 42, () => game.SetSlice(game.SliceValue + 1), 23);
            var down = Action(slicePanel, "−", TopLeft, 74, -204, 48, 42, () => game.SetSlice(game.SliceValue - 1), 23);
            BindHover(up.gameObject, "Выше на одну пластину");
            BindHover(down.gameObject, "Ниже на одну пластину");
            Label(slicePanel, "3,2 мм", TopLeft, 65, -146, 66, 30, 13, WorkshopPalette.Muted, TextAnchor.MiddleCenter);
            sliceStep = Action(slicePanel, "", TopLeft, 8, -256, 122, 32, game.ToggleSliceStep, 14);
            BindHover(sliceStep.gameObject, "Переключить шаг ползунка");
            hiddenCount = Label(slicePanel, "", TopLeft, 4, -294, 130, 26, 13, WorkshopPalette.Muted, TextAnchor.MiddleCenter);
            slicePanel.gameObject.SetActive(false);

            marquee = Block(root, "Selection rectangle", TopLeft, 0, 0, 0, 0, Color.clear, true);
            marquee.GetComponent<Image>().raycastTarget = false;
            marqueeEdges = new Image[4];
            for (int i = 0; i < 4; i++)
            {
                bool horizontal = i < 2;
                Vector2 anchor = i == 1 ? BottomLeft : i == 3 ? TopRight : TopLeft;
                var edge = Block(marquee, "Edge", anchor, i == 3 ? -2 : 0, i == 1 ? 2 : 0,
                    horizontal ? 0 : 2, horizontal ? 2 : 0, Color.white, true);
                if (horizontal) edge.anchorMax = new Vector2(1, anchor.y);
                else edge.anchorMin = new Vector2(anchor.x, 0);
                marqueeEdges[i] = edge.GetComponent<Image>();
                marqueeEdges[i].raycastTarget = false;
            }
            HideSelectionBox();
        }

        internal void RefreshVisibilityControls()
        {
            visibilityBar.gameObject.SetActive(game.Runner == null);
            if (game.Runner != null) return;
            exitIsolation.gameObject.SetActive(game.Isolating);
            restoreButton.gameObject.SetActive(game.HasVisibilityFilter);
            ((RectTransform)restoreButton.transform).anchoredPosition = new Vector2(game.Isolating ? 273 : 102, 0);
            Tint(layersButton, slicePanel.gameObject.activeSelf ? WorkshopPalette.Gold : WorkshopPalette.Panel);
            if (!slicePanel.gameObject.activeSelf) return;
            sliceDirection.GetComponentInChildren<Text>().text = game.SliceFromBelow ? "Снизу вверх" : "Сверху вниз";
            sliceStep.GetComponentInChildren<Text>().text = game.SmoothSlice ? "Плавно" : "По пластинам";
            // Slider range changes may clamp its previous value and fire a callback.
            syncingSlice = true;
            sliceSlider.maxValue = game.SliceSteps;
            sliceSlider.wholeNumbers = !game.SmoothSlice;
            sliceSlider.SetValueWithoutNotify(game.SliceValue);
            syncingSlice = false;
            sliceReadout.text = game.SmoothSlice ? $"{game.SliceValue * 3.2f:0.0} мм" :
                $"{game.SliceValue:0} / {game.SliceSteps}";
            hiddenCount.text = $"Скрыто  {game.HiddenCount}";
        }

        internal void HideSelectionBox() => marquee.gameObject.SetActive(false);

        internal void DrawSelectionBox(Rect area, bool crossing, bool subtract)
        {
            Color color = subtract ? WorkshopPalette.Error : crossing ? new Color(.05f, .55f, .34f) : new Color(.1f, .42f, .8f);
            marquee.gameObject.SetActive(true);
            marquee.anchoredPosition = CanvasPoint(new Vector2(area.xMin, area.yMax));
            marquee.sizeDelta = area.size / canvas.scaleFactor;
            marquee.GetComponent<Image>().color = WithAlpha(color, .12f);
            foreach (var edge in marqueeEdges) edge.color = color;
            SetStatus((crossing ? "Пересечение" : "Целиком в рамке") +
                "     Shift — добавить     Ctrl — исключить     Esc — отменить", false);
        }
    }
}
