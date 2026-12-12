using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine;

namespace BrickShift
{
    // The solve uses newtons for loads and stud lengths for moment arms.
    // Each occupied mount is a spring with its own position, normal and pull-out limit.
    sealed partial class VehicleStrength : IDisposable
    {
        internal readonly struct Load
        {
            public readonly int Part;
            public readonly Vector3 Applied, Moment;

            public Load(int part, Vector3 applied, Vector3 moment) =>
                (Part, Applied, Moment) = (part, applied, moment);

            public static Load AtPoint(int part, Vector3 applied, Vector3 point) =>
                new(part, applied, Vector3.Cross(point, applied));
        }

        internal sealed class Fastener
        {
            public int A, B;
            public int MountA, MountB;
            public int Bundle, Edge;
            public Vector3 Normal, ArmA, ArmB, SeamArm;
            public bool Hub, Failed, TrackingRecovery;
            public float SeatingLoss;
            public double SeatingSampleTime;
            public bool StudJoint;
            public Vector3 PivotAxis;
            public float PivotPull;
            public float Engagement;
            public bool Compression;
        }

        sealed class Bundle
        {
            public int A, B, Remaining;
            public Vector3 Point;
            public readonly List<int> Edges = new();
            public SeamStiffness Stiffness;
            public Wrench Diagonal, Load, SeatedMotion;
            public Fastener Single;
            public int OpeningIndex = -1;
            public bool Dirty = true;

        }

        struct SeamStiffness
        {
            public Wrench X, Y, Z, Pitch, Yaw, Roll;

            public Wrench React(Wrench motion) => new(
                new Vector3(X.Dot(motion), Y.Dot(motion), Z.Dot(motion)),
                new Vector3(Pitch.Dot(motion), Yaw.Dot(motion), Roll.Dot(motion)));
        }

        struct LoopSeam
        {
            public int A, B;
            public Vector3 ArmA, ArmB, Normal;
            public Vector3 PivotAxis;
            public bool Single, Hub;
            public SeamStiffness Stiffness;
        }

        // Runs synchronously before splitting any PhysX bodies. Burst compiles the
        // numerical loop without moving contact callbacks or topology to worker threads.
        [BurstCompile]
        struct LoopSolve : IJob
        {
            [ReadOnly] public NativeArray<LoopSeam> Seams;
            [ReadOnly] public NativeArray<Wrench> Diagonal;
            public NativeArray<Wrench> Residual, Search, Product, Solution;

            public void Execute()
            {
                float energy = 0;
                for (int i = 0; i < Residual.Length; i++)
                {
                    Search[i] = Residual[i].Precondition(Diagonal[i]);
                    energy += Residual[i].Dot(Search[i]);
                }
                float tolerance = Math.Max(1e-10f, energy * 1e-7f);
                int maxIterations = Math.Min(96, 12 + Residual.Length * 5);
                for (int iteration = 0; iteration < maxIterations && energy > tolerance; iteration++)
                {
                    for (int i = 0; i < Residual.Length; i++) Product[i] = Search[i] * Regularization;
                    for (int i = 0; i < Seams.Length; i++)
                    {
                        LoopSeam seam = Seams[i];
                        Wrench a = Search[seam.A], b = Search[seam.B];
                        Vector3 slip = b.Linear - a.Linear + Vector3.Cross(b.Angular, seam.ArmB) -
                            Vector3.Cross(a.Angular, seam.ArmA);
                        Vector3 angle = b.Angular - a.Angular;
                        Wrench spring = seam.Single ? Reaction(seam.Normal, seam.Hub, slip, angle, seam.PivotAxis) :
                            seam.Stiffness.React(new Wrench(slip, angle));
                        Product[seam.A] -= AtArm(spring, seam.ArmA);
                        Product[seam.B] += AtArm(spring, seam.ArmB);
                    }
                    float stiffness = 0;
                    for (int i = 0; i < Residual.Length; i++) stiffness += Search[i].Dot(Product[i]);
                    if (stiffness <= 0) break;
                    float step = energy / stiffness;
                    float next = 0;
                    for (int i = 0; i < Residual.Length; i++)
                    {
                        Solution[i] += Search[i] * step;
                        Residual[i] -= Product[i] * step;
                        Product[i] = Residual[i].Precondition(Diagonal[i]);
                        next += Residual[i].Dot(Product[i]);
                    }
                    for (int i = 0; i < Residual.Length; i++) Search[i] = Product[i] + Search[i] * (next / energy);
                    energy = next;
                }
            }
        }

