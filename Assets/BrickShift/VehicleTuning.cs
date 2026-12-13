using UnityEngine;

namespace BrickShift
{
    public enum TrackSurface { Asphalt, Dirt, Sand, Glass, Plastic, Grass, WetGrass, PackedSand, Mud, Ice }

    public enum TreadKind { Slick, Street, Gravel, Offroad }
    public enum DriveClass { Passive, Light, Street, Race, Crawler, Extreme, Drift }
    public enum WheelMaterial { Rubber, HardPlastic }

    public readonly struct TireProfile
    {
        public readonly TreadKind Tread;
        public readonly WheelMaterial Material;
        public readonly float Asphalt, Dirt, Sand, Plastic, RollingLoss;
        public readonly float SlidingGrip;
        readonly float dirtRollingLoss, sandRollingLoss;

        // Estimates in the original toy scale, independent of the normalized solver mass.
        internal readonly float StiffnessNPerMm, MaxSquashMm, RelaxationMs;
        internal readonly string Casing;

        public TireProfile(TreadKind tread, float asphalt, float dirt, float sand, float plastic,
            float rollingLoss, float dirtRollingLoss, float sandRollingLoss, float slidingGrip,
            WheelMaterial material = WheelMaterial.Rubber, float stiffness = 0, float squash = 0,
            float relaxation = 0, string casing = null)
        {
            Tread = tread;
            Material = material;
            Asphalt = asphalt;
            Dirt = dirt;
            Sand = sand;
            Plastic = plastic;
            RollingLoss = rollingLoss;
            this.dirtRollingLoss = dirtRollingLoss;
            this.sandRollingLoss = sandRollingLoss;
            SlidingGrip = slidingGrip;
            StiffnessNPerMm = stiffness;
            MaxSquashMm = squash;
            RelaxationMs = relaxation;
            Casing = casing;
        }

        internal TireProfile Sized(float diameter, float width, float rim, string description = "", bool balloon = false)
        {
            if (Material == WheelMaterial.HardPlastic) return this;
            // Imported rim names use width x diameter. Only parsed during catalog construction.
            if (rim <= 0)
            {
                var match = System.Text.RegularExpressions.Regex.Match(description ?? "",
                    @"(?i)rim\s+[\d.]+\s*x\s*([\d.]+)");
                float.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out rim);
            }
            if (rim <= 0 || rim >= diameter) rim = diameter * .615f;
            float sidewall = (diameter - rim) * .5f;
            balloon |= description?.IndexOf("balloon", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                description?.IndexOf("pneumatic", System.StringComparison.OrdinalIgnoreCase) >= 0;
            var (name, modulus, travel, ms) = balloon ? ("Баллонная", .40f, .20f, 35f) :
                Tread == TreadKind.Offroad ? ("Мягкая", .54f, .16f, 28f) :
                Tread == TreadKind.Gravel || sidewall > .6f * width ? ("Толстая", .74f, .12f, 24f) :
                Tread == TreadKind.Slick || sidewall < .3f * width ? ("Плотная", 1.35f, .07f, 14f) :
                ("Дорожная", 1f, .10f, 20f);
            return new TireProfile(Tread, Asphalt, Dirt, Sand, Plastic, RollingLoss, dirtRollingLoss,
                sandRollingLoss, SlidingGrip, Material, modulus * width / sidewall, sidewall * travel, ms, name);
        }

        internal static TireProfile HardPlastic { get; } =
            new(TreadKind.Slick, .43f, .34f, .23f, .30f, .009f, .06f, .13f, .74f, WheelMaterial.HardPlastic);

        internal static TireProfile ForCatalog(string name, bool rubber, float diameterMm, float widthMm,
            TreadKind? treadOverride = null)
        {
            if (!rubber) return HardPlastic;
            string description = name.ToLowerInvariant();
            TreadKind tread = treadOverride ?? (description.Contains("off road") || description.Contains("off-road") ||
                description.Contains("tractor") || description.Contains("balloon") ? TreadKind.Offroad :
                description.Contains("slick") || description.Contains("racing") || description.Contains("smooth") ? TreadKind.Slick :
                description.Contains("offset") || description.Contains("stagger") ? TreadKind.Gravel : TreadKind.Street);
            float size = Mathf.Clamp01((diameterMm - 11) / 35);
            float width = Mathf.Clamp01((widthMm / Mathf.Max(diameterMm, 1) - .25f) * 2);
            // Effective dry grip on smooth molded ABS. These are calibration
            // estimates for toy wheels, with small differences between tread types.
            return tread switch
            {
                TreadKind.Slick => new(tread, 1.01f + .12f * width, .44f + .06f * size,
                    .28f + .06f * size, .73f + .04f * width, .012f, .046f, .12f, .60f),
                TreadKind.Offroad => new(tread, .79f + .06f * width, .79f + .14f * size,
                    .65f + .14f * size, .58f + .03f * width, .037f, .037f, .061f, .81f),
                TreadKind.Gravel => new(tread, .82f + .05f * width, .83f + .10f * size,
                    .51f + .12f * size, .62f + .03f * width, .027f, .033f, .081f, .78f),
                _ => new(tread, .85f + .10f * width, .56f + .09f * size,
                    .38f + .08f * size, .67f + .04f * width, .020f, .041f, .105f, .72f)
            };
        }

        public float Grip(TrackSurface surface) => surface switch
        {
            TrackSurface.Dirt => Dirt,
            TrackSurface.Sand => Sand,
            TrackSurface.Grass => Mathf.Lerp(Sand, Dirt, .65f) * .9f,
            // Estimated toy-scale grip. Packed grain supports a slick, while lugs
            // can still transmit shear through wet turf and loose mud.
            TrackSurface.PackedSand => Mathf.Lerp(Sand, Dirt, .72f),
            TrackSurface.WetGrass => Grip(TrackSurface.Grass) * (Material == WheelMaterial.HardPlastic
                ? .55f : Tread == TreadKind.Offroad ? .82f : Tread == TreadKind.Gravel ? .75f : .68f),
            TrackSurface.Mud => Sand * (Material == WheelMaterial.HardPlastic
                ? .52f : Tread == TreadKind.Offroad ? .82f : Tread == TreadKind.Gravel ? .69f : .60f),
            TrackSurface.Ice => Material == WheelMaterial.HardPlastic ? .045f :
                Plastic * (Tread == TreadKind.Slick ? .14f : .18f),
            // Dry, smooth glass: rubber adhesion persists even without asphalt texture.
            // Use smooth-plastic grip as a reference, not chassis-on-glass friction.
            TrackSurface.Glass => Material == WheelMaterial.HardPlastic ? .22f :
                Mathf.Lerp(Plastic, Asphalt, Tread == TreadKind.Slick ? .30f : .15f),
            TrackSurface.Plastic => Plastic,
            _ => Asphalt
        };

        internal float SlidingGripOn(TrackSurface surface)
        {
            // Water films and remoulded mud lose shear strength after breakaway.
            if (surface == TrackSurface.WetGrass) return SlidingGrip * .92f;
            if (surface == TrackSurface.Mud) return SlidingGrip * .90f;
            if (surface == TrackSurface.Ice) return SlidingGrip * .85f;
            // Fraction of the tread's peak-to-slide drop retained by this surface.
            // A deformable bed continues to resist motion after rubber breaks away.
            float drop = surface switch
            {
                TrackSurface.Glass => .55f,
                TrackSurface.Plastic => .60f,
                TrackSurface.Dirt => .45f,
                TrackSurface.PackedSand => .50f,
                TrackSurface.Grass => .70f,
                TrackSurface.Sand => Tread == TreadKind.Slick ? .40f : .55f,
                _ => 1
            };
            return 1 - (1 - SlidingGrip) * drop;
        }

        // Fallback material for chassis and loose parts, not the tire friction law.
        internal static float SurfaceFriction(TrackSurface surface) => surface switch
        {
            TrackSurface.Dirt => .85f,
            TrackSurface.Sand => .65f,
            TrackSurface.Grass => .72f,
            TrackSurface.WetGrass => .34f,
            TrackSurface.PackedSand => .78f,
            TrackSurface.Mud => .32f,
            TrackSurface.Ice => .06f,
            TrackSurface.Glass => .22f,
            TrackSurface.Plastic => .70f,
            _ => 1
        };

        internal float RollingResistance(TrackSurface surface) => surface switch
        {
            TrackSurface.Dirt => dirtRollingLoss,
            TrackSurface.PackedSand => Mathf.Lerp(dirtRollingLoss, sandRollingLoss, .28f),
            TrackSurface.WetGrass => Mathf.Lerp(dirtRollingLoss, sandRollingLoss, .60f),
            TrackSurface.Mud => sandRollingLoss * 1.15f,
            TrackSurface.Ice => RollingLoss * .65f,
            TrackSurface.Sand => sandRollingLoss,
            TrackSurface.Grass => Mathf.Lerp(dirtRollingLoss, sandRollingLoss, .45f),
            TrackSurface.Glass => RollingLoss * .75f,
            TrackSurface.Plastic => RollingLoss * .8f,
            _ => RollingLoss
        };

        internal ContactTraction TractionOn(TrackSurface surface, float squashMm) =>
            new(surface, MaxSquashMm > 0 ? .12f * MaxSquashMm + .5f * squashMm : 0);

        internal float PneumaticTrail(float radius) => radius * (Material == WheelMaterial.HardPlastic
            ? 0
            : Tread switch
            {
                TreadKind.Slick => .30f,
                TreadKind.Street => .27f,
                TreadKind.Gravel => .24f,
                _ => .22f
            });
    }

