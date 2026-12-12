using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        const float OptionsWidth = 740, OptionsHeight = 730;
        const int ImpactOptionsTab = 4;
        const float OptionRowPitch = 55, OptionRowHeight = 47;
        static readonly string[] StudReleaseNames = { "Затухание", "От края", "По шипам" };
        readonly Button[] optionsTabs = new Button[6];
        readonly RectTransform[] optionsPages = new RectTransform[6];
        readonly List<OptionRow>[] optionsRows = { new(), new(), new(), new(), new(), new() };
        RectTransform optionsOverlay, optionsPanel;
        ScrollRect impactOptionsScroll;
        Button optionsButton, optionsReset, optionsDone;
        Text optionsScalePreview;
        int optionsTab, optionsFocus;
        bool optionsPadFocus;

        sealed class OptionRow
        {
            public Image Background;
            public Slider Slider;
            public UnityEngine.UI.Toggle Toggle;
            public Graphic Checkmark;
            public Button[] Choices;
            public Button Previous, Next;
            public Text Value;
            public Func<GamePreferences, float> Read;
            public System.Action<GamePreferences, float> Write;
            public Func<float, string> Format;
            public float Min, Max = 1, Step = 1;
        }

        bool OptionsVisible => optionsOverlay != null && optionsOverlay.gameObject.activeSelf;

        void CreateOptions()
        {
            optionsButton = Action(header, "Настройки", TopLeft, 391, -12, 118, 43, game.ToggleOptions, 16);
            BindHover(optionsButton.gameObject, "Настройки · F10 / Create");

            optionsOverlay = Block(root, "Settings overlay", BottomLeft, 0, 0, 0, 0,
                new Color(.07f, .07f, .09f, .68f), square: true);
            optionsOverlay.anchorMax = Vector2.one;
            optionsPanel = Block(optionsOverlay, "Game settings", new Vector2(.5f, .5f),
                -OptionsWidth / 2, OptionsHeight / 2, OptionsWidth, OptionsHeight, WorkshopPalette.Panel);
            Label(optionsPanel, "Настройки", TopLeft, 28, -18, 330, 50, 33, WorkshopPalette.Ink, bold: true);
            Label(optionsPanel, "Сохраняются автоматически", TopRight, -282, -26, 254, 31, 15,
                WorkshopPalette.Muted, TextAnchor.MiddleRight);

            string[] names = { "Симуляция", "Управление", "Звук", "Графика", "Замедление", "Колёса" };
            float tabWidth = (OptionsWidth - 56) / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                int tab = i;
                optionsTabs[i] = Action(optionsPanel, names[i], TopLeft, 28 + i * tabWidth, -81, tabWidth - 6, 42,
                    () => SelectOptionsTab(tab), 16);
                optionsPages[i] = i == ImpactOptionsTab ? CreateImpactOptionsPage() :
                    MakeRect(optionsPanel, names[i] + " controls", TopLeft, 28, -145, 684, 380);
            }

            AddOption(0, "Скорость игры", .25f, 2, .05f, p => p.GameSpeed, (p, value) => p.GameSpeed = value, x => $"{x:0.##}×");
            AddOption(0, "Гравитация", 0, 25, .1f, p => p.Gravity, (p, value) => p.Gravity = value, x => $"{x:0.##} м/с²");
            AddOption(0, "Масштаб машины", 1, 40, 1, p => p.ModelSize, (p, value) => p.ModelSize = value, x => $"{x:0}×");
            AddStepper(0, "Шаг физики · новый заезд", 0, GamePreferences.DrivingPhysicsSteps.Length - 1,
                p => p.DrivingPhysicsStepIndex, (p, value) => p.DrivingPhysicsStepIndex = value,
                x => $"{GamePreferences.DrivingPhysicsSteps[x] * 1000:0.##} мс");
            AddChoices(0, "Сон дальних обломков", p => p.DebrisSleep, (p, value) => p.DebrisSleep = value,
                "Штатный", "Обычный", "Раньше");
            AddChoices(0, "Другие препятствия трассы · новый заезд", p => p.ConnectedTrackStructures ? 1 : 0,
                (p, value) => p.ConnectedTrackStructures = value == 1, "По удару", "Крепления");
            AddChoices(0, "Расцепление шипов · новый заезд", p => (int)p.StudRelease,
                (p, value) => p.StudRelease = (StudReleaseMode)value, StudReleaseNames);
            optionsScalePreview = Label(optionsPages[0], "", TopLeft, 12, -389, 660, 59, 15,
                WorkshopPalette.Muted, TextAnchor.UpperLeft);

            AddOption(1, "Чувствительность руля · геймпад", .5f, 2, .05f, p => p.SteeringSensitivity,
                (p, value) => p.SteeringSensitivity = value, x => $"{x:0.##}×");
            AddCheckbox(1, "Плавная кривая стика", p => p.ProgressiveStick,
                (p, value) => p.ProgressiveStick = value);
            AddCheckbox(1, "Плавное руление клавишами", p => p.ProgressiveKeyboard,
                (p, value) => p.ProgressiveKeyboard = value);
            AddOption(1, "Скорость поворота колёс", 60, 240, 5, p => p.SteeringRate,
                (p, value) => p.SteeringRate = value, x => $"{x:0}°/с");
            AddOption(1, "Чувствительность камеры", .4f, 2.5f, .05f, p => p.CameraSensitivity,
                (p, value) => p.CameraSensitivity = value, x => $"{x:0.##}×");
            AddCheckbox(1, "Инверсия камеры по вертикали", p => p.InvertLook, (p, value) => p.InvertLook = value);
            AddOption(1, "Угол обзора в заезде", 38, 70, 1, p => p.DrivingFov,
                (p, value) => p.DrivingFov = value, x => $"{x:0}°");

            AddOption(2, "Общая громкость", 0, 1, .05f, p => p.MasterVolume,
                (p, value) => p.MasterVolume = value, Percent);
            AddOption(2, "Детали, столкновения и интерфейс", 0, 1, .05f, p => p.EffectsVolume,
                (p, value) => p.EffectsVolume = value, Percent);
            AddOption(2, "Двигатель и колёса", 0, 1, .05f, p => p.EngineVolume,
                (p, value) => p.EngineVolume = value, Percent);

            AddStepper(3, "Качество графики", -1, QualitySettings.names.Length - 1, p => p.Quality,
                (p, value) => p.Quality = value, x => x < 0 ? "Авто" : QualitySettings.names[x]);
            AddCheckbox(3, "Вертикальная синхронизация", p => p.VSync, (p, value) => p.VSync = value);
            AddStepper(3, "Предел кадров", 0, GamePreferences.FrameRates.Length - 1, p => p.FrameLimit,
                (p, value) => p.FrameLimit = value, x => GamePreferences.FrameRates[x] switch
                {
                    0 => "Авто", -1 => "Без лимита", var fps => $"{fps} кадр/с"
                });
            Label(optionsPages[3], "При включённой вертикальной синхронизации частоту задаёт дисплей.",
                TopLeft, 12, -170, 660, 37, 15, WorkshopPalette.Muted);

            AddCheckbox(4, "Замедление при тяжёлом ударе", p => p.ImpactSlowMotion,
                (p, value) => p.ImpactSlowMotion = value);
            AddOption(4, "Скорость в замедлении", GamePreferences.MinImpactSpeed, GamePreferences.MaxImpactSpeed,
                .01f, p => p.ImpactSpeed,
                (p, value) => p.ImpactSpeed = value, x => $"×{x:0.##}");
            AddOption(4, "Упреждение", 0, 1.5f, .01f, p => p.ImpactLead,
                (p, value) => p.ImpactLead = value, x => x == 0 ? "По контакту" : $"{x:0.##} с");
            AddOption(4, "Длительность входа", GamePreferences.MinImpactAttack, GamePreferences.MaxImpactAttack,
                .01f, p => p.ImpactAttack, (p, value) => p.ImpactAttack = value, Seconds);
            AddOption(4, "Удержание после удара", 0, GamePreferences.MaxImpactHold,
                .01f, p => p.ImpactHold, (p, value) => p.ImpactHold = value, Seconds);
            AddOption(4, "Длительность возврата", GamePreferences.MinImpactReturn, GamePreferences.MaxImpactReturn,
                .01f, p => p.ImpactReturn, (p, value) => p.ImpactReturn = value, Seconds);
            AddOption(4, "Камера и цветокоррекция", 0, 1, .05f, p => p.ImpactPresentation,
                (p, value) => p.ImpactPresentation = value, Percent);
            AddOption(4, "Приближение камеры", 0, GamePreferences.MaxImpactApproach, .05f, p => p.ImpactApproach,
                (p, value) => p.ImpactApproach = value, Percent);
            AddChoices(4, "Движение камеры при ударе", p => p.ImpactSideRail ? 1 : 0,
                (p, value) => p.ImpactSideRail = value == 1, "Долли-зум", "Проезд");
            AddCheckbox(4, "Отделять обломки порциями", p => p.BatchImpactDebris,
                (p, value) => p.BatchImpactDebris = value);
            optionsPages[4].sizeDelta = new Vector2(684, (optionsRows[4].Count - 1) * OptionRowPitch + OptionRowHeight);

            AddOption(5, "Трение колёс на всех покрытиях", 0, 3, .05f, p => p.TireGrip,
                (p, value) => p.TireGrip = value, x => $"{x:0.##}×");
            AddOption(5, "Боковое сцепление резины", .1f, 2, .05f, p => p.TireLateralGrip,
                (p, value) => p.TireLateralGrip = value, x => $"{x:0.##}×");
            AddOption(5, "Потеря сцепления в заносе", 0, 2, .05f, p => p.TireSlidingGripDrop,
                (p, value) => p.TireSlidingGripDrop = value, x => $"{x:0.##}×");
            AddOption(5, "Сопротивление качению", 0, 2, .05f, p => p.RollingResistance,
                (p, value) => p.RollingResistance = value, x => $"{x:0.##}×");
            AddOption(5, "Сцепление на асфальте", .6f, 1.3f, .05f, p => p.AsphaltGrip,
                (p, value) => p.AsphaltGrip = value, x => $"{x:0.##}×");
            AddOption(5, "Плавность перехода в скольжение", .5f, 2, .05f, p => p.TireSlipTransition,
                (p, value) => p.TireSlipTransition = value, x => $"{x:0.##}×");
            AddOption(5, "Момент рулевого привода", .5f, 6, .1f, p => p.MaxSteeringTorque,
                (p, value) => p.MaxSteeringTorque = value, x => $"{x:0.0} мН·м");
            AddCheckbox(5, "Помощь при выходе из заноса", p => p.SpinRecoveryAssist,
                (p, value) => p.SpinRecoveryAssist = value);

            Label(optionsPanel, "L1 / R1 — вкладки   ·   ↑ / ↓ — строка   ·   ← / → — значение   ·   ○ — закрыть",
                BottomLeft, 28, 99, 684, 27, 14, WorkshopPalette.Muted);
            optionsReset = Action(optionsPanel, "Сбросить настройки", BottomLeft, 28, 64, 210, 42, () =>
            {
                game.ResetPreferences();
                RefreshOptions();
            }, 17);
            optionsDone = Action(optionsPanel, "Готово", new Vector2(1, 0), -166, 64, 138, 42, game.ToggleOptions, 18);
            Tint(optionsDone, WorkshopPalette.Gold);
            Label(optionsPanel, "Геометрия · LDraw.org   |   Крепления · LDCad Shadow Library (CC BY-SA 4.0)",
                BottomLeft, 28, 19, 684, 16, 11, WorkshopPalette.Muted);
            SelectOptionsTab(0);
            optionsOverlay.gameObject.SetActive(false);
        }

        static string OnOff(float value) => value > .5f ? "Вкл." : "Выкл.";
        static string Percent(float value) => $"{value * 100:0}%";
        static string Seconds(float value) => $"{value:0.##} с";

        RectTransform CreateImpactOptionsPage()
        {
            RectTransform page = MakeRect(optionsPanel, "Slow motion settings", TopLeft, 28, -145, 700, 380);
            RectTransform viewport = Block(page, "Viewport", TopLeft, 0, 0, 684, 380, Color.clear, square: true);
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = MakeRect(viewport, "Controls", TopLeft, 0, 0, 684, 0);

            var track = Block(page, "Scrollbar", TopLeft, 690, 0, 10, 380, WorkshopPalette.Tile);
            var trackArea = MakeRect(track, "Sliding area", TopLeft, 0, 0, 10, 380);
            var handle = Block(trackArea, "Handle", TopLeft, 0, 0, 0, 0, WorkshopPalette.Gold);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handle.GetComponent<Image>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };

            impactOptionsScroll = page.gameObject.AddComponent<ScrollRect>();
            impactOptionsScroll.viewport = viewport;
            impactOptionsScroll.content = content;
            impactOptionsScroll.horizontal = false;
            impactOptionsScroll.movementType = ScrollRect.MovementType.Clamped;
            impactOptionsScroll.scrollSensitivity = OptionRowPitch;
            impactOptionsScroll.verticalScrollbar = scrollbar;
            return content;
        }

        OptionRow CreateOptionRow(int tab, string title, out RectTransform row)
        {
            var group = optionsRows[tab];
            row = Block(optionsPages[tab], title, TopLeft, 0, -group.Count * OptionRowPitch, 684,
                OptionRowHeight, WorkshopPalette.Tile);
            Label(row, title, TopLeft, 12, -3, 324, 41, 16, WorkshopPalette.Ink);
            var entry = new OptionRow { Background = row.GetComponent<Image>() };
            group.Add(entry);
            return entry;
        }

        void AddOption(int tab, string title, float min, float max, float step, Func<GamePreferences, float> read,
            System.Action<GamePreferences, float> write, Func<float, string> format)
        {
            OptionRow entry = CreateOptionRow(tab, title, out RectTransform row);
            entry.Value = Label(row, "", TopRight, -116, -3, 102, 41, 15, WorkshopPalette.Ink, TextAnchor.MiddleRight, true);
            RectTransform control = Block(row, title + " slider", TopLeft, 342, -7, 217, 33, Color.clear, square: true);
            Slider slider = control.gameObject.AddComponent<Slider>();
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = step == 1;
            var bar = Block(control, "Track", TopLeft, 9, -14, 199, 5, WorkshopPalette.Line, square: true);
            bar.GetComponent<Image>().raycastTarget = false;
            var fill = Block(bar, "Fill", TopLeft, 0, 0, 0, 0, WorkshopPalette.Gold, square: true);
            fill.anchorMax = Vector2.one;
            fill.GetComponent<Image>().raycastTarget = false;
            var handleArea = MakeRect(control, "Handle area", TopLeft, 9, -8, 199, 18);
            var handle = Block(handleArea, "Handle", TopLeft, 0, 0, 18, 0, WorkshopPalette.Ink);
            handle.pivot = new Vector2(.5f, .5f);
            handle.anchorMin = handle.anchorMax = new Vector2(0, .5f);
            handle.anchoredPosition = Vector2.zero;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            entry.Slider = slider;
            (entry.Min, entry.Max, entry.Step) = (min, max, step);
            (entry.Read, entry.Write, entry.Format) = (read, write, format);
            slider.onValueChanged.AddListener(raw => SetOption(entry, Mathf.Round(raw / step) * step));
        }

        void AddCheckbox(int tab, string title, Func<GamePreferences, bool> read, System.Action<GamePreferences, bool> write)
        {
            OptionRow entry = CreateOptionRow(tab, title, out RectTransform row);
            RectTransform box = Block(row, "Checkbox", TopRight, -100, -10, 26, 26, WorkshopPalette.Ink);
            RectTransform fill = Block(box, "Checkbox fill", TopLeft, 2, -2, 22, 22, WorkshopPalette.Paper);
            var mark = MakeRect(box, "Check mark", TopLeft, 2, -2, 22, 22).gameObject.AddComponent<WorkshopToolIcon>();
            mark.SetShape(ToolIcon.Check);
            mark.color = WorkshopPalette.Ink;
            mark.raycastTarget = false;
            fill.GetComponent<Image>().raycastTarget = false;
            var toggle = row.gameObject.AddComponent<UnityEngine.UI.Toggle>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.transition = Selectable.Transition.None;
            toggle.targetGraphic = fill.GetComponent<Image>();
            entry.Toggle = toggle;
            entry.Checkmark = mark;
            entry.Value = Label(row, "", TopRight, -64, -3, 52, 41, 15, WorkshopPalette.Ink, bold: true);
            entry.Read = prefs => read(prefs) ? 1 : 0;
            entry.Write = (prefs, state) => write(prefs, state > .5f);
            entry.Format = OnOff;
            toggle.onValueChanged.AddListener(state => SetOption(entry, state ? 1 : 0));
        }

        void AddChoices(int tab, string title, Func<GamePreferences, int> read,
            System.Action<GamePreferences, int> write, params string[] labels)
        {
            OptionRow entry = CreateOptionRow(tab, title, out RectTransform row);
            entry.Max = labels.Length - 1;
            entry.Read = prefs => read(prefs);
            entry.Write = (prefs, value) => write(prefs, (int)value);
            entry.Choices = new Button[labels.Length];
            const float gap = 4;
            float width = (330 - (labels.Length - 1) * gap) / labels.Length;
            var track = Block(row, "Mode choices", TopLeft, 338, -5, 334, 37, WorkshopPalette.Line);
            for (int i = 0; i < labels.Length; i++)
            {
                int choice = i;
                entry.Choices[i] = Action(track, labels[i], TopLeft, 2 + i * (width + gap), -2, width, 33,
                    () => SetOption(entry, choice), 15);
            }
        }

        void AddStepper(int tab, string title, int min, int max, Func<GamePreferences, int> read,
            System.Action<GamePreferences, int> write, Func<int, string> format)
        {
            OptionRow entry = CreateOptionRow(tab, title, out RectTransform row);
            (entry.Min, entry.Max) = (min, max);
            entry.Read = prefs => read(prefs);
            entry.Write = (prefs, value) => write(prefs, (int)value);
            entry.Format = value => format((int)value);
            entry.Previous = Action(row, "‹", TopLeft, 338, -5, 34, 37,
                () => SetOption(entry, entry.Read(GamePreferences.Current) - 1), 22);
            entry.Next = Action(row, "›", TopLeft, 638, -5, 34, 37,
                () => SetOption(entry, entry.Read(GamePreferences.Current) + 1), 22);
            Tint(entry.Previous, WorkshopPalette.Paper);
            Tint(entry.Next, WorkshopPalette.Paper);
            var field = Block(row, "Selected value", TopLeft, 376, -5, 258, 37, WorkshopPalette.Paper);
            entry.Value = Label(field, "", TopLeft, 6, 0, 246, 37, 15, WorkshopPalette.Ink, TextAnchor.MiddleCenter, true);
            entry.Value.resizeTextForBestFit = true;
            entry.Value.resizeTextMinSize = 11;
            entry.Value.resizeTextMaxSize = 15;
        }

        static void SetOptionDisplay(OptionRow row, float value)
        {
            if (row.Toggle != null)
            {
                bool enabled = value > .5f;
                row.Toggle.SetIsOnWithoutNotify(enabled);
                row.Toggle.targetGraphic.color = enabled ? WorkshopPalette.Gold : WorkshopPalette.Paper;
                row.Checkmark.gameObject.SetActive(enabled);
            }
            else if (row.Choices != null)
            {
                for (int i = 0; i < row.Choices.Length; i++)
                    Tint(row.Choices[i], i == (int)value ? WorkshopPalette.Gold : WorkshopPalette.Paper);
            }
            else if (row.Slider != null) row.Slider.SetValueWithoutNotify(value);
            else
            {
                row.Previous.interactable = value > row.Min;
                row.Next.interactable = value < row.Max;
            }
            if (row.Value != null) row.Value.text = row.Format(value);
        }

        void SetOption(OptionRow row, float value)
        {
            value = Mathf.Clamp(value, row.Min, row.Max);
            SetOptionDisplay(row, value);
            if (Mathf.Approximately(value, row.Read(GamePreferences.Current))) return;
            row.Write(GamePreferences.Current, value);
            game.PreferencesChanged();
            RefreshScalePreview();
        }

        internal void SetOptionsVisible(bool visible)
        {
            optionsOverlay.gameObject.SetActive(visible);
            optionsPadFocus = false;
            if (!visible) return;
            optionsOverlay.SetAsLastSibling();
            padFocusFrame.gameObject.SetActive(false);
            float fit = Mathf.Min((root.rect.width - 24) / OptionsWidth, (root.rect.height - 24) / OptionsHeight);
            optionsPanel.localScale = Vector3.one * Mathf.Clamp(fit, .25f, 1);
            // Recenter after fitting the panel to narrow or short windows.
            Vector2 size = Vector2.Scale(optionsPanel.sizeDelta, optionsPanel.localScale);
            optionsPanel.anchoredPosition = new Vector2(-size.x * .5f, size.y * .5f);
            SelectOptionsTab(optionsTab);
            RefreshOptions();
        }

        void SelectOptionsTab(int tab)
        {
            optionsTab = tab;
            optionsFocus = 0;
            for (int i = 0; i < optionsTabs.Length; i++)
            {
                Tint(optionsTabs[i], i == tab ? WorkshopPalette.Gold : WorkshopPalette.Tile);
                if (i != ImpactOptionsTab) optionsPages[i].gameObject.SetActive(i == tab);
            }
            impactOptionsScroll.gameObject.SetActive(tab == ImpactOptionsTab);
            if (tab == ImpactOptionsTab)
            {
                impactOptionsScroll.StopMovement();
                impactOptionsScroll.content.anchoredPosition = Vector2.zero;
            }
            UpdateOptionsFocus();
        }

        void RefreshOptions()
        {
            foreach (var group in optionsRows)
            foreach (OptionRow row in group)
            {
                SetOptionDisplay(row, row.Read(GamePreferences.Current));
            }
            RefreshScalePreview();
        }

        void RefreshScalePreview()
        {
            SimulationScale scale = new(GamePreferences.Current.ModelSize);
            Vector3 dimensions = game.OptionsVehicleSize / scale.WorldUnitsPerMeter;
            string applies = game.Runner != null && SimulationScale.Active.Size != scale.Size
                ? "Новый масштаб применится при следующем запуске теста."
                : "Размеры машины и площадки меняются вместе.";
            StudReleaseMode activeRelease = SimulationScale.Active.StudRelease;
            string releaseName = StudReleaseNames[(int)activeRelease];
            string release = game.Runner == null ? "" : "\n" +
                (activeRelease == GamePreferences.Current.StudRelease
                    ? $"Расцепление в текущем заезде: {releaseName}."
                    : $"Сейчас: {releaseName}. Новый режим — при следующем запуске.");
            optionsScalePreview.text = $"Сборка  {dimensions.z:0.###} × {dimensions.x:0.###} × {dimensions.y:0.###} м   ·   " +
                $"{FormatMass(scale.Kilograms(game.Assembly.Mass))}\n{applies}{release}";
        }

        internal void UpdateOptionsPad(Gamepad pad, Vector2Int direction)
        {
            if (pad == null) return;
            bool previousTab = pad.leftShoulder.wasPressedThisFrame, nextTab = pad.rightShoulder.wasPressedThisFrame;
            bool confirm = pad.buttonSouth.wasPressedThisFrame;
            if (!previousTab && !nextTab && !confirm && direction == Vector2Int.zero) return;
            optionsPadFocus = true;
            if (previousTab || nextTab)
                SelectOptionsTab((optionsTab + (previousTab ? -1 : 1) + optionsTabs.Length) % optionsTabs.Length);
            var current = optionsRows[optionsTab];
            optionsFocus = Mathf.Clamp(optionsFocus - direction.y, 0, current.Count + 1);
            if (optionsFocus < current.Count)
            {
                if (optionsTab == ImpactOptionsTab && direction.y != 0)
                {
                    impactOptionsScroll.StopMovement();
                    RectTransform content = impactOptionsScroll.content;
                    float rowTop = optionsFocus * OptionRowPitch;
                    float window = impactOptionsScroll.viewport.rect.height;
                    content.anchoredPosition = new Vector2(0, Mathf.Clamp(content.anchoredPosition.y,
                        Mathf.Max(0, rowTop + OptionRowHeight - window), rowTop));
                }
                OptionRow option = current[optionsFocus];
                float currentValue = option.Read(GamePreferences.Current);
                if (option.Slider == null && confirm)
                    SetOption(option, currentValue >= option.Max ? option.Min : currentValue + option.Step);
                else if (direction.x != 0) SetOption(option, currentValue + direction.x * option.Step);
            }
            if (confirm && optionsFocus >= current.Count)
                (optionsFocus == current.Count ? optionsReset : optionsDone).onClick.Invoke();
            if (OptionsVisible) UpdateOptionsFocus();
        }

        void UpdateOptionsFocus()
        {
            List<OptionRow> current = optionsRows[optionsTab];
            for (int i = 0; i < current.Count; i++)
                current[i].Background.color = optionsPadFocus && i == optionsFocus
                    ? Color.Lerp(WorkshopPalette.Tile, WorkshopPalette.Gold, .35f) : WorkshopPalette.Tile;
            Tint(optionsReset, optionsPadFocus && optionsFocus == current.Count ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            Tint(optionsDone, optionsPadFocus && optionsFocus == current.Count + 1 ? WorkshopPalette.Orange : WorkshopPalette.Gold);
        }

        static string FormatMass(float kilograms) =>
            kilograms >= 1 ? $"{kilograms:0.##} кг" : $"{kilograms * 1000:0.##} г";
    }
}