        struct Wrench
        {
            public Vector3 Linear, Angular;

            public Wrench(Vector3 linear, Vector3 angular) => (Linear, Angular) = (linear, angular);
            public static Wrench operator +(Wrench a, Wrench b) => new(a.Linear + b.Linear, a.Angular + b.Angular);
            public static Wrench operator -(Wrench a, Wrench b) => new(a.Linear - b.Linear, a.Angular - b.Angular);
            public static Wrench operator *(Wrench a, float b) => new(a.Linear * b, a.Angular * b);
            public float Dot(Wrench b) => Vector3.Dot(Linear, b.Linear) + Vector3.Dot(Angular, b.Angular);
            public Wrench Precondition(Wrench d) => new(
                new Vector3(Linear.x / d.Linear.x, Linear.y / d.Linear.y, Linear.z / d.Linear.z),
                new Vector3(Angular.x / d.Angular.x, Angular.y / d.Angular.y, Angular.z / d.Angular.z));
        }

        const float Regularization = .00001f;
        const float NormalStiffness = 1.6f;
        const float StudPullOut = 2.5f;
        const float StudShear = 5f;
        const float StudBend = .0104f / .008f;
        const float StudTwist = .014f / .008f;
        const float HubPullOut = 5f;
        const float HubCompression = 25f;
        const float HubShear = 18f;
        const float HubMoment = 15f;
        const float SeatingRecoveryTime = 1.2f;
        const float SeatingResponseTime = .04f;
        const float MaximumSeatingLoss = .18f;
        static readonly ProfilerMarker GraphMarker = new("BrickShift.SolveFastenerGraph");
        readonly Wrench[] solution, residual, product, diagonal;
        readonly float[] masses;
        readonly Vector3[] centers, freeSpin;
        readonly MassTensor[] inertia;
        readonly Fastener[] hubs;
        readonly float[] stress;
        readonly bool[] visited;
        readonly int[] queue, parentBundle, componentIndex;
        readonly List<int>[] neighbors;
        readonly List<Bundle> bundles = new();
        readonly List<int> componentLinks = new();
        readonly List<int> componentSeams = new();
        readonly List<int> component = new();
        readonly List<Fastener> recovering = new();
        LoopSolve loopBuffers;
        // A fragment keeps the same member list until it splits. Only reuse the last
        // connected loop, whose ordering and matrix still occupy the scratch buffers.
        List<int> cachedLoop;

        public readonly IReadOnlyList<VehiclePart> Parts;
        public readonly Fastener[] Fasteners;
        internal StudReleaseMode StudRelease { get; }