    internal readonly struct ContactTraction
    {
        readonly float initialGrip, shearDistance;
        public readonly float LateralGrip, GroundDepth;

        internal ContactTraction(TrackSurface surface, float tireComplianceMm)
        {
            // Effective displacement scales for the toy-sized contact patch.
            (float groundComplianceMm, float lateralGrip) = surface switch
            {
                TrackSurface.Glass => (.02f, 1f),
                TrackSurface.Plastic => (.10f, 1f),
                TrackSurface.Dirt => (.8f, .95f),
                TrackSurface.Grass => (1.8f, .82f),
                TrackSurface.Sand => (3.5f, .80f),
                TrackSurface.WetGrass => (1.4f, .78f),
                TrackSurface.PackedSand => (1.2f, .92f),
                TrackSurface.Mud => (4.2f, .75f),
                TrackSurface.Ice => (.02f, 1f),
                _ => (.04f, 1f)
            };
            float complianceMm = tireComplianceMm + groundComplianceMm;
            LateralGrip = lateralGrip;
            GroundDepth = surface is TrackSurface.Dirt or TrackSurface.Grass or TrackSurface.Sand
                or TrackSurface.WetGrass or TrackSurface.PackedSand or TrackSurface.Mud
                ? groundComplianceMm * PartSpec.Millimeter : 0;
            shearDistance = complianceMm * PartSpec.Millimeter;
            initialGrip = 2.5f / (2.5f + complianceMm);
        }

        internal float GripScale(float shear) => Mathf.Lerp(initialGrip, 1, shear);

        internal float Advance(float shear, float slipSpeed, float roadSpeed, float radius, float dt)
        {
            // Slip develops shear stress. Forward motion brings fresh ground under the tread.
            float buildup = slipSpeed / shearDistance;
            float renewal = roadSpeed / (.6f * radius) + 4;
            float rate = buildup + renewal;
            return Mathf.LerpUnclamped(buildup / rate, shear, Mathf.Exp(-rate * dt));
        }
    }

