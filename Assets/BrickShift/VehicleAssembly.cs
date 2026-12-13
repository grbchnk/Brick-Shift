using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BrickShift
{
    public enum PartKind
    {
        Chassis, Brick, Beam, Ballast, Wheel, Brick22, Brick24, Brick14, Brick26,
        Plate11, Plate12, Plate22, Plate24, Plate26, Tile12, Round, TallRound, Round22,
        SideBrick, SideBrick12, Bracket12, Bracket22, InvertedBracket, Corner, Seat,
        Axle, NarrowAxle, SmallWheel, OffroadWheel, SlickWheel, GravelWheel, LightAxle, PowerAxle,
        Brick13, Brick16, Brick23, Brick28, Plate13, Plate14, Plate16, Plate23, Tile11, Tile22, Tile14,
        Arch13, Arch14, Arch16, Slope12, Slope22, Slope23, Curved12, Curved22, RoundPlate11, RoundPlate22,
        MicroSlick, ClassicWheel, BareRim, SmallWagonWheel, LargeWagonWheel,
        SingleHolder12, SingleHolder22, TwinHolder22, TwinHolder14, CompactMotorAxle, SprintAxle,
        SingleBrickHolder22, GentleAxle14, GentleAxle12,
        FigureStanding, FigureSeated, FigureGlassesStanding, FigureGlassesSeated, HingedSunroof,
        HaulerAxle, BulldozerAxle, TitanAxle, TurboAxle, ArrowAxle, HyperAxle, OverdriveAxle, SingularityAxle, BalloonWheel
    }

    [Flags]
    public enum WheelRole { Free = 0, Steering = 1, Driven = 2, InvertedSteering = 4, Automatic = 8 }
    public enum PartPaint
    {
        Catalog, Black, Silver, White, Orange, Yellow, Red, Navy, Cyan, Green, Smoke,
        LightGray, Tan, DarkTan, Brown, DarkRed, Coral, Pink, Magenta, Purple, Lavender,
        Blue, SkyBlue, Teal, Mint, Lime
    }

    public enum MountKind { Stud, Socket, AxlePin, WheelHub, Insert, Receptacle, Seat, Passenger }
    public enum PartCategory { Bricks, Plates, Tiles, Arches, Rounded, Slopes, Side, Wheels, WheelMounts, Doors, Windows, Glazing, Fenders, Figures, ExtremeAxles, Hinges, Body, Clips, Accessories, Modules }
    public enum PartShape { Box, Round, Bracket, Seat, Axle, Tire, Tile, Corner, Arch, Slope, Curved, Imported }

    public readonly struct Mount
    {
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly MountKind Kind;
        public readonly string Key;
        public readonly Vector3 Guide;
        internal readonly bool Legacy;

        public Mount(Vector3 position, Vector3 normal, MountKind kind, string key = null, Vector3 guide = default,
            bool legacy = false)
        {
            Position = position;
            Normal = normal;
            Kind = kind;
            Key = key;
            Guide = guide;
            Legacy = legacy;
        }

        public bool Accepts(MountKind other) =>
            (Kind, other) is (MountKind.Stud, MountKind.Socket) or (MountKind.Socket, MountKind.Stud)
                or (MountKind.AxlePin, MountKind.WheelHub) or (MountKind.WheelHub, MountKind.AxlePin)
                or (MountKind.Seat, MountKind.Passenger) or (MountKind.Passenger, MountKind.Seat);

        public bool Accepts(Mount other) => Accepts(other.Kind) ||
            (!string.IsNullOrEmpty(Key) && Key == other.Key &&
                (Kind, other.Kind) is (MountKind.Insert, MountKind.Receptacle) or (MountKind.Receptacle, MountKind.Insert));

        internal bool IsClip => Key?.StartsWith("clip:", StringComparison.Ordinal) == true;
        internal bool IsRotary => Key?.StartsWith("rotary:", StringComparison.Ordinal) == true;
        internal bool HasPivot => IsClip || IsRotary;

        public bool Faces(Mount other, Quaternion rotation) =>
            Vector3.Dot(rotation * Normal, other.Normal) < -.99f &&
            (Guide == Vector3.zero || Vector3.Dot(rotation * Guide, other.Guide) > .99f ||
             IsClip && Vector3.Dot(rotation * Guide, other.Guide) < -.99f);
    }

    public sealed class PartSpec
    {
        // Keep workshop geometry large in Unity while simulating time at the model's real scale.
        internal const float UnitsPerMeter = 50;
        public const float Millimeter = UnitsPerMeter / 1000;
        public const float Stud = 8 * Millimeter;
        public const float Plate = 3.2f * Millimeter;
        public const float Height = 9.6f * Millimeter;
        public const float StudDiameter = 4.8f * Millimeter;
        public const float StudHeight = 1.6f * Millimeter;
        public const float PinDiameter = 3.2f * Millimeter;
        public const float PinReach = .15f;

        // Masses are in grams. Standard bricks, plates and tiles use BrickLink catalog weights.
        static readonly PartSpec[] BuiltinCatalog =
        {
            new("Платформа", "4 × 8", 4.7f, 4, 8, 1, tone: 1),
            new("Кубик", "1 × 1", .44f, 1, 1),
            new("Кирпич", "1 × 2", .83f, 1, 2, tone: 1),
            new("Балласт", "1 × 1", 4.5f, 1, 1, tone: 2),
            Tire("Дорожная", "30,4 × 14 мм", 30.4f, 14, 5, new(TreadKind.Street, .89f, .63f, .43f, .69f, .018f, .035f, .090f, .72f)),
            new("Кирпич", "2 × 2", 1.35f, 2, 2),
            new("Кирпич", "2 × 4", 2.32f, 2, 4, tone: 1),
            new("Кирпич", "1 × 4", 1.64f, 1, 4),
            new("Кирпич", "2 × 6", 3.74f, 2, 6, tone: 1),
            new("Пластина", "1 × 1", .2f, 1, 1, 1),
            new("Пластина", "1 × 2", .36f, 1, 2, 1, tone: 1),
            new("Пластина", "2 × 2", .64f, 2, 2, 1),
            new("Пластина", "2 × 4", 1.2f, 2, 4, 1, tone: 1),
            new("Пластина", "2 × 6", 1.74f, 2, 6, 1, tone: 1),
            new("Плитка", "1 × 2", .26f, 1, 2, 1, PartShape.Tile, tone: 2),
            new("Цилиндр", "1 × 1", .65f, 1, 1, 3, PartShape.Round),
            new("Высокий цилиндр", "1 × 1 × 2", 1.2f, 1, 1, 6, PartShape.Round),
            new("Круглый кирпич", "2 × 2", 1.5f, 2, 2, 3, PartShape.Round, tone: 2),
            new("Боковой шип", "1 × 1", .9f, 1, 1, 3, sideRows: 1),
            new("Боковые шипы", "1 × 2", 1.5f, 2, 1, 3, sideRows: 1, tone: 1),
            new("Уголок", "1 × 2 / 1 × 2", .65f, 2, 1, 1, PartShape.Bracket, 1),
            new("Уголок", "1 × 2 / 2 × 2", .85f, 2, 1, 1, PartShape.Bracket, 2, tone: 1),
            new("Обратный уголок", "1 × 2 / 2 × 2", .85f, 2, 1, 1, PartShape.Bracket, -2, tone: 2),
            new("Угловая пластина", "2 × 2", .55f, 2, 2, 1, PartShape.Corner),
            new("Сиденье", "2 × 2", 2f, 2, 2, 1, PartShape.Seat, tone: 1),
            new("Широкая ось", "1 × 4", 3, 4, 1, 1, PartShape.Axle, tone: 1, axle: new(4.35f, 2.11f, 45, 135, 33, motorCurrentLimit: .5f)),
            new("Узкая ось", "1 × 2", 2, 2, 1, 1, PartShape.Axle, tone: 1, axle: new(2.45f, 1.54f, 35, 108, 37, motorCurrentLimit: .5f)),
            Tire("Малая дорожная", "24 × 12 мм", 24, 12, 3.6f, new(TreadKind.Street, .84f, .59f, .40f, .67f, .020f, .044f, .115f, .72f)),
            Tire("Внедорожная", "43,2 × 22 мм", 43.2f, 22, 8, new(TreadKind.Offroad, .83f, .89f, .77f, .60f, .032f, .040f, .075f, .82f)),
            Tire("Слик", "30,4 × 14 мм", 30.4f, 14, 4.7f, new(TreadKind.Slick, 1.12f, .46f, .30f, .76f, .012f, .041f, .120f, .55f)),
            Tire("Грунтовая", "30,4 × 14 мм", 30.4f, 14, 5.3f, new(TreadKind.Gravel, .81f, .94f, .62f, .63f, .026f, .034f, .085f, .80f)),
            new("Лёгкая ось", "1 × 4", 2.2f, 4, 1, 1, PartShape.Axle, tone: 2, axle: new(1.63f, 1.15f, 55, 155, 39, motorCurrentLimit: .5f)),
            new("Тяговая ось", "1 × 4", 5.4f, 4, 1, 1, PartShape.Axle, tone: 0, axle: new(16.0f, 4.1f, 22, 57, 29, 2.4f)),
            new("Кирпич", "1 × 3", 1.24f, 1, 3, tone: 3),
            new("Кирпич", "1 × 6", 2.42f, 1, 6, tone: 4),
            new("Кирпич", "2 × 3", 1.92f, 2, 3, tone: 5),
            new("Кирпич", "2 × 8", 4.75f, 2, 8, tone: 3),
            new("Пластина", "1 × 3", .53f, 1, 3, 1, tone: 4),
            new("Пластина", "1 × 4", .71f, 1, 4, 1, tone: 3),
            new("Пластина", "1 × 6", 1.06f, 1, 6, 1, tone: 5),
            new("Пластина", "2 × 3", .93f, 2, 3, 1, tone: 6),
            new("Плитка", "1 × 1", .16f, 1, 1, 1, PartShape.Tile, tone: 5),
            new("Плитка", "2 × 2", .49f, 2, 2, 1, PartShape.Tile, tone: 3),
            new("Плитка", "1 × 4", .54f, 1, 4, 1, PartShape.Tile, tone: 4),
            new("Арка", "1 × 3", 1.4f, 3, 1, 3, PartShape.Arch, tone: 6),
            new("Арка", "1 × 4", 1.7f, 4, 1, 3, PartShape.Arch, tone: 3),
            new("Арка", "1 × 6 × 2", 3.4f, 6, 1, 6, PartShape.Arch, tone: 5),
            new("Скос", "1 × 2", 1.1f, 1, 2, 3, PartShape.Slope, tone: 3),
            new("Скос", "2 × 2", 1.8f, 2, 2, 3, PartShape.Slope, tone: 4),
            new("Скос", "2 × 3", 2.4f, 2, 3, 3, PartShape.Slope, tone: 6),
            new("Закруглённый скос", "1 × 2", .7f, 1, 2, 2, PartShape.Curved, tone: 5),
            new("Закруглённый скос", "2 × 2", 1.2f, 2, 2, 2, PartShape.Curved, tone: 3),
            new("Круглая пластина", "1 × 1", .2f, 1, 1, 1, PartShape.Round, tone: 4),
            new("Круглая пластина", "2 × 2", .6f, 2, 2, 1, PartShape.Round, tone: 6),
            // BrickLink catalog dimensions and assembly masses. The tread coefficients are simulation estimates.
            Tire("Микрослик", "14 × 9 мм", 14, 9, 1.13f, new(TreadKind.Slick, .98f, .43f, .28f, .73f, .015f, .056f, .135f, .59f), rimDiameter: 8), // 74967c01
            Tire("Классическое", "21 × 12 мм", 21, 12, 2.57f, new(TreadKind.Street, .85f, .67f, .46f, .68f, .021f, .046f, .105f, .74f), rimDiameter: 11), // 6014bc01
            Tire("Голый диск", "11 × 12 мм", 11, 12, .57f, TireProfile.HardPlastic), // 6014b
            Tire("Литые спицы", "27 × 6,4 мм", 27, 6.4f, 1.08f, TireProfile.HardPlastic, openSpokes: true), // 2470
            Tire("Литые спицы", "33 × 6,4 мм", 33, 6.4f, 1.42f, TireProfile.HardPlastic, openSpokes: true), // 4489a
            Holder("Один штифт", "1 × 2", .44f, 1, 2, pinSides: 1), // 21445, pin on the long side
            Holder("Один штифт", "2 × 2", 1.18f, 2, 2, pinSides: 1, steppedBase: true), // 4488, deeper on the pin side
            Holder("Два штифта", "2 × 2", .82f, 2, 2, pinSides: 2), // 4600
            Holder("Два штифта", "1 × 4", .90f, 4, 1, pinSides: 2), // 2926
            Holder("Компактный привод", "2 × 2", 2.75f, 2, 2, pinSides: 2, axle: new(4.2f, 1.75f, 43, 119, 32, .45f)),
            new("Спринт-ось", "1 × 4", 6.7f, 4, 1, 1, PartShape.Axle, tone: 4, axle: new(17f, 3.26f, 66, 162, 29, differentialLockTorque: .9f)),
            new("Один штифт", "2 × 2 × 1", 1.65f, 2, 2, 3, PartShape.Axle, pins: 1, catalogPin: true),
            new("Плавная ось", "1 × 4", 2.5f, 4, 1, 1, PartShape.Axle, tone: 6,
                axle: new(1.45f, 1.2f, 50, 124, 34, motorCurrentLimit: .36f)),
            new("Плавная ось", "1 × 2", 1.8f, 2, 1, 1, PartShape.Axle, tone: 6,
                axle: new(1.15f, .9f, 42, 111, 36, motorCurrentLimit: .31f))
        };

        static readonly Dictionary<string, PartKind> ldrawIds = new(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<(PartKind, DriveClass), PartKind> axleVariants = new();
        static PartSpec[] catalog;
        public static PartSpec[] Catalog => catalog ??= LoadCatalog();

        internal static void AppendExtraParts(List<PartSpec> specs)
        {
            if (specs.Count != (int)PartKind.HaulerAxle)
                throw new InvalidOperationException("Unexpected order of the stock axle catalog.");

            specs.AddRange(new PartSpec[]
            {
                new("Тягач", "2 × 6", 12, 6, 2, 2, PartShape.Axle, axle: new(64, 10, 48, 105, 33, 8, extreme: true)),
                new("Бульдозер", "3 × 4", 17, 4, 3, 2, PartShape.Axle, axle: new(140, 20, 35, 78, 32, 18, extreme: true)),
                new("Титан", "2 × 8", 27, 8, 2, 3, PartShape.Axle, axle: new(360, 36, 26, 60, 28, 40, extreme: true)),
                new("Турбо", "2 × 2", 5.5f, 2, 2, 2, PartShape.Axle, axle: new(28, 10, 170, 340, 36, 1.5f, extreme: true)),
                new("Стрела", "2 × 4", 8, 4, 2, 2, PartShape.Axle, axle: new(56, 15, 330, 680, 32, 3, extreme: true)),
                new("Гипер", "1 × 6", 11, 6, 1, 2, PartShape.Axle, axle: new(95, 20, 510, 1020, 28, 5, extreme: true)),
                new("Форсаж", "1 × 8", 20, 8, 1, 2, PartShape.Axle, axle: new(240, 38, 235, 520, 30, 16, extreme: true)),
                new("Сингулярность", "3 × 8", 42, 8, 3, 3, PartShape.Axle, axle: new(1200, 80, 610, 1250, 26, 42, extreme: true)),
                // Fictional low-pressure option. Reuses the normal wheel geometry and attachment.
                Tire("Баллонная шина", "36 × 18 мм", 36, 18, 5.8f,
                    new(TreadKind.Offroad, .79f, .84f, .82f, .58f, .039f, .046f, .069f, .84f),
                    rimDiameter: 16, balloon: true)
            });
        }

        static PartSpec[] LoadCatalog()
        {
            PartSpec[] baseCatalog = ImportedPartCatalog.Load(
                Array.ConvertAll(BuiltinCatalog, spec => (PartSpec)spec.MemberwiseClone()), ldrawIds);
            var specs = new List<PartSpec>(baseCatalog);
            for (int i = 0; i < baseCatalog.Length; i++)
            {
                PartSpec part = baseCatalog[i];
                if (!part.IsPassiveHolder || !part.Mounts.Any(mount => mount.Kind == MountKind.AxlePin))
                    continue;

                PartKind baseKind = (PartKind)i;
                foreach (AxleProfile profile in AxleProfile.CatalogVariants)
                {
                    var variant = (PartSpec)part.MemberwiseClone();
                    variant.AxleBaseKind = baseKind;
                    variant.AxleTuning = profile;
                    axleVariants.Add((baseKind, profile.Class), (PartKind)specs.Count);
                    specs.Add(variant);
                }
            }
            // Keep the legacy variants together. Saved variants resolve by base ID and drive class.
            for (int i = 0; i < baseCatalog.Length; i++)
            {
                PartSpec part = baseCatalog[i];
                if (!part.IsPassiveHolder || part.Mounts.Count(m => m.Kind == MountKind.AxlePin) < 2) continue;
                var variant = (PartSpec)part.MemberwiseClone();
                variant.AxleBaseKind = (PartKind)i;
                variant.AxleTuning = AxleProfile.Drift;
                axleVariants.Add(((PartKind)i, DriveClass.Drift), (PartKind)specs.Count);
                specs.Add(variant);
            }
            return specs.ToArray();
        }

        internal static bool TryFindAxleVariant(PartKind baseKind, DriveClass drive, out PartKind kind)
        {
            _ = Catalog;
            return axleVariants.TryGetValue((baseKind, drive), out kind);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCatalog()
        {
            ldrawIds.Clear();
            axleVariants.Clear();
            catalog = null;
        }

        public static bool TryFindLDraw(string id, out PartKind kind)
        {
            _ = Catalog;
            id = id?.Trim() ?? "";
            if (id.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
                id = id[..^4];
            return ldrawIds.TryGetValue(id, out kind);
        }

        public string LDrawId { get; internal set; }
        public string OfficialName => Visual?.id == LDrawId ? Visual?.officialName ?? Name : Name;
        public string GeometryLDrawId => Visual?.id;
        public string BrickLinkId => Visual?.brickLinkId;
        public string RebrickableId => Visual?.rebrickableId;
        public Vector3 DimensionsMm => Imported?.dimensionsMm ?? VisualBounds.size / Millimeter;
        public string MassSource { get; private set; }
        public bool UsesLDrawGeometry => Visual != null;
        internal ImportedPartCatalog.Item BuiltinVisual { get; private set; }
        internal ImportedPartCatalog.Item Visual => Imported ?? BuiltinVisual;
        internal Quaternion VisualRotation { get; private set; } = Quaternion.identity;
        internal Vector3 VisualOffset { get; private set; }
        internal Vector3 VisualScale { get; private set; } = Vector3.one;
        internal bool RebuildConnectors { get; private set; }
        internal Bounds VisualBounds
        {
            get
            {
                if (Visual == null) return Bounds;
                Bounds visual = Visual.visualBounds.Bounds;
                Vector3 size = Abs(VisualRotation * Vector3.Scale(VisualScale, visual.size));
                var bounds = new Bounds(VisualOffset + VisualRotation * Vector3.Scale(VisualScale, visual.center), size);
                if (RebuildConnectors)
                    foreach (Mount mount in Mounts)
                    {
                        if (mount.Kind == MountKind.Stud)
                            bounds.Encapsulate(mount.Position + mount.Normal * StudHeight);
                        else if (mount.Kind == MountKind.AxlePin)
                            bounds.Encapsulate(mount.Position + mount.Normal * (PinReach / 2));
                    }
                return bounds;
            }
        }

        internal bool TryModelFrame(out Vector3 origin, out Quaternion basis)
        {
            origin = Vector3.zero;
            basis = Quaternion.identity;
            if (Visual == null || !Visual.modelFrame || Visual.id != LDrawId)
                return false;
            origin = VisualOffset + VisualRotation * Vector3.Scale(VisualScale, Visual.modelOrigin);
            basis = VisualRotation * (Visual.modelAxis switch
            {
                2 => Quaternion.AngleAxis(-90, Vector3.up),
                1 => Quaternion.AngleAxis(90, Vector3.forward),
                _ => Quaternion.identity
            });
            return true;
        }

        static Vector3 Abs(Vector3 direction) =>
            new(Mathf.Abs(direction.x), Mathf.Abs(direction.y), Mathf.Abs(direction.z));

        internal void FitStockVisual(ImportedPartCatalog.Item item, int quarterTurns, bool rebuildConnectors)
        {
            BuiltinVisual = item;
            RebuildConnectors = rebuildConnectors;
            VisualRotation = Quaternion.AngleAxis(quarterTurns * 90, Vector3.up);
            Bounds source = item.bounds.Bounds;
            Vector3 localSize = Abs(Quaternion.Inverse(VisualRotation) * Bounds.size);
            VisualScale = new Vector3(localSize.x / source.size.x, localSize.y / source.size.y, localSize.z / source.size.z);
            VisualOffset = Bounds.center - VisualRotation * Vector3.Scale(VisualScale, source.center);
        }

        internal bool AlignBuiltinVisual(ImportedPartCatalog.Item item, Mount[] sourceMounts)
        {
            // Keep the original workshop origin and serialized mount indices.
            const float sizeTolerance = .025f;
            const float mountTolerance = .004f;
            Mount[] sources = sourceMounts.Where(m => m.Kind is MountKind.Stud or MountKind.Socket).ToArray();
            if (sources.Length == 0) return false;
            for (int step = 0; step < 4; step++)
            {
                Quaternion rotation = Quaternion.AngleAxis(step * 90, Vector3.up);
                Bounds source = item.bounds.Bounds;
                Vector3 extent = rotation * source.size;
                Vector3 difference = new Vector3(Mathf.Abs(extent.x), Mathf.Abs(extent.y), Mathf.Abs(extent.z)) - Bounds.size;
                if (Mathf.Max(Mathf.Abs(difference.x), Mathf.Abs(difference.y), Mathf.Abs(difference.z)) > sizeTolerance)
                    continue;
                Vector3 offset = Bounds.center - rotation * source.center;
                if (!sources.All(m => Mounts.Any(target => target.Kind == m.Kind &&
                    Vector3.Dot(target.Normal, rotation * m.Normal) > .999f &&
                    (target.Position - offset - rotation * m.Position).sqrMagnitude <= mountTolerance * mountTolerance)))
                    continue;
                BuiltinVisual = item;
                VisualOffset = offset;
                VisualRotation = rotation;
                if (item.massSource != "estimate")
                {
                    Mass = item.massGrams;
                    MassSource = item.massSource;
                }
                return true;
            }
            return false;
        }

        internal readonly ArticulatedSpec Articulation;
        internal bool SwingDoor => LDrawId is "3821" or "3822";
        internal readonly Bounds[] DoorLeaf;
        internal readonly Bounds[] DoorBarrel;
        internal Vector2 WorkshopLimits(int index)
        {
            if (Articulation != null) return Articulation.segments[index].limits;
            if (Turntable) return new Vector2(-180, 180);
            if (SwingDoor) return LDrawId == "3821" ? new Vector2(0, 95) : new Vector2(-95, 0);
            return new Vector2(-110, 110);
        }

        internal bool Turntable => RotaryJoint?.kind == "Turntable";
        internal bool PivotDoor => Category == PartCategory.Doors && Articulation == null &&
            Mounts.Count is 1 or 2 && Mounts.All(m => m.Kind is MountKind.Socket or MountKind.Stud &&
                Mathf.Abs(m.Normal.y) > .99f && Vector3.Cross(m.Position - Mounts[0].Position, Vector3.up).sqrMagnitude < .00001f);
        internal bool HasArticulation => Articulation != null || SwingDoor;

        internal PartSpec(ArticulatedSpec rig)
        {
            Articulation = rig;
            Shape = PartShape.Imported;
            Name = rig.name;
            Format = rig.format;
            Category = Enum.Parse<PartCategory>(rig.category);
            Mass = rig.segments.Sum(segment => segment.grams);
            MassSource = "estimate";
            Volumes = Array.ConvertAll(rig.segments, segment => segment.LocalBounds);
            Bounds bounds = Volumes[0];
            foreach (Bounds volume in Volumes) bounds.Encapsulate(volume);
            Bounds = bounds;
            Mounts = rig.Mounts(bounds);
            UnitInertia = MassTensor.FromVolumes(Volumes, Bounds, out MassCenter);
        }

        internal readonly ImportedPartCatalog.Item Imported;
        internal ImportedPartCatalog.RotaryJoint RotaryJoint => Imported?.rotaryJoint;

        internal PartSpec(ImportedPartCatalog.Item item, Mount[] mounts)
        {
            Imported = item;
            LDrawId = item.id;
            Name = item.name;
            Vector3 mm = item.dimensionsMm;
            Format = $"{mm.x:0.#}×{mm.y:0.#}×{mm.z:0.#}";
            Mass = item.massGrams;
            MassSource = item.massSource;
            Tone = (int)char.GetNumericValue(item.id[0]) % 7;
            Category = Enum.Parse<PartCategory>(item.category);
            Shape = item.wheel ? PartShape.Tire :
                Category == PartCategory.WheelMounts ? PartShape.Axle : PartShape.Imported;
            Bounds = item.bounds.Bounds;
            Mounts = mounts;
            Volumes = Array.ConvertAll(item.volumes, volume => volume.Bounds);
            if (SwingDoor)
            {
                // 3821/3822 share a mirrored LDraw profile. The bearing is round
                // and occupies the same space at every angle. Only the thin panel
                // and handle sweep through the surrounding bricks.
                float side = LDrawId == "3821" ? -1 : 1;
                Vector3 axis = new(mounts[0].Position.x, Bounds.center.y, mounts[0].Position.z);
                float unit = Stud / 20;
                DoorLeaf = new[]
                {
                    new Bounds(axis + new Vector3(side * 8, 0, -25) * unit, new Vector3(4, 24, 50) * unit),
                    new Bounds(axis + new Vector3(side * 12.5f, 0, -40) * unit, new Vector3(5, 4, 12) * unit)
                };
                DoorBarrel = new[]
                {
                    new Bounds(axis, new Vector3(20, 24, 8) * unit),
                    new Bounds(axis, new Vector3(14, 24, 14) * unit),
                    new Bounds(axis, new Vector3(8, 24, 20) * unit)
                };
            }
            if (item.wheel)
            {
                TireTuning = TireProfile.ForCatalog(item.officialName ?? item.name, item.rubber,
                    Radius * 2 / Millimeter, TireWidth / Millimeter,
                    // 50944c02 uses the same smooth 50951 tire as 93595-50951.
                    item.id == "50944c02" ? TreadKind.Slick :
                    Enum.TryParse(item.tyreTread, out TreadKind tread) ? tread : null)
                    .Sized(Radius * 2 / Millimeter, TireWidth / Millimeter, 0, item.officialName);
                MassCenter = Bounds.center;
                UnitInertia = MassTensor.Cylinder(TireWidth, Radius);
                return;
            }

            UnitInertia = MassTensor.FromVolumes(Volumes, Bounds, out MassCenter);
        }

        public readonly string Name;
        public readonly string Format;
        public float Mass { get; private set; }
        public readonly int Tone;
        public readonly PartShape Shape;
        public readonly PartCategory Category;
        public readonly IReadOnlyList<Mount> Mounts;
        public readonly IReadOnlyList<Bounds> Volumes;
        public readonly Bounds Bounds;
        internal readonly Vector3 MassCenter;
        internal readonly MassTensor UnitInertia;
        public readonly TireProfile TireTuning;
        public AxleProfile AxleTuning { get; private set; }
        internal PartKind? AxleBaseKind { get; private set; }
        public readonly IReadOnlyList<Vector2> Profile;
        public readonly float RimDiameter;
        internal readonly bool OpenSpokes;
        public float Radius => Bounds.extents.y;
        public float TireWidth => Bounds.size.x;
        public bool IsPassiveHolder => Shape == PartShape.Axle && AxleTuning.Torque <= 0 &&
            AxleTuning.SteeringDegrees <= 0;

        static PartSpec Tire(string name, string format, float diameter, float width, float mass, TireProfile tuning,
            float rimDiameter = 0, bool openSpokes = false, bool balloon = false) =>
            new(name, format, diameter * Millimeter, width * Millimeter, mass, tuning, rimDiameter * Millimeter, openSpokes, balloon);

        static PartSpec Holder(string name, string format, float mass, int width, int length, int pinSides,
            bool steppedBase = false, AxleProfile? axle = null) =>
            new(name, format, mass, width, length, 1, PartShape.Axle, tone: axle.HasValue ? 0 : 2,
                axle: axle ?? default, pins: pinSides, catalogPin: true, steppedBase: steppedBase);

        PartSpec(string name, string format, float diameter, float width, float mass, TireProfile tuning,
            float rimDiameter, bool openSpokes, bool balloon)
        {
            Name = name;
            Format = format;
            Mass = mass;
            Shape = PartShape.Tire;
            RimDiameter = rimDiameter > 0 ? rimDiameter : diameter * .615f;
            TireTuning = tuning.Sized(diameter / Millimeter, width / Millimeter, RimDiameter / Millimeter, balloon: balloon);
            OpenSpokes = openSpokes;
            Category = PartCategory.Wheels;
            Bounds = new Bounds(Vector3.zero, new Vector3(width, diameter, diameter));
            Volumes = new[] { Bounds };
            UnitInertia = MassTensor.Cylinder(width, diameter / 2);
            Mounts = new[]
            {
                new Mount(Vector3.left * (width / 2 - .05f), Vector3.left, MountKind.WheelHub),
                new Mount(Vector3.right * (width / 2 - .05f), Vector3.right, MountKind.WheelHub)
            };
        }

        PartSpec(string name, string format, float mass, int width, int length, int plates = 3,
            PartShape shape = PartShape.Box, int sideRows = 0, int tone = 0, AxleProfile axle = default,
            int pins = 2, bool catalogPin = false, bool steppedBase = false)
        {
            Name = name;
            Format = format;
            Mass = mass;
            Tone = tone;
            Shape = shape;
            AxleTuning = axle;
            Category = shape switch
            {
                PartShape.Axle => axle.Class == DriveClass.Extreme ? PartCategory.ExtremeAxles : PartCategory.WheelMounts,
                PartShape.Arch => PartCategory.Arches,
                PartShape.Seat => PartCategory.Accessories,
                PartShape.Round or PartShape.Curved => PartCategory.Rounded,
                PartShape.Slope => PartCategory.Slopes,
                PartShape.Tile => PartCategory.Tiles,
                PartShape.Bracket or PartShape.Corner => PartCategory.Side,
                _ => sideRows != 0 ? PartCategory.Side : plates == 1 && shape != PartShape.Seat ?
                    PartCategory.Plates : PartCategory.Bricks
            };

            float halfHeight = plates * Plate / 2;
            float faceZ = length * Stud / 2;
            var mounts = new List<Mount>();
            var volumes = new List<Bounds>();
            if (shape is PartShape.Slope or PartShape.Curved)
            {
                bool curved = shape == PartShape.Curved;
                var profile = curved
                    ? new List<Vector2> { new(-faceZ, -halfHeight + Plate), new(0, -halfHeight + Plate),
                        new(0, -halfHeight), new(faceZ, -halfHeight) }
                    : new List<Vector2> { new(-faceZ, -halfHeight), new(faceZ, -halfHeight) };
                int slices = shape == PartShape.Curved ? 20 : 2;
                float highEnd = -faceZ + Stud;
                float drop = plates * Plate - Plate / 2;
                float radius = (4 * faceZ * faceZ + drop * drop) / (2 * drop);
                float CurvedTop(float z) => halfHeight - radius +
                    Mathf.Sqrt(radius * radius - (z + faceZ) * (z + faceZ));
                for (int i = slices; i >= 0; i--)
                {
                    float t = i / (float)slices;
                    float z = Mathf.Lerp(curved ? -faceZ : highEnd, faceZ, t);
                    float y = curved ? CurvedTop(z) : Mathf.Lerp(halfHeight, -halfHeight + Plate, t);
                    profile.Add(new Vector2(z, y));
                }
                if (shape == PartShape.Slope) profile.Add(new Vector2(-faceZ, halfHeight));
                Profile = profile.AsReadOnly();
                const int steps = 20;
                for (int i = 0; i < steps; i++)
                {
                    float z = -faceZ + (i + .5f) * length * Stud / steps;
                    float t = Mathf.Clamp01((z - highEnd) / (faceZ - highEnd));
                    float bottom = -halfHeight + (curved && z < 0 ? Plate : 0);
                    float h = curved ? CurvedTop(z) - bottom : Mathf.Lerp(plates * Plate, Plate, t);
                    volumes.Add(new Bounds(new Vector3(0, bottom + h / 2, z),
                        new Vector3(width * Stud, h, length * Stud / steps)));
                }
            }
            else if (shape == PartShape.Arch)
            {
                // Open underside, supported by one-stud pillars.
                float opening = (width - 2) * Stud / 2;
                var profile = new List<Vector2>
                {
                    new(-width * Stud / 2, -halfHeight), new(-width * Stud / 2, halfHeight),
                    new(width * Stud / 2, halfHeight), new(width * Stud / 2, -halfHeight)
                };
                for (int i = 0; i <= 24; i++)
                {
                    float x = Mathf.Lerp(opening, -opening, i / 24f);
                    float rise = (plates * Plate - Plate) * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / (opening * opening)));
                    profile.Add(new Vector2(x, -halfHeight + rise));
                }
                Profile = profile.AsReadOnly();
                for (int i = 0; i < 32; i++)
                {
                    float x = (i + .5f) * width * Stud / 32 - width * Stud / 2;
                    float bottom = Mathf.Abs(x) >= opening ? -halfHeight : -halfHeight +
                        (plates * Plate - Plate) * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / (opening * opening)));
                    volumes.Add(new Bounds(new Vector3(x, (halfHeight + bottom) / 2, 0),
                        new Vector3(width * Stud / 32, halfHeight - bottom, length * Stud)));
                }
            }
            else if (shape == PartShape.Corner)
            {
                volumes.Add(new Bounds(Vector3.back * Stud / 2, new Vector3(2 * Stud, Plate, Stud)));
                volumes.Add(new Bounds(new Vector3(-Stud / 2, 0, Stud / 2), new Vector3(Stud, Plate, Stud)));
                Profile = Array.AsReadOnly(new Vector2[]
                {
                    new(-Stud, -Stud), new(Stud, -Stud), new(Stud, 0),
                    Vector2.zero, new(0, Stud), new(-Stud, Stud)
                });
            }
            else if (shape == PartShape.Bracket)
            {
                float flangeDepth = Plate / 2;
                float outer = faceZ + flangeDepth;
                // LDraw 99781, 44728 and 99207: the side grid starts at the opposite face of the base.
                float extension = Mathf.Abs(sideRows) * Stud - Plate;
                float direction = -Mathf.Sign(sideRows);
                volumes.Add(new Bounds(new Vector3(0, 0, flangeDepth / 2),
                    new Vector3(width * Stud, Plate, length * Stud + flangeDepth)));
                volumes.Add(new Bounds(new Vector3(0, direction * (halfHeight + extension / 2), faceZ + flangeDepth / 2),
                    new Vector3(width * Stud, extension, flangeDepth)));
                Profile = Array.AsReadOnly(new Vector2[]
                {
                    new(-faceZ, -direction * halfHeight), new(outer, -direction * halfHeight),
                    new(outer, direction * (halfHeight + extension)), new(faceZ, direction * (halfHeight + extension)),
                    new(faceZ, direction * halfHeight), new(-faceZ, direction * halfHeight)
                });
            }
            else
                volumes.Add(new Bounds(Vector3.zero, new Vector3(width * Stud, 2 * halfHeight, length * Stud)));

            if (steppedBase)
                volumes.Add(new Bounds(new Vector3(Stud / 2, -halfHeight - Plate / 2, 0),
                    new Vector3(Stud, Plate, length * Stud)));

            for (int x = 0; x < width; x++)
            for (int z = 0; z < length; z++)
            {
                if (shape == PartShape.Corner && x == 1 && z == 1)
                    continue;
                var cell = new Vector3((x + .5f - width / 2f) * Stud, 0, (z + .5f - length / 2f) * Stud);
                if (shape is not (PartShape.Tile or PartShape.Seat or PartShape.Curved) &&
                    (shape != PartShape.Slope || z == 0))
                    mounts.Add(new Mount(cell + Vector3.up * halfHeight, Vector3.up, MountKind.Stud));
                if (shape != PartShape.Arch || x == 0 || x == width - 1)
                    mounts.Add(new Mount(cell + Vector3.down * (halfHeight + (steppedBase && x > 0 ? Plate : 0)),
                        Vector3.down, MountKind.Socket));
            }

            if (shape == PartShape.Bracket)
            {
                int rows = Mathf.Abs(sideRows);
                float y = -Mathf.Sign(sideRows) * (rows * Stud / 2 - halfHeight);
                for (int x = 0; x < width; x++)
                for (int row = 0; row < rows; row++)
                    mounts.Add(new Mount(new Vector3((x + .5f - width / 2f) * Stud,
                        y + (row + .5f - rows / 2f) * Stud, faceZ + Plate / 2), Vector3.forward, MountKind.Stud));
            }
            else if (sideRows > 0)
            {
                for (int x = 0; x < width; x++)
                    mounts.Add(new Mount(new Vector3((x + .5f - width / 2f) * Stud,
                        halfHeight - Stud / 2, faceZ), Vector3.forward, MountKind.Stud));
            }

            if (shape == PartShape.Axle)
            {
                float seatOffset = catalogPin ? 1.2f * Millimeter : PinReach;
                float height = catalogPin ? -.4f * Millimeter : 0;
                for (int side = pins == 1 ? 1 : -1; side <= 1; side += 2)
                    mounts.Add(new Mount(new Vector3(side * (width * Stud / 2 + seatOffset), height, 0),
                        Vector3.right * side, MountKind.AxlePin));
            }
            if (shape == PartShape.Seat)
            {
                volumes.Add(new Bounds(new Vector3(0, .34f, -.29f), new Vector3(.74f, .55f, .18f)));
                mounts.Add(new Mount(new Vector3(0, halfHeight, .012f), Vector3.up, MountKind.Seat,
                    guide: Vector3.forward));
            }
            if (shape == PartShape.Curved)
            {
                // The shallow half overhangs one plate above the main mounting plane.
                // Preserve the old mounting points for existing saved connections only.
                int originalCount = mounts.Count;
                for (int i = 0; i < originalCount; i++)
                {
                    Mount mount = mounts[i];
                    if (mount.Position.z >= 0) continue;
                    mounts[i] = new Mount(mount.Position + Vector3.up * Plate, mount.Normal, mount.Kind);
                    mounts.Add(new Mount(mount.Position, mount.Normal, mount.Kind, legacy: true));
                }
            }
            Mounts = mounts.AsReadOnly();
            Volumes = volumes.AsReadOnly();
            Bounds bounds = volumes[0];
            foreach (Bounds volume in volumes)
                bounds.Encapsulate(volume);
            Bounds = bounds;
            // Estimate the mass distribution from the solid shape volumes and the
            // catalog mass. A bounding box puts too much mass in the empty space.
            UnitInertia = MassTensor.FromVolumes(volumes, Bounds, out MassCenter);
        }
    }

    [Serializable]
    public sealed class VehiclePart
    {
        [SerializeField] int id;
        [SerializeField] PartKind kind;
        [SerializeField] string ldrawId;
        [SerializeField] DriveClass axleVariant;
        [SerializeField] Vector3 position;
        [SerializeField] Quaternion rotation;
        [SerializeField] WheelRole role;
        [SerializeField] bool controlRoot;
        [SerializeField] PartPaint paint;
        [SerializeField] bool hasSourceColor;
        [SerializeField] Color32 sourceColor;
        [SerializeField] bool mirrored;

        // Shared by immutable part copies. A pose edit always produces a fresh array.
        float[] jointAngles;
        internal float[] JointAngles => jointAngles;
        internal float Angle(int index) => jointAngles != null && index < jointAngles.Length ? jointAngles[index] : 0;
        internal VehiclePart WithAngles(float[] angles)
        {
            var copy = (VehiclePart)MemberwiseClone();
            copy.jointAngles = angles;
            return copy;
        }

        public int Id => id;
        [SerializeField] string editorGroup;
        internal string GroupId => string.IsNullOrEmpty(editorGroup) ? null : editorGroup;
        internal VehiclePart WithGroup(string group)
        {
            var copy = (VehiclePart)MemberwiseClone();
            copy.editorGroup = group;
            return copy;
        }
        public PartKind Kind
        {
            get
            {
                PartKind baseKind = kind;
                if (!string.IsNullOrEmpty(ldrawId))
                {
                    PartSpec[] specs = PartSpec.Catalog;
                    if (((uint)kind >= (uint)specs.Length || specs[(int)kind].AxleBaseKind.HasValue ||
                         specs[(int)kind].LDrawId != ldrawId) &&
                        !PartSpec.TryFindLDraw(ldrawId, out baseKind))
                        throw new InvalidOperationException($"Unknown LDraw part {ldrawId}");
                }
                if (axleVariant == DriveClass.Passive) return baseKind;
                return PartSpec.TryFindAxleVariant(baseKind, axleVariant, out PartKind variant) ? variant :
                    throw new InvalidOperationException($"Unknown axle variant {axleVariant} for {ldrawId ?? kind.ToString()}");
            }
        }
        public Vector3 Position => position;
        public Quaternion Rotation => rotation;
        public WheelRole Role => role;
        internal bool IsControlRoot => controlRoot;
        public PartPaint Paint => paint;
        public Color32? SourceColor => hasSourceColor ? sourceColor : null;
        internal bool Mirrored => mirrored;
        public PartSpec Spec => PartSpec.Catalog[(int)Kind];
        public bool IsWheel => Spec.Shape == PartShape.Tire;
        public float Mass => Spec.Mass;
        internal Vector3 MassCenter => WorldPoint(Spec.MassCenter);
        internal MassTensor UnitInertia => mirrored ? Spec.UnitInertia.ReflectX() : Spec.UnitInertia;
        public Bounds Bounds => WorldVolume(Spec.Bounds);

        public VehiclePart(int id, PartKind kind, Vector3 position, Quaternion rotation, WheelRole role,
            PartPaint paint = PartPaint.Catalog, Color32? importedColor = null, bool mirrored = false,
            bool controlRoot = false)
        {
            this.id = id;
            PartSpec spec = PartSpec.Catalog[(int)kind];
            this.kind = spec.AxleBaseKind ?? kind;
            ldrawId = spec.Imported?.id;
            axleVariant = spec.AxleBaseKind.HasValue ? spec.AxleTuning.Class : DriveClass.Passive;
            this.position = position;
            this.rotation = rotation;
            this.role = IsWheel ? role : WheelRole.Free;
            this.paint = paint;
            hasSourceColor = importedColor.HasValue;
            sourceColor = importedColor.GetValueOrDefault();
            this.mirrored = mirrored;
            this.controlRoot = controlRoot;
        }

        internal static Vector3 ReflectX(Vector3 value) => new(-value.x, value.y, value.z);
        internal static Quaternion ReflectRotation(Quaternion value) => new(value.x, -value.y, -value.z, value.w);
        internal Vector3 LocalVector(Vector3 value) => mirrored ? ReflectX(value) : value;
        internal Vector3 WorldPoint(Vector3 value) => position + rotation * LocalVector(value);

        internal VehiclePart Reflected(int newId, float planeX) =>
            new(newId, Kind, ReflectX(position) + Vector3.right * (2 * planeX),
                ReflectRotation(rotation), role, paint, SourceColor, !mirrored) { jointAngles = jointAngles, editorGroup = editorGroup };

        // Compose child-to-parent hinge turns in the part's bind frame.
        internal Pose SegmentPose(int index)
        {
            var rig = Spec.Articulation;
            var segment = rig.segments[index];
            var pose = new Pose(segment.position, segment.Orientation);
            for (int k = index; k > 0; k = rig.segments[k].parent)
            {
                if (Angle(k) == 0) continue;
                var joint = rig.segments[k];
                Quaternion turn = Quaternion.AngleAxis(Angle(k), joint.axis);
                pose.position = joint.pivot + turn * (pose.position - joint.pivot);
                pose.rotation = turn * pose.rotation;
            }
            return pose;
        }

        internal int WorkshopVolumeCount => Spec.SwingDoor
            ? Spec.DoorLeaf.Length + Spec.DoorBarrel.Length : Spec.Volumes.Count;

        internal Bounds WorkshopBounds
        {
            get
            {
                if (jointAngles == null || Spec.Turntable) return Bounds;
                Bounds bounds = WorkshopVolume(0);
                for (int i = 1; i < WorkshopVolumeCount; i++) bounds.Encapsulate(WorkshopVolume(i));
                return bounds;
            }
        }

        internal Bounds WorkshopVolume(int index)
        {
            if (Spec.SwingDoor && index >= Spec.DoorLeaf.Length)
                return WorldVolume(Spec.DoorBarrel[index - Spec.DoorLeaf.Length]);
            Bounds volume = Spec.SwingDoor ? Spec.DoorLeaf[index] : Spec.Volumes[index];
            if (jointAngles == null || Spec.Turntable) return WorldVolume(volume);
            Pose pose;
            if (Spec.Articulation != null)
            {
                volume = Spec.Articulation.segments[index].mesh.bounds.Bounds;
                pose = SegmentPose(index);
            }
            else
            {
                Vector3 pivot = Spec.Mounts[0].Position;
                Quaternion turn = Quaternion.AngleAxis(Angle(0), Vector3.up);
                pose = new Pose(pivot - turn * pivot, turn);
            }
            return OrientedBounds(WorldPoint(pose.position + pose.rotation * volume.center), volume.size,
                rotation * (mirrored ? ReflectRotation(pose.rotation) : pose.rotation));
        }

        public Bounds WorldVolume(Bounds volume) => OrientedBounds(WorldPoint(volume.center), volume.size, rotation);

        static Bounds OrientedBounds(Vector3 center, Vector3 size, Quaternion rotation)
        {
            Vector3 x = rotation * Vector3.right * size.x;
            Vector3 y = rotation * Vector3.up * size.y;
            Vector3 z = rotation * Vector3.forward * size.z;
            return new Bounds(center,
                new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                    Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                    Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)));
        }

        internal Mount LocalMount(int index)
        {
            Mount mount = Spec.Mounts[index];
            if (Spec.Turntable && mount.Kind == MountKind.Stud && Angle(0) != 0)
            {
                var joint = Spec.RotaryJoint;
                Quaternion turn = Quaternion.AngleAxis(Angle(0), joint.axis);
                mount = new Mount(joint.pivot + turn * (mount.Position - joint.pivot), turn * mount.Normal,
                    mount.Kind, mount.Key, turn * mount.Guide, mount.Legacy);
            }
            return new Mount(LocalVector(mount.Position), LocalVector(mount.Normal), mount.Kind, mount.Key,
                LocalVector(mount.Guide), mount.Legacy);
        }

        public Mount WorldMount(int index)
        {
            Mount mount = LocalMount(index);
            return new Mount(position + rotation * mount.Position, rotation * mount.Normal, mount.Kind, mount.Key,
                rotation * mount.Guide, mount.Legacy);
        }

        internal VehiclePart WithId(int value) =>
            new(value, Kind, position, rotation, role, paint, SourceColor, mirrored, controlRoot) { jointAngles = jointAngles, editorGroup = editorGroup };
        public VehiclePart At(Vector3 point, Quaternion orientation) =>
            new(id, Kind, point, orientation, role, paint, SourceColor, mirrored, controlRoot) { jointAngles = jointAngles, editorGroup = editorGroup };
        public VehiclePart WithRole(WheelRole value) =>
            new(id, Kind, position, rotation, value, paint, SourceColor, mirrored, controlRoot) { jointAngles = jointAngles, editorGroup = editorGroup };
        public VehiclePart WithPaint(PartPaint value, Color32? custom = null) =>
            new(id, Kind, position, rotation, role, value, custom, mirrored, controlRoot) { jointAngles = jointAngles, editorGroup = editorGroup };

        internal VehiclePart Repaint(PartPaint? preset, Color32? custom, bool? transparent)
        {
            if (preset == PartPaint.Catalog) return WithPaint(PartPaint.Catalog);
            Color32 current = WorkshopPalette.Plastic(this);
            VehiclePart target = preset.HasValue ? WithPaint(preset.Value) : this;
            Color32 color = custom ?? (Color32)WorkshopPalette.Plastic(target);
            byte opacity = transparent switch
            {
                false => 255,
                true when current.a == 255 => 128,
                _ => current.a
            };
            if (!custom.HasValue && opacity == color.a) return target;
            color.a = opacity;
            return WithPaint(preset ?? PartPaint.Catalog, color);
        }
    }

    [Serializable]
    public struct PartConnection
    {
        public int PartA, MountA, PartB, MountB;

        public PartConnection(int partA, int mountA, int partB, int mountB)
        {
            PartA = partA;
            MountA = mountA;
            PartB = partB;
            MountB = mountB;
        }

        public bool Touches(int id) => PartA == id || PartB == id;
    }

    [Serializable]
    public sealed class VehicleAssembly
    {
        const float Tolerance = .002f;
        static readonly Quaternion[] Orientations = MakeOrientations();

        [SerializeField] List<VehiclePart> parts = new();
        [SerializeField] List<PartConnection> connections = new();
        [SerializeField] int nextId = 1;

        public IReadOnlyList<VehiclePart> Parts => parts;
        public IReadOnlyList<PartConnection> Connections => connections;
        public float Mass => parts.Sum(part => part.Mass);
        public Vector3 CenterOfMass => parts.Count == 0 ? Vector3.zero :
            parts.Aggregate(Vector3.zero, (sum, p) => sum + p.MassCenter * p.Mass) / Mass;

        internal static VehicleAssembly Restore(List<VehiclePart> parts, List<PartConnection> connections)
        {
            var index = parts.ToDictionary(part => part.Id);
            foreach (PartConnection link in connections)
                if (!SavedJointFits(index[link.PartA].WorldMount(link.MountA), index[link.PartB].WorldMount(link.MountB)))
                    throw new System.IO.InvalidDataException("Сохранённые точки соединения больше не совпадают.");
            if (!Connected(parts, connections))
                throw new System.IO.InvalidDataException("Детали должны образовывать одну сборку с совместимыми креплениями.");
            return new VehicleAssembly
            {
                parts = parts, connections = connections, nextId = parts.Max(part => part.Id) + 1
            };
        }

        internal static VehicleAssembly FromPlacedParts(List<VehiclePart> parts) =>
            Restore(parts, FindPlacedConnections(parts));

        internal static VehicleAssembly[] ConnectedAssemblies(List<VehiclePart> parts)
        {
            var links = FindPlacedConnections(parts);
            var indices = new Dictionary<int, int>(parts.Count);
            var parents = new int[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                indices.Add(parts[i].Id, i);
                parents[i] = i;
            }
            foreach (PartConnection link in links)
                parents[Root(indices[link.PartB])] = Root(indices[link.PartA]);

            var groups = new Dictionary<int, (List<VehiclePart> Parts, List<PartConnection> Links)>();
            for (int i = 0; i < parts.Count; i++)
            {
                int root = Root(i);
                if (!groups.TryGetValue(root, out var group))
                    groups.Add(root, group = (new List<VehiclePart>(), new List<PartConnection>()));
                group.Parts.Add(parts[i]);
            }
            foreach (PartConnection link in links)
                groups[Root(indices[link.PartA])].Links.Add(link);
            return groups.Values.Select(group => Restore(group.Parts, group.Links)).ToArray();

            int Root(int index)
            {
                while (index != parents[index])
                {
                    parents[index] = parents[parents[index]];
                    index = parents[index];
                }
                return index;
            }
        }

        internal static List<PartConnection> FindPlacedConnections(List<VehiclePart> parts)
        {
            // Sweep along X while preserving file order and instance IDs.
            float margin = PartSpec.PinReach * 2 + Tolerance * 4;
            var ordered = parts.Select(part => (Part: part, Bounds: part.Bounds, Mounts: WorldMounts(part)))
                .OrderBy(item => item.Bounds.min.x).ToArray();
            var links = new List<PartConnection>();
            for (int i = 0; i < ordered.Length; i++)
            for (int j = i + 1; j < ordered.Length &&
                 ordered[j].Bounds.min.x <= ordered[i].Bounds.max.x + margin; j++)
            {
                var a = ordered[i];
                var b = ordered[j];
                if (a.Bounds.max.y + margin < b.Bounds.min.y || b.Bounds.max.y + margin < a.Bounds.min.y ||
                    a.Bounds.max.z + margin < b.Bounds.min.z || b.Bounds.max.z + margin < a.Bounds.min.z)
                    continue;
                Bounds broad = a.Bounds;
                broad.Expand(margin);
                if (broad.Intersects(b.Bounds)) AppendConnections(a.Part, a.Mounts, b.Part, b.Mounts, links, placed: true);
            }
            return links;
        }

        public VehiclePart Find(int id)
        {
            foreach (VehiclePart part in parts)
                if (part.Id == id) return part;
            return null;
        }
        public VehiclePart AxleFor(int wheelId) => AxleFor(wheelId, out _);

        internal VehiclePart AxleFor(int wheelId, out Mount pin)
        {
            foreach (PartConnection connection in connections)
            {
                if (!connection.Touches(wheelId)) continue;
                bool wheelIsA = connection.PartA == wheelId;
                VehiclePart linked = Find(wheelIsA ? connection.PartB : connection.PartA);
                if (linked?.Spec.Shape != PartShape.Axle) continue;
                pin = linked.WorldMount(wheelIsA ? connection.MountB : connection.MountA);
                return linked;
            }
            pin = default;
            return null;
        }
        // Project each pin onto its axle line through the holder's sagittal plane.
        // Two pairs of pins on one molded base can occupy different longitudinal stations.
        internal static float AxleStation(VehiclePart holder, Mount pin) =>
            pin.Position.z - pin.Normal.z * Vector3.Dot(pin.Position - holder.Position, pin.Normal);

        internal WheelRole ResolveWheelRole(VehiclePart wheel)
        {
            VehiclePart axle = AxleFor(wheel.Id, out Mount pin);
            if (axle == null) return WheelRole.Free;
            AxleProfile profile = axle.Spec.AxleTuning;
            WheelRole driven = profile.Torque > 0 ? WheelRole.Driven : WheelRole.Free;
            WheelRole steering = profile.SteeringDegrees > 0 ? WheelRole.Steering : WheelRole.Free;
            WheelRole available = steering == WheelRole.Free ? driven : steering | WheelRole.InvertedSteering | driven;
            if (wheel.Role != WheelRole.Automatic) return wheel.Role & available;

            float station = AxleStation(axle, pin);
            float front = station, rear = front;
            foreach (VehiclePart other in parts)
            {
                if (!other.IsWheel || other.Id == wheel.Id) continue;
                VehiclePart otherAxle = AxleFor(other.Id, out Mount otherPin);
                if (otherAxle == null) continue;
                float otherStation = AxleStation(otherAxle, otherPin);
                if (otherAxle.Id == axle.Id && Mathf.Abs(otherStation - station) <= Tolerance &&
                    other.Role != WheelRole.Automatic) return other.Role & available;
                front = Mathf.Max(front, otherStation);
                rear = Mathf.Min(rear, otherStation);
            }
            if (front - rear <= Tolerance) return steering | driven;
            bool atFront = front - station <= Tolerance;
            if (axle.Spec.AxleBaseKind.HasValue)
                return driven | (atFront ? steering : WheelRole.Free);
            return atFront ? steering : driven;
        }

        public VehiclePart NewPart(PartKind kind, WheelRole role = WheelRole.Automatic, PartPaint paint = PartPaint.Catalog,
            Color32? importedColor = null) => new(nextId, kind, Vector3.zero, Quaternion.identity, role, paint, importedColor);

        public VehicleAssembly Copy() => new()
        {
            parts = new List<VehiclePart>(parts),
            connections = new List<PartConnection>(connections),
            nextId = nextId
        };

        public static VehicleAssembly Starter() => VehicleLibrary.Starter().Open();

        public IEnumerable<VehiclePart> SnapsAt(VehiclePart held, int turn, int targetId, int mountIndex, Mount destination,
            bool flipped = false, VehicleAssembly sourceGroup = null)
        {
            if (destination.Legacy || IsOccupied(targetId, mountIndex))
                yield break;

            Quaternion preferred = held.Rotation;
            // Keep bricks upright on the work surface. A side-facing stud tips the brick
            // so that its underside becomes the mating face.
            if (!held.IsWheel && Mathf.Abs(destination.Normal.y) < .5f && destination.Kind == MountKind.Stud)
                preferred = Quaternion.FromToRotation(preferred * Vector3.up, destination.Normal) * preferred;
            if (held.IsWheel)
            {
                Vector3 axle = preferred * Vector3.right;
                Vector3 aligned = Vector3.Dot(axle, destination.Normal) < 0 ? -destination.Normal : destination.Normal;
                preferred = Quaternion.FromToRotation(axle, aligned) * preferred;
            }
            if (flipped) preferred *= Quaternion.AngleAxis(180, Vector3.right);
            preferred = Quaternion.AngleAxis(turn * 90, destination.Normal) * preferred;

            if (destination.HasPivot)
            {
                // Align both frames directly, including mounts on an already tilted panel.
                Quaternion frame = Quaternion.LookRotation(-destination.Normal, destination.Guide);
                for (int i = 0; i < held.Spec.Mounts.Count; i++)
                {
                    if (sourceGroup != null && sourceGroup.IsOccupied(held.Id, i)) continue;
                    Mount source = held.LocalMount(i);
                    if (source.Legacy || !source.Accepts(destination)) continue;
                    Quaternion aligned = frame * Quaternion.Inverse(Quaternion.LookRotation(source.Normal, source.Guide));
                    if (destination.IsClip)
                    {
                        Quaternion reverse = Quaternion.AngleAxis(180, destination.Normal) * aligned;
                        if (Quaternion.Angle(reverse, preferred) < Quaternion.Angle(aligned, preferred))
                            (aligned, reverse) = (reverse, aligned);
                        yield return held.At(destination.Position - aligned * source.Position, aligned);
                        aligned = reverse;
                    }
                    yield return held.At(destination.Position - aligned * source.Position, aligned);
                }
                yield break;
            }

            foreach (Quaternion rotation in Orientations.OrderBy(q => Quaternion.Angle(q, preferred)))
            {
                if (held.IsWheel && Mathf.Abs((rotation * Vector3.right).y) > .01f)
                    continue;
                if (held.Spec.Shape == PartShape.Axle && Mathf.Abs((rotation * Vector3.right).y) > .01f)
                    continue;
                bool found = false;
                PartSpec spec = held.Spec;
                for (int i = 0; i < spec.Mounts.Count; i++)
                {
                    if (sourceGroup != null && sourceGroup.IsOccupied(held.Id, i)) continue;
                    Mount source = held.LocalMount(i);
                    if (source.Legacy || !source.Accepts(destination) || !source.Faces(destination, rotation) ||
                        (spec.OpenSpokes && source.Kind == MountKind.WheelHub &&
                            Vector3.Dot(source.Normal, held.LocalVector(Vector3.right)) <= .99f)) continue;
                    found = true;
                    yield return held.At(destination.Position - rotation * source.Position, rotation);
                }
                if (found) yield break;
            }
        }

        public bool CanPlace(VehiclePart part) => CanPlace(part, null);

        // Geometry edits replace the lists. Paint and wheel roles do not move mounts.
        sealed class PlacementIndex
        {
            public readonly List<PartConnection> Links;
            public readonly HashSet<(int, int)> Occupied = new();
            public readonly Bounds[] Boxes;
            public readonly Mount[][] Mounts;
            public readonly bool ConnectedBase;
            public readonly List<PartConnection> Added = new();
            public readonly HashSet<int> Used = new();

            public PlacementIndex(List<VehiclePart> parts, List<PartConnection> links)
            {
                Links = links;
                ConnectedBase = Connected(parts, links);
                foreach (PartConnection link in links)
                {
                    Occupied.Add((link.PartA, link.MountA));
                    Occupied.Add((link.PartB, link.MountB));
                }
                Boxes = new Bounds[parts.Count];
                Mounts = new Mount[parts.Count][];
                for (int i = 0; i < parts.Count; i++) Boxes[i] = parts[i].WorkshopBounds;
            }
        }

        [NonSerialized] PlacementIndex placement;
        PlacementIndex Placement => placement?.Links == connections ? placement :
            placement = new PlacementIndex(parts, connections);

        internal bool CanPlace(VehiclePart pivot, VehicleAssembly group, float? mirrorX = null)
        {
            if (pivot == null) return false;
            if (group != null || mirrorX.HasValue || parts.Count == 0 || !Placement.ConnectedBase)
                return TryPlacement(pivot, group, out _, out _, mirrorX);

            // A single new vertex extends an already connected graph iff it makes at least
            // one valid link. Existing wheels already have their one permitted connection.
            PlacementIndex index = Placement;
            if (Find(pivot.Id) != null || !Fits(pivot, parts, index.Boxes)) return false;
            index.Added.Clear();
            index.Used.Clear();
            Mount[] sources = null;
            Bounds target = pivot.Bounds;
            for (int i = 0; i < parts.Count; i++)
            {
                Bounds broad = index.Boxes[i];
                broad.Expand(PartSpec.PinReach * 2 + Tolerance * 4);
                if (!broad.Intersects(target)) continue;
                int before = index.Added.Count;
                VehiclePart part = parts[i];
                AppendConnections(part, index.Mounts[i] ??= WorldMounts(part), pivot,
                    sources ??= WorldMounts(pivot), index.Added);
                if (index.Added.Count != before && part.IsWheel) return false;
                int lastMount = -1;
                for (int j = before; j < index.Added.Count; j++)
                {
                    PartConnection link = index.Added[j];
                    // AppendConnections emits the existing mount indices in ascending order.
                    if (link.MountA == lastMount || index.Occupied.Contains((part.Id, link.MountA)) ||
                        !index.Used.Add(link.MountB)) return false;
                    lastMount = link.MountA;
                }
            }
            return pivot.IsWheel ? index.Added.Count == 1 : index.Added.Count > 0;
        }

        public bool Place(VehiclePart part) => Place(part, null);

        internal bool Place(VehiclePart pivot, VehicleAssembly group, float? mirrorX = null)
        {
            if (!TryPlacement(pivot, group, out var nextParts, out var nextLinks, mirrorX))
                return false;
            parts = nextParts;
            connections = nextLinks;
            nextId = Mathf.Max(group?.nextId ?? nextId, parts.Max(part => part.Id) + 1);
            return true;
        }

        bool TryPlacement(VehiclePart pivot, VehicleAssembly group, out List<VehiclePart> nextParts,
            out List<PartConnection> nextLinks, float? mirrorX = null)
        {
            nextParts = null;
            nextLinks = null;
            if (pivot == null)
                return false;
            var moved = group == null ? new List<VehiclePart> { pivot } : group.PartsAt(pivot).ToList();
            if (moved.Any(part => Find(part.Id) != null || !Fits(part, parts)))
                return false;

            nextParts = new List<VehiclePart>(parts);
            nextParts.AddRange(moved);
            nextLinks = new List<PartConnection>(connections);
            if (group != null)
                nextLinks.AddRange(group.connections);
            foreach (VehiclePart part in moved) AppendConnections(parts, part, nextLinks);
            if (mirrorX.HasValue)
            {
                int id = Mathf.Max(nextId, group?.nextId ?? pivot.Id + 1);
                var groups = new Dictionary<string, string>();
                foreach (VehiclePart part in moved)
                {
                    if (OnMirrorPlane(part, mirrorX.Value)) continue;
                    VehiclePart reflected = part.Reflected(id++, mirrorX.Value).WithGroup(FreshGroup(part, groups));
                    if (!Fits(reflected, nextParts)) return false;
                    AppendConnections(nextParts, reflected, nextLinks);
                    nextParts.Add(reflected);
                }
            }
            return Connected(nextParts, nextLinks);
        }

        internal static bool OnMirrorPlane(VehiclePart part, float planeX) =>
            Mathf.Abs(part.Bounds.center.x - planeX) < Tolerance;

        internal IEnumerable<VehiclePart> PartsAt(VehiclePart pivot)
        {
            VehiclePart original = Find(pivot.Id);
            Quaternion delta = pivot.Rotation * Quaternion.Inverse(original.Rotation);
            foreach (VehiclePart part in parts)
                yield return part.Id == pivot.Id ? pivot :
                    part.At(pivot.Position + delta * (part.Position - original.Position), delta * part.Rotation);
        }

        internal VehicleAssembly Detach(int id)
        {
            if (Find(id) == null)
                return null;

            // Keep any part that still has a path to the base after cutting the selected part's links.
            var stationary = new HashSet<int>();
            if (parts[0].Id != id)
            {
                var neighbors = connections.Where(link => !link.Touches(id))
                    .SelectMany(link => new[] { (From: link.PartA, To: link.PartB), (From: link.PartB, To: link.PartA) })
                    .ToLookup(link => link.From, link => link.To);
                var pending = new Queue<int>();
                stationary.Add(parts[0].Id);
                pending.Enqueue(parts[0].Id);
                while (pending.TryDequeue(out int part))
                foreach (int neighbor in neighbors[part])
                    if (stationary.Add(neighbor))
                        pending.Enqueue(neighbor);
            }

            var group = new VehicleAssembly
            {
                parts = parts.Where(part => !stationary.Contains(part.Id)).ToList(),
                connections = connections.Where(link => !stationary.Contains(link.PartA) &&
                    !stationary.Contains(link.PartB)).ToList(),
                nextId = nextId
            };
            parts = parts.Where(part => stationary.Contains(part.Id)).ToList();
            connections = connections.Where(link => stationary.Contains(link.PartA) && stationary.Contains(link.PartB)).ToList();
            return group;
        }

        public bool Remove(int id) => Detach(id) != null;

        static string FreshGroup(VehiclePart part, Dictionary<string, string> groups)
        {
            if (part.GroupId == null) return null;
            if (!groups.TryGetValue(part.GroupId, out string key))
                groups.Add(part.GroupId, key = Guid.NewGuid().ToString("N"));
            return key;
        }

        internal void AssignGroup(HashSet<int> ids, string key)
        {
            for (int i = 0; i < parts.Count; i++)
                if (ids == null || ids.Contains(parts[i].Id)) parts[i] = parts[i].WithGroup(key);
        }

        internal VehicleAssembly CopyConnectedSelection(VehicleAssembly group)
        {
            if (!Connected(group.parts, group.connections)) return null;
            var copy = new VehicleAssembly { nextId = nextId };
            var ids = new Dictionary<int, int>();
            var groups = new Dictionary<string, string>();
            foreach (VehiclePart part in group.parts)
            {
                ids.Add(part.Id, copy.nextId);
                copy.parts.Add(part.WithId(copy.nextId++).WithGroup(FreshGroup(part, groups)));
            }
            foreach (PartConnection link in group.connections)
                copy.connections.Add(new PartConnection(ids[link.PartA], link.MountA, ids[link.PartB], link.MountB));
            return copy;
        }

        internal bool TrySplitSelection(IReadOnlyCollection<int> selection, out VehicleAssembly remaining,
            out VehicleAssembly group)
        {
            var ids = new HashSet<int>(selection);
            remaining = new VehicleAssembly { nextId = nextId };
            group = new VehicleAssembly { nextId = nextId };
            foreach (VehiclePart part in parts)
                (ids.Contains(part.Id) ? group : remaining).parts.Add(part);
            foreach (PartConnection link in connections)
            {
                bool selectedA = ids.Contains(link.PartA);
                bool selectedB = ids.Contains(link.PartB);
                if (selectedA == selectedB)
                    (selectedA ? group : remaining).connections.Add(link);
            }
            return group.parts.Count == ids.Count && group.parts.Count != 0 &&
                Connected(remaining.parts, remaining.connections);
        }

        public bool Rotate(int id)
        {
            VehiclePart part = Find(id);
            if (part == null || part.IsWheel)
                return false;

            VehicleAssembly remaining = Copy();
            VehicleAssembly group = remaining.Detach(id);
            var anchors = connections.Where(link => link.Touches(id) &&
                remaining.Find(link.PartA == id ? link.PartB : link.PartA) != null);
            foreach (PartConnection link in anchors)
            {
                int mountIndex = link.PartA == id ? link.MountA : link.MountB;
                Mount mount = part.WorldMount(mountIndex);
                Quaternion rotation = Quaternion.AngleAxis(90, -mount.Normal) * part.Rotation;
                Vector3 point = mount.Position - rotation * part.LocalMount(mountIndex).Position;
                if (TryRotateGroup(remaining, group, part.At(point, rotation)))
                    return true;
            }
            return TryRotateGroup(remaining, group,
                part.At(part.Position, Quaternion.AngleAxis(90, Vector3.up) * part.Rotation));
        }

        public bool Flip(int id)
        {
            VehiclePart part = Find(id);
            if (part == null || part.IsWheel) return false;
            VehicleAssembly remaining = Copy();
            VehicleAssembly group = remaining.Detach(id);
            Quaternion flipped = part.Rotation * Quaternion.AngleAxis(180, Vector3.right);
            foreach (PartConnection link in connections.Where(link => link.Touches(id)))
            {
                bool first = link.PartA == id;
                VehiclePart neighbor = remaining.Find(first ? link.PartB : link.PartA);
                if (neighbor == null) continue;
                Mount anchor = neighbor.WorldMount(first ? link.MountB : link.MountA);
                foreach (Mount source in Enumerable.Range(0, part.Spec.Mounts.Count).Select(part.LocalMount))
                {
                    if (source.Legacy || anchor.Legacy || !source.Accepts(anchor) || !source.Faces(anchor, flipped))
                        continue;
                    if (TryRotateGroup(remaining, group, part.At(anchor.Position - flipped * source.Position, flipped)))
                        return true;
                }
            }
            return TryRotateGroup(remaining, group, part.At(part.Position, flipped));
        }

        public void SetRole(int id, WheelRole role)
        {
            int index = parts.FindIndex(part => part.Id == id && part.IsWheel);
            if (index >= 0)
                parts[index] = parts[index].WithRole(role);
        }

        internal void ApplyPose(Dictionary<int, VehiclePart> changed)
        {
            for (int i = 0; i < parts.Count; i++)
                if (changed.TryGetValue(parts[i].Id, out var updated)) parts[i] = updated;
            placement = null;
        }

        public void SetPaint(int id, PartPaint paint, Color32? custom = null)
        {
            int index = parts.FindIndex(part => part.Id == id);
            if (index >= 0)
                parts[index] = parts[index].WithPaint(paint, custom);
        }

        bool TryRotateGroup(VehicleAssembly remaining, VehicleAssembly group, VehiclePart pivot)
        {
            if (!remaining.TryPlacement(pivot, group, out var moved, out var links))
                return false;
            parts = moved;
            connections = links;
            return true;
        }

        internal bool IsOccupied(int id, int mount) => Placement.Occupied.Contains((id, mount));

        internal static bool Fits(VehiclePart candidate, List<VehiclePart> parts, Bounds[] boxes = null)
        {
            if ((candidate.IsWheel || candidate.Spec.Shape == PartShape.Axle) &&
                Mathf.Abs((candidate.Rotation * Vector3.right).y) > .01f)
                return false;
            Bounds broad = candidate.WorkshopBounds;
            Bounds studs = broad;
            studs.Expand(PartSpec.StudHeight * 2 + Tolerance);
            broad.Expand(-Tolerance * 2);
            for (int i = 0; i < parts.Count; i++)
            {
                VehiclePart part = parts[i];
                if (part.Id == candidate.Id)
                    continue;
                Bounds other = boxes == null ? part.WorkshopBounds : boxes[i];
                if (!studs.Intersects(other)) continue;
                if (broad.Intersects(other) && !InsertsIntoFrame(candidate, part))
                {
                    for (int j = 0; j < candidate.WorkshopVolumeCount; j++)
                    {
                        Bounds bounds = candidate.WorkshopVolume(j);
                        bounds.Expand(-Tolerance * 2);
                        for (int k = 0; k < part.WorkshopVolumeCount; k++)
                            if (bounds.Intersects(part.WorkshopVolume(k))) return false;
                    }
                }
                if (SideStudsIntersect(candidate, part) || SideStudsIntersect(part, candidate))
                    return false;
            }
            return true;
        }

        static bool InsertsIntoFrame(VehiclePart a, VehiclePart b)
        {
            // LDCad's keyed inserts describe the pose inside a groove. A simplified
            // box collider can cover both sides of that groove, including the insert.
            if (a.Spec.Imported == null || b.Spec.Imported == null)
                return false;
            for (int i = 0; i < a.Spec.Mounts.Count; i++)
            {
                Mount mount = a.WorldMount(i);
                if (mount.Guide == Vector3.zero && mount.Key?.StartsWith("fingers:", StringComparison.Ordinal) != true)
                    continue;
                for (int j = 0; j < b.Spec.Mounts.Count; j++)
                    if (Mates(mount, b.WorldMount(j)))
                        return true;
            }
            return false;
        }

        static bool SideStudsIntersect(VehiclePart bracket, VehiclePart other)
        {
            if (bracket.Spec.Shape != PartShape.Bracket && bracket.Spec.Imported == null)
                return false;
            Bounds broad = bracket.Bounds;
            broad.Expand(PartSpec.StudHeight * 2);
            if (!broad.Intersects(other.Bounds))
                return false;

            for (int i = 0; i < bracket.Spec.Mounts.Count; i++)
            {
                Mount local = bracket.Spec.Mounts[i];
                if (local.Kind != MountKind.Stud || Mathf.Abs(local.Normal.y) > .5f)
                    continue;
                Mount stud = bracket.WorldMount(i);
                if (Enumerable.Range(0, other.Spec.Mounts.Count).Any(j => Mates(stud, other.WorldMount(j))))
                    continue;

                float radius = PartSpec.StudDiameter / 2 - Tolerance;
                Vector3 center = stud.Position + stud.Normal * (PartSpec.StudHeight / 2);
                Vector3 axis = new(Mathf.Abs(stud.Normal.x), Mathf.Abs(stud.Normal.y), Mathf.Abs(stud.Normal.z));
                var studBounds = new Bounds(center, 2 * radius * (Vector3.one - axis) +
                    (PartSpec.StudHeight - 2 * Tolerance) * axis);
                foreach (Bounds volume in other.Spec.Volumes)
                {
                    Bounds body = other.WorldVolume(volume);
                    Vector3 radial = Vector3.ProjectOnPlane(body.ClosestPoint(center) - center, stud.Normal);
                    if (studBounds.Intersects(body) && radial.sqrMagnitude < radius * radius)
                        return true;
                }
            }
            return false;
        }

        // The mating normals describe the initial snap. An articulated pair keeps
        // its pivot and hinge axis aligned after leaving that starting orientation.
        static bool SavedJointFits(Mount a, Mount b) => Mates(a, b) ||
            (a.HasPivot && a.Accepts(b) && (a.Position - b.Position).sqrMagnitude < Tolerance * Tolerance &&
             Mathf.Abs(Vector3.Dot(a.Guide, b.Guide)) > .999f);

        static bool Mates(Mount first, Mount second) =>
            first.Accepts(second) && first.Faces(second, Quaternion.identity) &&
            (first.Position - second.Position).sqrMagnitude < Tolerance * Tolerance;

        static Mount[] WorldMounts(VehiclePart part)
        {
            var mounts = new Mount[part.Spec.Mounts.Count];
            for (int i = 0; i < mounts.Length; i++) mounts[i] = part.WorldMount(i);
            return mounts;
        }

        static void AppendConnections(VehiclePart a, Mount[] first, VehiclePart b, Mount[] second,
            List<PartConnection> links, bool placed = false)
        {
            if (a.IsWheel && b.IsWheel) return;
            for (int i = 0; i < first.Length; i++)
            {
                if (first[i].Legacy) continue;
                for (int j = 0; j < second.Length; j++)
                    if (!second[j].Legacy && (placed ? SavedJointFits(first[i], second[j]) : Mates(first[i], second[j])))
                        links.Add(new PartConnection(a.Id, i, b.Id, j));
            }
        }

        internal void PreviewConnections(VehiclePart pivot, VehicleAssembly group, List<PartConnection> result)
        {
            result.Clear();
            if (group == null) AppendConnections(parts, pivot, result);
            else foreach (var member in group.PartsAt(pivot)) AppendConnections(parts, member, result);
        }

        static void AppendConnections(List<VehiclePart> existing, VehiclePart candidate, List<PartConnection> links)
        {
            Bounds target = candidate.Bounds;
            Mount[] sources = null;
            foreach (VehiclePart part in existing)
            {
                Bounds broad = part.Bounds;
                broad.Expand(PartSpec.PinReach * 2 + Tolerance * 4);
                if (broad.Intersects(target))
                    AppendConnections(part, WorldMounts(part), candidate, sources ??= WorldMounts(candidate), links);
            }
        }

        static bool Connected(List<VehiclePart> parts, List<PartConnection> links)
        {
            if (parts.Count == 0)
                return true;
            if (parts.All(part => part.IsWheel))
                return false;
            var neighbors = parts.ToDictionary(p => p.Id, _ => new List<int>());
            var occupied = new HashSet<(int, int)>();
            foreach (PartConnection link in links)
            {
                if (!occupied.Add((link.PartA, link.MountA)) || !occupied.Add((link.PartB, link.MountB)))
                    return false;
                neighbors[link.PartA].Add(link.PartB);
                neighbors[link.PartB].Add(link.PartA);
            }
            if (parts.Any(p => p.IsWheel && neighbors[p.Id].Count != 1))
                return false;
            var reached = new HashSet<int> { parts[0].Id };
            var pending = new Queue<int>();
            pending.Enqueue(parts[0].Id);
            while (pending.TryDequeue(out int id))
            foreach (int neighbor in neighbors[id])
                if (reached.Add(neighbor))
                    pending.Enqueue(neighbor);
            return reached.Count == parts.Count;
        }

        static Quaternion[] MakeOrientations()
        {
            Vector3[] normals = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            return (from up in normals from forward in normals
                where Vector3.Dot(up, forward) == 0 select Quaternion.LookRotation(forward, up)).ToArray();
        }
    }
}