        public VehicleStrength(VehicleAssembly assembly, IReadOnlyDictionary<int, int> index, StudReleaseMode? release = null)
        {
            StudRelease = release ?? SimulationScale.Active.StudRelease;
            Parts = assembly.Parts;
            int count = Parts.Count;
            masses = new float[count];
            solution = new Wrench[count];
            residual = new Wrench[count];
            product = new Wrench[count];
            diagonal = new Wrench[count];
            centers = new Vector3[count];
            inertia = new MassTensor[count];
            freeSpin = new Vector3[count];
            hubs = new Fastener[count];
            visited = new bool[count];
            queue = new int[count];
            parentBundle = new int[count];
            componentIndex = new int[count];
            neighbors = new List<int>[count];
            for (int i = 0; i < count; i++)
            {
                neighbors[i] = new List<int>();
                VehiclePart part = Parts[i];
                masses[i] = part.Mass;
                centers[i] = part.MassCenter / PartSpec.Stud;
                inertia[i] = part.UnitInertia.Rotate(part.Rotation) * (part.Mass / (PartSpec.Stud * PartSpec.Stud));
                if (!Parts[i].IsWheel) continue;
                SetWheelInertia(i, part.Rotation * Vector3.right);
            }

            Fasteners = new Fastener[assembly.Connections.Count];
            stress = new float[Fasteners.Length];
            var bundleIndex = new Dictionary<(int, int), int>();
            for (int i = 0; i < Fasteners.Length; i++)
            {
                PartConnection link = assembly.Connections[i];
                int a = index[link.PartA], b = index[link.PartB];
                int mountA = link.MountA, mountB = link.MountB;
                if (b < a) (a, b, mountA, mountB) = (b, a, mountB, mountA);
                Mount mount = Parts[a].WorldMount(mountA);
                Vector3 point = mount.Position / PartSpec.Stud;
                if (!bundleIndex.TryGetValue((a, b), out int bundle))
                {
                    bundle = bundles.Count;
                    bundleIndex.Add((a, b), bundle);
                    bundles.Add(new Bundle { A = a, B = b });
                    neighbors[a].Add(bundle);
                    neighbors[b].Add(bundle);
                }
                bundles[bundle].Edges.Add(i);
                bundles[bundle].Remaining++;
                bundles[bundle].Point += point;
                Fasteners[i] = new Fastener
                {
                    A = a, B = b, MountA = mountA, MountB = mountB, Bundle = bundle, Edge = i,
                    Normal = mount.Normal, ArmA = point - centers[a], ArmB = point - centers[b],
                    Hub = mount.Kind is MountKind.AxlePin or MountKind.WheelHub,
                    StudJoint = mount.Kind is MountKind.Stud or MountKind.Socket
                };
                if (Fasteners[i].Hub) hubs[Parts[a].IsWheel ? a : b] = Fasteners[i];
                if (mount.HasPivot)
                {
                    Fastener joint = Fasteners[i];
                    bool socketFirst = mount.Kind == MountKind.Receptacle;
                    Mount socket = socketFirst ? mount : Parts[b].WorldMount(mountB);
                    joint.PivotAxis = socket.Guide;
                    // The opening follows the jaws even when the bar has turned.
                    joint.Normal = socketFirst ? socket.Normal : -socket.Normal;
                    if (socket.Key == "rotary:swivel-1x4")
                        joint.Normal = socketFirst ? socket.Guide : -socket.Guide;
                    // Gameplay estimates relative to the pull-out force of a stud.
                    joint.PivotPull = StudPullOut * (socket.Key switch
                    {
                        "clip:bar-4" => .9f,
                        "rotary:click-1x2" => 2f,
                        "rotary:roof-4" => 2.4f,
                        _ => 1.6f
                    });
                }
            }
            foreach (Bundle seam in bundles)
            {
                seam.Point /= seam.Remaining;
                foreach (int edge in seam.Edges)
                {
                    Fastener f = Fasteners[edge];
                    f.SeamArm = centers[f.A] + f.ArmA - seam.Point;
                }
            }
        }

        internal void UpdateHubPose(int wheel, Vector3 center, Vector3 spinAxis,
            Quaternion mountRotation, Vector3 mountOffset)
        {
            Fastener hub = hubs[wheel];
            if (hub == null || hub.Failed) return;
            cachedLoop = null;
            int mount = hub.A == wheel ? hub.MountA : hub.MountB;
            Mount socket = Parts[wheel].WorldMount(mount);
            Quaternion steer = Quaternion.FromToRotation(Parts[wheel].Rotation * Vector3.right, spinAxis);
            Vector3 point = (mountRotation * socket.Position + mountOffset) / PartSpec.Stud;
            bundles[hub.Bundle].Point = point;
            centers[wheel] = center / PartSpec.Stud;
            hub.Normal = steer * (hub.A == wheel ? socket.Normal : -socket.Normal);
            hub.ArmA = point - centers[hub.A];
            hub.ArmB = point - centers[hub.B];
            SetWheelInertia(wheel, spinAxis);
        }

        void SetWheelInertia(int i, Vector3 spinAxis)
        {
            freeSpin[i] = spinAxis;
            // The bearing transmits radial inertia while the tire can spin on its axle.
            VehiclePart wheel = Parts[i];
            inertia[i] = (MassTensor.Identity - MassTensor.Along(spinAxis)) *
                (wheel.Spec.UnitInertia.Diagonal.y * wheel.Mass / (PartSpec.Stud * PartSpec.Stud));
        }

        public void Resolve(List<int> members, List<Load> loads, float loadScale, double time, float duration,
            List<Fastener> broken) => ResolveLoads(members, loads, loadScale, time, duration, broken, null);

        internal void ResolveMasonryImpact(List<int> members, List<Load> loads, float loadScale, double time,
            float duration, List<Fastener> broken, HashSet<int> struckParts) =>
            ResolveLoads(members, loads, loadScale, time, duration, broken, struckParts);

        void ResolveLoads(List<int> members, List<Load> loads, float loadScale, double time, float duration,
            List<Fastener> broken, HashSet<int> struckParts)
        {
            using var scope = GraphMarker.Auto();
            // These loads were measured on the intact topology for one physics sample.
            // After a break, wait for a fresh sample before loading the new topology.
            if (members == cachedLoop)
            {
                ResolveComponent(members, loads, loadScale, time, duration, broken, struckParts, false, true);
                return;
            }
            cachedLoop = null;
            foreach (int i in members) visited[i] = false;
            foreach (int seed in members)
            {
                if (visited[seed]) continue;
                bool tree = Collect(seed, component, componentLinks);
                if (componentLinks.Count == 0) continue;
                ResolveComponent(members, loads, loadScale, time, duration, broken, struckParts, tree, false);
            }
        }

