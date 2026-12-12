using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    public sealed partial class TestVehicle
    {
        readonly List<VehicleStrength.OpeningPose> openingPoses = new();
        readonly List<(VehicleStrength.Fastener Fastener, int Part, float Engagement)> openingMounts = new();
        readonly Dictionary<int, VehicleStrength.OpeningPose> visibleOpenings = new();
        readonly Dictionary<int, Transform> openingVisuals = new();
        readonly List<int> activeOpeningVisuals = new();

        internal StudReleaseMode StudRelease => strength?.StudRelease ?? StudReleaseMode.Recovery;
        bool ShowsProgressiveRelease => StudRelease == StudReleaseMode.Progressive;

        void UpdateOpeningVisuals()
        {
            if (!ShowsProgressiveRelease) return;
            openingPoses.Clear();
            strength.CollectOpeningVisuals(openingPoses, Time.timeAsDouble);
            visibleOpenings.Clear();
            foreach (VehicleStrength.OpeningPose pose in openingPoses)
            {
                if (partViews[pose.Part] == null) continue;
                visibleOpenings[pose.Part] = visibleOpenings.TryGetValue(pose.Part, out var parent)
                    ? new VehicleStrength.OpeningPose(pose.Part, parent.Offset + parent.Rotation * pose.Offset,
                        parent.Rotation * pose.Rotation) : pose;
            }

            foreach (int index in activeOpeningVisuals)
            {
                if (!visibleOpenings.ContainsKey(index))
                    openingVisuals[index].SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            activeOpeningVisuals.Clear();
            foreach (var (index, pose) in visibleOpenings)
            {
                if (!openingVisuals.TryGetValue(index, out Transform visual))
                {
                    visual = CreateOpeningVisual(index);
                    openingVisuals.Add(index, visual);
                }
                Transform root = partViews[index];
                Transform frame = partFragments[index].Body.transform;
                Vector3 center = frame.InverseTransformPoint(root.position);
                Vector3 target = frame.TransformPoint(pose.Rotation * center + pose.Offset);
                Quaternion bodyToPart = Quaternion.Inverse(root.rotation) * frame.rotation;
                Quaternion turn = bodyToPart * pose.Rotation * Quaternion.Inverse(bodyToPart);
                if (strength.Parts[index].Mirrored) turn = VehiclePart.ReflectRotation(turn);
                visual.SetLocalPositionAndRotation(root.InverseTransformPoint(target), turn);
                activeOpeningVisuals.Add(index);
            }
        }

        Transform CreateOpeningVisual(int index)
        {
            Transform root = partViews[index];
            Transform visual = new GameObject("Opening joint graphics").transform;
            for (int child = root.childCount - 1; child >= 0; child--)
            {
                Transform branch = root.GetChild(child);
                if (branch.GetComponentInChildren<Collider>(true) == null &&
                    branch.GetComponentInChildren<Rigidbody>(true) == null)
                    branch.SetParent(visual, false);
            }
            visual.SetParent(root, false);
            if (root.TryGetComponent(out MeshRenderer source) && root.TryGetComponent(out MeshFilter filter))
            {
                visual.gameObject.layer = root.gameObject.layer;
                visual.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var renderer = visual.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.shadowCastingMode = source.shadowCastingMode;
                renderer.receiveShadows = source.receiveShadows;
                renderer.enabled = source.enabled;
                source.enabled = false;
            }
            return visual;
        }

        void AddOpeningMounts(List<RecoveringMount> mounts, double time)
        {
            openingMounts.Clear();
            strength.CollectOpeningMounts(openingMounts, time);
            foreach (var (fastener, index, engagement) in openingMounts)
            {
                int mount = index == fastener.A ? fastener.MountA : fastener.MountB;
                Transform view = openingVisuals.TryGetValue(index, out Transform visual) ? visual : partViews[index];
                Vector3 point = strength.Parts[index].LocalMount(mount).Position;
                mounts.Add(new RecoveringMount(view, point, engagement, opening: true));
            }
        }
    }
}
