using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        const float GarageWidth = 900;
        const float GarageHeight = 660;
        const float GarageCardWidth = 266;
        const float GarageCardHeight = 169;
        readonly VehicleLibrary vehicles = new();
        readonly List<GarageCard> garageCards = new();
        IReadOnlyList<VehicleLibrary.Entry> savedVehicles = Array.Empty<VehicleLibrary.Entry>();
        RectTransform garageOverlay, garageContent;
        ScrollRect garageScroll;
        InputField garageName, importPath;
        Button garageSave, garageBrowse, garageImport, garageClose;
        Button replaceMissing, skipMissing;
        bool replaceOptional = true;
        Text garageMessage;
        string suggestedName;
        int damagedVehicles;
        string catalogueError;

        sealed class GarageCard
        {
            public Button Button;
            public Text Detail;
            public RawImage Image;
            public Texture2D Texture;
            public Func<VehicleAssembly> Open;
            public string Name;
            public bool Rendered;
        }

        internal bool GarageOpen => garageOverlay != null && garageOverlay.gameObject.activeSelf;

        void CreateGarage()
        {
            garageOverlay = Block(root, "Vehicle library overlay", BottomLeft, 0, 0, 0, 0,
                WithAlpha(WorkshopPalette.Ink, .56f), square: true);
            garageOverlay.anchorMax = Vector2.one;
            garageOverlay.offsetMin = garageOverlay.offsetMax = Vector2.zero;
            var panel = Block(garageOverlay, "Vehicle library", new Vector2(.5f, .5f),
                -GarageWidth / 2, GarageHeight / 2, GarageWidth, GarageHeight, WorkshopPalette.Panel);

            Label(panel, "Машины", TopLeft, 28, -16, 580, 50, 37, WorkshopPalette.Ink, bold: true);
            garageClose = Action(panel, "Закрыть", TopLeft, 746, -22, 126, 40, CloseGarage, 17);
            garageName = GarageField(panel, "Vehicle name", "Название машины", 28, -82, 688, 80);
            garageSave = Action(panel, "Сохранить", TopLeft, 726, -82, 146, 44, SaveGarageVehicle, 18);
            Tint(garageSave, WorkshopPalette.Gold);
            garageName.onEndEdit.AddListener(_ =>
            {
                Keyboard current = Keyboard.current;
                if (GarageOpen && (current?.enterKey.wasPressedThisFrame == true ||
                    current?.numpadEnterKey.wasPressedThisFrame == true) && garageSave.interactable)
                    SaveGarageVehicle();
            });

            Label(panel, "Сохранённые и готовые машины", TopLeft, 28, -137, 740, 34, 23, WorkshopPalette.Ink, bold: true);
            var view = Block(panel, "Vehicle catalogue viewport", TopLeft, 28, -182, 844, 334, WorkshopPalette.Tile, square: true);
            view.gameObject.AddComponent<RectMask2D>();
            garageScroll = view.gameObject.AddComponent<ScrollRect>();
            garageScroll.viewport = view;
            garageScroll.horizontal = false;
            garageScroll.movementType = ScrollRect.MovementType.Clamped;
            garageScroll.scrollSensitivity = 30;
            garageContent = MakeRect(view, "Vehicle catalogue cards", TopLeft, 0, 0, 844, 0);
            garageScroll.content = garageContent;

            Label(panel, "Импорт LDraw", TopLeft, 28, -521, 163, 34, 18, WorkshopPalette.Ink, bold: true);
            Label(panel, "Недостающие детали", TopLeft, 205, -521, 195, 34, 16, WorkshopPalette.Muted);
            replaceMissing = Action(panel, "Автозамена", TopLeft, 406, -521, 160, 34, () => SelectMissingMode(true), 16);
            skipMissing = Action(panel, "Пропустить необязательные", TopLeft, 576, -521, 296, 34, () => SelectMissingMode(false), 16);
            SelectMissingMode(true);
            importPath = GarageField(panel, "LDraw file path", "Путь к файлу .ldr или .mpd", 28, -561, 550, 1024);
            garageBrowse = Action(panel, "Выбрать файл", TopLeft, 590, -561, 142, 42, BrowseGarageImport, 16);
            garageBrowse.interactable = VehicleFilePicker.Available;
            garageImport = Action(panel, "Импорт", TopLeft, 742, -561, 130, 42, ImportGarageVehicle, 17);
            garageMessage = Label(panel, "", TopLeft, 28, -608, 844, 44, 15, WorkshopPalette.Muted);
            garageMessage.verticalOverflow = VerticalWrapMode.Overflow;
            garageOverlay.gameObject.SetActive(false);
            ReadGarageEntries();
        }

        InputField GarageField(RectTransform parent, string name, string placeholder, float x, float y, float width, int limit)
        {
            var box = Block(parent, name, TopLeft, x, y, width, 43, WorkshopPalette.Tile);
            var input = box.gameObject.AddComponent<InputField>();
            input.targetGraphic = box.GetComponent<Image>();
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.characterLimit = limit;
            var value = Label(box, "", TopLeft, 14, -2, width - 28, 38, 17, WorkshopPalette.Ink);
            value.supportRichText = false;
            value.horizontalOverflow = HorizontalWrapMode.Overflow;
            var hint = Label(box, placeholder, TopLeft, 14, -2, width - 28, 38, 17, WorkshopPalette.Muted);
            input.textComponent = value;
            input.placeholder = hint;
            input.caretColor = WorkshopPalette.Ink;
            return input;
        }

        void OpenGarage()
        {
            if (GarageOpen || game.Runner != null) return;
            game.CancelHeld();
            ClosePaintPalette();
            tooltip.gameObject.SetActive(false);
            garageOverlay.gameObject.SetActive(true);
            garageOverlay.SetAsLastSibling();
            garageName.SetTextWithoutNotify(suggestedName ?? "");
            garageSave.interactable = game.Assembly.Parts.Count != 0;
            importPath.SetTextWithoutNotify("");
            ReloadGarage();
        }

        internal void CloseGarage()
        {
            if (!GarageOpen) return;
            garageName.DeactivateInputField();
            importPath.DeactivateInputField();
            garageOverlay.gameObject.SetActive(false);
            ClearGarageCards();
        }

        void ReadGarageEntries()
        {
            try
            {
                savedVehicles = vehicles.Read(out damagedVehicles);
                catalogueError = null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                savedVehicles = Array.Empty<VehicleLibrary.Entry>();
                damagedVehicles = 0;
                catalogueError = "Не удалось открыть хранилище машин.";
            }
        }

        void ReloadGarage()
        {
            ReadGarageEntries();
            ClearGarageCards();
            foreach (VehicleLibrary.Entry entry in savedVehicles)
                AddGarageCard(entry.name, $"{entry.parts.Length} дет.  ·  Сохранено", entry.Open);
            VehicleLibrary.Entry starter = VehicleLibrary.Starter();
            AddGarageCard(starter.name, $"{starter.parts.Length} дет.  ·  Стартовая машина", starter.Open);

            foreach (VehicleLibrary.Entry entry in VehicleLibrary.Featured())
                AddGarageCard(entry.name, $"{entry.parts.Length} дет.  ·  Готовая сборка", entry.Open);

            AddGarageCard("Фургон", "Готовая сборка", () => VehiclePresets.Create(VehiclePreset.Van));
            AddGarageCard("Гоночный болид", "Готовая сборка", () => VehiclePresets.Create(VehiclePreset.Racer));
            AddGarageCard("Полицейский внедорожник", "Готовая сборка", () => VehiclePresets.Create(VehiclePreset.Patrol));
            garageContent.sizeDelta = new Vector2(844, Mathf.Ceil(garageCards.Count / 3f) * GarageCardHeight + 4);
            garageContent.anchoredPosition = Vector2.zero;
            garageScroll.StopMovement();
            garageScroll.verticalNormalizedPosition = 1;
            GarageMessage(catalogueError ?? (damagedVehicles > 0 ? $"Повреждённых сохранений: {damagedVehicles}." : ""),
                catalogueError != null || damagedVehicles > 0);
        }

        void AddGarageCard(string name, string description, Func<VehicleAssembly> open)
        {
            int index = garageCards.Count;
            Button button = Action(garageContent, "", TopLeft, 10 + index % 3 * 276,
                -8 - index / 3 * GarageCardHeight, GarageCardWidth, 156, () => UseGarageVehicle(name, open), objectName: name);
            Tint(button, WorkshopPalette.Panel);
            var rect = (RectTransform)button.transform;
            Text title = Label(rect, name, TopLeft, 12, -108, 242, 25, 16, WorkshopPalette.Ink, TextAnchor.MiddleCenter, true);
            title.supportRichText = false;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 12;
            title.resizeTextMaxSize = 16;
            Text detail = Label(rect, description, TopLeft, 12, -133, 242, 18, 13,
                WorkshopPalette.Muted, TextAnchor.MiddleCenter);
            garageCards.Add(new GarageCard
            {
                Name = name, Open = open, Button = button, Detail = detail,
                Image = Picture(rect, "Vehicle thumbnail", TopLeft, 79, -4, 108, 108)
            });
        }

        void ClearGarageCards()
        {
            foreach (GarageCard card in garageCards)
            {
                card.Button.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(card.Button.gameObject);
                if (card.Texture != null) UnityEngine.Object.Destroy(card.Texture);
            }
            garageCards.Clear();
        }

        internal void RefreshGarageThumbnail()
        {
            foreach (GarageCard card in garageCards)
            {
                float y = garageContent.anchoredPosition.y + ((RectTransform)card.Button.transform).anchoredPosition.y;
                if (card.Rendered || y > GarageCardHeight || y < -garageScroll.viewport.rect.height - 4) continue;
                card.Rendered = true;
                try
                {
                    card.Texture = thumbs.VehicleIcon(card.Open());
                    card.Image.texture = card.Texture;
                }
                catch (Exception error) when (IsGarageError(error))
                {
                    card.Detail.text = "Предпросмотр недоступен";
                }
                return;
            }
        }

        void SaveGarageVehicle()
        {
            try
            {
                var entry = vehicles.Save(garageName.text, game.Assembly);
                suggestedName = entry.name;
                garageName.SetTextWithoutNotify(entry.name);
                ReloadGarage();
                GarageMessage($"«{entry.name}» сохранена.");
            }
            catch (Exception error) when (IsGarageError(error))
            {
                GarageMessage(error.Message, true);
            }
        }

        void UseGarageVehicle(string name, Func<VehicleAssembly> open)
        {
            try
            {
                ApplyGarageVehicle(name, open());
            }
            catch (Exception error) when (IsGarageError(error))
            {
                GarageMessage(error.Message, true);
            }
        }

        void ApplyGarageVehicle(string name, VehicleAssembly assembly)
        {
            game.ReplaceAssembly(assembly);
            suggestedName = name;
            CloseGarage();
            SetStatus($"Открыта машина «{name}».", false);
        }

        void BrowseGarageImport()
        {
            string path = VehicleFilePicker.Open();
            if (!string.IsNullOrEmpty(path)) importPath.SetTextWithoutNotify(path);
        }

        void SelectMissingMode(bool replace)
        {
            replaceOptional = replace;
            Tint(replaceMissing, replace ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            Tint(skipMissing, replace ? WorkshopPalette.Tile : WorkshopPalette.Gold);
            if (garageMessage != null)
                GarageMessage("В обоих режимах автоматическая замена сохраняет соединения между частями машины.");
        }

        void ImportGarageVehicle()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(importPath.text))
                    throw new InvalidDataException("Выберите файл .ldr или .mpd.");
                var result = VehicleModelImport.Import(importPath.text, replaceOptional);
                ApplyGarageVehicle(result.Name, result.Assembly);
                SetStatus(result.Replaced + result.Skipped == 0 ? $"Импортирована машина «{result.Name}»." :
                    $"Импорт завершён. Заменено {result.Replaced}, пропущено {result.Skipped}.", false);
            }
            catch (Exception error) when (IsGarageError(error))
            {
                GarageMessage(error.Message, true);
            }
        }

        void GarageMessage(string text, bool error = false)
        {
            garageMessage.text = text;
            garageMessage.color = error ? WorkshopPalette.Error : WorkshopPalette.Muted;
        }

        static bool IsGarageError(Exception error) =>
            error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or NotSupportedException;

        internal Button[] GarageButtons() => new[] { garageClose, garageSave, replaceMissing, skipMissing, garageBrowse, garageImport }
            .Where(button => button.interactable).Concat(garageCards.Select(card => card.Button)).ToArray();

        internal void ScrollGarageTo(Button button)
        {
            var rect = (RectTransform)button.transform;
            if (rect.parent != garageContent) return;
            float top = garageContent.anchoredPosition.y;
            float offset = -rect.anchoredPosition.y;
            float visible = garageScroll.viewport.rect.height;
            float extent = Mathf.Max(0, garageContent.rect.height - visible);
            if (extent <= 0) return;
            if (offset < top) top = offset;
            else if (offset + rect.rect.height > top + visible) top = offset + rect.rect.height - visible;
            garageScroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(top / extent);
        }
    }
}