        void ResolveComponent(List<int> members, List<Load> loads, float loadScale, double time, float duration,
            List<Fastener> broken, HashSet<int> struckParts, bool tree, bool reuseLoop)
        {
            if (!PrepareLoads(loads, loadScale)) return;
            int before = broken.Count;
            if (tree) SolveTree();
            else SolveLoop(reuseLoop);
            if (struckParts != null) ResolveSeatingOverload(tree, time, duration, broken, struckParts);
            else if (StudRelease == StudReleaseMode.Individual) BreakIndividualMounts(broken);
            else if (ProgressiveStudRelease) ReleaseProgressively(tree, time, duration, broken);
            else ResolveSeatingOverload(tree, time, duration, broken);
            cachedLoop = !tree && before == broken.Count && members.Count == component.Count ? members : null;
            foreach (int i in component) residual[i] = default;
        }

        public void Partition(List<int> members, List<List<int>> groups)
        {
            groups.Clear();
            foreach (int i in members) visited[i] = false;
            foreach (int seed in members)
            {
                if (visited[seed]) continue;
                var group = new List<int>();
                Collect(seed, group, null);
                groups.Add(group);
            }
        }

        bool Collect(int seed, List<int> group, List<int> links)
        {
            group.Clear();
            links?.Clear();
            if (links != null) componentSeams.Clear();
            int tail = 0;
            queue[tail++] = seed;
            visited[seed] = true;
            int linkCount = 0;
            for (int head = 0; head < tail; head++)
            {
                int i = queue[head];
                group.Add(i);
                foreach (int index in neighbors[i])
                {
                    Bundle link = bundles[index];
                    if (link.Remaining == 0) continue;
                    if (link.A == i)
                    {
                        linkCount++;
                        if (links != null)
                        {
                            componentSeams.Add(index);
                            foreach (int edge in link.Edges)
                                if (!Fasteners[edge].Failed) links.Add(edge);
                        }
                    }
                    int next = link.A == i ? link.B : link.A;
                    if (visited[next]) continue;
                    visited[next] = true;
                    parentBundle[next] = index;
                    queue[tail++] = next;
                }
            }
            return linkCount == tail - 1;
        }

        bool PrepareLoads(List<Load> loads, float loadScale)
        {
            // Mark this component without a lookup or scanning the rest of the vehicle per contact.
            foreach (int i in component) diagonal[i].Linear.x = -1;
            bool hit = false;
            foreach (Load load in loads)
            {
                if (diagonal[load.Part].Linear.x >= 0) continue;
                hit = true;
                Vector3 force = load.Applied * loadScale;
                Vector3 appliedMoment = load.Moment * (loadScale / PartSpec.Stud) -
                    Vector3.Cross(centers[load.Part], force);
                Vector3 spin = freeSpin[load.Part];
                residual[load.Part] += new Wrench(force, appliedMoment - spin * Vector3.Dot(appliedMoment, spin));
            }
            foreach (int i in component)
                diagonal[i] = new Wrench(Vector3.one * Regularization, Vector3.one * Regularization);
            if (!hit) return false;

            // Remove the rigid body's linear and angular acceleration. The remainder is the
            // force the fasteners must transmit to give every part that same rigid motion.
            float mass = 0;
            Vector3 center = Vector3.zero;
            foreach (int i in component)
            {
                mass += masses[i];
                center += centers[i] * masses[i];
            }
            center /= mass;
            Vector3 total = Vector3.zero, moment = Vector3.zero;
            MassTensor tensor = default;
            foreach (int i in component)
            {
                Vector3 r = centers[i] - center;
                total += residual[i].Linear;
                moment += residual[i].Angular + Vector3.Cross(r, residual[i].Linear);
                tensor += inertia[i] + MassTensor.Offset(r) * masses[i];
            }
            Vector3 omega = tensor.Solve(moment);
            foreach (int i in component)
            {
                Vector3 rigid = (total / mass + Vector3.Cross(omega, centers[i] - center)) * masses[i];
                residual[i] -= new Wrench(rigid, inertia[i].Multiply(omega));
            }
            return true;
        }

