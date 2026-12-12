using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        const float SidebarWidth = 414;
        const float HeaderHeight = 68;
        const float CardWidth = 119;
        const float CardHeight = 133;
        const float ToolGroupGap = 9;
        const float PaletteWidth = 284;
        const float PaletteHeight = 370;
        static readonly Vector2 TopLeft = new(0, 1);
        static readonly Vector2 TopRight = new(1, 1);
        static readonly Vector2 BottomLeft = Vector2.zero;
        static readonly Vector2 TopCenter = new(.5f, 1);

        readonly BrickShiftGame game;
        readonly Canvas canvas;
        readonly RectTransform root;
        readonly Font font;
        readonly Texture2D roundTexture;
        readonly Sprite rounded;
        readonly PartThumbs thumbs;
        readonly RectTransform header;
        readonly RectTransform sidebar;
        readonly RectTransform measurement;
        readonly RectTransform toolbar;
        readonly RectTransform partActions;
        readonly RectTransform partProperties;
        readonly RectTransform paintPalette;
        readonly Image paintSwatch, secondPaintSwatch;
        readonly Button paint;
        readonly Dictionary<PartPaint, Button> paintButtons = new();
        readonly RectTransform selectionInfo;
        readonly RectTransform tooltip;
        readonly RectTransform contents;
        
        readonly ScrollRect scroll;
        readonly PartStats selectedSpecs;
        readonly PartStats hoverSpecs;
        readonly Text tooltipText;
        readonly Text status;
        readonly Shadow statusShadow;
        readonly Text stats;
        readonly Text speed;
        readonly Text traction;
        readonly Text frameRate;
        int sampledFrames;
        float frameSampleTime;
        readonly Button undo;
        readonly Button redo;
        readonly Button symmetry;
        readonly Button start;
        readonly Button restart;
        readonly Button back;
        readonly Button rampStart, rampLaunch;
        readonly RectTransform rampControls;
        readonly (RampWallType Type, Button Button)[] rampWalls;
        readonly Button rotate;
        readonly Button flip;
        readonly Button copy, move, remove;
        readonly Button steering;
        readonly Button driven;
        readonly Button inverted;
        readonly Dictionary<PartKind, RawImage> cardPreviews = new();
        readonly Button[] tabs = new Button[Enum.GetValues(typeof(PartCategory)).Length];
        readonly Dictionary<PartKind, Button> cards = new();
        PartCategory category;
        int palettePartId;

        static readonly (PartPaint Paint, string Name)[] PaintColors =
        {
            (PartPaint.White, "Белый"), (PartPaint.LightGray, "Светло-серый"), (PartPaint.Silver, "Серебристый"),
            (PartPaint.Smoke, "Тёмно-серый"), (PartPaint.Black, "Чёрный"), (PartPaint.Brown, "Коричневый"),
            (PartPaint.DarkTan, "Тёмно-бежевый"), (PartPaint.Tan, "Бежевый"), (PartPaint.Yellow, "Жёлтый"),
            (PartPaint.Orange, "Оранжевый"), (PartPaint.Red, "Красный"), (PartPaint.DarkRed, "Тёмно-красный"),
            (PartPaint.Coral, "Коралловый"), (PartPaint.Pink, "Розовый"), (PartPaint.Magenta, "Малиновый"),
            (PartPaint.Purple, "Фиолетовый"), (PartPaint.Lavender, "Лавандовый"), (PartPaint.Navy, "Тёмно-синий"),
            (PartPaint.Blue, "Синий"), (PartPaint.SkyBlue, "Голубой"), (PartPaint.Cyan, "Ярко-голубой"),
            (PartPaint.Teal, "Бирюзовый"), (PartPaint.Green, "Зелёный"), (PartPaint.Mint, "Мятный"),
            (PartPaint.Lime, "Лаймовый")
        };

        public float SidebarFraction => Mathf.Clamp(SidebarWidth * canvas.scaleFactor / Mathf.Max(Screen.width, 1), 0, .48f);

        public WorkshopHud(BrickShiftGame game, WorkshopArt art)
        {
            this.game = game;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            rounded = MakeRounded(out roundTexture);
            thumbs = new PartThumbs(game.transform, art);
            var events = new GameObject("Workshop UI input", typeof(EventSystem), typeof(InputSystemUIInputModule));
            events.transform.SetParent(game.transform, false);
            events.GetComponent<EventSystem>().sendNavigationEvents = false;
            var screen = new GameObject("Workshop HUD", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            screen.transform.SetParent(game.transform, false);
            canvas = screen.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = screen.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1510, 850);
            scaler.matchWidthOrHeight = .5f;
            root = (RectTransform)screen.transform;

            header = Block(root, "Header", TopLeft, 0, 0, 0, HeaderHeight, WorkshopPalette.Panel, square: true);
            header.anchorMax = TopRight;
            StretchLine(header, "Header rule", WorkshopPalette.Line);
            Label(header, "BRICK SHIFT", TopLeft, 26, -6, 250, 53, 34, WorkshopPalette.Ink, bold: true).fontStyle = FontStyle.BoldAndItalic;
            Block(header, "Separator", TopLeft, 266, -15, 1, 38, WorkshopPalette.Line, square: true);
            undo = HistoryAction(ToolIcon.Undo, "Отменить действие", 284, game.Undo);
            redo = HistoryAction(ToolIcon.Redo, "Повторить действие", 338, game.Redo);
            stats = Label(header, "", TopCenter, -217, -10, 300, 48, 16, WorkshopPalette.Muted, TextAnchor.MiddleCenter);
            start = Action(header, "▶  Тестовый заезд", TopRight, -278, -11, 258, 46, game.StartRun, 24);
            Tint(start, WorkshopPalette.Gold);
            back = Action(header, "←  В мастерскую", TopRight, -224, -11, 204, 46, game.ReturnToBench, 21);
            Tint(back, WorkshopPalette.Gold);
            restart = Action(header, "На старт", TopRight, -353, -11, 118, 46, game.ResetRun);
            rampStart = Action(header, "Горка", TopRight, -644, -11, 139, 46, game.StartRamp, 21);
            rampControls = Block(root, "Ramp controls", TopCenter, -312, -HeaderHeight - 9, 624, 56, WorkshopPalette.Panel);
            Label(rampControls, "Стена", TopLeft, 15, -8, 63, 40, 17, WorkshopPalette.Ink, bold: true);
            (RampWallType Type, string Label)[] wallTypes =
            {
                (RampWallType.Standard, "Обычная"),
                (RampWallType.Thick, "Толстая"),
                (RampWallType.Cubes, "Кубики 1×1"),
                (RampWallType.Solid, "Сплошная")
            };
            rampWalls = new (RampWallType, Button)[wallTypes.Length];
            for (int i = 0; i < wallTypes.Length; i++)
            {
                var (type, label) = wallTypes[i];
                rampWalls[i] = (type, Action(rampControls, label, TopLeft, 80 + i * 102, -8, 96, 40,
                    () => game.SelectRampWall(type), 16));
            }
            Block(rampControls, "Launch separator", TopLeft, 489, -12, 1, 32, WorkshopPalette.Line, square: true);
            rampLaunch = Action(rampControls, "СТАРТ", TopLeft, 502, -8, 110, 40, game.LaunchRamp, 20);
            Tint(rampLaunch, WorkshopPalette.Gold);

            sidebar = Block(root, "Catalog", TopLeft, 0, -HeaderHeight, SidebarWidth, -HeaderHeight, WorkshopPalette.Panel, square: true);
            sidebar.anchorMin = BottomLeft;
            Block(sidebar, "Catalog edge", TopRight, -1, 0, 1, 0, WorkshopPalette.Line, square: true).anchorMin = new Vector2(1, 0);
            string[] names = { "Брики", "Пластины", "Плитки", "Арки", "Округлые", "Скосы", "Консоли", "Колёса", "Крепления", "Двери", "Окна", "Стёкла", "Крылья", "Люди", "Экстрим", "Шарниры", "Кузов", "Клипсы", "Аксесс.", "Модули" };
            for (int i = 0; i < tabs.Length; i++)
            {
                PartCategory tab = (PartCategory)i;
                tabs[i] = Action(sidebar, names[i], TopLeft, 14 + i % 5 * 78, -16 - i / 5 * 37,
                    74, 32, () => ShowCategory(tab), 14);
            }

            int catalogTop = 23 + (tabs.Length + 4) / 5 * 37;
            RectTransform viewport = Block(sidebar, "Catalog viewport", TopLeft, 14, -catalogTop, -26, -catalogTop - 62,
                Color.clear, square: true);
            viewport.anchorMin = BottomLeft;
            viewport.anchorMax = TopRight;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 34;
            contents = MakeRect(viewport, "Part cards", TopLeft, 0, 0, 386, 0);
            scroll.content = contents;
            const string garageLabel = "Гараж";
            padGarageButton = Action(sidebar, "", BottomLeft, 15, 49, 44, 36, OpenGarage, objectName: garageLabel);
            AddIcon(padGarageButton, ToolIcon.Folder, 10, -6, 24);
            BindHover(padGarageButton.gameObject, garageLabel);
            symmetry = Action(sidebar, "Симметрия [M]", BottomLeft, 69, 49, 194, 36,
                game.ToggleSymmetricBuild, 16);
            BindHover(symmetry.gameObject, "Зеркальная установка относительно продольной плоскости");
            padClearButton = Action(sidebar, "Очистить", BottomLeft, 275, 49, 120, 36, game.ClearAssembly);

            CreateVisibilityControls();
            CreateNavigation();
            CreateEngineering();
            toolbar = MakeRect(root, "Part tools", TopLeft, 0, 0, 0, 36);
            partActions = Block(toolbar, "Part actions", TopLeft, 0, 0, 0, 36, WithAlpha(WorkshopPalette.Panel, .88f));
            partProperties = Block(toolbar, "Part properties", TopLeft, 0, 0, 0, 36, WorkshopPalette.Panel);
            rotate = IconAction(partActions, ToolIcon.Rotate, "Повернуть", game.RotatePart);
            flip = IconAction(partActions, ToolIcon.Flip, "Перевернуть на 180°", game.FlipPart);
            copy = IconAction(partActions, ToolIcon.Copy, "Копировать", game.DuplicatePart);
            move = IconAction(partActions, ToolIcon.Move, "Снять и переместить", game.PickUpPart);
            IconAction(partActions, ToolIcon.Hide, "Скрыть выделение  H", game.HideSelection);
            IconAction(partActions, ToolIcon.Isolate, "Изолировать / вернуть  /", game.ToggleIsolation);
            CreateGroupTools();
            remove = IconAction(partActions, ToolIcon.Remove, "Удалить", game.RemovePart);
            paint = Action(partProperties, "", TopLeft, 0, 0, 30, 30, TogglePaintPalette, objectName: "Цвет детали");
            paintSwatch = MakeSwatch(paint, 5, 20);
            secondPaintSwatch = MakeSwatch(paint, 5, 20);
            secondPaintSwatch.rectTransform.anchoredPosition = new Vector2(15, -5);
            secondPaintSwatch.rectTransform.sizeDelta = new Vector2(10, 20);
            BindHover(paint.gameObject, "Цвет детали");
            steering = IconAction(partProperties, ToolIcon.Steering, "Поворотное колесо", () => game.ToggleRole(WheelRole.Steering));
            driven = IconAction(partProperties, ToolIcon.Drive, "Ведущее колесо", () => game.ToggleRole(WheelRole.Driven));
            inverted = IconAction(partProperties, ToolIcon.Reverse, "Инверсия руля", () => game.ToggleRole(WheelRole.InvertedSteering));
            paintPalette = Block(root, "Part paint palette", TopLeft, 0, 0, PaletteWidth, PaletteHeight, WorkshopPalette.Panel);
            for (int i = 0; i < PaintColors.Length; i++)
            {
                var (color, name) = PaintColors[i];
                Button chip = Action(paintPalette, "", TopLeft, 12 + i % 7 * 38, -10 - i / 7 * 31, 32, 28,
                    () => ApplyPaint(color), objectName: name);
                MakeSwatch(chip, 3, 22).color = WorkshopPalette.Plastic(new VehiclePart(0, PartKind.Brick,
                    Vector3.zero, Quaternion.identity, WheelRole.Free, color));
                BindHover(chip.gameObject, name);
                paintButtons.Add(color, chip);
            }
            CreateColorPicker();
            padCatalogColor = Action(paintPalette, "Из каталога", TopLeft, 12, -325, 122, 34,
                () => ApplyPaint(PartPaint.Catalog), 14);
            paintPalette.gameObject.SetActive(false);
            selectionInfo = Block(root, "Selected part specifications", new Vector2(1, 0), -348, PartStats.Height + 42,
                PartStats.Width, PartStats.Height,
                WithAlpha(WorkshopPalette.Panel, .91f));
            selectionInfo.GetComponent<Image>().raycastTarget = false;
            selectedSpecs = new PartStats(this, selectionInfo);
            selectionInfo.gameObject.SetActive(false);
            tooltip = Block(root, "Tooltip", TopLeft, 0, 0, 325, 108, WorkshopPalette.Panel);
            tooltip.GetComponent<Image>().raycastTarget = false;
            tooltipText = Label(tooltip, "", TopLeft, 12, -9, 300, 90, 15, WorkshopPalette.Ink, TextAnchor.UpperLeft);
            hoverSpecs = new PartStats(this, tooltip, compact: true);
            tooltip.gameObject.SetActive(false);

            measurement = Block(root, "Run readout", BottomLeft, 24, 152, 244, 104, WorkshopPalette.Panel);
            speed = Label(measurement, "", TopLeft, 15, -9, 211, 52, 35, WorkshopPalette.Ink, bold: true);
            traction = Label(measurement, "", TopLeft, 16, -58, 210, 29, 17, WorkshopPalette.Muted);
            status = Label(root, "", BottomLeft, SidebarWidth + 32, 54, 960, 42, 17, WorkshopPalette.Muted);
            status.horizontalOverflow = HorizontalWrapMode.Overflow;
            statusShadow = status.gameObject.AddComponent<Shadow>();
            statusShadow.effectColor = new Color(0, 0, 0, .8f);
            statusShadow.effectDistance = new Vector2(1.2f, -1.2f);

            CreateStrengthControls();
            CreatePadFocus();
            CreateOptions();
            CreateGarage();
            RectTransform frameBadge = Block(root, "Frame rate", TopRight, -108, -HeaderHeight - 10,
                92, 30, WorkshopPalette.Panel);
            frameBadge.GetComponent<Image>().raycastTarget = false;
            var frameLayer = frameBadge.gameObject.AddComponent<Canvas>();
            frameLayer.overrideSorting = true;
            frameLayer.sortingOrder = 10;
            frameRate = Label(frameBadge, "— FPS", TopLeft, 0, 0, 92, 30, 16, WorkshopPalette.Ink,
                TextAnchor.MiddleCenter, bold: true);
            ShowCategory(PartCategory.Bricks);
        }

        public void Dispose()
        {
            ClearModules();
            ClearGarageCards();
            thumbs.Dispose();
            UnityEngine.Object.Destroy(strengthRamp);
            UnityEngine.Object.Destroy(hueTexture);
            UnityEngine.Object.Destroy(colorTexture);
            UnityEngine.Object.Destroy(rounded);
            UnityEngine.Object.Destroy(roundTexture);
        }

        public bool Covers(Vector2 point) => GarageOpen || OptionsVisible || Contains(header, point) || Contains(sidebar, point) ||
            Contains(engineeringPanel, point) || Contains((RectTransform)engineeringButton.transform, point) ||
            Contains(navigationPanel, point) || Contains((RectTransform)layersButton.transform, point) || Contains(slicePanel, point) ||
            Contains((RectTransform)restoreButton.transform, point) || Contains((RectTransform)exitIsolation.transform, point) ||
            Contains(partActions, point) || Contains(partProperties, point) || Contains(paintPalette, point) ||
            Contains(strengthPanel, point) || Contains(rampControls, point) ||
            Contains((RectTransform)analysisButton.transform, point) || Contains(analysisPanel, point);

        static Image MakeSwatch(Button button, int inset, int size)
        {
            var swatch = MakeRect((RectTransform)button.transform, "Color swatch", TopLeft, inset, -inset, size, size)
                .gameObject.AddComponent<Image>();
            swatch.raycastTarget = false;
            return swatch;
        }

        void TogglePaintPalette()
        {
            if (ClosePaintPalette() || game.Selected == null) return;
            palettePartId = game.Selected.Id;
            ResetColorPicker();
            foreach (var chip in paintButtons)
                Tint(chip.Value, game.SelectedParts.All(part => part.Paint == chip.Key) ?
                    WorkshopPalette.Gold : WorkshopPalette.Line);
            tooltip.gameObject.SetActive(false);
            paintPalette.SetAsLastSibling();
            tooltip.SetAsLastSibling();
            paintPalette.gameObject.SetActive(true);
            PositionPaintPalette();
        }

        void ApplyPaint(PartPaint paint)
        {
            ClosePaintPalette();
            game.PaintPart(paint);
        }

        public bool ClosePaintPalette()
        {
            if (!paintPalette.gameObject.activeSelf) return false;
            paintPalette.gameObject.SetActive(false);
            tooltip.gameObject.SetActive(false);
            return true;
        }

        public void ClosePaintPaletteOutside(Vector2 point)
        {
            if (!Contains(partProperties, point) && !Contains(paintPalette, point))
                ClosePaintPalette();
        }

        static bool Contains(RectTransform item, Vector2 point) =>
            item.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(item, point);

        public static PartKind[] CatalogOrder(PartCategory tab) => Enumerable.Range(0, PartSpec.Catalog.Length).Select(i => (PartKind)i)
            .Where(k => PartSpec.Catalog[(int)k].Category == tab)
            .OrderBy(k => PartSpec.Catalog[(int)k].Shape)
            .ThenBy(k => PartSpec.Catalog[(int)k].AxleTuning.Class)
            .ThenBy(k => PartSpec.Catalog[(int)k].TireTuning.Material)
            .ThenBy(k => PartSpec.Catalog[(int)k].TireTuning.Tread)
            .ThenBy(k => PartSpec.Catalog[(int)k].Bounds.size.y)
            .ThenBy(k => PartSpec.Catalog[(int)k].Bounds.size.x * PartSpec.Catalog[(int)k].Bounds.size.z)
            .ThenBy(k => PartSpec.Catalog[(int)k].Bounds.size.x)
            .ToArray();

        public void ShowHeldCategory()
        {
            if (game.Held.Spec.Category != category)
                ShowCategory(game.Held.Spec.Category);
        }

        void ShowCategory(PartCategory tab)
        {
            tooltip.gameObject.SetActive(false);
            ClearModules();
            category = tab;
            foreach (Button card in cards.Values)
            {
                card.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(card.gameObject);
            }
            cards.Clear();
            cardPreviews.Clear();
            int index = 0;
            if (tab == PartCategory.Modules)
            {
                BuildModules();
                UpdateCards();
                return;
            }
            foreach (PartKind kind in CatalogOrder(tab))
            {
                PartSpec part = PartSpec.Catalog[(int)kind];
                float x = 1 + index % 3 * (CardWidth + 11);
                float y = -(index / 3) * CardHeight;
                Button card = Action(contents, "", TopLeft, x, y, CardWidth, CardHeight - 8,
                    () => game.ChoosePart(kind), objectName: $"{part.Name} {part.Format}");
                RectTransform frame = (RectTransform)card.transform;
                RawImage pic = Picture(frame, "Part model", TopLeft, (CardWidth - 70) / 2, 0, 70, 70);
                cardPreviews.Add(kind, pic);
                if (part.Shape is PartShape.Tire or PartShape.Axle)
                {
                    Color groupColor = part.Shape == PartShape.Tire
                        ? WorkshopPalette.TireColor(part.TireTuning)
                        : WorkshopPalette.DriveColor(part.AxleTuning.Class);
                    Block((RectTransform)card.transform, "Wheel group", TopLeft, 7, -13, 4, 57, groupColor)
                        .GetComponent<Image>().raycastTarget = false;
                }
                CardLine(PartDisplayName(part), -71, 20, 13, WorkshopPalette.Ink, bold: true);
                CardLine(PartDisplaySize(part), -91, 15, 11, WorkshopPalette.Muted);
                CardLine(PartDisplayId(part, kind), -106, 15, 11, WorkshopPalette.Muted);
                BindPartHover(card.gameObject, kind);
                cards.Add(kind, card);
                index++;

                void CardLine(string value, float y, float height, int fontSize, Color color, bool bold = false)
                {
                    Text label = Label(frame, value, TopLeft, 3, y, CardWidth - 6, height, fontSize,
                        color, TextAnchor.MiddleCenter, bold);
                    label.resizeTextForBestFit = true;
                    label.resizeTextMinSize = 9;
                    label.resizeTextMaxSize = fontSize;
                }
            }
            contents.sizeDelta = new Vector2(386, Mathf.Ceil(index / 3f) * CardHeight + 4);
            contents.anchoredPosition = Vector2.zero;
            scroll.verticalNormalizedPosition = 1;
            UpdateCards();
        }

        public void RefreshThumbnails()
        {
            if (!sidebar.gameObject.activeInHierarchy)
                return;
            if (category == PartCategory.Modules) { DrawModulePreview(); return; }
            int remaining = 6;
            foreach (var card in cardPreviews)
            {
                RawImage pic = card.Value;
                if (pic.texture != null)
                    continue;
                float y = contents.anchoredPosition.y + ((RectTransform)pic.rectTransform.parent).anchoredPosition.y;
                float viewHeight = scroll.viewport.rect.height;
                if (y > CardHeight || y < -viewHeight - CardHeight)
                    continue;
                pic.texture = thumbs.Icon(card.Key);
                if (--remaining == 0)
                    break;
            }
        }

        public void Refresh()
        {
            bool run = game.Runner != null;
            bool strength = game.StrengthMode;
            bool ramp = game.RampMode;
            bool selected = !run && game.Held == null && game.Selected != null;
            bool wheel = selected && game.CanSetWheelRoles;
            bool multiple = selected && game.SelectionCount > 1;
            sidebar.gameObject.SetActive(!run);
            navigationPanel.gameObject.SetActive(!run);
            RefreshEngineering();
            contactLayer.gameObject.SetActive(!run);
            if (run) ShowArrows(false);
            RefreshVisibilityControls();
            Tint(symmetry, game.SymmetricBuild ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            if (run) CloseGarage();
            toolbar.gameObject.SetActive(selected);
            rotate.gameObject.SetActive(selected && game.CanRotateSelection);
            flip.gameObject.SetActive(selected && game.CanFlipSelection);
            copy.gameObject.SetActive(selected && game.CanCopySelection);
            move.gameObject.SetActive(selected && game.CanMoveSelection);
            remove.gameObject.SetActive(selected && game.CanDeleteSelection);
            steering.gameObject.SetActive(wheel && game.CanSetSteeringRole);
            driven.gameObject.SetActive(wheel && game.CanSetDrivenRole);
            inverted.gameObject.SetActive(wheel && game.CanInvertSteering);
            groupTool.gameObject.SetActive(selected && game.CanGroup);
            ungroupTool.gameObject.SetActive(selected && game.CanUngroup);
            moduleTool.gameObject.SetActive(selected && game.CanCopySelection);
            bool hasActions = selected;
            partActions.gameObject.SetActive(hasActions);
            float propertiesX = hasActions ? LayoutTools(partActions) + ToolGroupGap : 0;
            partProperties.anchoredPosition = new Vector2(propertiesX, 0);
            toolbar.sizeDelta = new Vector2(propertiesX + LayoutTools(partProperties), 36);
            if (!selected || game.Selected.Id != palettePartId) ClosePaintPalette();
            else if (paintPalette.gameObject.activeSelf) RefreshTransparency();
            if (selected)
            {
                paintSwatch.color = SelectionPaint(game.Selected);
                secondPaintSwatch.gameObject.SetActive(false);
                foreach (VehiclePart part in game.SelectedParts)
                {
                    Color color = SelectionPaint(part);
                    if (color == paintSwatch.color) continue;
                    secondPaintSwatch.color = color;
                    secondPaintSwatch.gameObject.SetActive(true);
                    break;
                }
            }
            bool showsSpecs = selected && !multiple && (game.Selected.Spec.Shape is PartShape.Tire or PartShape.Axle);
            selectionInfo.gameObject.SetActive(showsSpecs);
            tooltip.gameObject.SetActive(false);
            if (showsSpecs)
            {
                VehiclePart linkedAxle = wheel ? game.Assembly.AxleFor(game.Selected.Id) : null;
                WheelRole role = wheel ? game.Assembly.ResolveWheelRole(game.Selected) : WheelRole.Free;
                string steeringStatus = (role & WheelRole.Steering) == 0 ? "" :
                    (role & WheelRole.InvertedSteering) != 0 ? " · обратный руль" : " · рулевое";
                string detail = linkedAxle == null ? "" : linkedAxle.Spec.Name + steeringStatus;
                selectedSpecs.Show(game.Selected.Kind, detail);
            }
            measurement.gameObject.SetActive(run && !strength);
            start.gameObject.SetActive(!run);
            rampStart.gameObject.SetActive(!run);
            rampStart.interactable = game.CanTest;
            rampControls.gameObject.SetActive(ramp);
            restart.gameObject.SetActive(run && !strength);
            back.gameObject.SetActive(run);
            undo.gameObject.SetActive(!run);
            redo.gameObject.SetActive(!run);
            SetHistoryAvailable(undo, game.CanUndo);
            SetHistoryAvailable(redo, game.CanRedo);
            start.interactable = game.CanTest;
            stats.text = strength ? "ТЕСТ ПРОЧНОСТИ" : run ? "ПОЛИГОН" :
                $"{game.Assembly.Parts.Count} дет.   ·   {FormatMass(new SimulationScale(GamePreferences.Current.ModelSize).Kilograms(game.Assembly.Mass))}";
            stats.enabled = !ramp;
            strengthStart.gameObject.SetActive(!run);
            strengthStart.interactable = game.CanTestStrength;
            strengthPanel.gameObject.SetActive(strength);
            strengthOverlay.gameObject.SetActive(strength);
            bool drive = run && !strength && !ramp;
            SetDriveAnalysis(drive, drive && game.DriveAnalysis);
            status.rectTransform.anchoredPosition = new Vector2(run ? 26 : SidebarWidth + 32, 54);
            statusShadow.enabled = run;
            if (strength)
            {
                SetStatus("", false);
                RefreshStrength(true);
                return;
            }
            if (run)
            {
                if (ramp) RefreshRampControls();
                else SetStatus("WASD / стрелки — газ и руль     Пробел — тормоз ведущих колёс     Shift — тормоз всех колёс     R — на старт     Esc — мастерская" +
                    (game.Runner.HasPanels ? "     O — двери и люк" : ""), false);
                UpdateRun(0, 0);
                return;
            }

            if (wheel)
            {
                TintTool(steering, AllSelectedWheels(WheelRole.Steering));
                TintTool(driven, AllSelectedWheels(WheelRole.Driven));
                TintTool(inverted, AllSelectedWheels(WheelRole.InvertedSteering));
            }
            UpdateCards();
            string cycle = game.CanCycleHeld ? "     Shift + ЛКМ — ставить подряд     Ctrl + колесо — сменить деталь" : "";
            string discard = game.CarryingMovedParts ? "ПКМ — удалить     Esc — вернуть" : "ПКМ — отменить";
            string copyHelp = game.CanCopySelection ? "     Ctrl + D или ПКМ по выделению — копировать" : "";
            SetStatus(game.DraggingAxis ? "Отпустите ЛКМ для установки     Esc — вернуть" :
                game.DraggingPart ? "Отпустите ЛКМ, чтобы установить деталь     Esc — вернуть" :
                game.Held?.IsWheel == true ? "ЛКМ — поставить     " + discard + cycle :
                game.Held != null ? "Колесо / R — поворот     ЛКМ — поставить     " + discard + cycle :
                multiple ? $"Выбрано деталей: {game.SelectionCount}     Shift + ЛКМ — изменить выделение" + copyHelp :
                selected && BrickShiftGame.CanPose(game.Selected.Spec) ?
                    "Потяните за подвижную часть     Shift — шаг 15°     Alt + ЛКМ — переместить целиком" :
                selected ? "Shift + ЛКМ — выбрать ещё     ПКМ по детали — копировать     Колесо — масштаб" :
                "ЛКМ на фоне — рамка     Shift — добавить     Ctrl — исключить     Ctrl + A — выделить всё", false);
        }

        Color SelectionPaint(VehiclePart part) => WorkshopPalette.Plastic(part.IsWheel ?
            part.WithRole(game.Assembly.ResolveWheelRole(part)) : part);

        bool AllSelectedWheels(WheelRole role) => game.SelectedParts.All(part =>
            (game.Assembly.ResolveWheelRole(part) & role) != 0);

        static float LayoutTools(RectTransform group)
        {
            int index = 0;
            foreach (RectTransform tool in group)
                if (tool.gameObject.activeSelf)
                    tool.anchoredPosition = new Vector2(4 + index++ * 33, -3);
            group.sizeDelta = new Vector2(4 + index * 33, 36);
            return group.sizeDelta.x;
        }

        void UpdateCards()
        {
            for (int i = 0; i < tabs.Length; i++)
                Tint(tabs[i], category == (PartCategory)i ? WorkshopPalette.Gold : WorkshopPalette.Panel);
            foreach (var card in cards)
                Tint(card.Value, game.Held?.Kind == card.Key ? Color.Lerp(WorkshopPalette.Gold, WorkshopPalette.Paper, .55f) :
                    WorkshopPalette.Tile);
        }

        public void PositionSelection(Rect screenBounds)
        {
            if (!toolbar.gameObject.activeSelf) return;
            Vector2 upper = CanvasPoint(new Vector2(screenBounds.center.x, screenBounds.yMax));
            Vector2 lower = CanvasPoint(new Vector2(screenBounds.center.x, screenBounds.yMin));
            float width = toolbar.rect.width;
            float x = Mathf.Clamp(upper.x - width / 2, SidebarWidth + 10, root.rect.width - width - 10);
            float y = upper.y + 44;
            if (game.CanMoveSelection)
                y = Mathf.Max(y, (upper.y + lower.y) * .5f + 144);
            if (y > -HeaderHeight - 8)
                y = Mathf.Min(lower.y - 9, (upper.y + lower.y) * .5f - 106);
            y = Mathf.Clamp(y, -root.rect.height + 49, -HeaderHeight - 8);
            // Leave room for the FPS badge and the view controls even at the right edge.
            float navigationBottom = game.Engineering ? engineeringPanel.anchoredPosition.y - engineeringPanel.rect.height - 6 :
                navigationPanel.anchoredPosition.y - navigationPanel.rect.height - 6;
            float rightLimit = root.rect.width + (game.Engineering ? engineeringPanel.anchoredPosition.x :
                navigationPanel.anchoredPosition.x) - 6;
            if (y > -HeaderHeight - 48)
                rightLimit = Mathf.Min(rightLimit, root.rect.width + ((RectTransform)engineeringButton.transform).anchoredPosition.x - 6);
            if (y > navigationBottom && x + width > rightLimit)
            {
                if (rightLimit - width >= SidebarWidth + 10) x = rightLimit - width;
                else y = navigationBottom;
            }
            float barEnd = visibilityBar.anchoredPosition.x + (game.Isolating ? 411 : game.HasVisibilityFilter ? 240 : 96);
            if (x < barEnd + 6) y = Mathf.Min(y, visibilityBar.anchoredPosition.y - 42);
            if (slicePanel.gameObject.activeSelf && y > visibilityBar.anchoredPosition.y - 378)
            {
                float panelEnd = visibilityBar.anchoredPosition.x + slicePanel.rect.width + 6;
                if (panelEnd + width <= (y > navigationBottom ? rightLimit : root.rect.width - 10)) x = Mathf.Max(x, panelEnd);
                else y = visibilityBar.anchoredPosition.y - 378;
            }
            toolbar.anchoredPosition = new Vector2(x, y);
            if (paintPalette.gameObject.activeSelf)
                PositionPaintPalette();
        }

        void PositionPaintPalette()
        {
            Vector2 tool = toolbar.anchoredPosition;
            float x = Mathf.Clamp(tool.x + partProperties.anchoredPosition.x,
                SidebarWidth + 10, root.rect.width - PaletteWidth - 10);
            float rightLimit = root.rect.width + (game.Engineering ? engineeringPanel.anchoredPosition.x :
                navigationPanel.anchoredPosition.x) - 6;
            if (rightLimit - PaletteWidth > SidebarWidth + 10) x = Mathf.Min(x, rightLimit - PaletteWidth);
            float y = tool.y - toolbar.rect.height - 6;
            if (y - PaletteHeight < -root.rect.height + 8)
                y = tool.y + PaletteHeight + 6;
            paintPalette.anchoredPosition = new Vector2(x, Mathf.Clamp(y, PaletteHeight - root.rect.height + 8, -8));
        }

        Vector2 CanvasPoint(Vector2 screenPoint)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPoint, null, out Vector2 local);
            return local + new Vector2(root.rect.width / 2, -root.rect.height / 2);
        }

        public void SetStatus(string message, bool error)
        {
            status.text = message;
            status.color = error ? WorkshopPalette.Error : game.Runner != null ? WorkshopPalette.Paper : WorkshopPalette.Muted;
        }

        internal void RefreshRampControls()
        {
            foreach (var (type, button) in rampWalls)
                Tint(button, type == game.SelectedRampWall ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            rampLaunch.interactable = game.RampReady;
            string state = game.RampReady ? "СТАРТ / Enter / ✕ — запустить машину" :
                game.RampHitVisible ? "Удар   ·   R / △ — на старт" : "Спуск под действием гравитации";
            SetStatus(state + "   ·   ПКМ / правый стик — обзор   ·   Колесо / курки — масштаб", false);
            if (game.RampReady) UpdateRun(0, 0);
        }

        int shownSpeedTenth = int.MinValue;
        int shownGrounded = -1;
        bool shownRampReady;

        public void UpdateRun(float metersPerSecond, int grounded)
        {
            float kmh = metersPerSecond * 3.6f;
            int tenth = Mathf.RoundToInt(kmh * 10);
            if (tenth != shownSpeedTenth)
            {
                shownSpeedTenth = tenth;
                speed.text = $"{kmh:0.0} км/ч";
            }
            bool rampReady = game.RampReady;
            if (grounded == shownGrounded && rampReady == shownRampReady) return;
            shownGrounded = grounded;
            shownRampReady = rampReady;
            traction.text = rampReady ? "На старте" :
                grounded == 0 ? "В воздухе" : $"Колёс на поверхности  {grounded}";
        }

        internal void UpdateFrameRate(float elapsed)
        {
            sampledFrames++;
            frameSampleTime += elapsed;
            if (frameSampleTime < .4f) return;
            frameRate.text = $"{Mathf.RoundToInt(sampledFrames / frameSampleTime)} FPS";
            sampledFrames = 0;
            frameSampleTime = 0;
        }

        Button IconAction(RectTransform group, ToolIcon icon, string label, Action command)
        {
            Button button = Action(group, "", TopLeft, 0, 0, 30, 30, command, objectName: label);
            AddIcon(button, icon, 4, -4, 22);
            TintTool(button, false);
            BindHover(button.gameObject, label);
            return button;
        }

        Button HistoryAction(ToolIcon icon, string label, float x, Action command)
        {
            Button button = Action(header, "", TopLeft, x, -12, 46, 43, command, objectName: label);
            AddIcon(button, icon, 11, -9, 24);
            var colors = button.colors;
            colors.disabledColor = WorkshopPalette.Paper;
            button.colors = colors;
            BindHover(button.gameObject, label);
            return button;
        }

        static void SetHistoryAvailable(Button button, bool available)
        {
            button.interactable = available;
            button.GetComponentInChildren<WorkshopToolIcon>().color = available ? WorkshopPalette.Ink :
                WithAlpha(WorkshopPalette.Muted, .60f);
        }

        static void AddIcon(Button button, ToolIcon icon, float x, float y, float size)
        {
            RectTransform rect = MakeRect((RectTransform)button.transform, "Icon", TopLeft, x, y, size, size);
            var glyph = rect.gameObject.AddComponent<WorkshopToolIcon>();
            glyph.SetShape(icon);
            glyph.color = WorkshopPalette.Ink;
            glyph.raycastTarget = false;
        }

        void BindHover(GameObject item, string message)
        {
            var hover = item.AddComponent<WorkshopHover>();
            hover.Enter = point => ShowTooltip(point, message);
            hover.Exit = () => tooltip.gameObject.SetActive(false);
        }

        void ShowTooltip(Vector2 screenPoint, string message)
        {
            worldHoverId = 0;
            hoverSpecs.SetVisible(false);
            tooltipText.gameObject.SetActive(true);
            bool multiline = message.Contains('\n');
            float width = multiline ? 325 : Mathf.Clamp(message.Length * 8 + 25, 115, 270);
            float height = multiline ? 108 : 35;
            tooltipText.rectTransform.sizeDelta = new Vector2(width - 22, height - 11);
            tooltipText.text = message;
            PositionTooltip(screenPoint, width, height);
        }

        void PositionTooltip(Vector2 screenPoint, float width, float height)
        {
            Vector2 point = CanvasPoint(screenPoint);
            tooltip.sizeDelta = new Vector2(width, height);
            tooltip.anchoredPosition = new Vector2(Mathf.Clamp(point.x + 17, 7, root.rect.width - width - 7),
                Mathf.Clamp(point.y - 16, -root.rect.height + height + 8, -8));
            tooltip.gameObject.SetActive(true);
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        static void TintTool(Button button, bool enabled)
        {
            Tint(button, enabled ? WithAlpha(WorkshopPalette.Gold, .82f) : WithAlpha(WorkshopPalette.Paper, .16f));
            var colors = button.colors;
            colors.disabledColor = WithAlpha(WorkshopPalette.Line, .22f);
            button.colors = colors;
            button.GetComponentInChildren<WorkshopToolIcon>().color = enabled || button.interactable
                ? WorkshopPalette.Ink : WithAlpha(WorkshopPalette.Ink, .46f);
        }

        Button Action(RectTransform parent, string label, Vector2 anchor, float x, float y, float width, float height,
            Action callback, int size = 17, string objectName = null)
        {
            RectTransform rect = Block(parent, objectName ?? label, anchor, x, y, width, height, WorkshopPalette.Tile);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = rect.GetComponent<Image>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (label.Length != 0 || objectName == null)
                Label(rect, label, TopLeft, 0, 0, width, height, size, WorkshopPalette.Ink, TextAnchor.MiddleCenter, true);
            button.onClick.AddListener(() => { callback(); BrickAudio.Editor(BrickAudio.Cue.Ui); });
            Tint(button, WorkshopPalette.Tile);
            return button;
        }

        static void Tint(Button button, Color fill)
        {
            button.colors = new ColorBlock
            {
                normalColor = fill, highlightedColor = Color.Lerp(fill, WorkshopPalette.Gold, .23f),
                pressedColor = Color.Lerp(fill, WorkshopPalette.Orange, .27f), selectedColor = fill,
                disabledColor = WorkshopPalette.Line, colorMultiplier = 1, fadeDuration = .07f
            };
            button.targetGraphic.color = Color.white;
        }

        Text Label(RectTransform parent, string text, Vector2 anchor, float x, float y, float width, float height,
            int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false)
        {
            Text label = MakeRect(parent, "Text", anchor, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.text = text;
            label.color = color;
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }

        RawImage Picture(RectTransform parent, string name, Vector2 anchor, float x, float y, float width, float height)
        {
            RawImage image = MakeRect(parent, name, anchor, x, y, width, height).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        RectTransform Block(RectTransform parent, string name, Vector2 anchor, float x, float y, float width, float height,
            Color fill, bool square = false)
        {
            RectTransform rect = MakeRect(parent, name, anchor, x, y, width, height);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = fill;
            if (!square)
            {
                image.sprite = rounded;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1.15f;
            }
            return rect;
        }

        void StretchLine(RectTransform parent, string name, Color fill) =>
            Block(parent, name, BottomLeft, 0, 1, 0, 1, fill, square: true).anchorMax = new Vector2(1, 0);

        static RectTransform MakeRect(RectTransform parent, string name, Vector2 anchor, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = TopLeft;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        static Sprite MakeRounded(out Texture2D texture)
        {
            const int size = 48;
            const int radius = 11;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Abs(x + .5f - size / 2f) - (size / 2f - radius));
                float dy = Mathf.Max(0, Mathf.Abs(y + .5f - size / 2f) - (size / 2f - radius));
                float coverage = Mathf.Clamp01(radius + .5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * coverage));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one / 2, 100, 0, SpriteMeshType.FullRect,
                Vector4.one * (radius + 1));
        }
    }

    sealed class PartThumbs
    {
        const int Resolution = 160;
        readonly WorkshopArt art;
        readonly Camera camera;
        readonly RenderTexture buffer;
        readonly Dictionary<PartKind, Texture2D> icons = new();

        public PartThumbs(Transform parent, WorkshopArt art)
        {
            this.art = art;
            camera = new GameObject("Catalog preview camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.SetParent(parent, false);
            camera.enabled = false;
            camera.cullingMask = 1 << WorkshopArt.PreviewLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.orthographic = true;
            camera.allowHDR = false;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 30;
            buffer = new RenderTexture(Resolution, Resolution, 24, RenderTextureFormat.ARGB32) { name = "Catalog preview" };
            camera.targetTexture = buffer;
        }

        public Texture2D Icon(PartKind kind)
        {
            if (icons.TryGetValue(kind, out Texture2D icon)) return icon;
            var part = new VehiclePart(0, kind, Vector3.zero, Quaternion.identity, WheelRole.Free);
            icon = RenderModel(art.Part(camera.transform.parent, part), part.WorldVolume(part.Spec.VisualBounds),
                part.Spec.Category == PartCategory.Figures ? 139 : -41);
            icons.Add(kind, icon);
            return icon;
        }

        internal Texture2D VehicleIcon(VehicleAssembly assembly)
        {
            var root = new GameObject("Vehicle preview").transform;
            root.SetParent(camera.transform.parent, false);
            Bounds bounds = assembly.Parts[0].WorldVolume(assembly.Parts[0].Spec.VisualBounds);
            try
            {
                foreach (VehiclePart part in assembly.Parts)
                {
                    art.Part(root, part.IsWheel ? part.WithRole(assembly.ResolveWheelRole(part)) : part);
                    bounds.Encapsulate(part.WorldVolume(part.Spec.VisualBounds));
                }
            }
            catch
            {
                root.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(root.gameObject);
                throw;
            }
            return RenderModel(root, bounds, 139);
        }

        Texture2D RenderModel(Transform model, Bounds visual, float yaw = -41)
        {
            Quaternion rotation = Quaternion.Euler(29, yaw, 0);
            foreach (Transform child in model.GetComponentsInChildren<Transform>())
                child.gameObject.layer = WorkshopArt.PreviewLayer;
            float distance = Mathf.Max(9, visual.extents.magnitude * 2);
            camera.farClipPlane = distance + visual.extents.magnitude + 1;
            camera.transform.SetPositionAndRotation(visual.center - rotation * Vector3.forward * distance, rotation);
            camera.orthographicSize = Mathf.Max(.32f, visual.size.magnitude * .53f);
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.Render();
                RenderTexture.active = buffer;
                var icon = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
                icon.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0, false);
                Color32[] pixels = icon.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color32 pixel = pixels[i];
                    if (pixel.a == 0 || pixel.a == 255) continue;
                    float alpha = pixel.a / 255f;
                    pixels[i] = new Color32((byte)Mathf.Min(255, pixel.r / alpha),
                        (byte)Mathf.Min(255, pixel.g / alpha), (byte)Mathf.Min(255, pixel.b / alpha), pixel.a);
                }
                icon.SetPixels32(pixels);
                icon.Apply(false, true);
                return icon;
            }
            finally
            {
                RenderTexture.active = previous;
                model.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(model.gameObject);
            }
        }

        public void Dispose()
        {
            foreach (Texture2D texture in icons.Values) UnityEngine.Object.Destroy(texture);
            buffer.Release();
            UnityEngine.Object.Destroy(buffer);
        }
    }
}

