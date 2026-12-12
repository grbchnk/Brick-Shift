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

        internal StudReleaseMode StudRelease => strength?.StudRelease ?? GamePreferences.DefaultStudRelease;
        bool ShowsProgressiveRelease => StudRelease == StudReleaseMode.Progressive;

        readonly HashSet<int> axleParts = new();

        void SyncOpeningPoses(bool reconnect = false)
        {
            if (ShowsProgressiveRelease && strength.CollectOpeningVisuals(openingPoses, Time.fixedTimeAsDouble))
                ApplyOpeningPoses();
            else if (!reconnect) return;

            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Bearing == null || wheel.AxlePart < 0) continue;
                bool opened = visibleOpenings.TryGetValue(wheel.AxlePart, out var pose);
                BindBearing(wheel, opened ? pose.Rotation : Quaternion.identity, pose.Offset);
            }
        }

        // Unity captures the connected angular frame when a joint is bound.
        // Bind in the design pose, never in the current steered or deflected pose.
        static void BindBearing(RunningWheel wheel, Quaternion rotation, Vector3 offset)
        {
            Rigidbody host = wheel.Fragment.Body;
            Joint joint = wheel.Steering != null ? wheel.Steering : wheel.Bearing;
            if (joint.connectedBody == host && rotation.Equals(wheel.MountRotation) &&
                offset.Equals(wheel.MountOffset)) return;

            Quaternion frame = host.rotation;
            Quaternion delta = frame * rotation * Quaternion.Inverse(wheel.MountRotation) * Quaternion.Inverse(frame);
            Vector3 anchor = rotation * wheel.MountPoint + offset;
            Vector3 point = host.position + frame * anchor;
            Rigidbody carrier = wheel.Knuckle != null ? wheel.Knuckle : wheel.Tire;
            Quaternion neutral = frame * rotation * wheel.Upright;
            Quaternion current = delta * carrier.rotation;
            // Keep only the permitted relative rotation (steering or spin).
            Quaternion relative = Quaternion.Inverse(neutral) * current;
            Vector3 axis = wheel.Knuckle != null ? Vector3.up : Vector3.right;
            Vector3 twist = Vector3.Project(new Vector3(relative.x, relative.y, relative.z), axis);
            Quaternion aligned = neutral * new Quaternion(twist.x, twist.y, twist.z, relative.w).normalized;
            Quaternion correction = aligned * Quaternion.Inverse(carrier.rotation);
            // Transport spin with the bearing instead of feeding the old
            // transverse angular velocity back as a constraint impulse.
            if (!wheel.Tire.isKinematic)
                wheel.Tire.angularVelocity = host.angularVelocity +
                    correction * (wheel.Tire.angularVelocity - host.angularVelocity);
            Vector3 center = point - aligned * joint.anchor;
            if (wheel.Knuckle != null)
            {
                Quaternion tireRotation = correction * wheel.Tire.rotation;
                Vector3 bearing = aligned * wheel.AxleInKnuckle;
                tireRotation = Quaternion.FromToRotation(tireRotation * Vector3.right, bearing) * tireRotation;
                SetBearingPose(wheel.Tire, center - tireRotation * wheel.Bearing.anchor, tireRotation);
            }
            // The joint frame is built from Transforms, which can still contain
            // the interpolated render pose after a Rigidbody teleport.
            host.transform.SetPositionAndRotation(host.position, frame);
            joint.connectedBody = null;
            SetBearingPose(carrier, point - neutral * joint.anchor, neutral);
            joint.connectedBody = host;
            joint.connectedAnchor = anchor;
            SetBearingPose(carrier, center, aligned);
            wheel.HubMoved = true;
            wheel.MountRotation = rotation;
            wheel.MountOffset = offset;
        }

        static void SetBearingPose(Rigidbody body, Vector3 position, Quaternion rotation)
        {
            body.transform.SetPositionAndRotation(position, rotation);
            body.position = position;
            body.rotation = rotation;
        }

        void ApplyOpeningPoses()
        {
            visibleOpenings.Clear();
            foreach (VehicleStrength.OpeningPose pose in openingPoses)
            {
                if (partViews[pose.Part] == null || wheelsByPart[pose.Part] != null) continue;
                visibleOpenings[pose.Part] = visibleOpenings.TryGetValue(pose.Part, out var parent)
                    ? new VehicleStrength.OpeningPose(pose.Part, parent.Offset + parent.Rotation * pose.Offset,
                        parent.Rotation * pose.Rotation) : pose;
            }

            foreach (int index in activeOpeningVisuals)
            {
                if (visibleOpenings.ContainsKey(index)) continue;
                if (axleParts.Contains(index))
                {
                    VehiclePart part = strength.Parts[index];
                    partViews[index].SetLocalPositionAndRotation(part.Position, part.Rotation);
                }
                else openingVisuals[index].SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            activeOpeningVisuals.Clear();
            foreach (var (index, pose) in visibleOpenings)
            {
                activeOpeningVisuals.Add(index);
                if (axleParts.Contains(index))
                {
                    VehiclePart part = strength.Parts[index];
                    partViews[index].SetLocalPositionAndRotation(pose.Rotation * part.Position + pose.Offset,
                        pose.Rotation * part.Rotation);
                    continue;
                }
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