        // A tree has a unique net force and moment through each seam. One sweep
        // finds those loads, then only the studs sharing a seam compete for them.
        void SolveTree()
        {
            foreach (int i in component) product[i] = AtArm(residual[i], centers[i]);
            for (int j = component.Count - 1; j > 0; j--)
            {
                int child = component[j];
                Bundle seam = bundles[parentBundle[child]];
                bool positive = child == seam.B;
                Wrench accumulated = product[child];
                product[positive ? seam.A : seam.B] += accumulated;
                seam.Load = AtArm(accumulated, -seam.Point) * (positive ? 1 : -1);
                SolveSeam(seam, seam.Load);
            }
        }

        void SolveSeam(Bundle seam, Wrench load)
        {
            RefreshSeam(seam);
            if (seam.Single is Fastener single)
            {
                Wrench reaction = AtArm(load, -single.SeamArm);
                if (single.Hub) reaction.Angular -= single.Normal * Vector3.Dot(reaction.Angular, single.Normal);
                foreach (int edge in seam.Edges)
                {
                    if (Fasteners[edge].Failed) continue;
                    stress[edge] = Stress(single, reaction);
                    break;
                }
                return;
            }
            Wrench motion = SolveSeamMotion(load, seam.Diagonal, seam.Stiffness);
            seam.SeatedMotion = motion;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                if (f.Failed) continue;
                Vector3 arm = f.SeamArm;
                stress[edge] = Stress(f, Reaction(f, motion.Linear + Vector3.Cross(motion.Angular, arm), motion.Angular));
            }
        }

        static Wrench SolveSeamMotion(Wrench load, Wrench diagonal, SeamStiffness stiffnessMatrix)
        {
            Wrench motion = default;
            Wrench direction = load.Precondition(diagonal);
            float energy = load.Dot(direction);
            float tolerance = Mathf.Max(1e-12f, energy * 1e-9f);
            // The seam has six degrees of freedom regardless of its stud count.
            for (int iteration = 0; iteration < 9 && energy > tolerance; iteration++)
            {
                Wrench response = stiffnessMatrix.React(direction) + direction * Regularization;
                float stiffness = direction.Dot(response);
                if (stiffness <= 0) break;
                float step = energy / stiffness;
                motion += direction * step;
                load -= response * step;
                Wrench preconditioned = load.Precondition(diagonal);
                float next = load.Dot(preconditioned);
                direction = preconditioned + direction * (next / energy);
                energy = next;
            }
            return motion;
        }

        void SolveLoop(bool reuseLoop)
        {
            if (!loopBuffers.Seams.IsCreated)
            {
                loopBuffers.Seams = new NativeArray<LoopSeam>(bundles.Count, Allocator.Persistent);
                loopBuffers.Diagonal = new NativeArray<Wrench>(Parts.Count, Allocator.Persistent);
                loopBuffers.Residual = new NativeArray<Wrench>(Parts.Count, Allocator.Persistent);
                loopBuffers.Search = new NativeArray<Wrench>(Parts.Count, Allocator.Persistent);
                loopBuffers.Product = new NativeArray<Wrench>(Parts.Count, Allocator.Persistent);
                loopBuffers.Solution = new NativeArray<Wrench>(Parts.Count, Allocator.Persistent);
            }
            int count = component.Count;
            var job = new LoopSolve
            {
                Seams = loopBuffers.Seams.GetSubArray(0, componentSeams.Count),
                Diagonal = loopBuffers.Diagonal.GetSubArray(0, count),
                Residual = loopBuffers.Residual.GetSubArray(0, count),
                Search = loopBuffers.Search.GetSubArray(0, count),
                Product = loopBuffers.Product.GetSubArray(0, count),
                Solution = loopBuffers.Solution.GetSubArray(0, count)
            };
            if (!reuseLoop) BuildLoopMatrix(job);
            for (int j = 0; j < count; j++)
            {
                int i = component[j];
                job.Residual[j] = residual[i];
                job.Solution[j] = default;
            }
            job.Run();
            for (int j = 0; j < count; j++) solution[component[j]] = job.Solution[j];

            foreach (int edge in componentLinks)
            {
                Fastener f = Fasteners[edge];
                stress[edge] = Stress(f, Extension(f, solution));
            }
        }