    public readonly struct AxleProfile
    {
        internal static readonly AxleProfile[] CatalogVariants =
        {
            new(.95f, .9f, 42, 110, 36),
            new(3.2f, 1.8f, 46, 124, 33),
            new(11f, 3f, 67, 162, 26, differentialLockTorque: 1.1f),
            new(16f, 4.1f, 22, 57, 22, differentialLockTorque: 2.4f)
        };

        internal static readonly AxleProfile Drift = new(13, 3.8f, 75, 180, 39, 5, drift: true);

        internal static string ClassName(DriveClass kind) => kind switch
        {
            DriveClass.Light => "Слабый привод",
            DriveClass.Street => "Дорожный привод",
            DriveClass.Race => "Гоночный привод",
            DriveClass.Crawler => "Тяговый привод",
            DriveClass.Drift => "Дрифт-привод",
            DriveClass.Extreme => "Экстремальный привод",
            _ => "Свободное качение"
        };

        // Torque in mN·m at the wheel side of the reduction, speed in rad/s.
        readonly float motorTorque, motorCurrentLimit;
        readonly bool extreme, drift;
        public readonly float BrakeTorque, BaseSpeed, FreeSpin, SteeringDegrees;
        // Estimated mechanical loss at rated speed, in mN·m per rad/s.
        internal float ShaftDrag => FreeSpin > 0 ? .025f * Torque / FreeSpin : 0;
        internal float FreeSpinRpm => FreeSpin * (60 / (2 * Mathf.PI));
        public float Torque => motorTorque * Mathf.Clamp01(motorCurrentLimit);
        public DriveClass Class => Torque <= 0 ? DriveClass.Passive :
            drift ? DriveClass.Drift : extreme ? DriveClass.Extreme :
            FreeSpin < 75 ? DriveClass.Crawler :
            Torque < 1.4f ? DriveClass.Light :
            BaseSpeed >= 60 && Torque >= 10 ? DriveClass.Race : DriveClass.Street;
        internal readonly float DifferentialLockTorque;
        // Full coupling at this difference between the two wheel speeds (rad/s).
        internal float LockSpeed => drift ? 6 : Class == DriveClass.Crawler ? 24 :
            extreme ? Mathf.Clamp(FreeSpin * .25f, 24, 120) : 60;
        internal float PeakPower
        {
            get
            {
                if (Torque <= 0) return 0;
                float currentToVoltageSpeed = Mathf.Lerp(FreeSpin, BaseSpeed, motorCurrentLimit);
                float peakSpeed = Mathf.Max(currentToVoltageSpeed, FreeSpin * .5f);
                return MotorTorque(1, peakSpeed) * peakSpeed;
            }
        }

        public AxleProfile(float torque, float brakeTorque, float baseSpeed, float freeSpin, float steeringDegrees,
            float differentialLockTorque = 0, float motorCurrentLimit = 1, bool extreme = false, bool drift = false)
        {
            motorTorque = torque;
            this.motorCurrentLimit = motorCurrentLimit;
            this.extreme = extreme;
            this.drift = drift;
            BrakeTorque = brakeTorque;
            BaseSpeed = baseSpeed;
            FreeSpin = freeSpin;
            SteeringDegrees = steeringDegrees;
            DifferentialLockTorque = differentialLockTorque;
        }

        internal float MotorTorque(float throttle, float shaftSpeed)
        {
            float command = Mathf.Abs(throttle);
            if (Torque <= 0 || command == 0) return 0;
            // A fixed current limit caps torque. The existing power and voltage
            // limits take over below that cap. Partial throttle lowers the
            // effective voltage and therefore the no-load speed.
            float speed = Mathf.Max(0, shaftSpeed * Mathf.Sign(throttle)) / command;
            float powerLimit = BaseSpeed / Mathf.Max(BaseSpeed, speed);
            float voltageLimit = 1 - Mathf.InverseLerp(BaseSpeed, FreeSpin, speed);
            return throttle * Mathf.Min(Torque, motorTorque * Mathf.Min(powerLimit, voltageLimit));
        }
    }
}
