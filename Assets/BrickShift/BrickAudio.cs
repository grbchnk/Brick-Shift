using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    internal static class BrickAudio
    {
        static readonly Dictionary<string, AudioClip[]> clips = new();
        static AudioSource source;
        static float nextImpact;
        internal static System.Func<string, bool> DeferImpactSound;

        internal static void Play(string category)
        {
            if (DeferImpactSound?.Invoke(category) == true) return;
            PlayNow(category);
        }

        internal static void PlayNow(string category)
        {
            if (!clips.TryGetValue(category, out AudioClip[] choices))
            {
                choices = Resources.LoadAll<AudioClip>("Audio/" + category);
                clips.Add(category, choices);
            }
            if (choices.Length == 0) return;
            if (source == null)
            {
                var player = new GameObject("Sound effects");
                Object.DontDestroyOnLoad(player);
                source = player.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.ignoreListenerPause = true;
            }
            source.PlayOneShot(choices[Random.Range(0, choices.Length)], GamePreferences.Current.EffectsVolume);
        }

        internal static void Impact(Collision collision, bool rollingContact = false)
        {
            if (Time.unscaledTime < nextImpact) return;
            float minimumSpeed = PartSpec.UnitsPerMeter * (rollingContact ? .32f : .07f);
            Vector3 velocity = collision.relativeVelocity;
            if (velocity.sqrMagnitude < minimumSpeed * minimumSpeed) return;
            float minimumImpulse = (rollingContact ? .08f : .012f) * SimulationScale.Active.MassFactor;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                if (Mathf.Abs(Vector3.Dot(velocity, contact.normal)) < minimumSpeed ||
                    Mathf.Abs(Vector3.Dot(contact.impulse, contact.normal)) < minimumImpulse) continue;
                nextImpact = Time.unscaledTime + .06f;
                Play("Impact");
                return;
            }
        }
    }

    internal sealed class BrickImpactAudio : MonoBehaviour
    {
        void OnCollisionEnter(Collision collision) =>
            BrickAudio.Impact(collision, TryGetComponent<TireContact>(out _) &&
                (collision.rigidbody == null || collision.rigidbody.isKinematic));
    }
}