        void BuildLoopMatrix(LoopSolve job)
        {
            foreach (int edge in componentLinks)
            {
                Fastener f = Fasteners[edge];
                diagonal[f.A] += DiagonalAt(f.ArmA);
                diagonal[f.B] += DiagonalAt(f.ArmB);
            }
            for (int j = 0; j < component.Count; j++)
            {
                int i = component[j];
                componentIndex[i] = j;
                job.Diagonal[j] = diagonal[i];
            }
            for (int j = 0; j < componentSeams.Count; j++)
            {
                Bundle seam = bundles[componentSeams[j]];
                RefreshSeam(seam);
                Fastener single = seam.Single;
                job.Seams[j] = new LoopSeam
                {
                    A = componentIndex[seam.A], B = componentIndex[seam.B],
                    ArmA = single?.ArmA ?? seam.Point - centers[seam.A],
                    ArmB = single?.ArmB ?? seam.Point - centers[seam.B],
                    Normal = single?.Normal ?? Vector3.zero, Hub = single?.Hub ?? false,
                    PivotAxis = single?.PivotAxis ?? Vector3.zero,
                    Single = single != null, Stiffness = seam.Stiffness
                };
            }
        }

        public void Dispose()
        {
            if (loopBuffers.Seams.IsCreated) loopBuffers.Seams.Dispose();
            if (loopBuffers.Diagonal.IsCreated) loopBuffers.Diagonal.Dispose();
            if (loopBuffers.Residual.IsCreated) loopBuffers.Residual.Dispose();
            if (loopBuffers.Search.IsCreated) loopBuffers.Search.Dispose();
            if (loopBuffers.Product.IsCreated) loopBuffers.Product.Dispose();
            if (loopBuffers.Solution.IsCreated) loopBuffers.Solution.Dispose();
        }

