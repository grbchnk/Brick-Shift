using System.Collections.Concurrent;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace BrickShift
{
    public sealed class TireContact : MonoBehaviour
    {
        const float MinimumSupport = .2f;
        static readonly ConcurrentDictionary<EntityId, TireData> Tires = new();
        internal static readonly ConcurrentDictionary<EntityId, (TrackSurface Surface, RoadPlane? Plane, Vector3 MassOffset)> Surfaces = new();
        static volatile float tireGrip = 1;
        static volatile float lateralGrip = 1;
        static volatile float slidingGripDrop = 1;
        static volatile float asphaltGrip = 1;
        static volatile float slipTransition = 1;
        readonly Dictionary<Collider, float> contacts = new();
        readonly ConcurrentDictionary<EntityId, float> contactShear = new();
        Collider tire;
        EntityId? tireId;
        TireProfile profile;
        float radius;
        Vector2 tread;
        float rollingImpulse;
        float normalLoad;
        Vector3 terrainImpulse;
        internal float BearingImpulse { get; private set; }
        float supportedImpulse;
        float longitudinalSlipImpulse;
        Vector3 drivingAudioImpulse;
        float pneumaticTrail;
        Vector3 aligningImpulse;
        Vector3 aligningTorque;
        public bool Touching { get; private set; }
        internal float LongitudinalSlip { get; private set; }
        internal float LateralSlip { get; private set; }
        internal float RollingSpeed { get; private set; }
        internal float SurfaceRoughness { get; private set; }

        TireData published;
        internal float CompressionMm => published?.CompressionMm ?? 0;

        sealed class TireData
        {
            public volatile float CompressionMm;
            public readonly TireProfile Profile;
            public readonly float Radius;
            public readonly Vector2 Tread;
            public readonly Vector3 MassOffset;
            public readonly ConcurrentDictionary<EntityId, float> ContactShear;

            public TireData(TireProfile profile, float radius, Vector2 tread, Vector3 massOffset,
                ConcurrentDictionary<EntityId, float> contactShear)
            {
                Profile = profile;
                Radius = radius;
                Tread = tread;
                MassOffset = massOffset;
                ContactShear = contactShear;
            }
        }

        static TireContact()
        {
            Physics.ContactModifyEvent += (_, pairs) => ModifyFriction(pairs, refineTread: true);
            Physics.ContactModifyEventCCD += (_, pairs) => ModifyFriction(pairs, refineTread: false);
        }

        internal static void ApplyTuning(GamePreferences settings)
        {
            tireGrip = settings.TireGrip;
            lateralGrip = settings.TireLateralGrip;
            slidingGripDrop = settings.TireSlidingGripDrop;
            asphaltGrip = settings.AsphaltGrip;
            slipTransition = settings.TireSlipTransition;
        }

        internal void Initialize(Collider collider, TireProfile tuning, float rollingRadius, Vector2 treadEdges,
            bool steerable = false)
        {
            tire = collider;
            profile = tuning;
            radius = rollingRadius;
            tread = treadEdges;
            pneumaticTrail = steerable ? profile.PneumaticTrail(radius) : 0;
            aligningImpulse = aligningTorque = Vector3.zero;
            OnEnable();
        }

        void OnEnable()
        {
            if (tire == null) return;
            tireId = tire.GetEntityId();
            Tires[tireId.Value] = published = new TireData(profile, radius, tread, tire.attachedRigidbody.centerOfMass, contactShear);
            tire.hasModifiableContacts = true;
        }

        void OnDisable()
        {
            if (tireId is EntityId id) Tires.TryRemove(id, out _);
            tireId = null;
            published = null;
            if (tire != null) tire.hasModifiableContacts = false;
            contacts.Clear();
            contactShear.Clear();
            normalLoad = rollingImpulse = BearingImpulse = 0;
            terrainImpulse = Vector3.zero;
            supportedImpulse = 0;
            longitudinalSlipImpulse = 0;
            drivingAudioImpulse = Vector3.zero;
            aligningImpulse = aligningTorque = Vector3.zero;
            LongitudinalSlip = 0;
            LateralSlip = RollingSpeed = SurfaceRoughness = 0;
            Touching = false;
        }

        static void ModifyFriction(NativeArray<ModifiableContactPair> pairs, bool refineTread)
        {
            // This callback runs on physics worker threads. Read only the published
            // tire and surface values and the solver's contact data.
            float gripScale = tireGrip;
            foreach (ModifiableContactPair pair in pairs)
            {
                bool first = Tires.TryGetValue(pair.colliderEntityId, out var tire);
                if (!first && !Tires.TryGetValue(pair.otherColliderEntityId, out tire)) continue;
                EntityId ground = first ? pair.otherColliderEntityId : pair.colliderEntityId;
                if (!Surfaces.TryGetValue(ground, out var road))
                {
                    if (gripScale == 1) continue;
                    for (int i = 0; i < pair.contactCount; i++)
                    {
                        pair.SetStaticFriction(i, pair.GetStaticFriction(i) * gripScale);
                        pair.SetDynamicFriction(i, pair.GetDynamicFriction(i) * gripScale);
                    }
                    continue;
                }
                TireProfile tuning = tire.Profile;
                TrackSurface surface = road.Surface;
                float squash = tire.CompressionMm;
                ContactTraction traction = tuning.TractionOn(surface, squash);
                tire.ContactShear.TryGetValue(ground, out float shear);
                GripCoefficients(tuning, surface, traction, shear, gripScale, out float peak, out float sliding, out float lateralScale);
                float transition = slipTransition * SlipWidth(tuning, squash);
                float slipSpeedScale = SlipSpeedScale(tuning, tire.Radius, surface);
                Vector3 translation = first ? pair.bodyVelocity - pair.otherBodyVelocity :
                    pair.otherBodyVelocity - pair.bodyVelocity;
                Vector3 tireAngular = first ? pair.bodyAngularVelocity : pair.otherBodyAngularVelocity;
                Vector3 groundAngular = first ? pair.otherBodyAngularVelocity : pair.bodyAngularVelocity;
                Vector3 hub = first ? pair.position : pair.otherPosition;
                Quaternion tireRotation = first ? pair.rotation : pair.otherRotation;
                Quaternion groundRotation = first ? pair.otherRotation : pair.rotation;
                // Pair poses describe collider shapes. Linear velocity is measured at the body's center of mass.
                Vector3 tireCenter = hub + tireRotation * tire.MassOffset;
                Vector3 groundCenter = (first ? pair.otherPosition : pair.position) + groundRotation * road.MassOffset;
                Vector3 axis = tireRotation * Vector3.right;
                Vector3 spinAngular = axis * Vector3.Dot(tireAngular, axis);
                Vector3 radial = Vector3.zero;
                if (refineTread && road.Plane is RoadPlane plane)
                {
                    float camber = Vector3.Dot(axis, plane.Up);
                    if (Mathf.Abs(camber) < .12f)
                        radial = (plane.Up - camber * axis).normalized;
                }
                for (int i = 0; i < pair.contactCount; i++)
                {
                    Vector3 point = pair.GetPoint(i);
                    Vector3 normal = pair.GetNormal(i);
                    if (radial.sqrMagnitude > 0 && road.Plane is RoadPlane flat &&
                        Mathf.Abs(Vector3.Dot(normal, flat.Up)) > .98f &&
                        flat.TryGetRollingPoint(point, hub, axis, radial, tire.Radius, tire.Tread, out Vector3 rollingPoint))
                    {
                        // Retreat the running surface on supported plane interiors only.
                        // Leave edges, sidewalls and continuous collision sweeps intact.
                        float retreat = squash * PartSpec.Millimeter;
                        point = rollingPoint + radial * retreat;
                        if (retreat > 0) pair.SetSeparation(i, pair.GetSeparation(i) + retreat);
                        pair.SetPoint(i, point);
                    }
                    Vector3 rotation = Vector3.Cross(tireAngular, point - tireCenter) -
                        Vector3.Cross(groundAngular, point - groundCenter);
                    Vector3 spin = Vector3.Cross(spinAngular, point - hub);
                    float grip = ContactGrip(axis, normal, translation + rotation - spin, spin, peak, sliding,
                        transition, lateralScale, slipSpeedScale);
                    pair.SetStaticFriction(i, grip);
                    pair.SetDynamicFriction(i, grip);
                }
            }
        }

        // More tread in contact spreads the transition from adhesion to sliding.
        static float SlipWidth(TireProfile tire, float squash) => tire.MaxSquashMm > 0
            ? .9f + .4f * squash / tire.MaxSquashMm : 1;

        // The compound responds to absolute slip speed even on soft ground.
        // Ground shear has its own displacement law. Rigid rims have no rubber lag.
        // Wet interfaces can shear at the surface before the casing relaxes.
        static float SlipSpeedScale(TireProfile tire, float radius, TrackSurface surface) =>
            surface is TrackSurface.WetGrass or TrackSurface.Mud or TrackSurface.Ice ? 0 :
            tire.RelaxationMs > 0 ? radius * 1000 / tire.RelaxationMs : 0;

        static void GripCoefficients(TireProfile tuning, TrackSurface surface, ContactTraction traction,
            float shear, float gripScale, out float peak, out float sliding, out float lateralScale)
        {
            peak = tuning.Grip(surface) * gripScale * (surface == TrackSurface.Asphalt ? asphaltGrip : 1);
            float slidingRatio = Mathf.LerpUnclamped(1, tuning.SlidingGripOn(surface), slidingGripDrop);
            sliding = peak * Mathf.Clamp01(slidingRatio);
            float tractionScale = traction.GripScale(shear);
            peak *= tractionScale;
            sliding *= tractionScale;
            lateralScale = traction.LateralGrip * (tuning.Material == WheelMaterial.Rubber ? lateralGrip : 1);
        }

        static float ContactGrip(Vector3 axis, Vector3 normal, Vector3 travelVelocity, Vector3 spinVelocity,
            float peak, float sliding, float transition, float lateralScale, float slipSpeedScale)
        {
            const float minSpeed = .12f * PartSpec.UnitsPerMeter;
            Vector3 slip = travelVelocity + spinVelocity;
            Vector3 across = Vector3.ProjectOnPlane(axis, normal);
            if (across.sqrMagnitude < .01f)
            {
                float speed = Mathf.Max(Vector3.ProjectOnPlane(travelVelocity, normal).magnitude,
                    Vector3.ProjectOnPlane(spinVelocity, normal).magnitude);
                float ratio = Vector3.ProjectOnPlane(slip, normal).magnitude / Mathf.Max(minSpeed, speed);
                return SlipGrip(peak, sliding, ratio, .08f, .27f * transition);
            }

            across.Normalize();
            Vector3 along = Vector3.Cross(across, normal);
            float travel = Mathf.Abs(Vector3.Dot(travelVelocity, along));
            float treadSpeed = Mathf.Abs(Vector3.Dot(spinVelocity, along));
            float forwardSlip = Vector3.Dot(slip, along);
            float sideSlip = Vector3.Dot(slip, across);
            float forwardRatio = Mathf.Abs(forwardSlip) / Mathf.Max(minSpeed, Mathf.Max(travel, treadSpeed));
            // The tangent of the slip angle is referenced to road speed, even when the tread spins.
            float sideRatio = Mathf.Abs(sideSlip) / Mathf.Max(minSpeed, travel);
            // Both directions use the same sliding transition when traction and cornering overlap.
            float forwardBlend = Mathf.Max(0, forwardRatio - .08f) / (.27f * transition);
            float sideBlend = Mathf.Max(0, sideRatio - .10f) / (.40f * transition);
            float blend = Mathf.SmoothStep(0, 1, Mathf.Sqrt(forwardBlend * forwardBlend + sideBlend * sideBlend));
            float slipSquared = forwardSlip * forwardSlip + sideSlip * sideSlip;
            if (slipSpeedScale > 0 && blend > 0)
            {
                float slidingSpeed = Mathf.Sqrt(slipSquared);
                blend *= slidingSpeed / (slidingSpeed + slipSpeedScale);
            }
            float availableGrip = Mathf.Lerp(peak, sliding, blend);
            if (availableGrip <= 0) return 0;
            float forwardGrip = availableGrip;
            float sideGrip = availableGrip * lateralScale;
            if (forwardGrip == sideGrip) return forwardGrip;

            // The solver takes one coefficient. Use the radius of the friction
            // ellipse in the instantaneous slip direction to keep a shared limit.
            if (slipSquared == 0) return Mathf.Min(forwardGrip, sideGrip);
            float alongWeight = forwardSlip == 0 ? 0 : forwardSlip / forwardGrip;
            float acrossWeight = sideSlip == 0 ? 0 : sideSlip / sideGrip;
            return Mathf.Sqrt(slipSquared /
                (alongWeight * alongWeight + acrossWeight * acrossWeight));
        }

        static float SlipGrip(float peak, float sliding, float ratio, float onset, float width)
        {
            float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(onset, onset + width, ratio));
            return Mathf.Lerp(peak, sliding, blend);
        }

        internal readonly struct RoadPlane
        {
            public readonly Vector3 Up;
            readonly Vector3 center, right, forward;
            readonly float halfWidth, halfLength;

            public RoadPlane(BoxCollider box)
            {
                Transform transform = box.transform;
                center = transform.TransformPoint(box.center + Vector3.up * (box.size.y * .5f));
                Up = transform.up;
                right = transform.right;
                forward = transform.forward;
                halfWidth = Mathf.Abs(transform.lossyScale.x) * box.size.x * .5f;
                halfLength = Mathf.Abs(transform.lossyScale.z) * box.size.z * .5f;
            }

            internal bool TryGetRollingPoint(Vector3 contact, Vector3 hub, Vector3 axis,
                Vector3 radial, float radius, Vector2 tread, out Vector3 point)
            {
                // Use the continuous circle on the top face, keeping the lateral
                // position of each contact so the tread supports the car across its width.
                // The solver still owns separation and impulse. Edges keep their native contacts.
                float across = Mathf.Clamp(Vector3.Dot(contact - hub, axis), tread.x, tread.y);
                point = hub + axis * across - radial * radius;
                const float margin = 1.5f * PartSpec.Millimeter;
                return Vector3.Dot(hub - center, Up) > 0 &&
                    Mathf.Abs(Vector3.Dot(contact - center, Up)) < margin &&
                    InsideFace(contact - center, margin) && InsideFace(point - center, margin);
            }

            bool InsideFace(Vector3 point, float margin) =>
                Mathf.Abs(Vector3.Dot(point, right)) < halfWidth - margin &&
                Mathf.Abs(Vector3.Dot(point, forward)) < halfLength - margin;
        }

        void OnCollisionEnter(Collision hit) => UpdateContact(hit);
        void OnCollisionStay(Collision hit) => UpdateContact(hit);

        void UpdateContact(Collision hit)
        {
            if (hit.contactCount == 0) return;
            var surface = hit.collider.GetComponent<TrackSurfaceTag>();
            TrackSurface track = surface == null ? TrackSurface.Asphalt : surface.Surface;
            EntityId groundId = hit.collider.GetEntityId();
            ContactTraction traction = profile.TractionOn(track, CompressionMm);
            float peak = 0, sliding = 0, lateralScale = 1;
            contactShear.TryGetValue(groundId, out float shear);
            if (pneumaticTrail > 0)
                GripCoefficients(profile, track, traction, shear, tireGrip, out peak, out sliding, out lateralScale);
            float roughness = track switch
            {
                TrackSurface.Dirt or TrackSurface.Sand => 1,
                TrackSurface.Grass => .65f,
                TrackSurface.WetGrass => .48f,
                TrackSurface.PackedSand => .74f,
                TrackSurface.Mud => .58f,
                TrackSurface.Glass or TrackSurface.Plastic or TrackSurface.Ice => 0,
                _ => .3f
            };
            float resistance = GamePreferences.Current.RollingResistance;
            float loss = profile.RollingResistance(track) * resistance;
            float support = 0;
            Vector3 up = Physics.gravity.sqrMagnitude > 0 ? -Physics.gravity.normalized : Vector3.up;
            Rigidbody wheel = tire.attachedRigidbody;
            Rigidbody ground = hit.rigidbody;
            // Sinkage resists translation across a deformable bed, even with locked
            // wheels. Keep tire hysteresis as a rolling moment, without counting it twice.
            float soil = 0, ploughing = 0;
            if (ground == null && traction.GroundDepth > 0)
            {
                // Approximate a linear pressure-depth law. Contact length varies
                // as sqrt(radius * depth), so load varies as width * sqrt(R) * depth^1.5.
                // Reference bed depth is specified at 0.4 N, 10 mm tread, 15 mm radius.
                float width = Mathf.Max(tread.y - tread.x, PartSpec.Millimeter);
                float relativeLoad = normalLoad / .4f * (10 * PartSpec.Millimeter / width)
                    * Mathf.Sqrt(15 * PartSpec.Millimeter / radius);
                // Slip digs into the bed. Use the fraction of travel spent slipping
                // to interpolate between rolling and full excavation (estimated 2x).
                float slip = Mathf.Abs(LongitudinalSlip);
                // On wet turf the tread slides over flattened blades. The root mat
                // still flexes under load but wheelspin does not excavate loose soil.
                float digging = track == TrackSurface.WetGrass ? 0 : slip / (slip + RollingSpeed + .05f * PartSpec.UnitsPerMeter);
                float depth = Mathf.Min(.5f * radius,
                    traction.GroundDepth * Mathf.Pow(relativeLoad, 2f / 3f) * (1 + digging));
                float compaction = Mathf.Max(0, loss - profile.RollingLoss * resistance);
                loss -= compaction;
                soil = compaction * Mathf.Sqrt(depth / traction.GroundDepth * (15 * PartSpec.Millimeter / radius));
                // Side resistance acts on the immersed wall, relative to tread width.
                // Effective passive pressure tan²(45° + phi/2), with estimated
                // phi of 35° for packed dirt and 30° for looser ground.
                // Shear mobilizes the side force, which is bounded by the normal load.
                float passivePressure = track switch
                {
                    TrackSurface.Dirt => 3.69f,
                    TrackSurface.PackedSand => 3.4f,
                    // Flattened wet blades and saturated soil offer little side support.
                    TrackSurface.WetGrass or TrackSurface.Mud => 1f,
                    _ => 3f
                };
                ploughing = Mathf.Min(1, passivePressure * depth / width) * shear;
            }
            Vector3 axis = wheel.rotation * Vector3.right;
            Vector3 spin = axis * Vector3.Dot(wheel.angularVelocity, axis);
            float normalImpulse = 0, slipSpeed = 0, roadSpeed = 0;
            for (int i = 0; i < hit.contactCount; i++)
            {
                ContactPoint contact = hit.GetContact(i);
                Vector3 normal = contact.normal;
                float alignment = surface?.SupportsInversion == true ?
                    Mathf.Sqrt(normal.y * normal.y + normal.z * normal.z) : Vector3.Dot(normal, up);
                support = Mathf.Max(support, alignment);
                if (alignment <= MinimumSupport) continue;
                float axial = Vector3.Dot(normal, axis);
                float radial = Mathf.Sqrt(Mathf.Max(0, 1 - axial * axial));
                float load = Mathf.Abs(Vector3.Dot(contact.impulse, normal)) * radial;
                rollingImpulse += load * loss * (radius - CompressionMm * PartSpec.Millimeter);
                if (load <= 0 || radial < .1f) continue;

                Vector3 relativeVelocity = wheel.GetPointVelocity(contact.point);
                if (ground != null) relativeVelocity -= ground.GetPointVelocity(contact.point);
                Vector3 forward = Vector3.Cross(axis, normal) / radial;
                float forwardSlip = Vector3.Dot(relativeVelocity, forward);
                longitudinalSlipImpulse -= forwardSlip * load;
                supportedImpulse += load;
                Vector3 treadVelocity = Vector3.Cross(spin, contact.point - wheel.position);
                Vector3 travelVelocity = relativeVelocity - treadVelocity;
                Vector3 across = (axis - axial * normal) / radial;
                float alongSpeed = Vector3.Dot(travelVelocity, forward);
                float sideSlip = Vector3.Dot(travelVelocity, across);
                if (soil > 0 || ploughing > 0)
                {
                    Vector3 motion = forward * alongSpeed + across * sideSlip;
                    float speed = Mathf.Max(motion.magnitude, .05f * PartSpec.UnitsPerMeter);
                    terrainImpulse -= (motion * soil + across * (sideSlip * ploughing)) * (load / speed);
                }
                drivingAudioImpulse += new Vector3(Mathf.Abs(sideSlip), Mathf.Abs(alongSpeed), roughness) * load;
                if (pneumaticTrail > 0)
                {
                    float grip = ContactGrip(axis, normal, travelVelocity, treadVelocity, peak, sliding,
                        slipTransition * SlipWidth(profile, CompressionMm), lateralScale, SlipSpeedScale(profile, radius, track));
                    AccumulateAligningImpulse(load * grip, forward, across, alongSpeed, forwardSlip, sideSlip);
                }
                if (surface == null) continue;
                slipSpeed += Vector3.ProjectOnPlane(relativeVelocity, normal).magnitude * load;
                roadSpeed += Vector3.ProjectOnPlane(travelVelocity, normal).magnitude * load;
                normalImpulse += load;
            }
            if (surface != null)
            {
                if (support <= MinimumSupport)
                    contactShear.TryRemove(groundId, out _);
                else if (normalImpulse > 0)
                {
                    contactShear[groundId] = traction.Advance(shear, slipSpeed / normalImpulse,
                        roadSpeed / normalImpulse, radius, Time.fixedDeltaTime);
                }
            }
            contacts[hit.collider] = support;
            UpdateSupport();
        }

        void AccumulateAligningImpulse(float gripImpulse, Vector3 forward, Vector3 across,
            float alongSpeed, float forwardSlip, float sideSlip)
        {
            // ContactPoint.impulse supplies normal load. Estimate tread shear
            // from slip and the same friction budget used by the contact solver.
            float rollSpeed = Mathf.Abs(alongSpeed);
            float rolling = rollSpeed / (rollSpeed + .55f * PartSpec.UnitsPerMeter);
            float slipAngle = Mathf.Atan2(Mathf.Abs(sideSlip), rollSpeed);
            float patch = profile.MaxSquashMm > 0 ? .7f + .6f * Mathf.Sqrt(CompressionMm / profile.MaxSquashMm) : 0;
            float trail = pneumaticTrail * patch * rolling *
                (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, .52f, slipAngle)));
            float slipAtPeak = .06f * Mathf.Max(rollSpeed, .12f * PartSpec.UnitsPerMeter);
            float lateralShare = sideSlip / Mathf.Sqrt(sideSlip * sideSlip + forwardSlip * forwardSlip + slipAtPeak * slipAtPeak);
            Vector3 trailingArm = -forward * (Mathf.Sign(alongSpeed) * trail);
            aligningImpulse += Vector3.Cross(trailingArm, -across * (gripImpulse * lateralShare));
        }

        void OnCollisionExit(Collision hit)
        {
            contacts.Remove(hit.collider);
            contactShear.TryRemove(hit.collider.GetEntityId(), out _);
            UpdateSupport();
        }

        void UpdateSupport()
        {
            Touching = false;
            foreach (float support in contacts.Values)
            {
                if (support <= MinimumSupport) continue;
                Touching = true;
                break;
            }
        }

        internal static float InverseSpinInertia(Rigidbody wheel)
        {
            Vector3 axis = Quaternion.Inverse(wheel.inertiaTensorRotation) * Vector3.right;
            Vector3 moments = wheel.inertiaTensor;
            return axis.x * axis.x / moments.x + axis.y * axis.y / moments.y + axis.z * axis.z / moments.z;
        }

        internal void ApplyRollingResistance(Rigidbody wheel, float dt)
        {
            // Journal drag is proportional to the load at the pin, not the tire radius.
            const float pinRadius = 1.6f * PartSpec.Millimeter;
            const float journalFriction = .12f;
            BearingImpulse = Touching ? supportedImpulse * journalFriction * pinRadius : 0;
            if (Touching && terrainImpulse.sqrMagnitude > 0)
            {
                Vector3 v = wheel.linearVelocity;
                float work = -Vector3.Dot(terrainImpulse, v);
                if (work > 0)
                    wheel.AddForce(terrainImpulse * Mathf.Min(1, wheel.mass * work / terrainImpulse.sqrMagnitude), ForceMode.Impulse);
            }
            terrainImpulse = Vector3.zero;
            float impulse = rollingImpulse;
            rollingImpulse = 0;
            float inverseSupport = Touching && supportedImpulse > 0 ? 1 / supportedImpulse : 0;
            LongitudinalSlip = inverseSupport > 0 ? longitudinalSlipImpulse / supportedImpulse : 0;
            Vector3 audioMotion = drivingAudioImpulse * inverseSupport;
            LateralSlip = audioMotion.x;
            RollingSpeed = audioMotion.y;
            SurfaceRoughness = audioMotion.z;
            normalLoad = Touching ? supportedImpulse / (dt * PartSpec.UnitsPerMeter * SimulationScale.Active.MassFactor) : 0;
            if (profile.StiffnessNPerMm > 0 && published != null)
            {
                // Impulse -> normalized newtons. A bounded first-order response prevents
                // an impact from instantly changing the contact radius by a whole sidewall.
                float target = Mathf.Min(profile.MaxSquashMm, normalLoad / profile.StiffnessNPerMm);
                float blend = dt / (dt + .001f * profile.RelaxationMs);
                published.CompressionMm += blend * (target - published.CompressionMm);
            }
            supportedImpulse = 0;
            longitudinalSlipImpulse = 0;
            drivingAudioImpulse = Vector3.zero;
            if (pneumaticTrail > 0)
            {
                // Relax the tread response over a few steps so the tire and
                // the joint do not correct the same contact in a single spike.
                aligningTorque = Touching
                    ? Vector3.Lerp(aligningTorque, aligningImpulse / dt, dt / (dt + .001f * profile.RelaxationMs))
                    : Vector3.zero;
                if (aligningTorque.sqrMagnitude > 1e-8f) wheel.AddTorque(aligningTorque);
            }
            aligningImpulse = Vector3.zero;
            if (impulse <= 0 || !Touching) return;
            Vector3 axis = wheel.rotation * Vector3.right;
            float inverseInertia = InverseSpinInertia(wheel);
            float spin = Vector3.Dot(wheel.angularVelocity, axis);
            // Rolling resistance dissipates energy and cannot reverse the wheel.
            float stoppingImpulse = Mathf.Abs(spin) / inverseInertia;
            wheel.AddTorque(-Mathf.Sign(spin) * axis * (Mathf.Min(impulse, stoppingImpulse) / dt));
        }
    }
}

