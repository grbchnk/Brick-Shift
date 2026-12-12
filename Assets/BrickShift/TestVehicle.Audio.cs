using UnityEngine;

namespace BrickShift
{
    public sealed partial class TestVehicle
    {
        AudioSource motorLoop;
        AudioSource brakeLoop;
        AudioSource rollingLoop;
        AudioSource wheelspinLoop;
        AudioSource slideLoop;

        void UpdateDriveAudio(float shaftSpeed, float load, float braking)
        {
            const float units = PartSpec.UnitsPerMeter;
            float rolling = 0, wheelspin = 0, slide = 0, roughness = 0;
            int grounded = 0;
            foreach (RunningWheel wheel in wheels)
            {
                TireContact tire = wheel.Contact;
                if (wheel.Fragment != main || !tire.Touching) continue;

                float travel = tire.RollingSpeed / units;
                float longitudinal = tire.LongitudinalSlip / units;
                float lateral = tire.LateralSlip / units;
                // A powered tread outruns the road in its own spin direction.
                // A locked or dragged wheel contributes to scrape instead.
                float overspeed = wheel.Drive != null && Mathf.Abs(wheel.ShaftSpeed) > 5
                    ? Mathf.Max(0, longitudinal * wheel.DriveSign * Mathf.Sign(wheel.ShaftSpeed)) : 0;
                float spinLevel = Mathf.InverseLerp(.10f + .07f * travel, .95f + .07f * travel, overspeed);
                float lateralLevel = Mathf.InverseLerp(.09f + .10f * travel, .65f + .10f * travel, lateral);
                float dragLevel = Mathf.InverseLerp(.14f, .9f, Mathf.Abs(longitudinal) - overspeed);
                wheelspin = Mathf.Max(wheelspin, spinLevel);
                slide = Mathf.Max(slide, Mathf.Max(lateralLevel, .75f * dragLevel));
                rolling += travel * (1 - .8f * Mathf.Max(spinLevel, Mathf.Max(lateralLevel, dragLevel)));
                roughness += tire.SurfaceRoughness;
                grounded++;
            }
            if (grounded > 0)
            {
                rolling /= grounded;
                roughness /= grounded;
            }

            float speed = Mathf.InverseLerp(0, 150 * SimulationScale.Active.TimeFactor, shaftSpeed);
            float rollSpeed = Mathf.InverseLerp(.07f, 2.2f, rolling);
            UpdateDriveLoop(ref motorLoop, "Motor", load * Mathf.Lerp(.24f, .34f, speed),
                Mathf.Lerp(.7f, 1.9f, speed));
            UpdateDriveLoop(ref rollingLoop, "Roll", Mathf.Sqrt(rollSpeed) * Mathf.Lerp(.19f, .34f, roughness),
                Mathf.Lerp(.65f, 1.6f, rollSpeed) * Mathf.Lerp(1.15f, .85f, roughness));
            UpdateDriveLoop(ref wheelspinLoop, "Wheelspin", wheelspin * .40f,
                Mathf.Lerp(.85f, 1.45f, Mathf.Max(speed, wheelspin)));
            UpdateDriveLoop(ref slideLoop, "Slide", slide * .44f,
                Mathf.Lerp(.80f, 1.24f, slide) * Mathf.Lerp(1.10f, .84f, roughness));
            UpdateDriveLoop(ref brakeLoop, "Brake", braking * .18f, Mathf.Lerp(.85f, 1.15f, braking));
        }

        void UpdateDriveLoop(ref AudioSource loop, string name, float volume, float pitch)
        {
            volume *= GamePreferences.Current.EngineVolume;
            if (volume < .001f) volume = 0;
            if (loop == null)
            {
                if (volume <= 0) return;
                AudioClip clip = Resources.Load<AudioClip>("Audio/Drive/" + name);
                if (clip == null) return;
                loop = gameObject.AddComponent<AudioSource>();
                loop.playOnAwake = false;
                loop.clip = clip;
                loop.loop = true;
                loop.volume = 0;
                loop.pitch = pitch;
            }

            float blend = 1 - Mathf.Exp(-Time.fixedDeltaTime * (volume > loop.volume ? 22 : 13));
            loop.volume = Mathf.Lerp(loop.volume, volume, blend);
            loop.pitch = Mathf.Lerp(loop.pitch, pitch, blend);
            if (volume > 0 && !loop.isPlaying) loop.Play();
            if (volume == 0 && loop.isPlaying && loop.volume < .001f) loop.Stop();
        }
    }
}
