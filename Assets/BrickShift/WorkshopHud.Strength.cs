using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        RectTransform strengthPanel;
        RectTransform aimReadout;
        StrengthOverlay strengthOverlay;
        Button strengthStart, strike;
        Button analysisButton;
        RectTransform analysisPanel;
        Text analysisCounts, analysisRecovery, analysisContact, analysisLegend, strengthLegend;
        int shownDriveBreaks = -1, shownTrackBreaks = -1, shownImpactPart = -2;
        int shownDriveRecovering = -1, shownStrengthRecovering = -1;
        StudReleaseMode shownDriveMode, shownStrengthMode;
        const string IndividualLegend = "Точки — нагрузка при разрыве";
        const string RecoveryLegend = IndividualLegend + "\nКонтур зеленеет при восстановлении";
        const string OpeningLegend = IndividualLegend + "\nКонтур краснеет при раскрытии";
        readonly List<TestVehicle.RecoveringMount> strengthRecoveringMounts = new();
        InputField force, azimuth, elevation, height, dropPitch, dropRoll;
        Text targetLabel, strengthResult, aimReading;
        int shownBreaks = -1;
        SimulationScale shownStrengthScale = new(1);

        internal float UiScale => Mathf.Max(.01f, canvas.scaleFactor);
        internal float StrikeForce
        {
            get
            {
                float factor = SimulationScale.Active.ForceFactor;
                return Value(force, 4 * factor, .01f * factor, 500 * factor);
            }
        }

        internal Vector3 StrikeDirection
        {
            get
            {
                float yaw = Value(azimuth, 0, -180, 180) * Mathf.Deg2Rad;
                float pitch = Value(elevation, 0, -90, 90) * Mathf.Deg2Rad;
                float horizontal = Mathf.Cos(pitch);
                return new Vector3(Mathf.Sin(yaw) * horizontal, Mathf.Sin(pitch), Mathf.Cos(yaw) * horizontal);
            }
        }

        void BreakLegend(RectTransform panel, float y)
        {
            Picture(panel, "Break load", TopLeft, 15, y, 274, 7).texture = strengthRamp;
            foreach (int ratio in new[] { 0, 1, 3, 9 })
            {
                float x = 15 + 274 * StrengthOverlay.BreakScale(ratio);
                TextAnchor align = ratio == 0 ? TextAnchor.MiddleLeft :
                    ratio == 9 ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter;
                Label(panel, ratio == 9 ? "900%+" : $"{ratio * 100}%", TopLeft,
                    Mathf.Clamp(x - 21, 15, 247), y - 7, 42, 18, 12, WorkshopPalette.Muted, align);
            }
        }

        void CreateStrengthControls()
        {
            RectTransform overlay = MakeRect(root, "Strength markers", TopLeft, 0, 0, 0, 0);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            strengthOverlay = overlay.gameObject.AddComponent<StrengthOverlay>();
            strengthOverlay.raycastTarget = false;
            aimReadout = Block(overlay, "Aim force", TopLeft, 0, 0, 90, 29, WorkshopPalette.Gold);
            aimReadout.GetComponent<Image>().raycastTarget = false;
            aimReading = Label(aimReadout, "", TopLeft, 0, 0, 90, 29, 17, WorkshopPalette.Ink,
                TextAnchor.MiddleCenter, bold: true);

            analysisButton = Action(root, "Анализ удара · I", TopLeft, 24, -HeaderHeight - 10, 168, 36,
                game.ToggleDriveAnalysis, 16);
            analysisPanel = Block(root, "Drive impact analysis", TopLeft, 24, -HeaderHeight - 50, 304, 159,
                WorkshopPalette.Panel);
            analysisCounts = Label(analysisPanel, "", TopLeft, 12, -6, 280, 21, 15, WorkshopPalette.Ink);
            analysisRecovery = Label(analysisPanel, "", TopLeft, 12, -27, 280, 21, 15, WorkshopPalette.Ink);
            analysisContact = Label(analysisPanel, "", TopLeft, 12, -48, 280, 21, 15, WorkshopPalette.Ink);
            analysisLegend = Label(analysisPanel, RecoveryLegend + "\nЖёлтая точка — место удара",
                TopLeft, 12, -72, 280, 54, 13, WorkshopPalette.Muted, TextAnchor.UpperLeft);
            BreakLegend(analysisPanel, -126);
            SetDriveAnalysis(available: false, visible: false);

            strengthStart = Action(header, "Тест прочности", TopRight, -494, -11, 205, 46, game.StartStrength, 21);
            strengthPanel = Block(root, "Strength controls", TopLeft, 18, -86, 304, 668, WorkshopPalette.Panel);
            Label(strengthPanel, "Удар", TopLeft, 15, -12, 274, 33, 24, WorkshopPalette.Ink, bold: true);
            targetLabel = Label(strengthPanel, "", TopLeft, 15, -45, 274, 37, 15, WorkshopPalette.Muted);
            force = Number("Сила, Н (10 мс)", "4", 82);
            azimuth = Number("Азимут, °", "0", 120);
            elevation = Number("Подъём, °", "0", 158);
            strike = Action(strengthPanel, "Повторить удар", TopLeft, 15, -200, 274, 38,
                () => game.RepeatStrike(StrikeForce, StrikeDirection));

            Label(strengthPanel, "Падение", TopLeft, 15, -254, 274, 36, 24, WorkshopPalette.Ink, bold: true);
            height = Number("Высота, м", "0.5", 296);
            dropPitch = Number("Тангаж, °", "15", 334);
            dropRoll = Number("Крен, °", "0", 372);
            Action(strengthPanel, "Сбросить с высоты", TopLeft, 15, -414, 274, 38, DropAtSettings);
            Action(strengthPanel, "Восстановить сборку", TopLeft, 15, -461, 274, 36, game.ResetRun);
            strengthResult = Label(strengthPanel, "", TopLeft, 15, -506, 274, 83, 16, WorkshopPalette.Ink, TextAnchor.UpperLeft);
            strengthLegend = Label(strengthPanel, RecoveryLegend,
                TopLeft, 15, -587, 274, 34, 13, WorkshopPalette.Muted, TextAnchor.UpperLeft);
            BreakLegend(strengthPanel, -622);
            Label(strengthPanel, "ПКМ — обзор    •    Колесо — масштаб", TopLeft, 15, -647, 274, 20, 14, WorkshopPalette.Muted);
        }

        internal void DropAtSettings() => game.DropStrength(Value(height,
                .5f * SimulationScale.Active.Size, 0, 5 * SimulationScale.Active.Size),
            Value(dropPitch, 15, -180, 180), Value(dropRoll, 0, -180, 180));

        InputField Number(string title, string initial, float y)
        {
            Label(strengthPanel, title, TopLeft, 15, -y, 174, 31, 16, WorkshopPalette.Ink);
            RectTransform box = Block(strengthPanel, title, TopLeft, 193, -y, 96, 31, WorkshopPalette.Tile);
            InputField field = box.gameObject.AddComponent<InputField>();
            field.targetGraphic = box.GetComponent<Image>();
            field.textComponent = Label(box, "", TopLeft, 9, 0, 79, 31, 16, WorkshopPalette.Ink);
            field.characterLimit = 12;
            field.onValidateInput = (_, index, key) =>
                key >= '0' && key <= '9' || key == '.' || key == ',' || (key == '-' && index == 0) ? key : '\0';
            field.SetTextWithoutNotify(initial);
            return field;
        }

        static float Value(InputField field, float fallback, float min, float max)
        {
            string value = field.text;
            if (value.IndexOf(',') >= 0) value = value.Replace(',', '.');
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                float.IsFinite(parsed) ? Mathf.Clamp(parsed, min, max) : fallback;
        }

        internal void SetStrikeDirection(Vector3 direction)
        {
            azimuth.SetTextWithoutNotify((Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg).ToString("0.#", CultureInfo.InvariantCulture));
            elevation.SetTextWithoutNotify((Mathf.Asin(Mathf.Clamp(direction.y, -1, 1)) * Mathf.Rad2Deg).ToString("0.#", CultureInfo.InvariantCulture));
        }

        internal void SetStrikeParameters(float newtons, Vector3 direction)
        {
            force.SetTextWithoutNotify(newtons.ToString("0.#", CultureInfo.InvariantCulture));
            SetStrikeDirection(direction);
        }

        internal void RefreshStrength(bool forceRefresh)
        {
            SimulationScale scale = SimulationScale.Active;
            if (scale.Size != shownStrengthScale.Size)
            {
                float oldForce = shownStrengthScale.ForceFactor;
                float normalizedForce = Value(force, 4 * oldForce, .01f * oldForce, 500 * oldForce) / oldForce;
                float oldSize = shownStrengthScale.Size;
                float normalizedHeight = Value(height, .5f * oldSize, 0, 5 * oldSize) / oldSize;
                force.SetTextWithoutNotify((normalizedForce * scale.ForceFactor).ToString("0.#", CultureInfo.InvariantCulture));
                height.SetTextWithoutNotify((normalizedHeight * scale.Size).ToString("0.##", CultureInfo.InvariantCulture));
                shownStrengthScale = scale;
            }
            TestVehicle runner = game.Runner;
            var broken = runner.BrokenMounts;
            strengthRecoveringMounts.Clear();
            runner.CollectRecoveringMounts(strengthRecoveringMounts, Time.timeAsDouble);
            int recovering = strengthRecoveringMounts.Count;
            StudReleaseMode mode = runner.StudRelease;
            if (!forceRefresh && shownBreaks == broken.Count && shownStrengthRecovering == recovering &&
                shownStrengthMode == mode) return;
            shownBreaks = broken.Count;
            shownStrengthRecovering = recovering;
            shownStrengthMode = mode;
            strengthLegend.text = StudReleaseLegend(mode);
            VehiclePart target = game.StrikeTarget;
            strike.interactable = game.CanRepeatStrengthStrike;
            targetLabel.text = target == null ? "Зажми ЛКМ на детали, потяни и отпусти"
                : $"{target.Spec.Name} #{target.Id}\nЗажми ЛКМ, потяни и отпусти";
            string recoveryText = StudReleaseStatus(mode, recovering);
            strengthResult.text = broken.Count == 0
                ? (recovering > 0 ? recoveryText : recoveryText + "\nКрепления целы")
                : $"Разошлось креплений: {broken.Count}\nФрагментов: {runner.FragmentCount}\n" +
                    $"Последний разрыв: #{broken[broken.Count - 1].PartA} ↔ #{broken[broken.Count - 1].PartB}\n" +
                    recoveryText;
        }

        internal void DrawStrength(Camera camera, Vector3? point, Vector3? tail, float newtons)
        {
            RefreshStrength(false);
            strengthOverlay.Draw(camera, game.Runner.BrokenMounts, strengthRecoveringMounts, point, tail);
            Vector3 screen = point.HasValue ? camera.WorldToScreenPoint(point.Value) : Vector3.zero;
            bool showForce = tail.HasValue && screen.z > camera.nearClipPlane && screen.x >= 0 &&
                screen.x <= Screen.width && screen.y >= 0 && screen.y <= Screen.height;
            aimReadout.gameObject.SetActive(showForce);
            if (!showForce) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(strengthOverlay.rectTransform, screen, null, out Vector2 position);
            aimReadout.anchoredPosition = new Vector2(
                Mathf.Clamp(position.x + 14, 4, Mathf.Max(4, root.rect.width - 94)),
                Mathf.Clamp(position.y - 12, 33 - root.rect.height, -HeaderHeight - 4));
            string reading = $"{newtons:0.#} Н";
            if (aimReading.text != reading) aimReading.text = reading;
        }

        internal void SetDriveAnalysis(bool available, bool visible)
        {
            analysisButton.gameObject.SetActive(available);
            analysisPanel.gameObject.SetActive(visible);
            Tint(analysisButton, visible ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            if (game.StrengthMode) return;
            aimReadout.gameObject.SetActive(false);
            strengthOverlay.gameObject.SetActive(visible);
        }

        internal void DrawDriveAnalysis(Camera camera, IReadOnlyList<TestVehicle.BrokenMount> broken,
            IReadOnlyList<TestVehicle.RecoveringMount> recovering, int vehicleCount, Vector3? point, Vector3? tail, int impactPart)
        {
            strengthOverlay.Draw(camera, broken, recovering, point, tail);
            int trackCount = broken.Count - vehicleCount;
            if (vehicleCount != shownDriveBreaks || trackCount != shownTrackBreaks)
            {
                (shownDriveBreaks, shownTrackBreaks) = (vehicleCount, trackCount);
                analysisCounts.text = $"Разрывов · авто {vehicleCount} · трасса {trackCount}";
            }
            StudReleaseMode mode = game.Runner.StudRelease;
            if (recovering.Count != shownDriveRecovering || mode != shownDriveMode)
            {
                shownDriveRecovering = recovering.Count;
                shownDriveMode = mode;
                analysisRecovery.text = StudReleaseStatus(mode, shownDriveRecovering);
                analysisLegend.text = StudReleaseLegend(mode) + "\nЖёлтая точка — место удара";
            }
            int hit = point.HasValue ? impactPart : -1;
            if (hit == shownImpactPart) return;
            shownImpactPart = hit;
            analysisContact.text = hit > 0 ? $"Последний удар · деталь #{hit}" :
                hit == 0 ? "Последний удар отмечен на трассе" : "Ударов пока нет";
        }

        static string StudReleaseLegend(StudReleaseMode mode) => mode switch
        {
            StudReleaseMode.Progressive => OpeningLegend,
            StudReleaseMode.Individual => IndividualLegend,
            _ => RecoveryLegend
        };

        static string StudReleaseStatus(StudReleaseMode mode, int recovering) => mode switch
        {
            StudReleaseMode.Progressive => $"От края · приоткрыты: {recovering}",
            StudReleaseMode.Individual => "Режим «По шипам»",
            _ => $"Затухание · восстанавливаются: {recovering}"
        };
    }
}
