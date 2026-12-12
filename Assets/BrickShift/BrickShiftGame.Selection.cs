using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        readonly List<int> selectionIds = new();
        readonly List<Transform> tintedParts = new();
        int[] pickedSelection;
        int[] copiedFromSelection;
        Bounds pickedBounds;
        VehicleAssembly rotatedSelection, flippedSelection, remainingSelection, liftedSelection, copiedSelection;
        internal int SelectionCount => selectionIds.Count;
        internal IEnumerable<VehiclePart> SelectedParts => selectionIds.Select(assembly.Find);
        internal bool CanRotateSelection => rotatedSelection != null;
        internal bool CanFlipSelection => flippedSelection != null;
        internal bool CanMoveSelection => SelectionCount == 1 || liftedSelection != null;
        internal bool CanDeleteSelection => CanMoveSelection;
        internal bool CanCopySelection => held == null && (SelectionCount == 1 || copiedSelection != null);
        internal bool CanSetWheelRoles => SelectionCount != 0 && SelectedParts.All(part => part.IsWheel);
        internal bool CanSetDrivenRole => CanSetWheelRoles &&
            SelectedParts.All(part => assembly.AxleFor(part.Id)?.Spec.AxleTuning.Torque > 0);
        internal bool CanSetSteeringRole => CanSetWheelRoles &&
            SelectedParts.All(part => assembly.AxleFor(part.Id)?.Spec.AxleTuning.SteeringDegrees > 0);
        internal bool CanInvertSteering => CanSetWheelRoles &&
            SelectedParts.All(part => (assembly.ResolveWheelRole(part) & WheelRole.Steering) != 0);

        void SetSelection(int id, bool toggle = false)
        {
            hud.ClosePaintPalette();
            if (!toggle) selectionIds.Clear();
            if (id != 0 && (!toggle || !selectionIds.Remove(id))) selectionIds.Add(id);
            UpdateSelection();
            hud.Refresh();
        }

        Bounds SelectionBounds()
        {
            Bounds bounds = Selected.Bounds;
            foreach (VehiclePart part in SelectedParts) bounds.Encapsulate(part.Bounds);
            return bounds;
        }

        void RefreshSelectionActions()
        {
            rotatedSelection = flippedSelection = remainingSelection = liftedSelection = copiedSelection = null;
            if (held != null || SelectionCount == 0) return;
            if (SelectionCount > 1)
            {
                if (assembly.TrySplitSelection(selectionIds, out var remaining, out var group))
                {
                    remainingSelection = remaining;
                    liftedSelection = group;
                }
                copiedSelection = assembly.CopyConnectedSelection(group);
                return;
            }
            if (Selected.IsWheel) return;
            var rotated = assembly.Copy();
            if (rotated.Rotate(Selected.Id)) rotatedSelection = rotated;
            var flipped = assembly.Copy();
            if (flipped.Flip(Selected.Id)) flippedSelection = flipped;
        }

        IEnumerable<(VehiclePart Pivot, Vector3 ContactingCenter)> SnapHeldAt(int targetId, int mountIndex, Mount destination)
        {
            if (pickedSelection is not { Length: > 1 })
            {
                foreach (VehiclePart candidate in assembly.SnapsAt(held, heldTurn, targetId, mountIndex, destination, heldFlipped))
                    yield return (candidate, candidate.Bounds.center);
                yield break;
            }
            foreach (VehiclePart member in heldGroup.Parts)
            foreach (VehiclePart candidate in assembly.SnapsAt(member, heldTurn, targetId, mountIndex, destination, heldFlipped))
            {
                Quaternion rotation = candidate.Rotation * Quaternion.Inverse(member.Rotation);
                Vector3 position = candidate.Position + rotation * (held.Position - member.Position);
                yield return (held.At(position, rotation * held.Rotation), candidate.Bounds.center);
            }
        }
    }
}
