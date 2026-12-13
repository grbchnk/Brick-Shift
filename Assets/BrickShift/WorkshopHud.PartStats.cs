using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        int worldHoverId;
        float worldHoverStarted;

        // Keep LDraw metadata intact. Only the workshop needs short Russian titles.
        static string PartDisplayName(PartSpec part)
        {
            if (part.AxleBaseKind.HasValue) return AxleProfile.ClassName(part.AxleTuning.Class);
            if (part.Category == PartCategory.Figures && part.Articulation != null)
                return part.Articulation.seated ? "Сидящая фигурка" : "Стоящая фигурка";
            string name = part.Name;
            if (string.IsNullOrWhiteSpace(name)) return "Деталь";
            if (part.Imported == null) return name;
            if (part.LDrawId == "93595-50951") return "Гоночный слик";
            if (part.LDrawId == "93595") return "Диск с восемью спицами";
            if (name[0] >= 'А' && name[0] <= 'я' || name[0] == 'Ё')
                return System.Text.RegularExpressions.Regex.Replace(name,
                    @"\s+\d+(?:[.,]\d+)?(?:\s*[×xх]\s*\d+(?:[.,]\d+)?)+", "");

            bool Has(string word) => name.Contains(word, System.StringComparison.OrdinalIgnoreCase);
            switch (part.Category)
            {
                case PartCategory.Wheels:
                    if (part.TireTuning.Material == WheelMaterial.HardPlastic)
                        return Has("Spokes") ? "Диск со спицами" : Has("Slot") ? "Диск с пазом" : "Колёсный диск";
                    if (Has("Centre Band")) return "Шина с центральным ребром";
                    if (Has("ZR")) return Has("20 Spokes") ? "Колесо на 20 спицах" :
                        Has("Pegholes") ? "Колесо с отверстиями" : "Колесо на 10 спицах";
                    if (Has("Wide")) return "Широкая шина";
                    if (Has("Smooth")) return Has("Type 2") ? "Гладкая шина · II" : "Гладкая шина";
                    if (Has("Offset")) return "Шина со смещённым протектором";
                    return Has("Spokes") ? "Колесо со спицами" : "Дорожное колесо";
                case PartCategory.WheelMounts:
                    return Has("4 Wheel Pins") ? "Основание на 4 колеса" :
                        Has("Curved") ? "Изогнутое шасси" : Has("Plate") ? "Пластина с осью" : "Кирпич с осью";
                case PartCategory.Slopes:
                    return SlopeTitle(name);
                case PartCategory.Side:
                    return Has("Hinges") ? "Уголок с петлями" : Has("Cutout") ? "Уголок с вырезом" :
                        Has(" Up") ? "Обратный уголок" : Has("Rounded") ? "Скруглённый уголок" :
                        Has("Stud Hole") ? "Уголок с отверстием" : Has("Front Studs") ? "Уголок с шипами" : "Уголок";
                case PartCategory.Arches:
                    return Has("Half Arch") ? "Полуарка" : Has("Inverted") ? "Обратная арка" :
                        Has("Pointed") ? "Стрельчатая арка" : Has("Ornamented") ? "Фигурная арка" :
                        Has("Raised") ? "Приподнятая арка" : Has("Grooves") ? "Арка с пазами" : "Арка";
                case PartCategory.Windows:
                    return Has("Windscreen") ? "Рама лобового стекла" : Has("Shutter") ? "Окно со ставнями" :
                        Has("Lattice") ? "Оконная решётка" : Has("Bay") ? "Эркерное окно" :
                        Has("Round") ? "Округлое окно" : Has("Roof") ? "Мансардное окно" :
                        Has("Frame") ? "Оконная рама" : Has("Slop") ? "Наклонное окно" :
                        Has("Curved") ? "Арочное окно" : Has("Panorama") ? "Панорамное окно" : "Окно";
                case PartCategory.Glazing:
                    return Has("Glass for Window") ? "Оконное стекло" : Has("Helicopter") ? "Стекло вертолёта" :
                        Has("Hinge") ? "Стекло на петле" : Has("Canopy") ? "Фонарь кабины" :
                        Has("Curved") ? "Изогнутое стекло" : Has("Inverted") ? "Обратное стекло" : "Лобовое стекло";
                case PartCategory.Doors:
                    return Has("Frame") ? "Дверная рама" : Has("Left") ? "Левая дверь" :
                        Has("Right") ? "Правая дверь" : Has("Barred") ? "Решётчатая дверь" :
                        Has("Glass") || Has("Panes") ? "Дверь со стеклом" :
                        Has("Curved") || Has("Circle") ? "Арочная дверь" : "Дверь";
                case PartCategory.Fenders:
                    return Has("Headlights") ? "Крыло с фарами" : Has("Arch") ? "Крыло с аркой" :
                        Has("Curved") || Has("Rounded") ? "Скруглённое крыло" :
                        Has("without Studs") ? "Гладкое крыло" : "Крыло";
                case PartCategory.Plates: return "Пластина";
                case PartCategory.Tiles: return "Плитка";
                case PartCategory.Bricks: return "Кирпич";
                default: return "Деталь";
            }
        }

        static string SlopeTitle(string name)
        {
            bool inverted = name.Contains("Inverted");
            string shape = name.Contains("Curved") ? inverted ? "Обратный изгиб" : "Закруглённый скос" :
                name.Contains("Concave") ? "Вогнутый скос" : name.Contains("Convex") ? "Выпуклый скос" :
                inverted ? "Обратный скос" : name.Contains("Double") ? "Двойной скос" :
                name.Contains("Corner") ? "Угловой скос" : name.Contains("Grille") ? "Скос с решёткой" : "Скос";
            var angle = System.Text.RegularExpressions.Regex.Match(name, @"^Slope (?:Brick|Plate) (\d{2}(?:/\d{2})?) (?!x )");
            return angle.Success ? $"{shape} {angle.Groups[1].Value}°" : shape;
        }

        static string PartDisplaySize(PartSpec part)
        {
            // Assembly envelope in the part's local axes, excluding stud protrusions.
            Vector3 mm = part.Bounds.size / PartSpec.Millimeter;
            return part.Shape == PartShape.Tire
                ? $"Ø{mm.y:0.#} × {mm.x:0.#} мм"
                : $"{mm.x:0.#} × {mm.z:0.#} × {mm.y:0.#} мм";
        }

        static string PartDisplayId(PartSpec part, PartKind kind) =>
            $"ID {part.LDrawId ?? (part.AxleBaseKind ?? kind).ToString()}";

        internal void HoverWorkshopPart(VehiclePart part, Vector2 point)
        {
            if ((game.Engineering && game.LinkView) || part == null || (!part.Spec.UsesLDrawGeometry && part.Spec.Shape is not (PartShape.Tire or PartShape.Axle)))
            {
                if (worldHoverId != 0) tooltip.gameObject.SetActive(false);
                worldHoverId = 0;
                return;
            }
            if (worldHoverId != part.Id)
            {
                if (worldHoverId != 0) tooltip.gameObject.SetActive(false);
                worldHoverId = part.Id;
                worldHoverStarted = Time.unscaledTime;
            }
            if (Time.unscaledTime - worldHoverStarted < .28f) return;
            if (!tooltip.gameObject.activeSelf)
            {
                var axle = part.IsWheel ? game.Assembly.AxleFor(part.Id) : null;
                hoverSpecs.Show(part.Kind, axle == null ? "" : PartDisplayName(axle.Spec));
                tooltipText.gameObject.SetActive(false);
            }
            PositionTooltip(point, hoverSpecs.Size.x, hoverSpecs.Size.y);
        }

        void BindPartHover(GameObject item, PartKind kind)
        {
            var hover = item.AddComponent<WorkshopHover>();
            hover.Enter = point =>
            {
                worldHoverId = 0;
                tooltipText.gameObject.SetActive(false);
                hoverSpecs.Show(kind);
                PositionTooltip(point, hoverSpecs.Size.x, hoverSpecs.Size.y);
            };
            hover.Exit = () => tooltip.gameObject.SetActive(false);
        }

        sealed class PartStats
        {
            internal const float Width = 326;
            internal const float Height = 302;
            const float CompactWidth = 310;
            const float Padding = 10;
            const float IconSize = 16;
            static readonly PartSpec[] axleParts = PartSpec.Catalog.Where(p => p.Shape == PartShape.Axle).ToArray();
            static readonly float maxMass = PartSpec.Catalog.Where(p => p.Shape is PartShape.Tire or PartShape.Axle).Max(p => p.Mass);
            static readonly float maxGrip = PartSpec.Catalog.Max(p => Mathf.Max(
                Mathf.Max(p.TireTuning.Asphalt, p.TireTuning.Plastic), Mathf.Max(p.TireTuning.Dirt, p.TireTuning.Sand)));
            static readonly float maxTorque = axleParts.Max(p => p.AxleTuning.Torque);
            static readonly float maxPower = axleParts.Max(p => p.AxleTuning.PeakPower);
            static readonly float maxBrake = axleParts.Max(p => p.AxleTuning.BrakeTorque);
            static readonly float maxSteering = axleParts.Max(p => p.AxleTuning.SteeringDegrees);
            static readonly float maxLock = axleParts.Max(p => p.AxleTuning.DifferentialLockTorque);
            static readonly float maxStiffness = PartSpec.Catalog.Max(p => p.TireTuning.StiffnessNPerMm);
            static readonly float maxSquash = PartSpec.Catalog.Max(p => p.TireTuning.MaxSquashMm);
            static readonly float maxRpm = axleParts.Max(p => p.AxleTuning.FreeSpinRpm);
            static readonly Color GripColor = new(.17f, .52f, .41f);
            static readonly Color DriveColor = new(.73f, .35f, .11f);
            static readonly Color StructureColor = new(.24f, .40f, .57f);
            readonly RectTransform root;
            readonly Text title, sizeText, idText, detailText, mass;
            readonly RectTransform massIcon, sizeIcon;
            readonly bool compact;
            const float BarStart = 130, BarGap = 4;
            readonly float barWidth, columnWidth;
            readonly RectTransform[] peakBars = new RectTransform[7];
            readonly Text[] peakColumn = new Text[7];
            readonly (RectTransform Root, Text Label, Text Value, RectTransform Fill)[] rows;

            internal Vector2 Size => root.sizeDelta;

            internal PartStats(WorkshopHud hud, RectTransform parent, bool compact = false)
            {
                this.compact = compact;
                rows = new (RectTransform, Text, Text, RectTransform)[compact ? 11 : 12];
                root = MakeRect(parent, "Part comparison", TopLeft, 0, 0, Width, Height);
                title = hud.Label(root, "", TopLeft, 13, -8, 300, 23, 17, WorkshopPalette.Ink, TextAnchor.MiddleLeft, true);
                sizeIcon = MakeRect(root, "Dimensions", TopLeft, 13, -31, IconSize, IconSize);
                var ruler = sizeIcon.gameObject.AddComponent<WorkshopToolIcon>();
                ruler.SetShape(ToolIcon.Ruler);
                ruler.color = StructureColor;
                ruler.raycastTarget = false;
                sizeText = hud.Label(root, "", TopLeft, 33, -31, 280, 17, 13, WorkshopPalette.Ink, TextAnchor.MiddleLeft);
                idText = hud.Label(root, "", TopLeft, 13, -48, 300, 17, 13, WorkshopPalette.Muted, TextAnchor.MiddleLeft);
                detailText = hud.Label(root, "", TopLeft, 13, -65, 300, 17, 13, WorkshopPalette.Muted, TextAnchor.MiddleLeft);
                idText.resizeTextForBestFit = true;
                idText.resizeTextMinSize = 10;
                idText.resizeTextMaxSize = 13;
                if (compact)
                {
                    massIcon = MakeRect(root, "Mass icon", TopLeft, 0, 0, IconSize, IconSize);
                    var icon = massIcon.gameObject.AddComponent<WorkshopToolIcon>();
                    icon.SetShape(ToolIcon.Mass);
                    icon.color = StructureColor;
                    icon.raycastTarget = false;
                    mass = hud.Label(root, "", TopLeft, 0, 0, 0, 18, 13, WorkshopPalette.Ink);
                }
                float inset = compact ? Padding : 13;
                float rowWidth = (compact ? CompactWidth : Width) - 2 * inset;
                barWidth = rowWidth - BarStart;
                columnWidth = (barWidth - BarGap) / 2;

                RectTransform Bar(RectTransform parent)
                {
                    var track = hud.Block(parent, "Scale", TopLeft, BarStart, -1, barWidth, 16,
                        Color.Lerp(WorkshopPalette.Panel, WorkshopPalette.Line, .55f), square: true);
                    track.SetAsFirstSibling();
                    track.GetComponent<Image>().raycastTarget = false;
                    var fill = hud.Block(track, "Value", TopLeft, 0, 0, barWidth, 16, StructureColor, square: true);
                    fill.GetComponent<Image>().raycastTarget = false;
                    return fill;
                }

                for (int i = 0; i < rows.Length; i++)
                {
                    RectTransform row = MakeRect(root, "Specification", TopLeft, inset, -85 - i * 19, rowWidth, 18);
                    Text label = hud.Label(row, "", TopLeft, 0, 0, 128, 18, 13, WorkshopPalette.Ink, TextAnchor.MiddleLeft);
                    Text value = hud.Label(row, "", TopLeft, BarStart, 0, barWidth, 18, 12, WorkshopPalette.Ink, TextAnchor.MiddleCenter);
                    value.resizeTextForBestFit = true;
                    value.resizeTextMinSize = 10;
                    value.resizeTextMaxSize = 12;
                    RectTransform fill = Bar(row);
                    if (i < peakColumn.Length)
                    {
                        peakBars[i] = Bar(row);
                        peakBars[i].parent.gameObject.SetActive(false);
                        peakColumn[i] = hud.Label(row, "", TopLeft, BarStart, 0, columnWidth, 18, 12,
                            WorkshopPalette.Ink, TextAnchor.MiddleCenter, i == 0);
                        peakColumn[i].gameObject.SetActive(false);
                    }
                    rows[i] = (row, label, value, fill);
                }
            }

            internal void SetVisible(bool visible) => root.gameObject.SetActive(visible);

            internal void Show(PartKind kind, string detail = "")
            {
                SetVisible(true);
                PartSpec part = PartSpec.Catalog[(int)kind];
                title.text = PartDisplayName(part);
                int pinCount = part.Mounts.Count(mount => mount.Kind == MountKind.AxlePin);
                bool axlePart = part.Shape == PartShape.Axle;
                TireProfile tire = part.TireTuning;
                AxleProfile axle = part.AxleTuning;
                bool coupled = pinCount >= 2 && axle.DifferentialLockTorque > 0;
                string type = axlePart ? axle.Torque <= 0 ? "Свободное качение" :
                    pinCount < 2 ? "Прямой привод · один выход" :
                    coupled ? (pinCount > 2 ? "Самоблокировка по парам · общий мотор" : "Самоблокирующийся дифференциал") : "Открытый дифференциал" :
                    part.Shape != PartShape.Tire || tire.Material == WheelMaterial.HardPlastic ? "" :
                    $"{tire.Casing} резина · оценка при 1×";
                SimulationScale scale = new(GamePreferences.Current.ModelSize);
                sizeText.text = PartDisplaySize(part);
                idText.text = PartDisplayId(part, kind);
                detailText.text = type;
                if (!compact && detail.Length > 0) idText.text += " · " + detail;
                for (int i = 0; i < rows.Length; i++)
                    rows[i].Root.gameObject.SetActive(false);
                int next = 0;
                if (axlePart && pinCount > 0 && !part.IsPassiveHolder)
                {
                    Meter(0, "Мощность", axle.PeakPower, maxPower,
                        FormatOutput(axle.PeakPower * scale.TorqueFactor / scale.TimeFactor, "мВт", "Вт", "кВт"), DriveColor);
                    Meter(1, "Момент на оси", axle.Torque, maxTorque,
                        FormatOutput(axle.Torque * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), DriveColor);
                    Meter(2, "Тормоз на колесо", axle.BrakeTorque * .5f, maxBrake * .5f,
                        FormatOutput(axle.BrakeTorque * .5f * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), DriveColor);
                    Meter(3, "Угол руля", axle.SteeringDegrees, maxSteering, $"{axle.SteeringDegrees:0}°", StructureColor);
                    if (axle.FreeSpinRpm > 0)
                        Meter(4, "Холостой ход", axle.FreeSpinRpm, maxRpm,
                            $"{axle.FreeSpinRpm / scale.TimeFactor:0} об/мин", DriveColor);
                    next = axle.FreeSpinRpm > 0 ? 5 : 4;
                    if (coupled)
                    {
                        Meter(next++, "Блокировка", axle.DifferentialLockTorque, maxLock,
                            FormatOutput(axle.DifferentialLockTorque * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), DriveColor);
                        Meter(next++, "Порог блокировки", axle.LockSpeed, 120,
                            $"{axle.LockSpeed * 30 / Mathf.PI / scale.TimeFactor:0} об/мин", DriveColor);
                    }
                    if (axle.SteeringDegrees > 0)
                        Meter(next++, "Момент руля", TestVehicle.SteeringStallTorque, 6,
                            FormatOutput(TestVehicle.SteeringStallTorque * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), StructureColor);
                }
                else if (part.Shape == PartShape.Tire)
                {
                    GripRow(0, "Покрытие", "Пик μ", "Скольж. μ");
                    Grip(1, "Асфальт", TrackSurface.Asphalt);
                    Grip(2, "Грунт", TrackSurface.Dirt);
                    Grip(3, "Песок", TrackSurface.Sand);
                    Grip(4, "Стекло", TrackSurface.Glass);
                    Grip(5, "Пластик", TrackSurface.Plastic);
                    Grip(6, "Трава", TrackSurface.Grass);
                    next = 7;
                    Meter(next++, "Качение · асфальт", tire.RollingLoss, .08f, $"{tire.RollingLoss:0.000}", GripColor);
                    if (tire.StiffnessNPerMm > 0)
                    {
                        Meter(next++, "Жёсткость", tire.StiffnessNPerMm, maxStiffness,
                            $"{tire.StiffnessNPerMm:0.##} Н/мм", StructureColor);
                        Meter(next++, "Предел сжатия", tire.MaxSquashMm, maxSquash, $"{tire.MaxSquashMm:0.##} мм", StructureColor);
                        Meter(next++, "Время отклика", tire.RelaxationMs, 35, $"{tire.RelaxationMs:0} мс", StructureColor);
                    }
                }
                bool estimated = part.MassSource == "estimate";
                string massValue = FormatMass(scale.Kilograms(part.Mass));
                if (compact)
                    LayoutCompact(estimated ? $"≈ {massValue}" : massValue);
                else
                {
                    float extra = Mathf.Max(0, Mathf.Ceil(title.preferredHeight) - 23);
                    title.rectTransform.sizeDelta = new Vector2(300, 23 + extra);
                    sizeIcon.anchoredPosition = new Vector2(13, -31 - extra);
                    sizeText.rectTransform.anchoredPosition = new Vector2(33, -31 - extra);
                    idText.rectTransform.anchoredPosition = new Vector2(13, -48 - extra);
                    detailText.rectTransform.anchoredPosition = new Vector2(13, -65 - extra);
                    float rowsTop = (type.Length == 0 ? 68 : 85) + extra;
                    for (int i = 0; i <= next; i++)
                        rows[i].Root.anchoredPosition = new Vector2(13, -rowsTop - i * 19);
                    float height = rowsTop + 13 + 19 * (next + 1);
                    root.sizeDelta = new Vector2(Width, height);
                    var panel = (RectTransform)root.parent;
                    panel.sizeDelta = root.sizeDelta;
                    panel.anchoredPosition = new Vector2(panel.anchoredPosition.x, height + 42);
                    Meter(next, estimated ? "Масса (оценка)" : "Масса",
                        part.Mass, maxMass, massValue, StructureColor);
                }

                void Grip(int row, string label, TrackSurface surface)
                {
                    // Nominal profile, before global multipliers and contact history.
                    float peak = tire.Grip(surface);
                    float sliding = peak * tire.SlidingGripOn(surface);
                    GripRow(row, label, $"{peak:0.00}", $"{sliding:0.00}");
                    DrawBar(peakBars[row], BarStart, columnWidth, peak / maxGrip, GripColor);
                    DrawBar(rows[row].Fill, BarStart + columnWidth + BarGap, columnWidth, sliding / maxGrip, GripColor);
                }

                void GripRow(int index, string label, string peak, string sliding)
                {
                    var row = rows[index];
                    row.Root.gameObject.SetActive(true);
                    if (index == 0) row.Fill.parent.gameObject.SetActive(false);
                    row.Value.rectTransform.anchoredPosition = new Vector2(BarStart + columnWidth + BarGap, 0);
                    row.Value.rectTransform.sizeDelta = new Vector2(columnWidth, 18);
                    row.Label.text = label;
                    peakColumn[index].gameObject.SetActive(true);
                    peakColumn[index].text = peak;
                    row.Value.text = sliding;
                }
            }

            void LayoutCompact(string massValue)
            {
                mass.text = massValue;
                float massWidth = Mathf.Ceil(mass.preferredWidth) + 2;
                const float iconAndGap = IconSize + 4;
                const float groupGap = 12;
                float sizeWidth = Mathf.Ceil(sizeText.preferredWidth) + 2;
                float contentWidth = Mathf.Max(title.preferredWidth + 2, sizeWidth + groupGap + 2 * iconAndGap + massWidth,
                    idText.preferredWidth + 2, detailText.preferredWidth + 2);
                bool hasMeters = rows.Any(row => row.Root.gameObject.activeSelf);
                float width = hasMeters ? CompactWidth : Mathf.Clamp(contentWidth + 2 * Padding, 126, CompactWidth);
                contentWidth = width - 2 * Padding;

                title.rectTransform.sizeDelta = new Vector2(contentWidth, 21);
                float titleHeight = Mathf.Max(21, Mathf.Ceil(title.preferredHeight));
                title.rectTransform.sizeDelta = new Vector2(contentWidth, titleHeight);
                title.rectTransform.anchoredPosition = new Vector2(Padding, -8);

                float massX = width - Padding - massWidth;
                float y = -9 - titleHeight;
                mass.rectTransform.sizeDelta = new Vector2(massWidth, 18);
                mass.rectTransform.anchoredPosition = new Vector2(massX, y);
                massIcon.anchoredPosition = new Vector2(massX - iconAndGap, y - 1);
                sizeIcon.anchoredPosition = new Vector2(Padding, y - 1);
                PlaceLine(sizeText, contentWidth - 2 * iconAndGap - groupGap - massWidth, iconAndGap);
                PlaceLine(idText, contentWidth);
                if (detailText.text.Length > 0) PlaceLine(detailText, contentWidth);

                if (hasMeters) y -= 4;
                foreach (var row in rows)
                {
                    if (!row.Root.gameObject.activeSelf) continue;
                    row.Root.anchoredPosition = new Vector2(Padding, y);
                    y -= 18;
                }
                root.sizeDelta = new Vector2(width, -y + 8);

                void PlaceLine(Text line, float lineWidth, float indent = 0)
                {
                    line.rectTransform.sizeDelta = new Vector2(lineWidth, 18);
                    float height = Mathf.Max(18, Mathf.Ceil(line.preferredHeight));
                    line.rectTransform.sizeDelta = new Vector2(lineWidth, height);
                    line.rectTransform.anchoredPosition = new Vector2(Padding + indent, y);
                    y -= height;
                }
            }

            static string FormatOutput(float value, string milli, string unit, string kilo) => value switch
            {
                >= 1000000 => $"{value / 1000000:0.#} {kilo}",
                >= 1000 => $"{value / 1000:0.##} {unit}",
                _ => $"{value:0.##} {milli}"
            };

            static void DrawBar(RectTransform fill, float x, float width, float fraction, Color color)
            {
                var track = (RectTransform)fill.parent;
                track.gameObject.SetActive(true);
                track.anchoredPosition = new Vector2(x, -1);
                track.sizeDelta = new Vector2(width, 16);
                fill.sizeDelta = new Vector2(width * Mathf.Clamp01(fraction), 16);
                fill.GetComponent<Image>().color = Color.Lerp(WorkshopPalette.Panel, color, .42f);
            }

            void Meter(int index, string label, float value, float maximum, string formatted, Color color)
            {
                var row = rows[index];
                if (compact && value <= 0) return;
                row.Root.gameObject.SetActive(true);
                if (index < peakColumn.Length)
                {
                    peakColumn[index].gameObject.SetActive(false);
                    peakBars[index].parent.gameObject.SetActive(false);
                }
                row.Label.text = label;
                row.Value.rectTransform.anchoredPosition = new Vector2(BarStart, 0);
                row.Value.rectTransform.sizeDelta = new Vector2(barWidth, 18);
                row.Value.text = formatted;
                DrawBar(row.Fill, BarStart, barWidth, maximum > 0 ? value / maximum : 0, color);
            }
        }
    }
}
