using System;
using UnityEngine;

namespace BrickShift
{
    internal enum DebrisSleepMode { Native, Standard, Earlier }
    internal enum StudReleaseMode { Recovery, Progressive, Individual }

    [Serializable]
    internal sealed class GamePreferences
    {
        const string StorageKey = "BrickShift.Settings.v1";
        const int DefaultDrivingPhysicsStepIndex = 4;
        internal const float MinImpactSpeed = .01f, MaxImpactSpeed = .8f;
        internal const float MaxImpactApproach = 1.5f;
        internal const float MinImpactAttack = .10f, MaxImpactAttack = 1.5f;
        internal const float MaxImpactHold = 3;
        internal const float MinImpactReturn = .15f, MaxImpactReturn = 2.5f;
        const float DefaultImpactSpeed = MinImpactSpeed, DefaultImpactLead = .32f;
        const float DefaultImpactAttack = .42f, DefaultImpactHold = .54f, DefaultImpactReturn = .85f;
        internal static GamePreferences Current { get; private set; } = new();
        internal static int[] FrameRates { get; } = new[] { 0, 30, 60, 120, -1 };
        internal static float[] DrivingPhysicsSteps { get; } = new[] { .00125f, 1f / 600, .002f, .0025f, .005f };

        public float GameSpeed = 1;
        public float Gravity = 9.81f;
        public float ModelSize = 1;
        public int DrivingPhysicsStepIndex = DefaultDrivingPhysicsStepIndex;
        public int DebrisSleep = (int)DebrisSleepMode.Standard;
        public bool ConnectedTrackStructures;
        internal const StudReleaseMode DefaultStudRelease = StudReleaseMode.Progressive;
        public StudReleaseMode StudRelease = DefaultStudRelease;
        [SerializeField] bool ProgressiveStudRelease;
        [SerializeField] bool ConnectedTrackWall;
        [SerializeField] int drivingPhysicsTuningVersion = 1;
        public float SteeringSensitivity = 1;
        public bool ProgressiveStick = true;
        public bool ProgressiveKeyboard = true;
        public float SteeringRate = 145;
        public float MaxSteeringTorque = 2;
        public bool SpinRecoveryAssist = true;
        public float RollingResistance = .5f;
        public float TireGrip = 1;
        public float TireLateralGrip = 1;
        public float TireSlidingGripDrop = 1;
        public float AsphaltGrip = 1;
        public float TireSlipTransition = 1;
        public float CameraSensitivity = 1;
        public float DrivingFov = 43;
        public bool InvertLook;
        public bool ImpactSlowMotion;
        public bool BatchImpactDebris;
        public bool ImpactSideRail;
        public float ImpactSpeed = DefaultImpactSpeed;
        public float ImpactLead = DefaultImpactLead;
        public float ImpactPresentation = 1;
        public float ImpactApproach = 1;
        public float ImpactAttack = DefaultImpactAttack;
        public float ImpactHold = DefaultImpactHold;
        public float ImpactReturn = DefaultImpactReturn;
        [SerializeField] int impactTuningVersion = 2;
        public float MasterVolume = 1;
        public float EffectsVolume = 1;
        public float EngineVolume = 1;
        public int Quality = -1;
        public bool VSync;
        public int FrameLimit;

        internal static void Load()
        {
            Reset();
            if (!PlayerPrefs.HasKey(StorageKey)) return;
            Current.impactTuningVersion = 0;
            Current.drivingPhysicsTuningVersion = 0;
            try { Current.ReadSavedSettings(PlayerPrefs.GetString(StorageKey)); }
            catch (ArgumentException) { Reset(); }
            if (Current.impactTuningVersion < 2)
            {
                bool oldSettings = Current.impactTuningVersion == 0;
                if (Mathf.Approximately(Current.ImpactSpeed, oldSettings ? .28f : .20f))
                    Current.ImpactSpeed = DefaultImpactSpeed;
                if (Mathf.Approximately(Current.ImpactLead, oldSettings ? 1 : 0))
                    Current.ImpactLead = DefaultImpactLead;
                Current.impactTuningVersion = 2;
            }
            bool migrateDrivingStep = Current.drivingPhysicsTuningVersion < 1;
            if (migrateDrivingStep)
            {
                Current.DrivingPhysicsStepIndex = DefaultDrivingPhysicsStepIndex;
                Current.drivingPhysicsTuningVersion = 1;
            }
            Current.ClampValues();
            if (migrateDrivingStep) Save();
        }

        internal static void Reset() => Current = new GamePreferences();

        internal void ReadSavedSettings(string json)
        {
            JsonUtility.FromJsonOverwrite(json, this);
            if (ProgressiveStudRelease && StudRelease == StudReleaseMode.Recovery)
                StudRelease = StudReleaseMode.Progressive;
            ProgressiveStudRelease = false;
            if (!ConnectedTrackWall) return;
            ConnectedTrackStructures = true;
            ConnectedTrackWall = false;
        }

