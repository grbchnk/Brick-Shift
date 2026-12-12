using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        int worldHoverId;
        float worldHoverStarted;

        static string PartDisplayName(PartSpec part) => part.AxleBaseKind.HasValue ? AxleProfile.ClassName(part.AxleTuning.Class) :
            !string.IsNullOrWhiteSpace(part.Name) ? part.Name :
            !string.IsNullOrWhiteSpace(part.OfficialName) ? part.OfficialName : "Деталь";

        static string PartDisplaySize(PartSpec part) => part.Imported == null ? part.Format : $"{part.Format} мм";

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
                hoverSpecs.Show(part.Kind, axle?.Spec.Name ?? "");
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
            internal const float Height = 234;
            const float CompactWidth = 310;
            const float Padding = 10;
            const float IconSize = 16;
            static readonly PartSpec[] axleParts = PartSpec.Catalog.Where(p => p.Shape == PartShape.Axle).ToArray();
            static readonly float maxMass = PartSpec.Catalog.Where(p => p.Shape is PartShape.Tire or PartShape.Axle).Max(p => p.Mass);
            static readonly float maxGrip = PartSpec.Catalog.Max(p => Mathf.Max(p.TireTuning.Asphalt,
                Mathf.Max(p.TireTuning.Dirt, p.TireTuning.Sand)));
            static readonly float maxTorque = axleParts.Max(p => p.AxleTuning.Torque);
            static readonly float maxPower = axleParts.Max(p => p.AxleTuning.PeakPower);
            static readonly float maxBrake = axleParts.Max(p => p.AxleTuning.BrakeTorque);
            static readonly float maxSteering = axleParts.Max(p => p.AxleTuning.SteeringDegrees);
            static readonly float maxRpm = axleParts.Max(p => p.AxleTuning.FreeSpinRpm);
            static readonly Color GripColor = new(.17f, .52f, .41f);
            static readonly Color DriveColor = new(.73f, .35f, .11f);
            static readonly Color StructureColor = new(.24f, .40f, .57f);
            readonly RectTransform root;
            readonly Text title, sizeText, idText, detailText, mass;
            readonly RectTransform massIcon;
            readonly bool compact;
            readonly float barWidth;
            readonly (RectTransform Root, Text Label, Text Value, RectTransform Fill)[] rows;

            internal Vector2 Size => root.sizeDelta;

            internal PartStats(WorkshopHud hud, RectTransform parent, bool compact = false)
            {
                this.compact = compact;
                barWidth = compact ? 68 : 94;
                rows = new (RectTransform, Text, Text, RectTransform)[compact ? 6 : 7];
                root = MakeRect(parent, "Part comparison", TopLeft, 0, 0, Width, Height);
                title = hud.Label(root, "", TopLeft, 13, -8, 300, 23, 17, WorkshopPalette.Ink, TextAnchor.MiddleLeft, true);
                sizeText = hud.Label(root, "", TopLeft, 13, -31, 300, 17, 13, WorkshopPalette.Muted, TextAnchor.MiddleLeft);
                idText = hud.Label(root, "", TopLeft, 13, -48, 300, 17, 13, WorkshopPalette.Muted, TextAnchor.MiddleLeft);
                detailText = hud.Label(root, "", TopLeft, 13, -65, 300, 17, 13, WorkshopPalette.Muted, TextAnchor.MiddleLeft);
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
                for (int i = 0; i < rows.Length; i++)
                {
                    RectTransform row = MakeRect(root, "Specification", TopLeft, inset, -85 - i * 19, rowWidth, 18);
                    Text label = hud.Label(row, "", TopLeft, 0, 0, 128, 18, 13, WorkshopPalette.Ink, TextAnchor.MiddleLeft);
                    Text value = hud.Label(row, "", TopLeft, rowWidth - 73, 0, 73, 18, 12, WorkshopPalette.Muted, TextAnchor.MiddleRight);
                    value.resizeTextForBestFit = true;
                    value.resizeTextMinSize = 10;
                    value.resizeTextMaxSize = 12;
                    RectTransform track = hud.Block(row, "Scale", TopLeft, 129, -5, barWidth, 8, WorkshopPalette.Line, square: true);
                    track.GetComponent<Image>().raycastTarget = false;
                    RectTransform fill = hud.Block(track, "Value", TopLeft, 0, 0, barWidth, 8, StructureColor, square: true);
                    fill.GetComponent<Image>().raycastTarget = false;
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
                string type = axlePart ? AxleProfile.ClassName(part.AxleTuning.Class) :
                    part.Shape != PartShape.Tire ? "" :
                    part.TireTuning.Material == WheelMaterial.HardPlastic ? "Пластик · сцепление μ" : "Резина · сцепление μ";
                SimulationScale scale = new(GamePreferences.Current.ModelSize);
                string size = scale.Size > 1 && part.Shape == PartShape.Tire
                    ? $"Ø{part.Radius * 2 / scale.WorldUnitsPerMeter:0.##} × {part.TireWidth / scale.WorldUnitsPerMeter:0.##} м"
                    : PartDisplaySize(part);
                sizeText.text = $"Размер {size}";
                idText.text = PartDisplayId(part, kind);
                detailText.text = detail.Length > 0 ? detail : type;
                if (compact)
                {
                    Vector3 sizeMm = part.Bounds.size / PartSpec.Millimeter;
                    string dimensions = $"Ш × Г × В   {sizeMm.x:0.#} × {sizeMm.z:0.#} × {sizeMm.y:0.#} мм";
                    detailText.text = type.Length == 0 ? dimensions : type + "\n" + dimensions;
                }
                for (int i = 0; i < rows.Length; i++)
                    rows[i].Root.gameObject.SetActive(false);
                if (axlePart && pinCount > 0)
                {
                    AxleProfile axle = part.AxleTuning;
                    Meter(0, "Мощность", axle.PeakPower, maxPower,
                        FormatOutput(axle.PeakPower * scale.TorqueFactor / scale.TimeFactor, "мВт", "Вт", "кВт"), DriveColor);
                    Meter(1, "Момент на оси", axle.Torque, maxTorque,
                        FormatOutput(axle.Torque * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), DriveColor);
                    Meter(2, "Тормоз на колесо", axle.BrakeTorque * .5f, maxBrake * .5f,
                        FormatOutput(axle.BrakeTorque * .5f * scale.TorqueFactor, "мН·м", "Н·м", "кН·м"), DriveColor);
                    Meter(3, "Угол руля", axle.SteeringDegrees, maxSteering, $"{axle.SteeringDegrees:0}°", StructureColor);
                    if (axle.FreeSpinRpm > 0)
                        Meter(4, "Обороты без нагрузки", axle.FreeSpinRpm, maxRpm,
                            $"{axle.FreeSpinRpm / scale.TimeFactor:0} об/мин", DriveColor);
                }
                else if (part.Shape == PartShape.Tire)
                {
                    Grip(0, "Асфальт", TrackSurface.Asphalt);
                    Grip(1, "Грунт", TrackSurface.Dirt);
                    Grip(2, "Песок", TrackSurface.Sand);
                    Grip(3, "Стекло", TrackSurface.Glass);
                    Grip(4, "Пластик", TrackSurface.Plastic);
                    Grip(5, "Трава", TrackSurface.Grass);
                }
                bool estimated = part.MassSource == "estimate";
                string massValue = FormatMass(scale.Kilograms(part.Mass));
                if (compact)
                    LayoutCompact(estimated ? $"≈ {massValue}" : massValue);
                else
                    Meter(part.Shape == PartShape.Tire ? 6 : part.AxleTuning.FreeSpinRpm > 0 ? 5 : 4, estimated ? "Масса (оценка)" : "Масса",
                        part.Mass, maxMass, massValue, StructureColor);

                void Grip(int row, string label, TrackSurface surface)
                {
                    float value = part.TireTuning.Grip(surface);
                    Meter(row, label, value, maxGrip, $"{value:0.00}", GripColor);
                }
            }

            void LayoutCompact(string massValue)
            {
                mass.text = massValue;
                float massWidth = Mathf.Ceil(mass.preferredWidth) + 2;
                const float iconAndGap = IconSize + 4;
                const float groupGap = 12;
                float sizeWidth = Mathf.Ceil(sizeText.preferredWidth) + 2;
                float contentWidth = Mathf.Max(title.preferredWidth + 2, sizeWidth + groupGap + iconAndGap + massWidth,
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
                PlaceLine(sizeText, contentWidth - iconAndGap - groupGap - massWidth);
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

                void PlaceLine(Text line, float lineWidth)
                {
                    line.rectTransform.sizeDelta = new Vector2(lineWidth, 18);
                    float height = Mathf.Max(18, Mathf.Ceil(line.preferredHeight));
                    line.rectTransform.sizeDelta = new Vector2(lineWidth, height);
                    line.rectTransform.anchoredPosition = new Vector2(Padding, y);
                    y -= height;
                }
            }

            static string FormatOutput(float value, string milli, string unit, string kilo) => value switch
            {
                >= 1000000 => $"{value / 1000000:0.#} {kilo}",
                >= 1000 => $"{value / 1000:0.##} {unit}",
                _ => $"{value:0.##} {milli}"
            };

            void Meter(int index, string label, float value, float maximum, string formatted, Color color)
            {
                var row = rows[index];
                if (compact && value <= 0) return;
                row.Root.gameObject.SetActive(true);
                row.Label.text = label;
                row.Value.text = formatted;
                row.Fill.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, barWidth * Mathf.Clamp01(value / maximum));
                row.Fill.GetComponent<Image>().color = color;
            }
        }
    }
}
