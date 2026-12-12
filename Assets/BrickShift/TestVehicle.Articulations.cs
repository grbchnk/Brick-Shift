using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    public sealed partial class TestVehicle
    {
        const float FigurePullOutForce = 6;
        const float FigureConnectorRadius = 1.5f * PartSpec.Millimeter;
        const float FigureJointFriction = .025f * TorqueUnitsPerMilliNewtonMeter;
        readonly List<ArticulatedMember> articulated = new();
        bool panelsOpen;
        internal bool HasPanels
        {
            get
            {
                foreach (ArticulatedMember member in articulated)
                    if (strength.Parts[member.Part].Spec.Category == PartCategory.Doors) return true;
                return false;
            }
        }

        void BuildArticulations()
        {
            for (int i = 0; i < strength.Parts.Count; i++)
            {
                VehiclePart part = strength.Parts[i];
                if (part.Spec.Articulation is ArticulatedSpec rig)
                {
                    var members = new ArticulatedMember[rig.segments.Length];
                    var nodes = new Transform[members.Length];
                    for (int k = 0; k < nodes.Length; k++) nodes[k] = partViews[i].GetChild(k);
                    for (int k = 1; k < rig.segments.Length; k++)
                    {
                        ArticulatedSpec.Segment entry = rig.segments[k];
                        members[k] = Articulate(i, nodes[k], members[entry.parent], entry.pivot, entry.axis,
                            entry.limits, entry.grams, panel: part.Spec.Category == PartCategory.Doors);
                    }
                }
                else if (part.Spec.SwingDoor)
                {
                    Vector3 pivot = part.Spec.Mounts[0].Position;
                    Vector2 limits = part.Spec.LDrawId == "3821" ? new Vector2(-4, 95) : new Vector2(-95, 4);
                    Articulate(i, partViews[i].GetChild(0), null, pivot, Vector3.up,
                        limits, part.Mass * .88f, panel: true);
                }
            }
        }

        ArticulatedMember Articulate(int part, Transform view, ArticulatedMember parent, Vector3 pivot,
            Vector3 axis, Vector2 limits, float grams, bool panel)
        {
            Transform root = partViews[part];
            Vector3 worldPivot = root.TransformPoint(pivot);
            Vector3 worldAxis = root.TransformDirection(strength.Parts[part].Mirrored ?
                -VehiclePart.ReflectX(axis) : axis);
            view.SetParent(transform, true);
            Rigidbody body = AddBody(view, SimulationScale.Active.Kilograms(grams));
            body.angularDamping = panel ? .35f : .65f;
            Rigidbody host = parent != null ? parent.Body : partFragments[part].Body;
            Joint joint;
            if (limits.x != limits.y)
            {
                HingeJoint hinge = view.gameObject.AddComponent<HingeJoint>();
                hinge.axis = view.InverseTransformDirection(worldAxis).normalized;
                hinge.useLimits = true;
                hinge.limits = new JointLimits { min = limits.x, max = limits.y, contactDistance = 1.5f };
                if (panel)
                {
                    hinge.spring = new JointSpring
                    {
                        spring = .085f * SimulationScale.Active.ForceFactor,
                        damper = .012f * SimulationScale.Active.ForceFactor
                    };
                    hinge.useSpring = true;
                }
                else
                {
                    // A zero-speed motor supplies capped joint friction. A load
                    // above it bends the limb without a spring restoring the pose.
                    hinge.motor = new JointMotor
                    {
                        force = FigureJointFriction * SimulationScale.Active.MassFactor
                    };
                    hinge.useMotor = true;
                }
                joint = hinge;
            }
            else
                joint = view.gameObject.AddComponent<FixedJoint>();

            joint.connectedBody = host;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = view.InverseTransformPoint(worldPivot);
            joint.connectedAnchor = host.transform.InverseTransformPoint(worldPivot);
            joint.enableCollision = false;
            joint.breakForce = (panel ? 10f : FigurePullOutForce * PartSpec.UnitsPerMeter) *
                SimulationScale.Active.ForceFactor;
            joint.breakTorque = joint.breakForce * (panel ? PartSpec.Stud * .6f : FigureConnectorRadius);

            var member = view.gameObject.AddComponent<ArticulatedMember>();
            member.Vehicle = this;
            member.Body = body;
            member.Joint = joint;
            member.Part = part;
            member.Parent = parent;
            member.Grams = grams;
            member.Colliders = view.GetComponentsInChildren<Collider>();
            Listen(body);
            foreach (Collider own in member.Colliders)
                foreach (Collider other in solidColliders[part])
                    if (own != other) Physics.IgnoreCollision(own, other);
            articulated.Add(member);
            return member;
        }

        float StructureGrams(int index)
        {
            PartSpec spec = strength.Parts[index].Spec;
            if (spec.Articulation != null) return spec.Articulation.segments[0].grams;
            return spec.SwingDoor ? spec.Mass * .12f : spec.Mass;
        }

        static Vector3 StructureCenter(VehiclePart part)
        {
            Vector3 point = part.Spec.Articulation?.segments[0].LocalBounds.center ??
                (part.Spec.SwingDoor ? part.Spec.Mounts[0].Position : part.Spec.MassCenter);
            return part.WorldPoint(point);
        }

        Rigidbody ClosestArticulatedBody(int part, Vector3 point)
        {
            Rigidbody target = null;
            float closest = .025f;
            foreach (ArticulatedMember member in articulated)
            {
                if (member.Part != part) continue;
                foreach (Collider collider in member.Colliders)
                {
                    float distance = (collider.ClosestPoint(point) - point).sqrMagnitude;
                    if (distance >= closest) continue;
                    target = member.Body;
                    closest = distance;
                }
            }
            return target;
        }

        void ReconnectArticulations()
        {
            foreach (ArticulatedMember member in articulated)
            {
                if (member.Parent != null || member.Joint == null) continue;
                Rigidbody host = partFragments[member.Part].Body;
                if (member.Joint.connectedBody == host) continue;
                member.Joint.connectedBody = host;
                member.Joint.connectedAnchor =
                    host.transform.InverseTransformPoint(member.transform.TransformPoint(member.Joint.anchor));
            }
        }

        internal void ReleaseArticulatedMember(ArticulatedMember broken)
        {
            var branch = new List<ArticulatedMember>();
            foreach (ArticulatedMember member in articulated)
                for (ArticulatedMember ancestor = member; ancestor != null; ancestor = ancestor.Parent)
                    if (ancestor == broken)
                    {
                        branch.Add(member);
                        break;
                    }
            foreach (ArticulatedMember member in branch)
            {
                articulated.Remove(member);
                member.Vehicle = null;
                partFragments[member.Part].Mass -= member.Grams;
                foreach (Collider own in member.Colliders)
                {
                    colliderParts.Remove(own);
                    foreach (Collider other in solidColliders[member.Part])
                        if (own != other && colliderParts.ContainsKey(other))
                            Physics.IgnoreCollision(own, other, false);
                }
            }
            if (branch.Count > 0) BrickAudio.Break(1, broken.Grams);
        }

        internal void TogglePanels()
        {
            panelsOpen = !panelsOpen;
            foreach (ArticulatedMember member in articulated)
            {
                if (strength.Parts[member.Part].Spec.Category != PartCategory.Doors ||
                    member.Joint is not HingeJoint hinge)
                    continue;
                JointSpring hingeSpring = hinge.spring;
                JointLimits limits = hinge.limits;
                hingeSpring.targetPosition = panelsOpen ?
                    (Mathf.Abs(limits.min) > limits.max ? limits.min + 5 : limits.max - 5) : 0;
                hinge.spring = hingeSpring;
            }
        }
    }
}
