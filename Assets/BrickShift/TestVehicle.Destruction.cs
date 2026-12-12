using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace BrickShift
{
    public sealed partial class TestVehicle
    {
        const float MinimumImpactSpeed = .65f * PartSpec.UnitsPerMeter;
        const float MinimumImpactImpulse = .075f;
        internal const float PressureResponseTime = .040f;
        const float ImpactResponseTime = .0035f;
        const float LegacyContactContinuationTime = .010f;
        const float SplitPenetrationTolerance = .05f * PartSpec.Millimeter;
        static readonly ProfilerMarker ResolveMarker = new("BrickShift.ResolveImpact");
        static readonly ProfilerMarker SplitMarker = new("BrickShift.SplitFragments");

        sealed class Fragment
        {
            public Rigidbody Body;
            public List<int> Parts;
            public float Mass;
            public int ShockUntil;
            public readonly Dictionary<(Rigidbody, Component), PairLoad> Pairs = new();
            public readonly List<VehicleStrength.Load> Impacts = new();
            public readonly List<int> SupportedParts = new();
        }

        sealed class PairLoad
        {
            public float NormalImpulse;
            public float ClosingSpeed;
            public float Elapsed;
            public readonly List<VehicleStrength.Load> Loads = new();
        }

        readonly struct ContactMotion
        {
            readonly Rigidbody body;
            readonly Vector3 center, linearCorrection, angularCorrection;

            public ContactMotion(Component participant, Vector3 linear, Vector3 angular)
            {
                body = participant as Rigidbody;
                center = body != null ? body.worldCenterOfMass :
                    participant is ArticulationBody articulation ? articulation.worldCenterOfMass : Vector3.zero;
                // GetPointVelocity reads the live body. Restore the velocities measured by
                // the collision so an inelastic stop does not erase the approach speed.
                linearCorrection = body != null ? linear - body.linearVelocity : linear;
                angularCorrection = body != null ? angular - body.angularVelocity : angular;
            }

            public Vector3 AtPoint(Vector3 point) =>
                (body != null ? body.GetPointVelocity(point) : Vector3.zero) +
                linearCorrection + Vector3.Cross(angularCorrection, point - center);
        }

        internal readonly struct BrokenMount
        {
            public readonly int PartA, PartB;
            public readonly Transform A, B;
            public readonly Vector3 PointA, PointB;
            public readonly float LoadRatio;

            public BrokenMount(VehiclePart a, VehiclePart b, Transform viewA, Transform viewB, int mountA, int mountB, float loadRatio)
            {
                (PartA, PartB, A, B) = (a.Id, b.Id, viewA, viewB);
                LoadRatio = loadRatio;
                PointA = a.LocalMount(mountA).Position;
                PointB = b.LocalMount(mountB).Position;
            }
        }

        internal readonly struct RecoveringMount
        {
            public readonly Transform Part;
            public readonly Vector3 LocalPoint;
            public readonly float Recovery;
            public readonly bool Opening;

            public RecoveringMount(Transform part, Vector3 localPoint, float recovery, bool opening = false) =>
                (Part, LocalPoint, Recovery, Opening) = (part, localPoint, recovery, opening);
        }

        readonly Dictionary<int, int> partIndex = new();
        readonly Dictionary<Collider, int> colliderParts = new();
        readonly List<Fragment> fragments = new();
        readonly List<Fragment> legacyPending = new();
        readonly Stack<PairLoad> freePairs = new();
        readonly List<(Rigidbody, Component)> finishedPairs = new();
        readonly List<VehicleStrength.Fastener> failures = new();
        readonly List<List<int>> groups = new();
        readonly List<BrokenMount> brokenMounts = new();
        readonly HashSet<(int, int)> fixedAxles = new();
        readonly Dictionary<(int, int), RunningWheel> unpairedHubs = new();
        readonly HashSet<int> masonryImpactParts = new();
        readonly List<(Collider Shape, Bounds Bounds, Fragment Owner)> splitShapes = new();
        readonly List<(Collider A, Collider B)> overlappingSplitContacts = new();
        VehicleStrength strength;
        Transform[] partViews;
        Collider[][] solidColliders;
        RunningWheel[] wheelsByPart;
        Fragment[] partFragments;
        Vector3[] supportForce, supportMoment;
        bool[] hasSupport;
        double pressureSampleTime;
        int legacyImpactStep = 1;
        Fragment main;
        int controlRootPart = -1;
        bool playerControlled;
        bool frozenAtStart;

        internal IReadOnlyList<BrokenMount> BrokenMounts => brokenMounts;

        internal void CollectRecoveringMounts(List<RecoveringMount> mounts, double time)
        {
            if (strength == null) return;
            if (ShowsProgressiveRelease)
            {
                AddOpeningMounts(mounts, time);
                return;
            }
            var recovering = strength.RecoveringFasteners(time);
            for (int i = 0; i < recovering.Count; i++)
            {
                VehicleStrength.Fastener f = recovering[i];
                mounts.Add(new RecoveringMount(partViews[f.A], strength.Parts[f.A].LocalMount(f.MountA).Position,
                    VehicleStrength.SeatingRecovery(f, time)));
            }
        }

        internal int ImpactPartId(Collider collider) =>
            collider != null && colliderParts.TryGetValue(collider, out int part) ? strength.Parts[part].Id : 0;
        internal int FragmentCount => fragments.Count;
        internal float LastFractureTime { get; private set; } = float.NegativeInfinity;
        internal bool SimulatedSeparately { get; set; }
        internal bool IsTrackStructure { get; set; }
        internal bool LocalMasonryFracture { get; set; }
        internal TrackDebrisSleep DebrisSleep { get; set; }
        internal event System.Action<Collider> CollisionEntered;
        internal event System.Action<Collision> ImpactEntered;

        internal Bounds ChaseBounds { get; private set; }
        internal bool ChaseTargetIsWheel { get; private set; }

        void UpdateChaseBounds()
        {
            List<int> parts = main.Parts;
            VehiclePart first = strength.Parts[parts[0]];
            ChaseTargetIsWheel = parts.Count == 1 && first.IsWheel;
            if (ChaseTargetIsWheel)
            {
                // A loose tire's body frame spins and its origin is already at the hub.
                ChaseBounds = new Bounds(Vector3.zero, Vector3.one * (2 * first.Spec.Radius));
                return;
            }

            Bounds bounds = first.Bounds;
            for (int i = 1; i < parts.Count; i++)
                bounds.Encapsulate(strength.Parts[parts[i]].Bounds);
            ChaseBounds = bounds;
        }

        public Vector3 FollowCenter => GetFollowCenter();

        internal Vector3 GetFollowCenter(bool renderPose = false)
        {
            Vector3 Center(Rigidbody rb) => renderPose
                ? rb.transform.TransformPoint(rb.centerOfMass) : rb.worldCenterOfMass;
            Vector3 center = Center(main.Body) * main.Body.mass;
            float mass = main.Body.mass;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Fragment != main || wheel.Tire == main.Body) continue;
                center += Center(wheel.Tire) * wheel.Tire.mass;
                mass += wheel.Tire.mass;
                if (wheel.Knuckle == null) continue;
                center += Center(wheel.Knuckle) * wheel.Knuckle.mass;
                mass += wheel.Knuckle.mass;
            }
            foreach (ArticulatedMember member in articulated)
            {
                if (partFragments[member.Part] != main) continue;
                center += Center(member.Body) * member.Body.mass;
                mass += member.Body.mass;
            }
            return center / mass;
        }

        void InitializeStrength(VehicleAssembly assembly)
        {
            int count = assembly.Parts.Count;
            partIndex.EnsureCapacity(count);
            colliderParts.EnsureCapacity(count);
            main = new Fragment { Parts = new List<int>(count), Mass = assembly.Mass };
            fragments.Add(main);
            partViews = new Transform[count];
            solidColliders = new Collider[count][];
            wheelsByPart = new RunningWheel[count];
            partFragments = new Fragment[count];
            supportForce = new Vector3[count];
            supportMoment = new Vector3[count];
            hasSupport = new bool[count];
            int rootPriority = 0, fallback = -1;
            bool hasWheels = false;
            for (int i = 0; i < count; i++)
            {
                VehiclePart part = assembly.Parts[i];
                partIndex.Add(part.Id, i);
                main.Parts.Add(i);
                partFragments[i] = main;
                hasWheels |= part.IsWheel;
                if (!part.IsWheel && part.Spec.Shape != PartShape.Axle &&
                    (fallback < 0 || part.Kind == PartKind.Chassis)) fallback = i;
                int priority = ControlRootPriority(part);
                if (priority > rootPriority || (priority != 0 && priority == rootPriority &&
                    part.Id < assembly.Parts[controlRootPart].Id))
                {
                    controlRootPart = i;
                    rootPriority = priority;
                }
            }
            // Without a designated seat, keep control on the chassis. Counting
            // driven wheels after a split can otherwise promote a loose axle.
            if (controlRootPart < 0 && !IsTrackStructure && hasWheels) controlRootPart = fallback;
            strength = new VehicleStrength(assembly, partIndex) { OpeningAnchorPart = controlRootPart };
            UpdateChaseBounds();
        }

        static int ControlRootPriority(VehiclePart part)
        {
            if (part.IsWheel) return 0;
            if (part.IsControlRoot) return 2;
            foreach (Mount mount in part.Spec.Mounts)
                if (mount.Kind == MountKind.Seat) return 1;
            return 0;
        }

        void OnDestroy() => strength?.Dispose();

        float LowestPointClearance(VehicleAssembly assembly, Vector3 up)
        {
            float bottom = float.PositiveInfinity;
            Vector3 down = Quaternion.Inverse(transform.rotation) * -up;
            foreach (VehiclePart part in assembly.Parts)
            {
                Vector3 normal = part.LocalVector(Quaternion.Inverse(part.Rotation) * down);
                float center = Vector3.Dot(down, part.Position);
                if (part.IsWheel)
                {
                    foreach (Vector3 vertex in art.TireCollisionMesh(part.Spec).vertices)
                        bottom = Mathf.Min(bottom, -center - Vector3.Dot(normal, vertex));
                    continue;
                }
                Vector3 abs = new(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
                foreach (Bounds volume in part.Spec.Volumes)
                    bottom = Mathf.Min(bottom, -center - Vector3.Dot(normal, volume.center) -
                        Vector3.Dot(abs, volume.extents));
            }
            return -bottom;
        }

        void RegisterPart(int id, Transform view)
        {
            int i = partIndex[id];
            partViews[i] = view;
            solidColliders[i] = view.GetComponentsInChildren<Collider>();
            foreach (Collider collider in solidColliders[i])
                colliderParts.Add(collider, i);
        }

        void Listen(Rigidbody target) => target.gameObject.AddComponent<VehicleImpactReceiver>().Vehicle = this;

        internal bool TryPick(RaycastHit hit, out int id, out Vector3 point, out Vector3 direction)
        {
            if (colliderParts.TryGetValue(hit.collider, out int i))
            {
                id = strength.Parts[i].Id;
                Rigidbody struckBody = hit.collider.attachedRigidbody;
                Transform part = partViews[i];
                Vector3 inBody = Quaternion.Inverse(struckBody.rotation) * (hit.point - struckBody.position);
                point = Quaternion.Inverse(part.localRotation) * (inBody - part.localPosition);
                direction = transform.InverseTransformDirection(-hit.normal);
                return true;
            }
            id = 0;
            point = direction = default;
            return false;
        }

        internal Vector3 WorldPoint(int id, Vector3 localPoint) => partViews[partIndex[id]].TransformPoint(localPoint);

        internal void Strike(int id, Vector3 partPoint, Vector3 localDirection, float newtons)
        {
            if (!partIndex.TryGetValue(id, out int i) || newtons <= 0) return;
            ReleaseFromStart();
            Fragment fragment = partFragments[i];
            if (fragment.Body == null || !fragment.Body.gameObject.activeInHierarchy) return;
            if (StudRelease == StudReleaseMode.Individual && fragment.Impacts.Count != 0)
            {
                legacyPending.Remove(fragment);
                ResolveLegacyContacts(fragment);
                fragment = partFragments[i];
            }
            else if (fragment.Pairs.Count != 0)
            {
                ResolveContacts(fragment, Time.fixedDeltaTime, false, flush: true);
                fragment = partFragments[i];
            }
            Rigidbody struckBody = wheelsByPart[i]?.Tire ?? fragment.Body;
            Transform struckPart = partViews[i];
            Vector3 point = struckBody.position +
                struckBody.rotation * (struckPart.localPosition + struckPart.localRotation * partPoint);
            SimulationScale scale = SimulationScale.Active;
            Vector3 force = transform.TransformDirection(localDirection) * newtons;
            float duration = .01f / scale.TimeFactor;
            Vector3 impulse = force * (duration * PartSpec.UnitsPerMeter);
            if (fragment.Parts.Count > 1)
            {
                Quaternion intoFragment = Quaternion.Inverse(fragment.Body.rotation);
                ClearSupport(fragment);
                fragment.Impacts.Add(VehicleStrength.Load.AtPoint(i, intoFragment * force / scale.ForceFactor,
                    intoFragment * (point - fragment.Body.position)));
                if (LocalMasonryFracture && StudRelease != StudReleaseMode.Individual) masonryImpactParts.Add(i);
                ResolveImpact(fragment, 1, duration);
                SyncOpeningPoses();
            }
            (wheelsByPart[i]?.Tire ?? ClosestArticulatedBody(i, point) ?? partFragments[i].Body)
                .AddForceAtPosition(impulse, point, ForceMode.Impulse);
        }

        internal void RecordCollisionEnter(Collision collision)
        {
            ImpactEntered?.Invoke(collision);
            CollisionEntered?.Invoke(collision.collider);
            RecordImpact(collision);
        }

        internal void RecordImpact(Collision collision)
        {
            if (collision.contactCount == 0) return;
            if (StudRelease == StudReleaseMode.Individual)
            {
                RecordLegacyImpact(collision);
                return;
            }
            Rigidbody body = collision.thisRigidbody;
            Component otherBody = collision.body;
            var pairKey = (body, otherBody ?? collision.collider);
            ContactMotion motion = default, otherMotion = default;
            Fragment current = null;
            PairLoad pair = null;
            Quaternion local = default;
            Vector3 origin = default;
            float inverseMassScale = 1 / SimulationScale.Active.MassFactor;
            for (int j = 0, count = collision.contactCount; j < count; j++)
            {
                ContactPoint contact = collision.GetContact(j);
                Vector3 impulse = contact.impulse * inverseMassScale;
                if (impulse.sqrMagnitude < 1e-10f) continue;
                if (!colliderParts.TryGetValue(contact.thisCollider, out int i)) continue;
                Fragment fragment = partFragments[i];
                if (fragment.Parts.Count <= 1 ||
                    (colliderParts.TryGetValue(contact.otherCollider, out int other) && partFragments[other] == fragment)) continue;
                if (current != fragment)
                {
                    if (current == null)
                    {
                        motion = new ContactMotion(body, collision.thisLinearVelocity, collision.thisAngularVelocity);
                        otherMotion = new ContactMotion(otherBody, collision.linearVelocity, collision.angularVelocity);
                    }
                    current = fragment;
                    local = Quaternion.Inverse(fragment.Body.rotation);
                    origin = fragment.Body.position;
                    if (!fragment.Pairs.TryGetValue(pairKey, out pair))
                    {
                        pair = freePairs.Count > 0 ? freePairs.Pop() : new PairLoad();
                        fragment.Pairs.Add(pairKey, pair);
                    }
                }
                float normalImpulse = Vector3.Dot(impulse, contact.normal);
                Vector3 relative = otherMotion.AtPoint(contact.point) - motion.AtPoint(contact.point);
                pair.NormalImpulse += Mathf.Abs(normalImpulse);
                pair.ClosingSpeed = Mathf.Max(pair.ClosingSpeed, Vector3.Dot(relative, contact.normal));
                if (normalImpulse < 0) impulse = -impulse;
                pair.Loads.Add(VehicleStrength.Load.AtPoint(i, local * impulse, local * (contact.point - origin)));
            }
        }

        internal void ResolvePendingImpacts()
        {
            RestoreSeparatedContacts();
            if (StudRelease == StudReleaseMode.Individual)
            {
                ResolveLegacyImpacts();
                return;
            }
            float step = Time.fixedDeltaTime;
            pressureSampleTime += step;
            bool samplePressure = pressureSampleTime >= PressureResponseTime;
            if (samplePressure) pressureSampleTime %= PressureResponseTime;
            for (int i = 0, count = fragments.Count; i < count; i++)
            {
                Fragment fragment = fragments[i];
                if (fragment.Pairs.Count != 0 || fragment.SupportedParts.Count != 0)
                    ResolveContacts(fragment, step, samplePressure);
            }
            SyncOpeningPoses();
        }

        static float ImpactShare(float closingSpeed, float normalImpulse) =>
            Mathf.SmoothStep(0, 1, (closingSpeed - MinimumImpactSpeed) / MinimumImpactSpeed) *
            Mathf.SmoothStep(0, 1, normalImpulse / MinimumImpactImpulse - .5f);

        void ResolveContacts(Fragment fragment, float step, bool samplePressure, bool flush = false)
        {
            // Integrate a first-order pressure response over the actual sample duration.
            // A steady force has the same response in elapsed seconds at any physics step.
            float decay = Mathf.Exp(-step / PressureResponseTime);
            foreach (int part in fragment.SupportedParts)
            {
                supportForce[part] *= decay;
                supportMoment[part] *= decay;
            }
            float peakShare = 0;
            foreach (var (key, pair) in fragment.Pairs)
            {
                pair.Elapsed += step;
                // PhysX can report a short collision over several substeps. Keep summing
                // the same pair's impulse until a full response interval is available.
                if (!flush && pair.ClosingSpeed > MinimumImpactSpeed && pair.Elapsed < ImpactResponseTime)
                    continue;

                float share = ImpactShare(pair.ClosingSpeed, pair.NormalImpulse);
                peakShare = Mathf.Max(peakShare, share);
                ApplyPairLoad(fragment, pair, share);
                finishedPairs.Add(key);
            }
            foreach (var key in finishedPairs)
            {
                fragment.Pairs.Remove(key, out PairLoad pair);
                RecyclePair(pair);
            }
            finishedPairs.Clear();

            bool impact = fragment.Impacts.Count != 0;
            for (int i = fragment.SupportedParts.Count - 1; i >= 0; i--)
            {
                int part = fragment.SupportedParts[i];
                if (supportForce[part].sqrMagnitude < 1e-8f && supportMoment[part].sqrMagnitude < 1e-8f)
                {
                    hasSupport[part] = false;
                    supportForce[part] = supportMoment[part] = Vector3.zero;
                    fragment.SupportedParts[i] = fragment.SupportedParts[^1];
                    fragment.SupportedParts.RemoveAt(fragment.SupportedParts.Count - 1);
                    continue;
                }
                if (samplePressure || impact)
                    fragment.Impacts.Add(new VehicleStrength.Load(part, supportForce[part], supportMoment[part]));
            }
            if (fragment.Impacts.Count != 0)
            {
                float duration = samplePressure
                    ? Mathf.Lerp(PressureResponseTime, ImpactResponseTime, peakShare)
                    : ImpactResponseTime;
                ResolveImpact(fragment, 1, duration);
            }
        }

        void ApplyPairLoad(Fragment fragment, PairLoad pair, float share)
        {
            // The graph uses force limits. For a short collision, comparing J / tau to
            // those limits is equivalent to using impulse limits F_limit * tau.
            float impulseScale = share / (PartSpec.UnitsPerMeter * ImpactResponseTime);
            float pressureScale = (1 - share) * (1 - Mathf.Exp(-pair.Elapsed / PressureResponseTime)) /
                (PartSpec.UnitsPerMeter * pair.Elapsed);
            foreach (VehicleStrength.Load load in pair.Loads)
            {
                if (share > 0)
                {
                    fragment.Impacts.Add(new VehicleStrength.Load(load.Part, load.Applied * impulseScale,
                        load.Moment * impulseScale));
                    if (LocalMasonryFracture) masonryImpactParts.Add(load.Part);
                }
                if (share >= 1) continue;
                int part = load.Part;
                if (!hasSupport[part]) fragment.SupportedParts.Add(part);
                hasSupport[part] = true;
                supportForce[part] += load.Applied * pressureScale;
                supportMoment[part] += load.Moment * pressureScale;
            }
        }

        void RecyclePair(PairLoad pair)
        {
            pair.Loads.Clear();
            pair.NormalImpulse = pair.ClosingSpeed = pair.Elapsed = 0;
            freePairs.Push(pair);
        }

        void ClearSupport(Fragment fragment)
        {
            foreach (int part in fragment.SupportedParts)
            {
                hasSupport[part] = false;
                supportForce[part] = supportMoment[part] = Vector3.zero;
            }
            fragment.SupportedParts.Clear();
        }

        void ResolveImpact(Fragment fragment, float loadScale, float duration)
        {
            using var scope = ResolveMarker.Auto();
            failures.Clear();
            Quaternion toFragment = Quaternion.Inverse(fragment.Body.rotation);
            foreach (int i in fragment.Parts)
            {
                RunningWheel wheel = wheelsByPart[i];
                if (wheel?.Bearing == null || (wheel.Steering == null && !wheel.HubMoved)) continue;
                strength.UpdateHubPose(i, toFragment * (wheel.Tire.worldCenterOfMass - fragment.Body.position),
                    toFragment * (wheel.Tire.rotation * Vector3.right), wheel.MountRotation, wheel.MountOffset);
                wheel.HubMoved = !wheel.MountRotation.Equals(Quaternion.identity) || !wheel.MountOffset.Equals(Vector3.zero);
            }
            double time = Time.fixedTimeAsDouble;
            if (masonryImpactParts.Count != 0)
            {
                strength.ResolveMasonryImpact(fragment.Parts, fragment.Impacts, loadScale, time, duration,
                    failures, masonryImpactParts);
                masonryImpactParts.Clear();
            }
            else strength.Resolve(fragment.Parts, fragment.Impacts, loadScale, time, duration, failures);
            fragment.Impacts.Clear();
            if (failures.Count == 0) return;
            foreach (VehicleStrength.Fastener f in failures)
                brokenMounts.Add(new BrokenMount(strength.Parts[f.A], strength.Parts[f.B],
                    partViews[f.A], partViews[f.B], f.MountA, f.MountB, strength.LoadRatio(f, time)));
            strength.Partition(fragment.Parts, groups);
            BrickAudio.Break(failures.Count, fragment.Mass);
            if (groups.Count > 1)
            {
                Separate(fragment);
            }
        }

        void Separate(Fragment original)
        {
            using var scope = SplitMarker.Auto();
            LastFractureTime = Time.time;
            original.ShockUntil = 0;
            ClearSupport(original);
            foreach (PairLoad pair in original.Pairs.Values) RecyclePair(pair);
            original.Pairs.Clear();
            Rigidbody source = original.Body;
            Vector3 position = source.position, center = source.worldCenterOfMass;
            Quaternion rotation = source.rotation.normalized;
            Vector3 linear = source.linearVelocity, angular = source.angularVelocity;
            List<int> formerParts = original.Parts;
            List<int> retained = null;
            int root = controlRootPart;
            bool containsRoot = HasControlRoot && partFragments[root] == original;
            foreach (List<int> group in groups)
            {
                if (group.Count == 1 && wheelsByPart[group[0]] != null) continue;
                retained ??= group;
                if (!containsRoot || !group.Contains(root)) continue;
                retained = group;
                break;
            }
            foreach (List<int> group in groups)
            {
                bool standaloneWheel = group.Count == 1 && wheelsByPart[group[0]] != null;
                Fragment fragment = group == retained ? original : new Fragment();
                if (fragment != original) fragments.Add(fragment);
                fragment.Parts = group;
                fragment.Mass = 0;
                if (standaloneWheel)
                {
                    ReleaseWheel(wheelsByPart[group[0]]);
                    fragment.Body = wheelsByPart[group[0]].Tire;
                }
                else if (fragment != original)
                {
                    fragment.Body = JointBody("Detached fragment", Vector3.zero, Quaternion.identity, .001f);
                    if (IsTrackStructure)
                    {
                        fragment.Body.automaticCenterOfMass = false;
                        fragment.Body.automaticInertiaTensor = false;
                    }
                    Vector3 origin = position;
                    Quaternion orientation = rotation;
                    if (visibleOpenings.Count > 0 && !IsTrackStructure)
                    {
                        // The lowest index becomes the fixed side of this new
                        // branch. Carry its last opening into the rigid body.
                        int reference = int.MaxValue;
                        foreach (int i in group) reference = Mathf.Min(reference, i);
                        if (visibleOpenings.TryGetValue(reference, out var pose))
                        {
                            origin += rotation * pose.Offset;
                            orientation *= pose.Rotation;
                            foreach (int i in group)
                                if (wheelsByPart[i] is RunningWheel wheel)
                                    wheel.MountRotation = Quaternion.Inverse(pose.Rotation) * wheel.MountRotation;
                        }
                    }
                    fragment.Body.transform.SetPositionAndRotation(origin, orientation);
                    fragment.Body.position = origin;
                    fragment.Body.rotation = orientation;
                    fragment.Body.solverIterations = 10;
                    fragment.Body.solverVelocityIterations = 4;
                    // A standalone track brick has no seam to load and no vehicle event subscribers.
                    if (IsTrackStructure && group.Count == 1) fragment.Body.gameObject.AddComponent<BrickImpactAudio>();
                    else Listen(fragment.Body);
                }

                foreach (int i in group)
                {
                    partFragments[i] = fragment;
                    fragment.Mass += StructureGrams(i);
                    if (wheelsByPart[i] == null && fragment != original)
                        partViews[i].SetParent(fragment.Body.transform, false);
                }

                if (!standaloneWheel)
                {
                    SetMassProperties(fragment);
                    fragment.Body.angularVelocity = angular;
                    fragment.Body.linearVelocity = linear + Vector3.Cross(angular, fragment.Body.worldCenterOfMass - center);
                }
            }

            foreach (ArticulatedMember member in articulated)
                if (formerParts.Contains(member.Part))
                    partFragments[member.Part].Mass += member.Grams;
            ReconnectArticulations();
            foreach (int i in formerParts)
            {
                RunningWheel wheel = wheelsByPart[i];
                if (wheel == null) continue;
                wheel.Fragment = partFragments[i];
            }
            Fragment previousMain = main;
            SelectMainFragment();
            SyncOpeningPoses(reconnect: true);
            UpdateWheelGeometry();
            ProtectSplitContacts(formerParts);
            UpdateChaseBounds();
            if (DebrisSleep != null)
            {
                foreach (List<int> group in groups) TrackFragment(partFragments[group[0]]);
                if (previousMain != original && previousMain != main) TrackFragment(previousMain);
                if (!IsTrackStructure) DebrisSleep.ForgetFragment(main.Body);
            }
        }

        void TrackFragment(Fragment fragment)
        {
            // Leave wheel contacts, articulated joints and the driven chassis to PhysX.
            if (fragment == main && !IsTrackStructure) return;
            foreach (ArticulatedMember member in articulated)
                if (partFragments[member.Part] == fragment) return;
            Vector3 center = fragment.Body.centerOfMass;
            float radius = 0;
            foreach (int index in fragment.Parts)
            {
                if (wheelsByPart[index] != null) return;
                Bounds box = strength.Parts[index].Bounds;
                radius = Mathf.Max(radius, (box.center - center).magnitude + box.extents.magnitude);
            }
            DebrisSleep.TrackFragment(fragment.Body, fragment.Parts, solidColliders, radius);
        }

        bool HasControlRoot => controlRootPart >= 0 && partViews[controlRootPart] != null &&
            partViews[controlRootPart].gameObject.activeInHierarchy;

        void SelectMainFragment()
        {
            if (HasControlRoot)
            {
                main = partFragments[controlRootPart];
                return;
            }

            Fragment previous = main;
            int bestWheels = -1;
            float bestMass = -1;
            foreach (Fragment fragment in fragments)
            {
                if (fragment.Body == null || !fragment.Body.gameObject.activeInHierarchy) continue;
                int count = 0;
                foreach (int part in fragment.Parts)
                {
                    RunningWheel wheel = wheelsByPart[part];
                    if (wheel?.Axle != null && wheel.AxlePart >= 0 && partFragments[wheel.AxlePart] == fragment &&
                        (wheel.Role & (WheelRole.Steering | WheelRole.Driven)) != 0)
                        count++;
                }
                if (count < bestWheels || (count == bestWheels &&
                    (fragment.Mass < bestMass || (fragment.Mass == bestMass && fragment != previous)))) continue;
                main = fragment;
                bestWheels = count;
                bestMass = fragment.Mass;
            }
        }

        void ProtectSplitContacts(List<int> formerParts)
        {
            Physics.SyncTransforms();
            // Wheel contacts were explicitly ignored while they belonged to one assembly.
            foreach (int i in formerParts)
            {
                RunningWheel wheel = wheelsByPart[i];
                if (wheel == null) continue;
                foreach (int j in formerParts)
                {
                    if (partFragments[i] == partFragments[j]) continue;
                    if (wheelsByPart[j] is RunningWheel other)
                    {
                        if (j < i) continue;
                        CheckSplitContact(wheel.Collider, other.Collider, restore: true);
                    }
                    else
                    {
                        foreach (Collider collider in solidColliders[j])
                            if (collider != null && colliderParts.ContainsKey(collider))
                                CheckSplitContact(wheel.Collider, collider, restore: true);
                    }
                }
            }

            // Shapes that shared a compound can already overlap before PhysX sees them
            // as separate bodies. Check only neighboring shapes in the old fragment.
            foreach (int i in formerParts)
            foreach (Collider shape in solidColliders[i])
                if (IsSolid(shape) && colliderParts.ContainsKey(shape))
                    splitShapes.Add((shape, shape.bounds, partFragments[i]));
            splitShapes.Sort((a, b) => a.Bounds.min.x.CompareTo(b.Bounds.min.x));
            for (int i = 0; i < splitShapes.Count; i++)
            {
                var a = splitShapes[i];
                float end = a.Bounds.max.x;
                for (int j = i + 1; j < splitShapes.Count && splitShapes[j].Bounds.min.x <= end; j++)
                {
                    var b = splitShapes[j];
                    if (a.Owner != b.Owner && a.Bounds.Intersects(b.Bounds) &&
                        !Physics.GetIgnoreCollision(a.Shape, b.Shape))
                        CheckSplitContact(a.Shape, b.Shape, restore: false);
                }
            }
            splitShapes.Clear();
        }

        void CheckSplitContact(Collider a, Collider b, bool restore)
        {
            if (!IsSolid(a) || !IsSolid(b)) return;
            bool penetrating = a.bounds.Intersects(b.bounds) && SplitPenetration(a, b) > SplitPenetrationTolerance;
            if (penetrating) overlappingSplitContacts.Add((a, b));
            if (penetrating || restore)
                Physics.IgnoreCollision(a, b, penetrating);
        }

        void RestoreSeparatedContacts()
        {
            for (int i = overlappingSplitContacts.Count - 1; i >= 0; i--)
            {
                var (a, b) = overlappingSplitContacts[i];
                if (IsSolid(a) && IsSolid(b) && SplitPenetration(a, b) > 0) continue;
                if (a != null && b != null && a.gameObject.activeInHierarchy && b.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(a, b, false);
                overlappingSplitContacts[i] = overlappingSplitContacts[^1];
                overlappingSplitContacts.RemoveAt(overlappingSplitContacts.Count - 1);
            }
        }

        static bool IsSolid(Collider shape) =>
            shape != null && shape.enabled && shape.gameObject.activeInHierarchy && !shape.isTrigger;

        static float SplitPenetration(Collider a, Collider b)
        {
            PhysicsPose(a, out Vector3 positionA, out Quaternion rotationA);
            PhysicsPose(b, out Vector3 positionB, out Quaternion rotationB);
            return Physics.ComputePenetration(a, positionA, rotationA, b, positionB, rotationB, out _, out float depth)
                ? depth : 0;
        }

        static void PhysicsPose(Collider shape, out Vector3 position, out Quaternion rotation)
        {
            Transform view = shape.transform;
            position = view.position;
            rotation = view.rotation;
            Rigidbody body = shape.attachedRigidbody;
            if (body == null) return;
            Quaternion delta = body.rotation * Quaternion.Inverse(body.transform.rotation);
            position = body.position + delta * (position - body.transform.position);
            rotation = delta * rotation;
        }

        void ReleaseWheel(RunningWheel wheel) => ReplaceTireBody(wheel, false);

        static void ConfigureLooseBearingBody(Rigidbody body)
        {
            // Sweep CCD can advance one link independently after projection.
            // Speculative contacts also account for the rotating axle's sweep.
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.solverIterations = 48;
            body.solverVelocityIterations = 16;
        }

        static void LimitJointDrift(ConfigurableJoint joint)
        {
            joint.projectionMode = JointProjectionMode.PositionAndRotation;
            joint.projectionDistance = .1f * PartSpec.Millimeter;
            joint.projectionAngle = .5f;
        }

        // A passive bearing has one free twist and no swing. Unlike HingeJoint,
        // this constraint supports projection after large collision impulses.
        void MakePassive(RunningWheel wheel)
        {
            Vector3 anchor = wheel.Axle.anchor;
            Vector3 pin = wheel.Axle.connectedAnchor;
            Rigidbody host = wheel.Axle.connectedBody;
            if (wheel.Steering != null)
            {
                wheel.Steering.angularYZDrive = default;
                LimitJointDrift(wheel.Steering);
            }
            ReplaceTireBody(wheel, true);
            ConfigureLooseBearingBody(wheel.Tire);
            ConfigureLooseBearingBody(wheel.Fragment.Body);
            if (wheel.Knuckle != null) ConfigureLooseBearingBody(wheel.Knuckle);
            var bearing = wheel.Tire.gameObject.AddComponent<ConfigurableJoint>();
            bearing.autoConfigureConnectedAnchor = false;
            bearing.anchor = anchor;
            bearing.connectedBody = host;
            bearing.connectedAnchor = pin;
            bearing.xMotion = bearing.yMotion = bearing.zMotion = ConfigurableJointMotion.Locked;
            bearing.angularXMotion = ConfigurableJointMotion.Free;
            bearing.angularYMotion = bearing.angularZMotion = ConfigurableJointMotion.Locked;
            LimitJointDrift(bearing);
            wheel.PassiveAxle = bearing;
        }

        void ReplaceTireBody(RunningWheel wheel, bool mounted)
        {
            // Deactivating the old jointed body removes its constraints before the next
            // physics step, including when several fixed steps run in one rendered frame.
            Rigidbody previous = wheel.Tire;
            Rigidbody pivot = mounted ? null : wheel.Knuckle;
            float mass = mounted ? previous.mass : SimulationScale.Active.Kilograms(strength.Parts[wheel.Part].Mass);
            Vector3 linear = previous.linearVelocity * previous.mass;
            if (pivot != null) linear += pivot.linearVelocity * pivot.mass;
            Rigidbody free = JointBody("Detached wheel", Vector3.zero, Quaternion.identity, mass);
            if (mounted) Listen(free);
            else free.gameObject.AddComponent<BrickImpactAudio>();
            SetBearingPose(free, previous.position, previous.rotation.normalized);
            free.angularDamping = previous.angularDamping;
            free.maxAngularVelocity = previous.maxAngularVelocity;
            free.linearVelocity = linear / mass;
            free.angularVelocity = previous.angularVelocity;
            if (!mounted)
            {
                free.solverIterations = 10;
                free.solverVelocityIterations = 4;
            }
            wheel.View.SetParent(free.transform, false);
            if (wheel.WheelVisual != null)
                wheel.WheelVisual.localRotation = Quaternion.identity;
            VehiclePart part = strength.Parts[wheel.Part];
            free.centerOfMass = previous.centerOfMass;
            AssignWheelInertia(free, part, Quaternion.identity);
            wheel.Contact = free.gameObject.AddComponent<TireContact>();
            wheel.Tire = free;
            wheel.Axle = null;
            wheel.PassiveAxle = null;
            if (!mounted)
            {
                wheel.Knuckle = null;
                wheel.Steering = null;
            }
            previous.gameObject.SetActive(false);
            PartSpec spec = part.Spec;
            art.TireCollisionMesh(spec, out Vector2 tread);
            if (part.Mirrored) tread = new Vector2(-tread.y, -tread.x);
            wheel.Contact.Initialize(wheel.Collider, spec.TireTuning, wheel.Radius, tread, wheel.Steering != null);
            Destroy(previous.gameObject);
            if (pivot != null)
            {
                pivot.gameObject.SetActive(false);
                Destroy(pivot.gameObject);
            }
        }

        void UpdateWheelGeometry()
        {
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity, fixedZ = 0;
            float treadSpeedLimit = StandardTreadSpeedLimit;
            bool normalSteering = false, invertedSteering = false;
            fixedAxles.Clear();
            unpairedHubs.Clear();
            axleDrives.Clear();
            foreach (RunningWheel wheel in wheels)
            {
                wheel.Drive = null;
                wheel.Partner = null;
                if (wheel.PassiveAxle != null)
                {
                    if (wheel.Fragment.Body.collisionDetectionMode != CollisionDetectionMode.ContinuousSpeculative)
                        ConfigureLooseBearingBody(wheel.Fragment.Body);
                    continue;
                }
                if (wheel.Axle == null || wheel.AxlePart < 0) continue;
                if (wheel.Fragment != main)
                {
                    MakePassive(wheel);
                    continue;
                }
                var station = (wheel.AxlePart, Mathf.RoundToInt(wheel.Station / PartSpec.Millimeter * 10));
                minX = Mathf.Min(minX, wheel.Position.x);
                maxX = Mathf.Max(maxX, wheel.Position.x);
                minZ = Mathf.Min(minZ, wheel.Position.z);
                maxZ = Mathf.Max(maxZ, wheel.Position.z);
                if (wheel.Steering == null)
                {
                    if (fixedAxles.Add(station)) fixedZ += wheel.Station;
                }
                else if (SteeringDirection(wheel) > 0) normalSteering = true;
                else invertedSteering = true;
                if ((wheel.Role & WheelRole.Driven) != 0 && wheel.Tuning.Torque > 0)
                {
                    if (!axleDrives.TryGetValue(wheel.AxlePart, out AxleDrive drive))
                    {
                        drive = new AxleDrive { Tuning = wheel.Tuning };
                        axleDrives.Add(wheel.AxlePart, drive);
                    }
                    drive.DrivenWheels++;
                    drive.SumInverseInertia += wheel.InverseSpinInertia;
                    wheel.Drive = drive;
                    if (drive.Tuning.DifferentialLockTorque > 0)
                    {
                        if (unpairedHubs.TryGetValue(station, out RunningWheel partner))
                        {
                            partner.Partner = wheel;
                            wheel.Partner = partner;
                            unpairedHubs.Remove(station);
                        }
                        else unpairedHubs.Add(station, wheel);
                    }
                    treadSpeedLimit = Mathf.Max(treadSpeedLimit, wheel.Radius * drive.Tuning.FreeSpin * 1.15f);
                }
            }
            if (minX > maxX) return;
            trackCenter = (minX + maxX) * .5f;
            steeringPivot = fixedAxles.Count > 0 ? fixedZ / fixedAxles.Count : (minZ + maxZ) * .5f;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Fragment != main || wheel.Axle == null) continue;
                // Free wheels also need to keep rolling at the speed set by
                // the fastest driven tire, even on a different tire radius.
                wheel.Tire.maxAngularVelocity = Mathf.Max(wheel.Tire.maxAngularVelocity, treadSpeedLimit / wheel.Radius);
                // Braking transfers load forward. A lower rear service torque
                // leaves unloaded rear tires more lateral grip.
                wheel.ServiceBrakeScale = maxZ - minZ > .01f
                    ? Mathf.Lerp(.55f, 1, Mathf.InverseLerp(minZ, maxZ, wheel.Position.z))
                    : 1;
                wheel.ReverseBrakeScale = maxZ - minZ > .01f
                    ? Mathf.Lerp(1, .55f, Mathf.InverseLerp(minZ, maxZ, wheel.Position.z))
                    : 1;
            }
            // Parallel steering describes a single axle or a build with every
            // wheel steered the same way. Counter-steering uses the axle spacing.
            bool parallel = maxZ - minZ < .01f || (fixedAxles.Count == 0 && !(normalSteering && invertedSteering));
            if (parallel != parallelSteering) steeringTurn = 0;
            parallelSteering = parallel;
            steeringTurn = Mathf.Clamp(steeringTurn, -SteeringLimit(-1), SteeringLimit(1));
        }

        void SetMassProperties(Fragment fragment)
        {
            float grams = 0;
            Vector3 center = Vector3.zero;
            foreach (int i in fragment.Parts)
            {
                VehiclePart p = strength.Parts[i];
                if (p.IsWheel) continue;
                float rootMass = StructureGrams(i);
                grams += rootMass;
                center += StructureCenter(p) * rootMass;
            }
            center /= grams;
            MassTensor inertia = default;
            foreach (int i in fragment.Parts)
            {
                VehiclePart p = strength.Parts[i];
                if (p.IsWheel) continue;
                inertia += (p.UnitInertia.Rotate(p.Rotation) + MassTensor.Offset(StructureCenter(p) - center)) *
                    SimulationScale.Active.Kilograms(StructureGrams(i));
            }
            fragment.Body.mass = SimulationScale.Active.Kilograms(grams);
            fragment.Body.centerOfMass = center;
            inertia.PrincipalAxes(out Vector3 moments, out Quaternion orientation);
            fragment.Body.inertiaTensorRotation = orientation;
            fragment.Body.inertiaTensor = moments;
        }
    }
}