        internal static void Save()
        {
            PlayerPrefs.SetString(StorageKey, JsonUtility.ToJson(Current));
            PlayerPrefs.Save();
        }

        void ClampValues()
        {
            GameSpeed = Finite(GameSpeed, .25f, 2, 1);
            Gravity = Finite(Gravity, 0, 25, 9.81f);
            ModelSize = Mathf.Round(Finite(ModelSize, 1, 40, 1));
            DrivingPhysicsStepIndex = Mathf.Clamp(DrivingPhysicsStepIndex, 0, DrivingPhysicsSteps.Length - 1);
            DebrisSleep = Mathf.Clamp(DebrisSleep, (int)DebrisSleepMode.Native, (int)DebrisSleepMode.Earlier);
            StudRelease = (StudReleaseMode)Mathf.Clamp((int)StudRelease, 0, (int)StudReleaseMode.Individual);
            SteeringSensitivity = Finite(SteeringSensitivity, .5f, 2, 1);
            SteeringRate = Finite(SteeringRate, 60, 240, 145);
            MaxSteeringTorque = Finite(MaxSteeringTorque, .5f, 6, 2);
            RollingResistance = Finite(RollingResistance, 0, 2, .5f);
            TireGrip = Finite(TireGrip, 0, 3, 1);
            TireLateralGrip = Finite(TireLateralGrip, .1f, 2, 1);
            TireSlidingGripDrop = Finite(TireSlidingGripDrop, 0, 2, 1);
            AsphaltGrip = Finite(AsphaltGrip, .6f, 1.3f, 1);
            TireSlipTransition = Finite(TireSlipTransition, .5f, 2, 1);
            CameraSensitivity = Finite(CameraSensitivity, .4f, 2.5f, 1);
            DrivingFov = Finite(DrivingFov, 38, 70, 43);
            ImpactSpeed = Finite(ImpactSpeed, MinImpactSpeed, MaxImpactSpeed, DefaultImpactSpeed);
            ImpactLead = Finite(ImpactLead, 0, 1.5f, DefaultImpactLead);
            ImpactPresentation = Finite(ImpactPresentation, 0, 1, 1);
            ImpactApproach = Finite(ImpactApproach, 0, MaxImpactApproach, 1);
            ImpactAttack = Finite(ImpactAttack, MinImpactAttack, MaxImpactAttack, DefaultImpactAttack);
            ImpactHold = Finite(ImpactHold, 0, MaxImpactHold, DefaultImpactHold);
            ImpactReturn = Finite(ImpactReturn, MinImpactReturn, MaxImpactReturn, DefaultImpactReturn);
            MasterVolume = Finite(MasterVolume, 0, 1, 1);
            EffectsVolume = Finite(EffectsVolume, 0, 1, 1);
            EngineVolume = Finite(EngineVolume, 0, 1, 1);
            Quality = Mathf.Clamp(Quality, -1, QualitySettings.names.Length - 1);
            FrameLimit = Mathf.Clamp(FrameLimit, 0, FrameRates.Length - 1);
        }

        static float Finite(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Mathf.Clamp(value, min, max) : fallback;

        internal static float Steering(float input) =>
            Mathf.Sign(input) * Mathf.Pow(Mathf.Abs(input),
                (Current.ProgressiveStick ? 2f : 1f) / Current.SteeringSensitivity);

        internal static Vector2 CameraMotion(Vector2 input) => new(
            input.x * Current.CameraSensitivity,
            input.y * Current.CameraSensitivity * (Current.InvertLook ? -1 : 1));
    }

    internal readonly struct SimulationScale
    {
        internal static SimulationScale Active { get; private set; } = new(1);
        internal static void Begin() => Active = new SimulationScale(GamePreferences.Current.ModelSize,
            GamePreferences.Current.StudRelease);
        internal static void End() => Active = new SimulationScale(1);

        internal readonly float Size, MassFactor, TimeFactor;
        internal readonly StudReleaseMode StudRelease;
        internal float WorldUnitsPerMeter => PartSpec.UnitsPerMeter / Size;
        internal float ForceFactor => MassFactor * TimeFactor;
        internal float TorqueFactor => MassFactor * Size;
        internal float SpeedInMeters(float speed) => speed * TimeFactor / PartSpec.UnitsPerMeter;
        internal float Kilograms(float grams) => grams * .001f * MassFactor;

        internal SimulationScale(float size, StudReleaseMode studRelease = GamePreferences.DefaultStudRelease)
        {
            // Keep the car and track in a normalized collision space. At the same physical
            // gravity, a geometrically similar run takes sqrt(size) times as many seconds.
            Size = size;
            MassFactor = size * size * size;
            TimeFactor = Mathf.Sqrt(size);
            StudRelease = studRelease;
        }
    }
}
