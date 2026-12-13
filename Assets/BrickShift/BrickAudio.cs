using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BrickShift
{
    internal static class BrickAudio
    {
        internal enum Cue
        {
            Ui, Select, Move, Rotate, Delete,
            SnapSmall, SnapMedium, SnapLarge, SnapPin,
            PullSmall, PullMedium, PullLarge, PullPin,
            Tick, Clack, Crack, Tap, Knock, Thud, Soft, Dull, Heavy, Glass, Bright, Brittle,
            Release, Split, Rip, Cascade
        }

        sealed class Bank
        {
            internal AudioClip[] Clips;
            int last = -1, previous = -1;

            internal int Pick(Cue cue)
            {
                int count = Clips.Length;
                // Two choices with a no-repeat rule would always alternate.
                if (cue == Cue.Ui || count == 1) return random.Next(count);
                int index;
                do index = random.Next(count);
                while (index == last || (cue == Cue.Move && count > 3 && index == previous));
                previous = last;
                last = index;
                return index;
            }
        }

        const int EditorVoices = 4;
        static readonly AudioSource[] voices = new AudioSource[12];
        static readonly Dictionary<Cue, Bank> banks = new();
        static readonly System.Random random = new();
        static float nextMove, nextUi;
        static int actionFrame;
        static double refill, nextCascade;
        static float tokens;
        static Mix pending;
        internal static Action<Hit> DeferImpactSound;

        internal static void Initialize(Transform parent)
        {
            Shutdown();
            var root = new GameObject("Sound effects");
            root.transform.SetParent(parent, false);
            for (int i = 0; i < voices.Length; i++)
            {
                var source = root.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.ignoreListenerPause = true;
                voices[i] = source;
            }
            foreach (string line in Resources.Load<TextAsset>("Audio/Palette").text.Split('\n'))
            {
                string[] fields = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2) continue;
                Cue cue = Enum.Parse<Cue>(fields[0]);
                var bank = new Bank { Clips = new AudioClip[fields.Length - 1] };
                for (int i = 1; i < fields.Length; i++)
                {
                    string name = fields[i];
                    string folder = name.StartsWith("lego_two_", StringComparison.Ordinal) ? "Rattle" :
                        name.Substring(0, name.IndexOf('_'));
                    bank.Clips[i - 1] = Prepare(Resources.Load<AudioClip>($"Audio/{folder}/{name}"), cue);
                }
                banks.Add(cue, bank);
            }
            tokens = 4;
            refill = AudioSettings.dspTime;
            nextCascade = nextMove = nextUi = 0;
            actionFrame = -1;
        }

        // Match peaks after import/decoding. Keep the original transients and relative
        // levels within multi-click recordings. No sample processing in physics callbacks.
        static AudioClip Prepare(AudioClip raw, Cue cue)
        {
            if (raw == null || !raw.LoadAudioData()) return null;
            var data = new float[raw.samples * raw.channels];
            if (!raw.GetData(data, 0)) return null;
            float peak = 0;
            for (int i = 0; i < raw.samples; i++)
            {
                float sum = 0;
                for (int c = 0; c < raw.channels; c++) sum += data[i * raw.channels + c];
                data[i] = sum / raw.channels;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            if (peak < .00001f) return null;
            int first = 0;
            while (Mathf.Abs(data[first]) < peak * .025f) first++;
            first = Mathf.Max(0, first - raw.frequency / 500);
            int end = raw.samples;
            while (end > first && Mathf.Abs(data[end - 1]) < peak * .005f) end--;
            end = Mathf.Min(raw.samples, end + raw.frequency / 100);
            var mono = new float[end - first];
            if (cue == Cue.Move)
            {
                // A short drag tick with a dense attack sounds louder at the same peak.
                // Cap integrated energy at 0.21 ms of full-scale signal, only for dragging.
                float energy = 0;
                for (int i = first; i < end; i++) energy += data[i] * data[i];
                peak = Mathf.Max(peak, Mathf.Sqrt(energy / (raw.frequency * .00021f)));
            }
            for (int i = 0; i < mono.Length; i++) mono[i] = data[first + i] / peak;
            AudioClip clip = AudioClip.Create(raw.name, mono.Length, 1, raw.frequency, false);
            clip.SetData(mono, 0);
            return clip;
        }

        internal static void Shutdown()
        {
            if (voices[0] != null) Object.Destroy(voices[0].gameObject);
            Array.Clear(voices, 0, voices.Length);
            foreach (var bank in banks.Values)
                foreach (var clip in bank.Clips)
                    if (clip != null) Object.Destroy(clip);
            banks.Clear();
            pending = default;
            DeferImpactSound = null;
        }

        static float Vary(float spread) => 1 + ((float)random.NextDouble() * 2 - 1) * spread;

        static void Play(Cue cue, float gain, float pitch, bool physical = false, float delay = 0)
        {
            if (!banks.TryGetValue(cue, out var bank)) return;
            AudioSource free = null;
            float volume = GamePreferences.Current.EffectsVolume;
            float headroom = (physical ? .59f : .28f) * volume;
            for (int i = physical ? EditorVoices : 0; i < (physical ? voices.Length : EditorVoices); i++)
            {
                AudioSource source = voices[i];
                if (source.isPlaying) headroom -= source.volume;
                else if (free == null) free = source;
            }
            if (free == null || volume <= 0 || headroom < .015f * volume) return;
            int index = bank.Pick(cue);
            if (bank.Clips[index] == null) return;
            free.clip = bank.Clips[index];
            free.volume = Mathf.Min(headroom, gain * Vary(.055f) * volume);
            float spread = cue switch
            {
                Cue.Ui or Cue.Select => .04f,
                Cue.Move => .06f,
                _ => physical ? .055f : .027f
            };
            free.pitch = pitch * Vary(spread);
            free.panStereo = physical ? (Vary(.18f) - 1) : 0;
            if (delay > 0) free.PlayDelayed(delay);
            else free.Play();
        }

        internal static void Editor(Cue cue, float pitch = 1, float gainScale = 1)
        {
            float now = Time.unscaledTime;
            if (cue == Cue.Ui)
            {
                if (now < nextUi || actionFrame == Time.frameCount) return;
                nextUi = now + .045f;
            }
            else
            {
                if (cue == Cue.Move)
                {
                    if (now < nextMove) return;
                    nextMove = now + .085f * Vary(.22f);
                }
                else nextMove = now + .06f;
                actionFrame = Time.frameCount;
            }
            float gain = cue switch
            {
                Cue.Ui => .052f, Cue.Move => .03f, Cue.Select => .075f, Cue.Rotate => .085f,
                Cue.PullLarge or Cue.SnapLarge => .20f,
                Cue.PullSmall or Cue.SnapSmall => .105f,
                _ => .145f
            };
            Play(cue, gain * gainScale, pitch);
        }

        internal static void Joint(bool attach, VehicleAssembly whole, VehicleAssembly group,
            int firstLink = 0, int firstPart = 0)
        {
            // Placement appends the moved parts and their internal links before new links.
            // For pickup inspect the original graph and count only edges across the cut.
            var moved = new Dictionary<int, VehiclePart>();
            var parts = attach ? whole.Parts : group.Parts;
            float grams = 0;
            for (int i = firstPart; i < parts.Count; i++)
            {
                moved.Add(parts[i].Id, parts[i]);
                grams += parts[i].Mass;
            }
            int count = 0;
            bool pin = false;
            for (int i = firstLink; i < whole.Connections.Count; i++)
            {
                var link = whole.Connections[i];
                bool left = moved.TryGetValue(link.PartA, out var a);
                bool right = moved.TryGetValue(link.PartB, out var b);
                if (left == right) continue;
                count++;
                var kind = (left ? a : b).Spec.Mounts[left ? link.MountA : link.MountB].Kind;
                pin |= kind is not (MountKind.Stud or MountKind.Socket);
            }
            if (count == 0) { Editor(Cue.Select); return; }
            // A thin single plate can engage many studs without the weight of a large assembly.
            if (attach && !pin && grams <= 2 && moved.Count == 1 &&
                parts[firstPart].Spec.Category == PartCategory.Plates && (count >= 2 || grams >= 1))
            {
                Editor(Cue.SnapMedium, Mathf.Lerp(1.02f, .96f, count / 9f), .78f);
                return;
            }
            int size = pin && count <= 2 ? 3 : count >= 6 || grams >= 5 ? 2 :
                count >= 2 || grams >= 1 ? 1 : 0;
            Editor((Cue)((int)(attach ? Cue.SnapSmall : Cue.PullSmall) + size),
                Mathf.Lerp(1.055f, .90f, Mathf.Clamp01(grams / 10 + count * .045f)));
        }

        internal readonly struct Hit
        {
            internal readonly Cue Sound;
            internal readonly float Strength, Pitch;
            internal readonly int Broken;
            internal Hit(Cue sound, float strength, float pitch, int broken = 0)
            {
                Sound = sound;
                Strength = strength;
                Pitch = pitch;
                Broken = broken;
            }
        }

        internal struct Mix
        {
            internal Hit Surface, Plastic, Fracture;
            internal int Breaks, Contacts;

            internal void Add(Hit hit)
            {
                if (hit.Broken > 0)
                {
                    Breaks += hit.Broken;
                    if (hit.Strength > Fracture.Strength) Fracture = hit;
                    return;
                }
                Contacts++;
                if (hit.Sound is Cue.Tick or Cue.Clack or Cue.Crack)
                {
                    if (hit.Strength > Plastic.Strength) Plastic = hit;
                }
                else if (hit.Strength > Surface.Strength) Surface = hit;
            }
        }

        static void Submit(Hit hit)
        {
            if (DeferImpactSound != null) DeferImpactSound(hit);
            else pending.Add(hit);
        }

        internal static void Merge(Mix mix)
        {
            if (mix.Surface.Strength > pending.Surface.Strength) pending.Surface = mix.Surface;
            if (mix.Plastic.Strength > pending.Plastic.Strength) pending.Plastic = mix.Plastic;
            if (mix.Fracture.Strength > pending.Fracture.Strength) pending.Fracture = mix.Fracture;
            pending.Breaks += mix.Breaks;
            pending.Contacts += mix.Contacts;
        }

        internal static void Flush()
        {
            Mix mix = pending;
            pending = default;
            if (mix.Breaks + mix.Contacts == 0) return;
            double now = AudioSettings.dspTime;
            tokens = Mathf.Min(4, tokens + (float)(now - refill) * 34);
            refill = now;
            if (mix.Breaks > 0)
            {
                Hit snap = mix.Fracture;
                Emit(new Hit(mix.Breaks >= 6 ? Cue.Rip : mix.Breaks >= 2 ? Cue.Split : snap.Sound,
                    Mathf.Max(snap.Strength, Mathf.Min(1, mix.Breaks * .12f)), snap.Pitch), 0);
            }
            bool surfaceFirst = mix.Surface.Strength >= mix.Plastic.Strength;
            Emit(surfaceFirst ? mix.Surface : mix.Plastic, mix.Breaks > 0 ? .006f : 0);
            if ((mix.Breaks >= 6 || mix.Contacts >= 12) && now >= nextCascade && tokens >= 1)
            {
                Emit(new Hit(Cue.Cascade, .54f, 1), .018f);
                nextCascade = now + .16;
            }
            Emit(surfaceFirst ? mix.Plastic : mix.Surface, .012f);
        }

        static void Emit(Hit hit, float delay)
        {
            if (tokens < 1 || hit.Strength <= 0) return;
            tokens--;
            Play(hit.Sound, .028f + .19f * hit.Strength, hit.Pitch, true, delay);
        }

        internal static void Break(int links, float grams)
        {
            if (links <= 0) return;
            float weight = Mathf.Clamp01(Mathf.Log(1 + grams) / 5);
            Submit(new Hit(links >= 6 ? Cue.Rip : links >= 2 ? Cue.Split : Cue.Release,
                Mathf.Clamp01(.2f + .10f * links + .2f * weight), 1.07f - .19f * weight, links));
        }

        internal static void Impact(Collision collision, bool rollingContact = false)
        {
            float units = PartSpec.UnitsPerMeter;
            float minSpeed = units * (rollingContact ? .32f : .07f);
            Vector3 velocity = collision.relativeVelocity;
            if (velocity.sqrMagnitude < minSpeed * minSpeed) return;
            float impulse = 0, speed = 0;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint point = collision.GetContact(i);
                float normal = Mathf.Abs(Vector3.Dot(velocity, point.normal));
                if (normal < minSpeed) continue;
                speed = Mathf.Max(speed, normal);
                impulse += Mathf.Abs(Vector3.Dot(point.impulse, point.normal));
            }
            float scale = SimulationScale.Active.MassFactor;
            if (impulse < (rollingContact ? .08f : .012f) * scale) return;
            var contact = collision.GetContact(0);
            Rigidbody own = contact.thisCollider.attachedRigidbody, other = collision.rigidbody;
            if (own == null || own.isKinematic) return;
            bool road = TireContact.Surfaces.TryGetValue(collision.collider.GetEntityId(), out var tag);
            bool paired = !road && other != null && (other.TryGetComponent<BrickImpactAudio>(out _) ||
                other.TryGetComponent<VehicleImpactReceiver>(out _));
            // Both dynamic receivers get the same collision. Count it once for cascades.
            if (paired && !other.isKinematic && own.GetEntityId().GetHashCode() > other.GetEntityId().GetHashCode())
                return;
            bool plastic = paired || (!road && other != null && other.TryGetComponent<TrackBreakable>(out _));
            // Reduced mass against another moving body, own mass against fixed scenery.
            float mass = own.mass;
            if (other != null && !other.isKinematic) mass *= other.mass / (mass + other.mass);
            Submit(Classify(speed / units, impulse / (units * scale), 1000 * mass / scale,
                Time.fixedDeltaTime, plastic ? TrackSurface.Plastic : road ? tag.Surface : TrackSurface.Asphalt));
        }

        // Inputs are in reference-model units so changing model scale alone does not
        // turn every tap into a crash. Mean force approximates the pulse over one step.
        internal static Hit Classify(float speed, float impulse, float grams, float step, TrackSurface surface)
        {
            float force = impulse / Mathf.Max(.0001f, step);
            float weight = Mathf.Clamp01(Mathf.Log(1 + grams) / 4);
            float strength = Mathf.Clamp01(.31f * Mathf.Log(1 + speed) +
                .14f * Mathf.Log(1 + impulse * 500) + .09f * Mathf.Log(1 + force) + .14f * weight);
            Cue family = surface switch
            {
                TrackSurface.Plastic => Cue.Tick,
                TrackSurface.Glass => Cue.Glass,
                TrackSurface.Grass or TrackSurface.Dirt or TrackSurface.Sand or
                    TrackSurface.WetGrass or TrackSurface.PackedSand or TrackSurface.Mud => Cue.Soft,
                TrackSurface.Ice => Cue.Tick,
                _ => Cue.Tap
            };
            int tier = strength < .31f ? 0 : strength < .67f ? 1 : 2;
            if (family == Cue.Soft) strength *= surface is TrackSurface.Sand or TrackSurface.Mud ? .48f : .68f;
            return new Hit((Cue)((int)family + tier), strength, 1.09f - .21f * weight);
        }
    }

    internal sealed class BrickImpactAudio : MonoBehaviour
    {
        void OnCollisionEnter(Collision collision) =>
            BrickAudio.Impact(collision, TryGetComponent<TireContact>(out _) &&
                (collision.rigidbody == null || collision.rigidbody.isKinematic));
    }
}
