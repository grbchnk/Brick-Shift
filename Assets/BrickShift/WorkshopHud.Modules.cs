using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        readonly VehicleLibrary modules = new(System.IO.Path.Combine(Application.persistentDataPath, "Modules"));
        readonly List<(VehicleLibrary.Entry Entry, Button Button, RawImage Image)> moduleCards = new();
        RectTransform modulePanel;
        InputField moduleName;
        Button moduleTool, groupTool, ungroupTool, commitModule;
        VehicleLibrary.Entry renaming, deleting;
        Text deleteLabel;
        internal bool EditingModuleName => moduleName != null && moduleName.isFocused;

        void CreateGroupTools()
        {
            groupTool = Action(partActions, "G", TopLeft, 0, 0, 30, 30, () => game.GroupSelection(false), 16);
            ungroupTool = Action(partActions, "G−", TopLeft, 0, 0, 30, 30, () => game.GroupSelection(true), 15);
            BindHover(groupTool.gameObject, "Сгруппировать  Ctrl + G");
            BindHover(ungroupTool.gameObject, "Разгруппировать  Ctrl + Shift + G");
            moduleTool = IconAction(partActions, ToolIcon.Folder, "Сохранить как модуль", () =>
            {
                ShowCategory(PartCategory.Modules);
                moduleName.ActivateInputField();
            });
        }

        void ClearModules()
        {
            foreach (var card in moduleCards)
                if (card.Image.texture != null) UnityEngine.Object.Destroy(card.Image.texture);
            moduleCards.Clear();
            if (modulePanel != null)
            {
                modulePanel.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(modulePanel.gameObject);
            }
            moduleName = null;
            deleting = renaming = null;
        }

        void ModuleAction(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                SetStatus(ex.Message, true);
            }
        }

        internal void CancelModuleEdit()
        {
            renaming = null;
            moduleName.text = "";
            moduleName.DeactivateInputField();
            commitModule.GetComponentInChildren<Text>().text = "Сохранить";
        }

        void BuildModules()
        {
            modulePanel = MakeRect(contents, "Modules", TopLeft, 0, 0, 386, 0);
            moduleName = GarageField(modulePanel, "Module name", "Название модуля", 1, -2, 247, 80);
            commitModule = Action(modulePanel, "Сохранить", TopLeft, 254, -2, 130, 43, () => ModuleAction(() =>
            {
                if (renaming != null) modules.Rename(renaming, moduleName.text);
                else
                {
                    var model = game.ModuleSelection;
                    if (model == null) throw new InvalidDataException("Выделите соединённые детали для сохранения.");
                    modules.Save(moduleName.text, model);
                }
                ShowCategory(PartCategory.Modules);
            }), 15);
            Tint(commitModule, WorkshopPalette.Gold);
            int count = 0;
            ModuleAction(() =>
            {
                var entries = modules.Read(out int damaged);
                if (damaged > 0) SetStatus($"Не удалось прочитать модулей: {damaged}", true);
                foreach (var entry in entries) AddModuleCard(entry, count++);
            });
            if (count == 0)
                Label(modulePanel, "Выделите детали, введите название и нажмите «Сохранить».", TopLeft,
                    10, -70, 364, 65, 16, WorkshopPalette.Muted, TextAnchor.UpperCenter);
            contents.sizeDelta = modulePanel.sizeDelta = new Vector2(386, 60 + Mathf.Max(1, count) * 102);
            contents.anchoredPosition = Vector2.zero;
            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 1;
        }

        void AddModuleCard(VehicleLibrary.Entry entry, int index)
        {
            var card = Action(modulePanel, "", TopLeft, 1, -58 - index * 102, 382, 94,
                () => ModuleAction(() => game.InsertModule(entry.Open())), objectName: "Module");
            var row = (RectTransform)card.transform;
            var image = Picture(row, "Preview", TopLeft, 4, -3, 88, 88);
            moduleCards.Add((entry, card, image));
            var title = Label(row, entry.name.Length > 31 ? entry.name.Substring(0, 30) + "…" : entry.name, TopLeft, 99, -4, 277, 26, 16, WorkshopPalette.Ink, bold:true);
            title.supportRichText = false;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 11;
            title.resizeTextMaxSize = 16;
            BindHover(card.gameObject, entry.name.Length > 26 ? entry.name.Insert(26, "\n") : entry.name);
            Label(row, $"Деталей  {entry.parts.Length}", TopLeft, 99, -29, 270, 20, 13, WorkshopPalette.Muted);
            Action(row, "Переименовать", TopLeft, 97, -55, 144, 31, () =>
            {
                renaming = entry;
                moduleName.text = entry.name;
                commitModule.GetComponentInChildren<Text>().text = "Изменить";
                scroll.verticalNormalizedPosition = 1;
                moduleName.ActivateInputField();
            }, 14);
            Button removeModule = null;
            removeModule = Action(row, "Удалить", TopLeft, 246, -55, 126, 31, () => ModuleAction(() =>
            {
                if (deleting != entry)
                {
                    if (deleteLabel != null) deleteLabel.text = "Удалить";
                    deleting = entry;
                    deleteLabel = removeModule.GetComponentInChildren<Text>();
                    deleteLabel.text = "Подтвердить";
                    return;
                }
                modules.Delete(entry);
                ShowCategory(PartCategory.Modules);
            }), 14);
            Tint(removeModule, new Color(1, .84f, .8f));
        }

        void DrawModulePreview()
        {
            foreach (var card in moduleCards)
            {
                if (card.Image.texture != null || !card.Image.enabled) continue;
                float y = contents.anchoredPosition.y + ((RectTransform)card.Button.transform).anchoredPosition.y;
                if (y > 102 || y < -scroll.viewport.rect.height) continue;
                card.Image.enabled = false;
                ModuleAction(() =>
                {
                    card.Image.texture = thumbs.VehicleIcon(card.Entry.Open());
                    card.Image.enabled = true;
                });
                break;
            }
        }
    }
}
