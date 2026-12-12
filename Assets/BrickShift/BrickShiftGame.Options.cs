using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        bool preferencesReady, optionsOpen, prefsDirty;
        float savePreferencesAt, defaultTimeScale, defaultVolume;
        int defaultQuality, defaultVSync, defaultFrameRate;
        bool defaultAudioPause;
        bool impactPhysicsCapped;
        float preImpactFrameLimit, impactPauseStarted;
        internal Vector3 OptionsVehicleSize => AssemblyBounds().size;

        void LoadPreferences()
        {
            defaultQuality = QualitySettings.GetQualityLevel();
            defaultVSync = QualitySettings.vSyncCount;
            defaultFrameRate = Application.targetFrameRate;
            defaultTimeScale = Time.timeScale;
            defaultVolume = AudioListener.volume;
            defaultAudioPause = AudioListener.pause;
            preferencesReady = true;
            GamePreferences.Load();
            ApplyPreferences();
        }

        internal void PreferencesChanged()
        {
            if (!GamePreferences.Current.ImpactSlowMotion) ResetImpactSequence();
            else if (RampMode) PrepareRampPlayback();
            ApplyPreferences();
            prefsDirty = true;
            savePreferencesAt = Time.unscaledTime + .3f;
            if (!runPhysicsActive) hud.Refresh();
        }

        internal void ResetPreferences()
        {
            GamePreferences.Reset();
            PreferencesChanged();
            FlushPreferences();
        }

        void ApplyPreferences()
        {
            GamePreferences prefs = GamePreferences.Current;
            int quality = prefs.Quality < 0 ? defaultQuality : prefs.Quality;
            if (QualitySettings.GetQualityLevel() != quality)
                QualitySettings.SetQualityLevel(quality, true);
            QualitySettings.vSyncCount = prefs.VSync ? 1 : 0;
            Application.targetFrameRate = prefs.FrameLimit == 0 ? defaultFrameRate : GamePreferences.FrameRates[prefs.FrameLimit];
            AudioListener.volume = prefs.MasterVolume;
            TireContact.ApplyTuning(prefs);
            if (runPhysicsActive)
                Physics.gravity = Vector3.down * (prefs.Gravity * PartSpec.UnitsPerMeter);
            ApplySimulationClock();
        }

        float BaseSimulationSpeed => GamePreferences.Current.GameSpeed / SimulationScale.Active.TimeFactor;

        void ApplySimulationClock()
        {
            Time.timeScale = runPhysicsActive
                ? optionsOpen ? 0 : BaseSimulationSpeed * PhysicsImpactFactor()
                : defaultTimeScale;

            bool cap = runPhysicsActive && !optionsOpen && (impactShotTarget != null || ImpactPlaybackActive) &&
                GamePreferences.Current.ImpactSlowMotion;
            if (cap)
            {
                if (!impactPhysicsCapped) preImpactFrameLimit = Time.maximumDeltaTime;
                // Allow the expected steps for one rendered frame and one catch-up step.
                float renderInterval = Mathf.Clamp(impactFrameBaseline, 1f / 120, 1f / 24);
                int steps = 1 + Mathf.CeilToInt(renderInterval * Time.timeScale / Time.fixedDeltaTime);
                if (ImpactPlaybackActive) steps = Mathf.Min(steps, 3);
                float frameLimit = Mathf.Min(preImpactFrameLimit, Time.fixedDeltaTime * steps);
                if (Time.maximumDeltaTime != frameLimit) Time.maximumDeltaTime = frameLimit;
            }
            else if (impactPhysicsCapped) Time.maximumDeltaTime = preImpactFrameLimit;
            impactPhysicsCapped = cap;
        }

        internal void ToggleOptions()
        {
            optionsOpen = !optionsOpen;
            if (optionsOpen)
            {
                impactPauseStarted = Time.unscaledTime;
                if (pointerDraggingPart) CancelHeld();
                pendingWorkshopClick = false;
                driveMouseDrag = aimingStrike = false;
                hud.ClosePaintPalette();
                hud.HoverWorkshopPart(null, default);
            }
            else if (impactShotTarget != null)
            {
                float paused = Time.unscaledTime - impactPauseStarted;
                impactLastPrediction += paused;
                impactConfirmedAt += paused;
                impactVisibleContactAt += paused;
                impactStableSince += paused;
            }
            hud.SetOptionsVisible(optionsOpen);
            AudioListener.pause = optionsOpen && runPhysicsActive || defaultAudioPause;
            if (!optionsOpen) FlushPreferences();
            ApplySimulationClock();
        }

        bool UpdateOptions(Keyboard keys)
        {
            if (prefsDirty && Time.unscaledTime >= savePreferencesAt) FlushPreferences();
            Gamepad pad = Gamepad.current;
            if (keys?.f10Key.wasPressedThisFrame == true || pad?.selectButton.wasPressedThisFrame == true ||
                (optionsOpen && (keys?.escapeKey.wasPressedThisFrame == true ||
                    pad?.buttonEast.wasPressedThisFrame == true || pad?.startButton.wasPressedThisFrame == true)))
            {
                ToggleOptions();
                return true;
            }
            if (optionsOpen) hud.UpdateOptionsPad(pad, pad == null ? Vector2Int.zero : PadStep(pad.dpad.ReadValue()));
            return optionsOpen;
        }

        void FlushPreferences()
        {
            if (!prefsDirty) return;
            GamePreferences.Save();
            prefsDirty = false;
        }

        void RestorePreferenceGlobals()
        {
            if (!preferencesReady) return;
            FlushPreferences();
            AudioListener.pause = defaultAudioPause;
            AudioListener.volume = defaultVolume;
            if (QualitySettings.GetQualityLevel() != defaultQuality)
                QualitySettings.SetQualityLevel(defaultQuality, true);
            QualitySettings.vSyncCount = defaultVSync;
            Application.targetFrameRate = defaultFrameRate;
            Time.timeScale = defaultTimeScale;
        }
    }
}