        void RefreshSeam(Bundle seam)
        {
            if (!seam.Dirty) return;
            seam.Dirty = false;
            seam.Single = null;
            if (seam.Remaining == 1)
            {
                foreach (int edge in seam.Edges)
                    if (!Fasteners[edge].Failed) seam.Single = Fasteners[edge];
                return;
            }

            seam.Stiffness = default;
            seam.Diagonal = new Wrench(Vector3.one * Regularization, Vector3.one * Regularization);
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                if (f.Failed) continue;
                seam.Diagonal += DiagonalAt(f.SeamArm);
                seam.Stiffness.X += AtArm(Reaction(f, Vector3.right, Vector3.zero), f.SeamArm);
                seam.Stiffness.Y += AtArm(Reaction(f, Vector3.up, Vector3.zero), f.SeamArm);
                seam.Stiffness.Z += AtArm(Reaction(f, Vector3.forward, Vector3.zero), f.SeamArm);
                seam.Stiffness.Pitch += AngularColumn(f, Vector3.right);
                seam.Stiffness.Yaw += AngularColumn(f, Vector3.up);
                seam.Stiffness.Roll += AngularColumn(f, Vector3.forward);
            }
            // Stiffness is symmetric: the response columns also serve as its rows.
        }

        static Wrench AngularColumn(Fastener f, Vector3 axis) =>
            AtArm(Reaction(f, Vector3.Cross(axis, f.SeamArm), axis), f.SeamArm);

        static float Stress(Fastener f, Wrench reaction)
        {
            float axial = Vector3.Dot(reaction.Linear, f.Normal);
            if (f.PivotPull > 0)
            {
                float pull = Mathf.Max(0, axial) / f.PivotPull;
                Vector3 shear = (reaction.Linear - axial * f.Normal) / (2 * f.PivotPull);
                // Torque about the bearing can rotate it without prying the jaws apart.
                Vector3 bend = Vector3.ProjectOnPlane(reaction.Angular, f.PivotAxis) /
                    (StudBend * f.PivotPull / StudPullOut);
                return pull * pull + shear.sqrMagnitude + bend.sqrMagnitude;
            }
            // Positive extension is extraction for either ordering of the axle
            // and wheel. Compression seats the hub against the axle shoulder.
            float axialStress = axial >= 0 ? axial / (f.Hub ? HubPullOut : StudPullOut) :
                f.Hub ? axial / HubCompression : 0;
            float shearLimit = f.Hub ? HubShear : StudShear;
            float twist = Vector3.Dot(reaction.Angular, f.Normal);
            float bendLimit = f.Hub ? HubMoment : StudBend;
            float twistStress = f.Hub ? 0 : twist / StudTwist;
            return axialStress * axialStress +
                (reaction.Linear - axial * f.Normal).sqrMagnitude / (shearLimit * shearLimit) +
                (reaction.Angular - twist * f.Normal).sqrMagnitude / (bendLimit * bendLimit) +
                twistStress * twistStress;
        }

        void BreakIndividualMounts(List<Fastener> broken)
        {
            float peak = 1;
            foreach (int edge in componentLinks) peak = Mathf.Max(peak, stress[edge]);
            // Commit the most overloaded mounts immediately. The next sample
            // carries their former load through the remaining mounts.
            float limit = Mathf.Max(1, .82f * peak);
            foreach (int edge in componentLinks)
            {
                if (stress[edge] <= limit) continue;
                BreakMount(Fasteners[edge], broken);
            }
        }

        void BreakMount(Fastener f, List<Fastener> broken)
        {
            f.Failed = true;
            Bundle seam = bundles[f.Bundle];
            seam.Remaining--;
            seam.Dirty = true;
            if (ProgressiveStudRelease && seam.Remaining == 0) openingTopologyRevision++;
            broken.Add(f);
        }

        bool SharedStudPlane(Bundle seam)
        {
            if (StudRelease == StudReleaseMode.Individual || seam.Remaining <= 1) return false;
            foreach (int edge in seam.Edges)
                if (!Fasteners[edge].StudJoint) return false;
            return true;
        }

        void ResolveSeatingOverload(bool tree, double time, float duration, List<Fastener> broken,
            HashSet<int> struckParts = null)
        {
            float peak = 1;
            foreach (int edge in componentLinks) peak = Mathf.Max(peak, Demand(edge, time));
            if (peak <= 1) return;

            // Use this sample's load on the seated joint. Virtually removing
            // studs and reapplying the same impulse can cascade into a false break.
            // A struck brick can break several neighboring seams in the same sample.
            // Keep the normal capacity test and leave more distant seams to later loads.
            float limit = struckParts != null ? 1 : Mathf.Max(1, .82f * peak);
            foreach (int index in componentSeams)
            {
                Bundle seam = bundles[index];
                if (struckParts != null && !struckParts.Contains(seam.A) && !struckParts.Contains(seam.B)) continue;
                if (PeakDemand(seam, time) <= limit) continue;
                int overloaded = 0;
                bool studs = SharedStudPlane(seam);
                foreach (int edge in seam.Edges)
                {
                    Fastener f = Fasteners[edge];
                    if (f.Failed) continue;
                    if (Demand(edge, time) > 1) overloaded++;
                }
                bool release = studs ? ExceedsSeatedCapacity(seam, SeamLoad(seam, tree), time) :
                    overloaded == seam.Remaining;
                if (release)
                {
                    foreach (int edge in seam.Edges)
                    {
                        Fastener f = Fasteners[edge];
                        if (f.Failed) continue;
                        f.Failed = true;
                        broken.Add(f);
                    }
                    seam.Remaining = 0;
                    seam.Dirty = true;
                    if (ProgressiveStudRelease) openingTopologyRevision++;
                }
                else
                {
                    foreach (int edge in seam.Edges)
                    {
                        Fastener f = Fasteners[edge];
                        if (f.Failed) continue;
                        float demand = Demand(edge, time);
                        if (demand > 1) RecordSeatingOverload(f, Mathf.Sqrt(demand) - 1, time, duration);
                    }
                }
            }
        }

        Wrench SeamLoad(Bundle seam, bool tree)
        {
            if (tree) return seam.Load;
            Wrench load = default;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                if (!f.Failed) load += AtArm(Extension(f, solution), f.SeamArm);
            }
            return load;
        }

        bool ExceedsSeatedCapacity(Bundle seam, Wrench load, double time, bool partlyOpen = false) =>
            SeatedDemandSquared(seam, load, time, partlyOpen) > 1;

        float SeatedDemandSquared(Bundle seam, Wrench load, double time, bool partlyOpen)
        {
            Vector3 normal = Fasteners[seam.Edges[0]].Normal;
            float normalForce = Vector3.Dot(load.Linear, normal);
            float twist = Vector3.Dot(load.Angular, normal);
            Vector3 bend = load.Angular - twist * normal;
            Vector3 liftDirection = Vector3.Cross(normal, bend.normalized);
            float pivot = float.PositiveInfinity;
            float grip = 0, liftMoment = 0, twistMoment = 0;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                if (f.Failed) continue;
                float capacity = 1 - CurrentSeatingLoss(f, time);
                // Only a previously retained gap weakens this sample. The closed
                // edge still supplies the compression pivot for bending.
                if (partlyOpen) capacity *= f.Engagement;
                float lever = Vector3.Dot(f.SeamArm, liftDirection);
                pivot = Mathf.Min(pivot, lever);
                grip += capacity;
                liftMoment += capacity * lever;
                twistMoment += capacity * Vector3.ProjectOnPlane(f.SeamArm, normal).magnitude;
            }

            if (grip <= 0) return float.MaxValue;
            float pull = Mathf.Max(0, normalForce) / (grip * StudPullOut);
            float shear = Vector3.ProjectOnPlane(load.Linear, normal).magnitude / (grip * StudShear);
            float yaw = Mathf.Abs(twist) / (grip * StudTwist + twistMoment * StudShear);
            // Compression can still react at the seated edge. Taking moments
            // about that edge lets an eccentric pull undo the joint as a lever.
            float peel = Mathf.Max(0, bend.magnitude - pivot * normalForce) /
                (grip * StudBend + (liftMoment - pivot * grip) * StudPullOut);
            float opening = Mathf.Max(pull, peel);
            return opening * opening + shear * shear + yaw * yaw;
        }

        void RecordSeatingOverload(Fastener f, float overload, double time, float duration)
        {
            float fraction = 1 - Mathf.Exp(-overload * duration / SeatingResponseTime);
            if (!f.TrackingRecovery)
            {
                f.TrackingRecovery = true;
                recovering.Add(f);
            }
            f.SeatingLoss = Mathf.Lerp(CurrentSeatingLoss(f, time), MaximumSeatingLoss, fraction);
            f.SeatingSampleTime = time;
        }

        float PeakDemand(Bundle seam, double time)
        {
            float peak = 0;
            foreach (int edge in seam.Edges)
                if (!Fasteners[edge].Failed) peak = Mathf.Max(peak, Demand(edge, time));
            return peak;
        }

        // Capture the last solved local load before the next physics sample.
        internal float LoadRatio(Fastener mount, double time) =>
            Mathf.Sqrt(Mathf.Max(0, Demand(mount.Edge, time)));

        float Demand(int edge, double time)
        {
            Fastener f = Fasteners[edge];
            if (f.SeatingLoss == 0) return stress[edge];
            float capacity = 1 - CurrentSeatingLoss(f, time);
            return stress[edge] / (capacity * capacity);
        }

        internal IReadOnlyList<Fastener> RecoveringFasteners(double time)
        {
            for (int i = recovering.Count - 1; i >= 0; i--)
            {
                Fastener f = recovering[i];
                if (!f.Failed && SeatingRecovery(f, time) < 1) continue;
                f.TrackingRecovery = false;
                int last = recovering.Count - 1;
                recovering[i] = recovering[last];
                recovering.RemoveAt(last);
            }
            return recovering;
        }

        internal static float SeatingRecovery(Fastener f, double time) =>
            Mathf.Clamp01((float)(time - f.SeatingSampleTime) / SeatingRecoveryTime);

        static float CurrentSeatingLoss(Fastener f, double time) => f.SeatingLoss * (1 - SeatingRecovery(f, time));

        static Wrench DiagonalAt(Vector3 arm) => new(Vector3.one * NormalStiffness,
            AxisMoments(Vector3.Scale(arm, arm)) * NormalStiffness + Vector3.one * .043f);

        static Wrench Extension(Fastener f, Wrench[] motion)
        {
            Wrench a = motion[f.A], b = motion[f.B];
            Vector3 slip = b.Linear + Vector3.Cross(b.Angular, f.ArmB) -
                a.Linear - Vector3.Cross(a.Angular, f.ArmA);
            return Reaction(f, slip, b.Angular - a.Angular);
        }

        static Wrench Reaction(Fastener f, Vector3 slip, Vector3 angle) =>
            Reaction(f.Normal, f.Hub, slip, angle, f.PivotAxis);

        static Wrench Reaction(Vector3 normal, bool hub, Vector3 slip, Vector3 angle, Vector3 pivotAxis)
        {
            Vector3 axial = normal * Vector3.Dot(slip, normal);
            angle -= pivotAxis * Vector3.Dot(angle, pivotAxis);
            Vector3 twist = normal * Vector3.Dot(angle, normal);
            return new Wrench(slip + axial * (NormalStiffness - 1),
                hub ? (angle - twist) * .075f : angle * .043f);
        }

        static Wrench AtArm(Wrench spring, Vector3 arm) =>
            new(spring.Linear, spring.Angular + Vector3.Cross(arm, spring.Linear));

        static Vector3 AxisMoments(Vector3 square) => new(square.y + square.z, square.x + square.z, square.x + square.y);
    }
}
