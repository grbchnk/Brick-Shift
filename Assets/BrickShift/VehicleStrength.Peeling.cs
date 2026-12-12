using System;
using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed partial class VehicleStrength
    {
        const float OpeningResponseTime = .012f;
        const float StudSeatingForce = .7f;
        const float ElasticDisplayTime = .10f;
        const float MinimumOpening = .025f * PartSpec.StudHeight;
        const float StudSideClearance = .15f * PartSpec.Millimeter;
        const float OpeningScale = PartSpec.StudHeight * NormalStiffness / (StudPullOut * 1.65f);
        readonly List<OpeningSample> openings = new();
        readonly List<(OpeningSample Sample, List<int> Parts, int Moving)> visibleBranches = new();
        readonly HashSet<int> carriedParts = new();
        readonly Dictionary<Bundle, (int Revision, List<int> Parts, int Moving)> openingGroups = new();
        bool[] openingVisited;
        int[] openingQueue;
        int openingTopologyRevision;
        int openingRevision;
        int collectedRevision = -1, collectedTopology = -1;
        internal int OpeningAnchorPart { get; set; } = -1;

        bool ProgressiveStudRelease => StudRelease == StudReleaseMode.Progressive;

        readonly struct OpeningSample
        {
            public readonly Bundle Joint;
            public readonly Wrench Motion;
            public readonly double Time;
            public readonly bool Retained;

            public OpeningSample(Bundle joint, Wrench motion, double time, bool retained) =>
                (Joint, Motion, Time, Retained) = (joint, motion, time, retained);
        }

        internal readonly struct OpeningPose
        {
            public readonly int Part;
            public readonly Vector3 Offset;
            public readonly Quaternion Rotation;

            public OpeningPose(int part, Vector3 offset, Quaternion rotation) =>
                (Part, Offset, Rotation) = (part, offset, rotation);
        }

        void ReleaseProgressively(bool tree, double time, float duration, List<Fastener> broken)
        {
            float peakComponent = 1;
            foreach (int edge in componentLinks) peakComponent = Mathf.Max(peakComponent, stress[edge]);
            float releaseLimit = Mathf.Max(1, .82f * peakComponent);
            foreach (int index in componentSeams)
            {
                Bundle seam = bundles[index];
                float peak = PeakDemand(seam, time);
                if (peak <= .04f && seam.OpeningIndex < 0) continue;

                // Studs share a mating plane. Axle pins and other connector
                // types keep the existing component-specific release rules.
                if (!SharedStudPlane(seam))
                {
                    foreach (int edge in seam.Edges)
                    {
                        Fastener f = Fasteners[edge];
                        if (!f.Failed && stress[edge] > releaseLimit) BreakMount(f, broken);
                    }
                    continue;
                }
                SolveOpening(seam, tree, peak > releaseLimit, time, duration, broken);
            }
        }

        void SolveOpening(Bundle seam, bool tree, bool mayBreak, double time, float duration, List<Fastener> broken)
        {
            int sample = seam.OpeningIndex;
            bool hadOpening = sample >= 0;
            bool braced = OpeningGroup(seam, out _).Count == 0;
            if (braced && hadOpening)
            {
                RemoveOpening(sample);
                hadOpening = false;
            }
            if (braced && !mayBreak) return;
            Wrench load = SeamLoad(seam, tree);
            bool retained = hadOpening && openings[sample].Retained;
            Wrench previous = retained ? openings[sample].Motion : default;
            Quaternion turn = OpeningRotation(previous.Angular);
            if (retained && CanSeatOpening(seam, load, previous, turn))
            {
                RemoveOpening(sample);
                return;
            }
            if (retained)
            {
                foreach (int edge in seam.Edges)
                {
                    Fastener f = Fasteners[edge];
                    float gap = OpeningGap(f, previous.Linear, turn);
                    f.Engagement = EngagementAtGap(gap);
                    f.Compression = gap <= MinimumOpening;
                }
            }

            // A fresh load sample can move the plate once. The shared pose sets
            // engagement at every stud for the next sample's stiffness.
            Vector3 normal = Fasteners[seam.Edges[0]].Normal;
            // SolveTree already evaluated the same six-dimensional system.
            if (!tree) RefreshSeam(seam);
            Wrench intact = tree ? seam.SeatedMotion : SolveSeamMotion(load, seam.Diagonal, seam.Stiffness);
            bool extraction = false, allOverloaded = true;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                Vector3 slip = intact.Linear + Vector3.Cross(intact.Angular, f.SeamArm);
                extraction |= Vector3.Dot(slip, f.Normal) * NormalStiffness > StudPullOut;
                allOverloaded &= stress[edge] > 1;
            }
            if (braced)
            {
                if (allOverloaded && ExceedsSeatedCapacity(seam, load, time))
                    foreach (int edge in seam.Edges) BreakMount(Fasteners[edge], broken);
                return;
            }
            // Elastic motion carries no damage into the next sample. Only
            // release-level tension can leave a partly withdrawn stud behind.
            Wrench elastic = retained && extraction ? RedistributeOpening(seam, load) : intact;
            Wrench target = new(
                Vector3.ClampMagnitude(Vector3.Project(elastic.Linear, normal) * OpeningScale, 4 * PartSpec.StudHeight),
                Vector3.ClampMagnitude(Vector3.ProjectOnPlane(elastic.Angular, normal) *
                    (OpeningScale / PartSpec.Stud), 18 * Mathf.Deg2Rad));
            Wrench motion = previous + (target - previous) * (1 - Mathf.Exp(-duration / OpeningResponseTime));
            turn = OpeningRotation(motion.Angular);
            float minGap = float.PositiveInfinity, maxGap = float.NegativeInfinity;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                float gap = OpeningGap(f, motion.Linear, turn);
                minGap = Mathf.Min(minGap, gap);
                maxGap = Mathf.Max(maxGap, gap);
            }
            if (mayBreak && (extraction ? maxGap >= PartSpec.StudHeight : allOverloaded) &&
                ExceedsSeatedCapacity(seam, load, time, retained))
            {
                foreach (int edge in seam.Edges) BreakMount(Fasteners[edge], broken);
                return;
            }
            if (maxGap <= MinimumOpening)
            {
                if (hadOpening && !retained) RemoveOpening(sample);
                return;
            }

            // The closed edge can press against the other part. Limit the
            // seated pose to the insertion depth without bending either part.
            float penetration = Mathf.Min(0, minGap);
            motion.Linear -= normal * penetration;
            motion *= Mathf.Min(1, PartSpec.StudHeight / (maxGap - penetration));
            // Withdraw along the stud axis. Restrict the arc of any stud that
            // is still inside its socket to the available lateral clearance.
            turn = OpeningRotation(motion.Angular);
            float sideways = 0;
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                if (OpeningGap(f, motion.Linear, turn) >= PartSpec.StudHeight) continue;
                Vector3 arm = f.SeamArm * PartSpec.Stud;
                sideways = Mathf.Max(sideways, Vector3.ProjectOnPlane(turn * arm - arm, normal).magnitude);
            }
            if (sideways > StudSideClearance) motion.Angular *= Mathf.Sqrt(StudSideClearance / sideways);
            if (retained)
            {
                Quaternion candidate = OpeningRotation(motion.Angular);
                Quaternion oldTurn = OpeningRotation(previous.Angular);
                foreach (int edge in seam.Edges)
                {
                    Fastener f = Fasteners[edge];
                    float earlier = OpeningGap(f, previous.Linear, oldTurn);
                    if (earlier > MinimumOpening &&
                        OpeningGap(f, motion.Linear, candidate) < earlier - .05f * MinimumOpening) return;
                }
            }
            openingRevision++;
            var updated = new OpeningSample(seam, motion, time, retained || extraction);
            if (hadOpening) openings[sample] = updated;
            else
            {
                seam.OpeningIndex = openings.Count;
                openings.Add(updated);
            }
        }

        bool CanSeatOpening(Bundle seam, Wrench load, Wrench motion, Quaternion turn)
        {
            // Compare the closing work along the shared pose with insertion
            // resistance and an upper bound on the moving branch's own weight.
            float closingWork = -load.Dot(new Wrench(motion.Linear / PartSpec.Stud, motion.Angular));
            if (closingWork <= 0) return false;
            float insertionWork = 0;
            foreach (int edge in seam.Edges)
                insertionWork += Mathf.Max(0, OpeningGap(Fasteners[edge], motion.Linear, turn));
            insertionWork *= StudSeatingForce / PartSpec.Stud;
            if (closingWork <= insertionWork) return false;

            List<int> parts = OpeningGroup(seam, out int moving);
            if (moving == seam.A)
            {
                turn = Quaternion.Inverse(turn);
                motion.Linear = -motion.Linear;
            }
            float weightWork = 0;
            foreach (int part in parts)
            {
                Vector3 arm = Parts[part].MassCenter - seam.Point * PartSpec.Stud;
                weightWork += Parts[part].Mass * (motion.Linear + turn * arm - arm).magnitude;
            }
            return closingWork > insertionWork + weightWork * (.001f * GamePreferences.Current.Gravity / PartSpec.Stud);
        }

        static Quaternion OpeningRotation(Vector3 angle) => angle.sqrMagnitude > 1e-8f
            ? Quaternion.AngleAxis(angle.magnitude * Mathf.Rad2Deg, angle) : Quaternion.identity;

        static float OpeningGap(Fastener f, Vector3 shift, Quaternion turn)
        {
            Vector3 arm = f.SeamArm * PartSpec.Stud;
            return Vector3.Dot(shift + turn * arm - arm, f.Normal);
        }

        static float EngagementAtGap(float gap) => 1 - Mathf.Clamp01(gap / PartSpec.StudHeight);

        Wrench RedistributeOpening(Bundle seam, Wrench load)
        {
            SeamStiffness stiffness = default;
            Wrench diagonal = new(Vector3.one * Regularization, Vector3.one * Regularization);
            foreach (int edge in seam.Edges)
            {
                Fastener f = Fasteners[edge];
                diagonal += DiagonalAt(f.SeamArm) * (f.Compression ? 1 : f.Engagement);
                stiffness.X += OpeningColumn(f, Vector3.right, Vector3.zero);
                stiffness.Y += OpeningColumn(f, Vector3.up, Vector3.zero);
                stiffness.Z += OpeningColumn(f, Vector3.forward, Vector3.zero);
                stiffness.Pitch += OpeningColumn(f, Vector3.zero, Vector3.right);
                stiffness.Yaw += OpeningColumn(f, Vector3.zero, Vector3.up);
                stiffness.Roll += OpeningColumn(f, Vector3.zero, Vector3.forward);
            }
            return SolveSeamMotion(load, diagonal, stiffness);
        }

        static Wrench OpeningColumn(Fastener f, Vector3 translation, Vector3 angle)
        {
            Vector3 slip = translation + Vector3.Cross(angle, f.SeamArm);
            Wrench wrench = Reaction(f, slip, angle) * f.Engagement;
            // A stud that has lost grip can still transmit normal compression
            // at the closed edge. This provides a pivot for opening the far edge.
            if (f.Compression)
                wrench.Linear += f.Normal * (Vector3.Dot(slip, f.Normal) * NormalStiffness * (1 - f.Engagement));
            return AtArm(wrench, f.SeamArm);
        }

        int OpeningSide(Bundle seam)
        {
            Fastener first = Fasteners[seam.Edges[0]];
            return Parts[seam.A].LocalMount(first.MountA).Kind == MountKind.Stud ? seam.B : seam.A;
        }

        void RemoveOpening(int index)
        {
            Bundle seam = openings[index].Joint;
            seam.OpeningIndex = -1;
            int last = openings.Count - 1;
            if (index != last)
            {
                openings[index] = openings[last];
                openings[index].Joint.OpeningIndex = index;
            }
            openings.RemoveAt(last);
            if (seam.Remaining == 0) openingGroups.Remove(seam);
            openingRevision++;
        }

        void PruneOpeningSamples(double time)
        {
            for (int i = openings.Count - 1; i >= 0; i--)
            {
                OpeningSample sample = openings[i];
                if (sample.Joint.Remaining == 0 || (!sample.Retained && time - sample.Time > ElasticDisplayTime))
                    RemoveOpening(i);
            }
        }

        internal void CollectOpeningMounts(List<(Fastener Fastener, int Part, float Engagement)> mounts, double time)
        {
            PruneOpeningSamples(time);
            CollectVisibleBranches();
            foreach (var (sample, _, side) in visibleBranches)
            {
                Bundle seam = sample.Joint;
                Wrench motion = sample.Motion;
                Quaternion turn = OpeningRotation(motion.Angular);
                foreach (int edge in seam.Edges)
                {
                    Fastener f = Fasteners[edge];
                    float gap = OpeningGap(f, motion.Linear, turn);
                    if (gap > MinimumOpening) mounts.Add((f, side, EngagementAtGap(gap)));
                }
            }
        }

        internal bool CollectOpeningVisuals(List<OpeningPose> poses, double time)
        {
            PruneOpeningSamples(time);
            if (collectedRevision == openingRevision && collectedTopology == openingTopologyRevision) return false;
            collectedRevision = openingRevision;
            collectedTopology = openingTopologyRevision;
            poses.Clear();
            CollectVisibleBranches();
            foreach (var (sample, parts, moving) in visibleBranches)
            {
                Bundle seam = sample.Joint;
                Wrench motion = sample.Motion;
                float sign = moving == seam.A ? -1 : 1;
                Quaternion turn = OpeningRotation(motion.Angular * sign);
                Vector3 pivot = seam.Point * PartSpec.Stud;
                Vector3 shift = motion.Linear * sign + pivot - turn * pivot;
                foreach (int part in parts) poses.Add(new OpeningPose(part, shift, turn));
            }
            return true;
        }

        void CollectVisibleBranches()
        {
            visibleBranches.Clear();
            foreach (OpeningSample sample in openings)
            {
                List<int> parts = OpeningGroup(sample.Joint, out int moving);
                if (parts.Count > 0) visibleBranches.Add((sample, parts, moving));
            }
            // Apply the parent transform outside any opening nested in that branch.
            visibleBranches.Sort((a, b) => b.Parts.Count.CompareTo(a.Parts.Count));
            carriedParts.Clear();
            int visibleCount = 0;
            for (int i = 0; i < visibleBranches.Count; i++)
            {
                var branch = visibleBranches[i];
                Bundle seam = branch.Sample.Joint;
                int stationary = branch.Moving == seam.A ? seam.B : seam.A;
                // A carried connection moves as a unit until its own studs
                // actually reach the pull-out threshold.
                if (!branch.Sample.Retained && carriedParts.Contains(stationary)) continue;
                visibleBranches[visibleCount++] = branch;
                if (branch.Sample.Retained) carriedParts.UnionWith(branch.Parts);
            }
            visibleBranches.RemoveRange(visibleCount, visibleBranches.Count - visibleCount);
        }

        List<int> OpeningGroup(Bundle seam, out int moving)
        {
            if (openingGroups.TryGetValue(seam, out var cached) && cached.Revision == openingTopologyRevision)
            {
                moving = cached.Moving;
                return cached.Parts;
            }
            moving = OpeningSide(seam);
            int stationary = moving == seam.A ? seam.B : seam.A;
            List<int> parts = cached.Parts ?? new List<int>();
            parts.Clear();
            openingVisited ??= new bool[Parts.Count];
            openingQueue ??= new int[Parts.Count];
            Array.Clear(openingVisited, 0, openingVisited.Length);

            // An alternate connection between the two sides braces the entire
            // branch. Keep it seated instead of moving a single part into it.
            int stationaryRoot = TraverseOpeningGroup(stationary, seam, null);
            if (!openingVisited[moving])
            {
                int movingRoot = TraverseOpeningGroup(moving, seam, parts);
                if (movingRoot < stationaryRoot)
                {
                    // Keep the chassis fixed in the visual frame when a branch
                    // such as an axle and its wheels opens underneath it.
                    moving = stationary;
                    parts.Clear();
                    Array.Clear(openingVisited, 0, openingVisited.Length);
                    TraverseOpeningGroup(moving, seam, parts);
                }
            }
            openingGroups[seam] = (openingTopologyRevision, parts, moving);
            return parts;
        }

        int TraverseOpeningGroup(int seed, Bundle cut, List<int> parts)
        {
            int root = seed;
            int tail = 0;
            openingQueue[tail++] = seed;
            openingVisited[seed] = true;
            for (int head = 0; head < tail; head++)
            {
                int part = openingQueue[head];
                if (part == OpeningAnchorPart || (root != OpeningAnchorPart && part < root))
                    root = part;
                parts?.Add(part);
                foreach (int index in neighbors[part])
                {
                    Bundle link = bundles[index];
                    if (link.Remaining == 0 || link == cut) continue;
                    int next = link.A == part ? link.B : link.A;
                    if (openingVisited[next]) continue;
                    openingVisited[next] = true;
                    openingQueue[tail++] = next;
                }
            }
            return root == OpeningAnchorPart ? -1 : root;
        }
    }
}
