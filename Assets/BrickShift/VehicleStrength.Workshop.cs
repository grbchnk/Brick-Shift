using System;
using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    // Each direction runs on an isolated solver. The workshop assembly stays intact.
    sealed partial class VehicleStrength
    {
        internal sealed class Survey
        {
            internal readonly int Anchor;
            internal readonly StudReleaseMode Mode;
            internal readonly int Gravity;
            internal readonly bool[] Released;
            internal readonly float[] Gap;
            internal readonly float[] Peak;
            internal readonly int[] Branch;
            internal readonly Dictionary<int, float> Worst = new();
            internal int Bridges;

            internal Survey(int anchor, int count, StudReleaseMode mode, int gravity)
            {
                Mode = mode;
                Gravity = gravity;
                Released = new bool[count];
                Gap = new float[count];
                Anchor = anchor;
                Peak = new float[count];
                Branch = new int[count];
            }
        }

        internal static Survey Inspect(VehicleAssembly model, int gravity = 1)
        {
            var indices = new Dictionary<int, int>(model.Parts.Count);
            for (int i = 0; i < model.Parts.Count; i++) indices.Add(model.Parts[i].Id, i);
            using var solver = new VehicleStrength(model, indices, GamePreferences.Current.StudRelease);
            return solver.Measure(model, indices, gravity);
        }

        Survey Measure(VehicleAssembly model, Dictionary<int, int> indices, int gravity)
        {
            int root = -1;
            for (int i = 0; i < Parts.Count; i++)
            {
                if (Parts[i].IsWheel) continue;
                if (root < 0 || Prefer(i, root)) root = i;
            }
            var result = new Survey(root < 0 ? 0 : Parts[root].Id, Fasteners.Length, StudRelease, gravity);
            if (root < 0 || Fasteners.Length == 0) return result;
            Collect(root, component, componentLinks);
            MarkBridges(root, result);
            // A resultant through the centre of mass gives uniform acceleration.
            // PrepareLoads subtracts the rigid motion; each seam carries the residual.
            var scale = new SimulationScale(GamePreferences.Current.ModelSize, StudRelease);
            float force = scale.Kilograms(model.Mass) * 9.81f * gravity / scale.ForceFactor;
            Vector3 center = model.CenterOfMass;
            var members = new List<int>(component);
            var loads = new List<Load>(1);
            var broken = new List<Fastener>();
            for (int i = 0; i < 6; i++)
            {
                Vector3 axis = i < 2 ? Vector3.right : i < 4 ? Vector3.up : Vector3.forward;
                loads.Clear();
                loads.Add(Load.AtPoint(root, axis * ((i & 1) == 0 ? force : -force), center));
                broken.Clear();
                using var probe = new VehicleStrength(model, indices, StudRelease) { OpeningAnchorPart = root };
                probe.Probe(members, loads, broken, result);
            }
            foreach (int edge in componentLinks)
            {
                var link = model.Connections[edge];
                Accumulate(link.PartA, result.Peak[edge]);
                Accumulate(link.PartB, result.Peak[edge]);
            }
            return result;

            void Accumulate(int id, float value)
            {
                result.Worst.TryGetValue(id, out float prior);
                result.Worst[id] = Mathf.Max(prior, value);
            }

            bool Prefer(int a, int b)
            {
                bool chassis = Parts[a].Kind == PartKind.Chassis;
                if (chassis != (Parts[b].Kind == PartKind.Chassis)) return chassis;
                if (neighbors[a].Count != neighbors[b].Count) return neighbors[a].Count > neighbors[b].Count;
                if (Parts[a].Mass != Parts[b].Mass) return Parts[a].Mass > Parts[b].Mass;
                return Parts[a].Id < Parts[b].Id;
            }
        }

        void Probe(List<int> members, List<Load> loads, List<Fastener> broken, Survey report)
        {
            // Use the same pressure sampling and release code as the running vehicle.
            // Reapply steady pressure only while there is retained deformation or wear.
            const float dt = TestVehicle.PressureResponseTime;
            for (int step = 0; step < 3; step++)
            {
                double time = step * (double)dt;
                Resolve(members, loads, 1, time, dt, broken);
                bool changed = recovering.Count != 0;
                foreach (int index in componentSeams)
                {
                    Bundle seam = bundles[index];
                    bool opened = seam.OpeningIndex >= 0;
                    OpeningSample sample = opened ? openings[seam.OpeningIndex] : default;
                    changed |= sample.Retained;
                    Quaternion turn = opened ? OpeningRotation(sample.Motion.Angular) : Quaternion.identity;
                    // A point can unload onto its neighbours while the whole plane still holds.
                    // Failed seams no longer have an intact reaction to measure.
                    float shared = float.PositiveInfinity;
                    if (SharedStudPlane(seam) &&
                        seam.Remaining == seam.Edges.Count)
                    {
                        Wrench load = SeamLoad(seam, componentSeams.Count == component.Count - 1);
                        shared = Mathf.Sqrt(SeatedDemandSquared(seam, load, time, false));
                    }
                    foreach (int edge in seam.Edges)
                    {
                        Fastener f = Fasteners[edge];
                        report.Released[edge] |= f.Failed;
                        float ratio = Mathf.Min(shared, Mathf.Sqrt(Mathf.Max(0, Demand(edge, time))));
                        if (f.Failed) ratio = Mathf.Max(1, ratio);
                        if (opened)
                        {
                            float gap = Mathf.Clamp01(OpeningGap(f, sample.Motion.Linear, turn) / PartSpec.StudHeight);
                            report.Gap[edge] = Mathf.Max(report.Gap[edge], gap);
                            ratio = Mathf.Max(ratio, gap);
                        }
                        if (float.IsFinite(ratio)) report.Peak[edge] = Mathf.Max(report.Peak[edge], ratio);
                    }
                }
                if (broken.Count != 0 || !changed) break;
            }
        }

        // Iterative DFS over seams, not individual studs. Branch is the number
        // detached from the anchor only if every fastener of that seam lets go.
        void MarkBridges(int root, Survey result)
        {
            int count = Parts.Count;
            var order = new int[count];
            var low = new int[count];
            var sizes = new int[count];
            var next = new int[count];
            var parent = new int[count];
            var stack = new Stack<int>();
            int time = 1;
            stack.Push(root);
            parent[root] = -1;
            order[root] = low[root] = sizes[root] = 1;
            while (stack.Count != 0)
            {
                int node = stack.Peek();
                if (next[node] < neighbors[node].Count)
                {
                    int index = neighbors[node][next[node]++];
                    if (index == parent[node]) continue;
                    Bundle seam = bundles[index];
                    int other = seam.A == node ? seam.B : seam.A;
                    if (order[other] != 0) low[node] = Math.Min(low[node], order[other]);
                    else
                    {
                        parent[other] = index;
                        order[other] = low[other] = ++time;
                        sizes[other] = 1;
                        stack.Push(other);
                    }
                    continue;
                }
                stack.Pop();
                if (node == root) break;
                int up = stack.Peek();
                sizes[up] += sizes[node];
                low[up] = Math.Min(low[up], low[node]);
                if (low[node] <= order[up]) continue;
                result.Bridges++;
                foreach (int edge in bundles[parent[node]].Edges) result.Branch[edge] = sizes[node];
            }
        }
    }
}
