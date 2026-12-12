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
        VehicleAssembly moduleSelection, rotatedSelection, flippedSelection, remainingSelection, liftedSelection, copiedSelection;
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
            if (id != 0) BrickAudio.Editor(BrickAudio.Cue.Select);
            if (!toggle) selectionIds.Clear();
            if (id != 0)
            {
                bool remove = toggle && selectionIds.Contains(id);
                string key = assembly.Find(id)?.GroupId;
                if (key == null)
                {
                    if (remove) selectionIds.Remove(id);
                    else selectionIds.Add(id);
                }
                else
                {
                    selectionIds.RemoveAll(member => assembly.Find(member)?.GroupId == key);
                    if (!remove)
                    {
                        foreach (var member in assembly.Parts)
                            if (member.GroupId == key && member.Id != id) selectionIds.Add(member.Id);
                        selectionIds.Add(id);
                    }
                }
            }
            UpdateSelection();
            hud.Refresh();
        }

        internal bool CanUngroup => SelectedParts.Any(p => p.GroupId != null);
        internal bool CanGroup => SelectionCount > 1 &&
            (Selected.GroupId == null || SelectedParts.Any(p => p.GroupId != Selected.GroupId));

        internal void GroupSelection(bool release)
        {
            if (held != null || !(release ? CanUngroup : CanGroup)) return;
            Remember(assembly.Copy());
            assembly.AssignGroup(new HashSet<int>(selectionIds), release ? null : System.Guid.NewGuid().ToString("N"));
            UpdateSelection();
            hud.Refresh();
        }

        internal VehicleAssembly ModuleSelection => SelectionCount == 1
            ? VehicleAssembly.FromPlacedParts(new List<VehiclePart> { Selected }) : moduleSelection;

        internal void InsertModule(VehicleAssembly model)
        {
            CancelHeld();
            var module = assembly.CopyConnectedSelection(model);
            if (module == null) throw new System.IO.InvalidDataException("Модуль должен быть связной сборкой.");
            module.AssignGroup(null, module.Parts.Count > 1 ? System.Guid.NewGuid().ToString("N") : null);
            copiedFromSelection = selectionIds.ToArray();
            heldGroup = module;
            pickedSelection = module.Parts.Select(p => p.Id).ToArray();
            BeginHold(module.Parts.FirstOrDefault(p => !p.IsWheel) ?? module.Parts[0]);
        }

        Bounds selectedBounds;
        Bounds SelectionBounds() => selectedBounds;

        // Undoing an ungroup after selecting one member restores the whole group.
        void ExpandRestoredGroups()
        {
            if (SelectionCount == 0) return;
            var ids = new HashSet<int>(selectionIds);
            var groups = new HashSet<string>();
            foreach (var part in assembly.Parts)
                if (ids.Contains(part.Id) && part.GroupId != null) groups.Add(part.GroupId);
            if (groups.Count == 0) return;
            foreach (var part in assembly.Parts)
                if (groups.Contains(part.GroupId) && ids.Add(part.Id)) selectionIds.Add(part.Id);
        }

        void RefreshSelectionActions()
        {
            moduleSelection = rotatedSelection = flippedSelection = remainingSelection = liftedSelection = copiedSelection = null;
            if (held != null || SelectionCount == 0) return;
            if (SelectionCount > 1)
            {
                if (assembly.TrySplitSelection(selectionIds, out var remaining, out var group))
                {
                    remainingSelection = remaining;
                    liftedSelection = group;
                }
                copiedSelection = assembly.CopyConnectedSelection(group);
                if (copiedSelection != null) moduleSelection = group;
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
            if (destination.Legacy || assembly.IsOccupied(targetId, mountIndex)) yield break;
            if (pickedSelection is not { Length: > 1 })
            {
                foreach (VehiclePart candidate in assembly.SnapsAt(held, heldTurn, targetId, mountIndex, destination, heldFlipped))
                    yield return (candidate, candidate.Bounds.center);
                yield break;
            }
            foreach (VehiclePart member in heldGroup.Parts)
            foreach (VehiclePart candidate in assembly.SnapsAt(member, heldTurn, targetId, mountIndex, destination, heldFlipped, heldGroup))
            {
                Quaternion rotation = candidate.Rotation * Quaternion.Inverse(member.Rotation);
                Vector3 position = candidate.Position + rotation * (held.Position - member.Position);
                yield return (held.At(position, rotation * held.Rotation), candidate.Bounds.center);
            }
        }
    }
}
