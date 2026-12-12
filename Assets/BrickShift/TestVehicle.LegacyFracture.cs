using UnityEngine;

namespace BrickShift
{
    public sealed partial class TestVehicle
    {
        void RecordLegacyImpact(Collision collision)
        {
            Vector3 relative = collision.relativeVelocity;
            bool fast = relative.sqrMagnitude >= MinimumImpactSpeed * MinimumImpactSpeed;
            float inverseMassScale = 1 / SimulationScale.Active.MassFactor;
            for (int j = 0; j < collision.contactCount; j++)
            {
                ContactPoint contact = collision.GetContact(j);
                if (!colliderParts.TryGetValue(contact.thisCollider, out int i)) continue;
                Fragment fragment = partFragments[i];
                if (fragment.Parts.Count <= 1 ||
                    (colliderParts.TryGetValue(contact.otherCollider, out int other) && partFragments[other] == fragment)) continue;
                Vector3 impulse = contact.impulse * inverseMassScale;
                if (impulse.sqrMagnitude < 1e-10f) continue;
                float normalImpulse = Vector3.Dot(impulse, contact.normal);
                if (fast && Mathf.Abs(normalImpulse) >= MinimumImpactImpulse &&
                    Mathf.Abs(Vector3.Dot(contact.normal, relative)) >= MinimumImpactSpeed)
                    fragment.ShockUntil = legacyImpactStep +
                        Mathf.RoundToInt(LegacyContactContinuationTime / Time.fixedDeltaTime);
                if (normalImpulse < 0) impulse = -impulse;
                if (fragment.Impacts.Count == 0) legacyPending.Add(fragment);
                Quaternion local = Quaternion.Inverse(fragment.Body.rotation);
                fragment.Impacts.Add(VehicleStrength.Load.AtPoint(i, local * impulse,
                    local * (contact.point - fragment.Body.position)));
            }
        }

        void ResolveLegacyImpacts()
        {
            foreach (Fragment fragment in legacyPending)
                ResolveLegacyContacts(fragment);
            legacyPending.Clear();
            float step = Time.fixedDeltaTime;
            int sampleSteps = Mathf.Max(1, Mathf.RoundToInt(PressureResponseTime / step));
            if (legacyImpactStep % sampleSteps == 0)
            {
                for (int i = 0, count = fragments.Count; i < count; i++)
                {
                    Fragment fragment = fragments[i];
                    if (fragment.SupportedParts.Count == 0) continue;
                    foreach (int part in fragment.SupportedParts)
                        fragment.Impacts.Add(new VehicleStrength.Load(part, supportForce[part], supportMoment[part]));
                    ClearSupport(fragment);
                    float duration = step * sampleSteps;
                    ResolveImpact(fragment, 1 / (PartSpec.UnitsPerMeter * duration), duration);
                }
            }
            legacyImpactStep++;
        }

        void ResolveLegacyContacts(Fragment fragment)
        {
            if (fragment.ShockUntil >= legacyImpactStep)
            {
                ClearSupport(fragment);
                float duration = Mathf.Min(Time.fixedDeltaTime, ImpactResponseTime);
                ResolveImpact(fragment, 1 / (PartSpec.UnitsPerMeter * duration), duration);
                return;
            }

            foreach (VehicleStrength.Load load in fragment.Impacts)
            {
                int part = load.Part;
                if (!hasSupport[part]) fragment.SupportedParts.Add(part);
                hasSupport[part] = true;
                supportForce[part] += load.Applied;
                supportMoment[part] += load.Moment;
            }
            fragment.Impacts.Clear();
        }
    }
}
