using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame : MonoBehaviour
    {
        [SerializeField] Shader litShader;
        [SerializeField] Shader unlitShader;

        readonly Dictionary<Collider, int> pickIds = new();
        readonly Dictionary<int, Transform> partViews = new();
        readonly List<PartConnection> clipPreview = new();
        readonly Stack<(VehicleAssembly Model, bool Replaced)> undo = new();
        readonly Stack<(VehicleAssembly Model, bool Replaced)> redo = new();

        VehicleAssembly assembly;
        VehicleAssembly beforePickup;
        VehicleAssembly heldGroup;
        VehiclePart held;
        VehiclePart snapped;
        WorkshopArt art;
        WorkshopHud hud;
        Camera view;
        Transform bench;
        Transform benchFloor;
        Transform track;
        Transform looseParts;
        Transform buildParts;
        Transform selection;
        Transform ghost;
        Transform mirrorGhost;
        float? mirrorX;
        Vector3? previousPreviewPosition;
        int heldSourceId;
        int heldTurn;
        bool heldFlipped;
        float wheelSteps;
        bool cyclingCatalog;
        bool editorRightHeld;
        bool rightPressConsumed;
        float yaw = 146;
        float pitch = 23;
        float orbitDistance = 8.5f;
        Vector3 orbitCenter;
        TestVehicle runner;
        float workshopPhysicsStep;
        Vector3 workshopGravity;
        bool workshopPatchFriction;
        bool runPhysicsActive;
        bool snapDirty = true;
        Ray previousSnapRay;
        public VehicleAssembly Assembly => assembly;
        public TestVehicle Runner => runner;
        public VehiclePart Selected => SelectionCount == 0 ? null : assembly.Find(selectionIds[^1]);
        public VehiclePart Held => held;
        internal bool CanCycleHeld => held != null && heldGroup == null;
        internal bool CarryingMovedParts => beforePickup != null;
        public bool CanUndo => undo.Count != 0;
        public bool CanRedo => redo.Count != 0;
        internal bool SymmetricBuild => mirrorX.HasValue;
        public bool CanTest => held == null && assembly.Parts.Any(part => part.IsWheel);

        void Awake()
        {
            LoadPreferences();
            BrickAudio.Initialize(transform);
            art = new WorkshopArt(litShader, unlitShader);
            view = new GameObject("Workshop camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            view.transform.SetParent(transform, false);
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = WorkshopPalette.Sky;
            view.fieldOfView = 40;
            view.nearClipPlane = .035f;
            view.farClipPlane = 145;
            view.allowHDR = true;
            art.Light(transform, view);
            CreateImpactGrade();
            bench = Group("Assembly studio", transform);
            benchFloor = art.Bench(bench);
            track = Group("Test grounds", transform);
            track.gameObject.SetActive(false);
            assembly = VehicleAssembly.Starter();
            hud = new WorkshopHud(this, art);
            Rebuild();
            FitCamera();
            UpdateCamera(true);
        }

        void OnDisable() => StopBufferedImpact();

        void OnDestroy()
        {
            BrickAudio.Shutdown();
            impactPlayback?.Dispose();
            EndStrength();
            RestoreWorkshopPhysics();
            RestorePreferenceGlobals();
            if (impactGradeProfile != null)
            {
                foreach (var component in impactGradeProfile.components) Destroy(component);
                Destroy(impactGradeProfile);
            }
            hud?.Dispose();
            art?.Dispose();
        }

        public void ClearAssembly() => ReplaceAssembly(new VehicleAssembly());
        public void LoadStarter() => ReplaceAssembly(VehicleAssembly.Starter());
        internal void LoadPreset(VehiclePreset preset) => ReplaceAssembly(VehiclePresets.Create(preset));

        internal void ReplaceAssembly(VehicleAssembly value)
        {
            strikePart = 0;
            CancelHeld();
            Remember(assembly.Copy(), replaced: true);
            ResetVisibility();
            assembly = value;
            if (SymmetricBuild) mirrorX = AssemblyMirrorPlane();
            selectionIds.Clear();
            Rebuild();
            FitCamera();
        }

        public void Undo()
        {
            CancelHeld();
            if (undo.Count == 0) return;
            var entry = undo.Pop();
            redo.Push((assembly.Copy(), entry.Replaced));
            if (entry.Replaced) ResetVisibility();
            assembly = entry.Model;
            Rebuild();
        }

        public void Redo()
        {
            CancelHeld();
            if (redo.Count == 0) return;
            var entry = redo.Pop();
            undo.Push((assembly.Copy(), entry.Replaced));
            if (entry.Replaced) ResetVisibility();
            assembly = entry.Model;
            Rebuild();
        }

        void Remember(VehicleAssembly previous, bool replaced = false)
        {
            undo.Push((previous, replaced));
            redo.Clear();
        }

        public void ChoosePart(PartKind kind)
        {
            CancelHeld();
            BeginHold(assembly.NewPart(kind));
        }

        public void DuplicatePart()
        {
            if (!CanCopySelection) return;
            VehiclePart part = Selected;
            if (SelectionCount == 1)
            {
                BeginHold(part.WithId(assembly.NewPart(part.Kind).Id).At(Vector3.zero, part.Rotation), part.Id);
                return;
            }
            copiedFromSelection = selectionIds.ToArray();
            heldGroup = copiedSelection;
            pickedSelection = heldGroup.Parts.Select(member => member.Id).ToArray();
            VehiclePart pivot = heldGroup.Parts.FirstOrDefault(member => !member.IsWheel) ?? heldGroup.Parts[0];
            BeginHold(pivot);
        }

        float AssemblyMirrorPlane() => assembly.Parts.Count == 0 ? 0 : assembly.Parts[0].Bounds.center.x;

        internal void ToggleSymmetricBuild()
        {
            mirrorX = SymmetricBuild ? null : AssemblyMirrorPlane();
            InvalidateSnap();
            hud.Refresh();
        }

        public void PickUpPart()
        {
            if (held != null || !CanMoveSelection) return;
            pickedSelection = selectionIds.ToArray();
            pickedBounds = SelectionBounds();
            VehiclePart part = Selected;
            beforePickup = assembly.Copy();
            if (SelectionCount == 1) heldGroup = assembly.Detach(part.Id);
            else
            {
                heldGroup = liftedSelection;
                assembly = remainingSelection;
                if (part.IsWheel) part = heldGroup.Parts.FirstOrDefault(item => !item.IsWheel) ?? part;
            }
            BrickAudio.Joint(false, beforePickup, heldGroup);
            StartHolding(part);
            Rebuild();
        }

        void BeginHold(VehiclePart part, int sourceId = 0)
        {
            BrickAudio.Editor(BrickAudio.Cue.Select);
            StartHolding(part, sourceId);
            InvalidateSnap();
            UpdateSelection();
            hud.Refresh();
        }

        void StartHolding(VehiclePart part, int sourceId = 0)
        {
            held = part;
            heldSourceId = sourceId;
            heldTurn = 0;
            heldFlipped = false;
            wheelSteps = 0;
            previousPreviewPosition = null;
            pendingWorkshopClick = false;
            selectionIds.Clear();
        }

        public void CancelHeld()
        {
            pendingWorkshopClick = false;
            pointerDraggingPart = false;
            int[] restoredSelection = selectionBeforePointerDrag ?? pickedSelection;
            selectionBeforePointerDrag = null;
            if (held == null) return;
            int[] originals = copiedFromSelection;
            copiedFromSelection = null;
            int sourceId = heldSourceId;
            held = null;
            heldSourceId = 0;
            heldGroup = null;
            pickedSelection = null;
            previousPreviewPosition = null;
            InvalidateSnap();
            if (beforePickup != null)
            {
                assembly = beforePickup;
                beforePickup = null;
                selectionIds.AddRange(restoredSelection);
                Rebuild();
            }
            else if (originals != null)
            {
                selectionIds.AddRange(originals);
                UpdateSelection();
                hud.Refresh();
            }
            else if (sourceId != 0) SetSelection(sourceId);
            else hud.Refresh();
        }

        void DiscardHeld()
        {
            if (beforePickup != null)
            {
                Remember(beforePickup);
                beforePickup = null;
            }
            CancelHeld();
        }

        public void ToggleRole(WheelRole role)
        {
            if (!CanSetWheelRoles || (role == WheelRole.InvertedSteering && !CanInvertSteering) ||
                (role == WheelRole.Steering && !CanSetSteeringRole) ||
                (role == WheelRole.Driven && !CanSetDrivenRole)) return;
            Remember(assembly.Copy());
            var wheels = SelectedParts.Select(part => (part.Id, Role: assembly.ResolveWheelRole(part))).ToArray();
            bool enable = wheels.Any(wheel => (wheel.Role & role) == 0);
            foreach (var wheel in wheels)
                assembly.SetRole(wheel.Id, enable ? wheel.Role | role : wheel.Role & ~role);
            Rebuild();
        }

        internal void PaintPart(PartPaint? paint, Color32? custom = null, bool? transparent = null)
        {
            if (held != null || SelectionCount == 0) return;
            bool changed = false;
            foreach (VehiclePart part in SelectedParts.ToArray())
            {
                var style = part.IsWheel ? part.WithRole(assembly.ResolveWheelRole(part)) : part;
                var updated = style.Repaint(paint, custom, transparent);
                if (part.Paint == updated.Paint && Nullable.Equals(part.SourceColor, updated.SourceColor)) continue;
                if (!changed) Remember(assembly.Copy());
                changed = true;
                assembly.SetPaint(part.Id, updated.Paint, updated.SourceColor);
            }
            if (changed) Rebuild();
        }

        public void RotatePart()
        {
            if (held != null)
            {
                ChangeHeldTurn(1);
                return;
            }
            if (!CanRotateSelection) return;
            BrickAudio.Editor(BrickAudio.Cue.Rotate);
            Remember(assembly);
            assembly = rotatedSelection;
            Rebuild();
        }

        public void RemovePart()
        {
            if (!CanDeleteSelection) return;
            if (SelectionCount == 1)
            {
                Remember(assembly.Copy());
                assembly.Remove(Selected.Id);
            }
            else
            {
                Remember(assembly);
                assembly = remainingSelection;
            }
            BrickAudio.Editor(BrickAudio.Cue.Delete);
            selectionIds.Clear();
            Rebuild();
        }

        internal void FlipPart()
        {
            if (held != null)
            {
                if (held.IsWheel) return;
                heldFlipped = !heldFlipped;
                InvalidateSnap();
                return;
            }
            if (!CanFlipSelection) return;
            Remember(assembly);
            assembly = flippedSelection;
            Rebuild();
        }

        public void StartRun()
        {
            if (runner != null || !CanTest) return;
            if (trackLifts == null) trackLifts = art.Track(track, out trackBridge);
            // The interval must resolve successive support points on the spinning
            // convex wheels. Joint iterations alone cannot recover a missed contact.
            BeginSimulation(GamePreferences.DrivingPhysicsSteps[GamePreferences.Current.DrivingPhysicsStepIndex]);
            track.gameObject.SetActive(true);
            SpawnVehicle();
            hud.Refresh();
        }

        void BeginSimulation(float maxPhysicsStep = .005f)
        {
            pendingWorkshopClick = false;
            workshopPhysicsStep = Time.fixedDeltaTime;
            workshopGravity = Physics.gravity;
            workshopPatchFriction = Physics.improvedPatchFriction;
            runPhysicsActive = true;
            SimulationScale.Begin();
            // Play speed changes the number of fixed updates per real second, not their simulated duration.
            Time.fixedDeltaTime = Mathf.Min(workshopPhysicsStep, maxPhysicsStep);
            Physics.gravity = Vector3.down * (GamePreferences.Current.Gravity * PartSpec.UnitsPerMeter);
            Physics.improvedPatchFriction = true;
            ApplySimulationClock();
            bench.gameObject.SetActive(false);
        }

        public void ResetRun()
        {
            if (runner == null) return;
            if (StrengthMode)
            {
                ResetStrength();
                return;
            }
            if (RampMode)
            {
                ResetRamp();
                return;
            }
            Discard(runner.transform);
            SpawnVehicle();
        }

        void SpawnVehicle()
        {
            ResetImpactSequence(clearTargets: true);
            trackDebrisSleep.Clear();
            ClearDriveAnalysis();
            Discard(looseParts);
            looseParts = Group("Loose parts", track);
            SpawnTrackDebris();
            ResetTrackLift();
            SpawnVehicle(WorkshopArt.TrackStart, WorkshopArt.TrackStartRotation);
        }

        void SpawnVehicle(Vector3 position, Quaternion orientation, Vector3? supportNormal = null)
        {
            runner = Group("Test vehicle", transform).gameObject.AddComponent<TestVehicle>();
            runner.DebrisSleep = trackDebrisSleep;
            runner.transform.position = position;
            runner.Assemble(assembly, art, orientation: orientation, supportNormal: supportNormal);
            runner.ImpactEntered += OnHeavyImpact;
            runner.ImpactEntered += RecordDriveImpact;
            driveZoom = 1;
            driveMouseDrag = false;
            Physics.SyncTransforms();
            UpdateCamera(true);
        }

        Rigidbody LooseBrick(PartKind kind, Vector3 position, Quaternion rotation, PartPaint color)
        {
            VehiclePart brick = new(0, kind, position, rotation, WheelRole.Free, color);
            Vector3 rest = position + Vector3.up * (position.y - brick.Bounds.min.y);
            Transform item = art.TrackBrick(looseParts, brick.At(rest, rotation));
            var physics = item.gameObject.AddComponent<Rigidbody>();
            item.gameObject.AddComponent<BrickImpactAudio>();
            physics.mass = SimulationScale.Active.Kilograms(brick.Mass);
            physics.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            physics.interpolation = RigidbodyInterpolation.Interpolate;
            return physics;
        }

        void PushBlock(Vector3 position, int studs, int seed)
        {
            Transform block = Group("Pushable brick block", looseParts);
            block.localPosition = position;
            var random = new System.Random(seed);
            int layers = studs == 4 ? 4 : 5;
            float grams = 0;
            int id = 0;
            for (int layer = 0; layer < layers; layer++)
            {
                Quaternion rotation = Quaternion.Euler(0, layer % 2 * 90, 0);
                for (int row = 0; row < studs; row += 2)
                {
                    for (int start = 0; start < studs;)
                    {
                        int length = random.Next(2) == 1 && studs - start >= 4 ? 4 : 2;
                        PartKind kind = length == 4 ? PartKind.Brick24 : PartKind.Brick22;
                        Vector3 offset = new(row + 1 - studs / 2f, (layer + .5f) * PartSpec.Height / PartSpec.Stud,
                            start + length / 2f - studs / 2f);
                        var brick = new VehiclePart(++id, kind, rotation * (offset * PartSpec.Stud), rotation, WheelRole.Free);
                        art.TrackBrick(block, brick);
                        grams += brick.Mass;
                        start += length;
                    }
                }
            }
            var physics = block.gameObject.AddComponent<Rigidbody>();
            block.gameObject.AddComponent<BrickImpactAudio>();
            physics.mass = SimulationScale.Active.Kilograms(grams);
            physics.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            physics.interpolation = RigidbodyInterpolation.Interpolate;
            trackDebrisSleep.AddBlock(physics);
        }

        public void ReturnToBench()
        {
            if (runner == null) return;
            Discard(runner.transform);
            runner = null;
            trackDebrisSleep.Clear();
            ClearDriveAnalysis();
            ResetImpactSequence(clearTargets: true);
            EndStrength();
            EndRamp();
            RestoreWorkshopPhysics();
            track.gameObject.SetActive(false);
            bench.gameObject.SetActive(true);
            editorRightHeld = Mouse.current?.rightButton.isPressed ?? false;
            UpdateCamera(true);
            hud.Refresh();
        }

        void RestoreWorkshopPhysics()
        {
            if (!runPhysicsActive) return;
            Time.fixedDeltaTime = workshopPhysicsStep;
            Physics.gravity = workshopGravity;
            Physics.improvedPatchFriction = workshopPatchFriction;
            runPhysicsActive = false;
            SimulationScale.End();
            ApplySimulationClock();
        }

        void Rebuild()
        {
            if (jointDrag != null)
            {
                Discard(jointDrag.Arc.transform);
                jointDrag = null;
            }
            inspectionMaterials.Clear();
            fadedParts.Clear();
            Discard(buildParts);
            buildParts = Group("Build parts", bench);
            pickIds.Clear();
            partViews.Clear();
            foreach (VehiclePart part in assembly.Parts)
            {
                Transform partView = art.Part(buildParts, part.IsWheel ? part.WithRole(assembly.ResolveWheelRole(part)) : part,
                    picking: true);
                partViews.Add(part.Id, partView);
                foreach (Collider collider in partView.GetComponentsInChildren<Collider>())
                    pickIds.Add(collider, part.Id);
            }
            selectionIds.RemoveAll(id => assembly.Find(id) == null);
            ExpandRestoredGroups();
            RefreshBuildPose();
        }

        void RefreshBuildPose()
        {
            survey = null;
            UpdateSliceRange();
            ApplyVisibility();
            float floorY = assembly.Parts.Count == 0 ? -.38f : assembly.Parts.Min(part => part.Bounds.min.y);
            benchFloor.localPosition = Vector3.up * (floorY - .166f);
            Physics.SyncTransforms();
            InvalidateSnap();
            UpdateSelection();
            hud.Refresh();
        }

        void UpdateSelection()
        {
            ClearInspectionMaterials();
            if (fadedParts.Count > 0) selectionIds.RemoveAll(fadedParts.ContainsKey);
            Discard(selection);
            foreach (Transform item in tintedParts)
                if (item != null) WorkshopArt.Highlight(item, false);
            tintedParts.Clear();
            RefreshSelectionActions();
            if (SelectionCount == 0 || held != null) return;
            selection = Group("Selection brackets", bench);
            selectedBounds = Selected.WorkshopBounds;
            bool sharedFrame = SelectionCount > 12 || (Selected.GroupId != null && !CanGroup);
            foreach (VehiclePart part in SelectedParts)
            {
                selectedBounds.Encapsulate(part.WorkshopBounds);
                Transform item = partViews[part.Id];
                WorkshopArt.Highlight(item, true);
                tintedParts.Add(item);
                if (!sharedFrame) DrawSelectionBrackets(part.WorkshopBounds);
            }
            if (sharedFrame) DrawSelectionBrackets(selectedBounds);
        }

        void DrawSelectionBrackets(Bounds bounds)
        {
            bounds.Expand(.056f);
            Vector3 half = bounds.extents;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 p = bounds.center + new Vector3(x * half.x, y * half.y, z * half.z);
                art.Box(selection, "Bracket", p - Vector3.right * (x * .063f), new Vector3(.14f, .013f, .013f), WorkshopPalette.Gold, unlit: true);
                art.Box(selection, "Bracket", p - Vector3.up * (y * .063f), new Vector3(.013f, .14f, .013f), WorkshopPalette.Gold, unlit: true);
                art.Box(selection, "Bracket", p - Vector3.forward * (z * .063f), new Vector3(.013f, .013f, .14f), WorkshopPalette.Gold, unlit: true);
            }
        }

        void InvalidateSnap()
        {
            snapDirty = true;
            padSnapDirty = true;
            ShowSnap(null);
        }

        void ShowSnap(VehiclePart value, VehiclePart freePose = null)
        {
            VehiclePart pose = value ?? freePose;
            bool valid = value != null;
            bool validityChanged = valid != (snapped != null);
            if (!valid || snapped == null || value.Position != snapped.Position || value.Rotation != snapped.Rotation)
                RefreshContacts(value);
            snapped = value;
            if (pose == null)
            {
                Discard(ghost);
                Discard(mirrorGhost);
                ghost = null;
                mirrorGhost = null;
                return;
            }
            // A valid first placement on an empty bench has no LEGO contact.
            if (valid && assembly.Parts.Count > 0 && previousPreviewPosition.HasValue &&
                (pose.Position - previousPreviewPosition.Value).sqrMagnitude > .000004f)
                BrickAudio.Editor(BrickAudio.Cue.Move);
            previousPreviewPosition = pose.Position;
            bool created = ghost == null;
            if (created)
            {
                ghost = Group("Held parts", bench);
                VehiclePart origin = held.At(Vector3.zero, Quaternion.identity);
                if (SymmetricBuild) mirrorGhost = Group("Mirror preview", bench);
                foreach (VehiclePart part in heldGroup?.PartsAt(origin) ?? new[] { origin })
                {
                    art.Part(ghost, part, ghost: true);
                    if (mirrorGhost != null) art.Part(mirrorGhost, part, ghost: true);
                }
            }
            if (created || validityChanged) art.SetPreviewValidity(ghost, valid);
            ghost.SetLocalPositionAndRotation(pose.Position, pose.Rotation);
            if (mirrorGhost != null)
            {
                mirrorGhost.gameObject.SetActive(valid);
                if (valid)
                {
                    mirrorGhost.localScale = Vector3.one - 2 * Vector3.right;
                    mirrorGhost.SetLocalPositionAndRotation(VehiclePart.ReflectX(pose.Position) +
                        Vector3.right * (2 * mirrorX.Value), VehiclePart.ReflectRotation(pose.Rotation));
                    int index = 0;
                    foreach (VehiclePart part in heldGroup?.PartsAt(pose) ?? new[] { pose })
                        mirrorGhost.GetChild(index++).gameObject.SetActive(!VehicleAssembly.OnMirrorPlane(part, mirrorX.Value));
                }
            }
        }

        void ChangeHeldTurn(int step)
        {
            if (held.IsWheel) return;
            heldTurn = (heldTurn + step) & 3;
            BrickAudio.Editor(BrickAudio.Cue.Rotate);
            snapDirty = true;
            padSnapDirty = true;
        }

        void Update()
        {
            if (hud == null) return;
            hud.UpdateFrameRate(Time.unscaledDeltaTime);
            Keyboard keys = Keyboard.current;
            if (hud.EditingModuleName)
            {
                if (keys?.escapeKey.wasPressedThisFrame == true) hud.CancelModuleEdit();
                return;
            }
            if (hud.EditingPaintCode && keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame) hud.ClosePaintPalette();
                return;
            }
            if (axisDragging)
            {
                UpdateAxisDrag(Mouse.current, keys);
                return;
            }
            if (jointDrag != null)
            {
                Mouse pointer = Mouse.current;
                UpdateJointDrag(pointer?.position.ReadValue() ?? jointDrag.LastPoint,
                    pointer == null || !pointer.leftButton.isPressed,
                    pointer == null || keys?.escapeKey.wasPressedThisFrame == true || pointer.rightButton.wasPressedThisFrame);
                return;
            }
            if (runner == null && (drawingBox || pendingWorkshopClick && pressedPartId == 0) &&
                HandleSelectionBox(Mouse.current, keys)) return;
            if (UpdateGarage(keys) || UpdateOptions(keys)) return;
            hud.RefreshThumbnails();
            if (runner != null)
            {
                if (keys != null && keys.escapeKey.wasPressedThisFrame)
                {
                    if (StrengthMode && aimingStrike) aimingStrike = false;
                    else ReturnToBench();
                }
                else if (keys != null && keys.rKey.wasPressedThisFrame) ResetRun();
                else if (keys != null && keys.oKey.wasPressedThisFrame) runner.TogglePanels();
                if (runner != null)
                {
                    if (StrengthMode) UpdateStrengthInput();
                    else
                    {
                        if (RampMode) UpdateRampInput();
                        else
                        {
                            if (keys != null && keys.iKey.wasPressedThisFrame) ToggleDriveAnalysis();
                            ReadDriveCamera();
                            UpdateTrackStatus();
                        }
                        float speed = ImpactPlaybackActive ? impactPlayback.Speed : runner.Speed;
                        int grounded = ImpactPlaybackActive ? impactPlayback.GroundedWheels : runner.GroundedWheels;
                        hud.UpdateRun(SimulationScale.Active.SpeedInMeters(speed), grounded);
                    }
                    if (runner != null) UpdateRunPad();
                }
                return;
            }

            if (keys != null)
            {
                if (keys.eKey.wasPressedThisFrame) ToggleEngineering();
                if (keys.hKey.wasPressedThisFrame)
                {
                    if (keys.altKey.isPressed) ShowAllParts();
                    else HideSelection();
                }
                if (keys.slashKey.wasPressedThisFrame || keys.numpadDivideKey.wasPressedThisFrame) ToggleIsolation();
                if (keys.ctrlKey.isPressed && keys.gKey.wasPressedThisFrame) GroupSelection(keys.shiftKey.isPressed);
                if (keys.ctrlKey.isPressed && keys.aKey.wasPressedThisFrame) SelectVisible();
                if (keys.rKey.wasPressedThisFrame) RotatePart();
                if (keys.tKey.wasPressedThisFrame) FlipPart();
                if (held == null && (keys.deleteKey.wasPressedThisFrame || keys.backspaceKey.wasPressedThisFrame))
                    RemovePart();
                if (keys.escapeKey.wasPressedThisFrame && !hud.ClosePaintPalette()) CancelHeld();
                if (keys.fKey.wasPressedThisFrame) FitCamera();
                if (keys.bKey.wasPressedThisFrame) OrientView(yaw, pitch < 0 ? 23 : -36);
                if (keys.numpad5Key.wasPressedThisFrame) SwitchProjection();
                if (keys.ctrlKey.isPressed && keys.zKey.wasPressedThisFrame)
                {
                    if (keys.shiftKey.isPressed) Redo(); else Undo();
                }
                if (keys.ctrlKey.isPressed && keys.yKey.wasPressedThisFrame) Redo();
                if (keys.ctrlKey.isPressed && keys.dKey.wasPressedThisFrame) DuplicatePart();
                if (keys.mKey.wasPressedThisFrame) ToggleSymmetricBuild();
            }

            if (UpdateWorkshopPad())
            {
                pendingWorkshopClick = false;
                if (pointerDraggingPart) CancelHeld();
                hud.HoverWorkshopPart(null, default);
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 point = mouse.position.ReadValue();
            bool leftHeld = mouse.leftButton.isPressed;
            bool leftDown = mouse.leftButton.wasPressedThisFrame;
            bool leftReleased = mouse.leftButton.wasReleasedThisFrame;
            bool rightHeld = mouse.rightButton.isPressed;
            bool rightDown = mouse.rightButton.wasPressedThisFrame || (rightHeld && !editorRightHeld);
            editorRightHeld = rightHeld;
            if (!rightHeld || rightDown) rightPressConsumed = false;
            if (leftDown || rightDown)
                hud.ClosePaintPaletteOutside(point);
            if (held != null && rightDown)
            {
                hud.HoverWorkshopPart(null, point);
                rightPressConsumed = true;
                DiscardHeld();
                return;
            }

            StartPointerDrag(point, leftHeld, leftReleased);
            if (jointDrag != null)
            {
                UpdateJointDrag(point, leftReleased, false);
                return;
            }
            if (hud.Covers(point))
            {
                hud.HoverWorkshopPart(null, point);
                if (rightDown) rightPressConsumed = true;
                InvalidateSnap();
                if (leftReleased && pointerDraggingPart) CancelHeld();
                if (!leftHeld) pendingWorkshopClick = false;
                return;
            }

            if (leftDown && held == null && CanMoveSelection && StartAxisDrag(point)) return;
            if (rightDown && CanCopySelection &&
                Physics.Raycast(view.ScreenPointToRay(point), out RaycastHit copyHit, view.farClipPlane) &&
                pickIds.TryGetValue(copyHit.collider, out int copyId) && selectionIds.Contains(copyId))
            {
                hud.HoverWorkshopPart(null, point);
                rightPressConsumed = true;
                DuplicatePart();
                return;
            }

            if (mouse.middleButton.isPressed || (held == null && rightHeld && !rightPressConsumed))
            {
                Vector2 delta = GamePreferences.CameraMotion(mouse.delta.ReadValue());
                changingView = false;
                yaw += delta.x * .24f;
                pitch = Mathf.Clamp(pitch - delta.y * .24f, -90, 90);
            }

            float scroll = mouse.scroll.ReadValue().y;
            // Windows and the normalized Input System backend report different wheel units.
            float steps = Mathf.Abs(scroll) >= 12 ? scroll / 120 : scroll;
            if (held != null)
            {
                bool cycle = keys?.ctrlKey.isPressed == true;
                if (cycle != cyclingCatalog)
                {
                    wheelSteps = 0;
                    cyclingCatalog = cycle;
                }
                wheelSteps += steps;
                int turns = (int)wheelSteps;
                if (turns != 0)
                {
                    wheelSteps -= turns;
                    if (cycle)
                    {
                        if (CanCycleHeld) CycleHeldPart(turns);
                    }
                    else
                        ChangeHeldTurn(turns);
                }
            }
            else
                ZoomAt(point, steps);

            UpdateCamera(false);
            Ray ray = view.ScreenPointToRay(point);
            bool hit = Physics.Raycast(ray, out RaycastHit contact, 145);
            int hitId = hit && pickIds.TryGetValue(contact.collider, out int id) ? id : 0;
            bool hoveringPart = held == null && !rightHeld && !mouse.middleButton.isPressed && !mouse.leftButton.isPressed;
            hud.HoverWorkshopPart(hoveringPart && hitId != 0 ? assembly.Find(hitId) : null, point);
            if (held != null && (snapDirty || previousSnapRay.origin != ray.origin || previousSnapRay.direction != ray.direction))
            {
                snapDirty = false;
                previousSnapRay = ray;
                VehiclePart candidate = FindSnap(point, hitId, ray);
                ShowSnap(candidate, candidate == null ? HoldingPose(ray) : null);
            }

            if (leftDown)
            {
                pressedJointHit = contact;
                initialBoxMode = boxMode = keys?.ctrlKey.isPressed == true ? BoxMode.Subtract :
                    keys?.shiftKey.isPressed == true ? BoxMode.Add : BoxMode.Replace;
            }
            HandleWorkshopClick(hitId, point, leftDown, leftReleased, keys?.shiftKey.isPressed == true);
        }

        void CycleHeldPart(int steps)
        {
            PartKind[] category = WorkshopHud.CatalogOrder(held.Spec.Category);
            int current = Array.IndexOf(category, held.Kind);
            int next = (current + steps % category.Length + category.Length) % category.Length;
            if (next == current) return;

            held = assembly.NewPart(category[next]).At(held.Position, held.Rotation);
            previousPreviewPosition = null;
            InvalidateSnap();
            hud.ShowHeldCategory();
            hud.Refresh();
        }

        VehiclePart HoldingPose(Ray ray, bool requireFloor = false)
        {
            float floorY = benchFloor.position.y + .166f;
            var plane = new Plane(Vector3.up, Vector3.up * floorY);
            if (!plane.Raycast(ray, out float distance))
            {
                if (requireFloor) return null;
                distance = Mathf.Max(0, Vector3.Dot(orbitCenter - ray.origin, ray.direction));
            }
            Quaternion rotation = HeldOrientation();
            Vector3 point = ray.GetPoint(distance);
            point.x = Mathf.Round(point.x / PartSpec.Stud) * PartSpec.Stud;
            point.z = Mathf.Round(point.z / PartSpec.Stud) * PartSpec.Stud;
            VehiclePart pose = held.At(point, rotation);
            float bottom = heldGroup == null ? pose.Bounds.min.y :
                heldGroup.PartsAt(pose).Min(part => part.Bounds.min.y);
            return pose.At(pose.Position + Vector3.up * (floorY - bottom), rotation);
        }

        Quaternion HeldOrientation() => Quaternion.Euler(0, heldTurn * 90, 0) * held.Rotation *
            (heldFlipped ? Quaternion.AngleAxis(180, Vector3.right) : Quaternion.identity);

        VehiclePart FindSnap(Vector2 pointer, int hitId, Ray ray)
        {
            if (assembly.Parts.Count == 0)
            {
                VehiclePart pose = heldGroup == null
                    ? held.At(Vector3.zero, HeldOrientation()) : HoldingPose(ray, requireFloor: true);
                return assembly.CanPlace(pose, heldGroup, mirrorX) ? pose : null;
            }

            float scale = Screen.height / 850f;
            float tolerance = (held.IsWheel ? 72 : 39) * scale;
            float reachLimit = (held.IsWheel ? 155 : 132) * scale;
            Vector3 eye = view.transform.position;
            VehiclePart best = null;
            float bestScore = float.PositiveInfinity;
            bool steady = snapped != null && (pointer - lastSnapPointer).sqrMagnitude < 36 * scale * scale;
            foreach (VehiclePart target in assembly.Parts)
            {
                if (fadedParts.ContainsKey(target.Id)) continue;
                for (int i = 0; i < target.Spec.Mounts.Count; i++)
                {
                    if (assembly.IsOccupied(target.Id, i)) continue;
                    Mount mount = target.WorldMount(i);
                    if (parallelView) eye = mount.Position - view.transform.forward * 70;
                    if (!mount.HasPivot && Vector3.Dot(mount.Normal, (eye - mount.Position).normalized) < -.08f)
                        continue;

                    float protrusion = mount.Kind == MountKind.Stud ? PartSpec.StudHeight : .015f;
                    Vector3 tip = mount.Position + mount.Normal * (protrusion + .01f);
                    Vector3 screen = view.WorldToScreenPoint(tip);
                    if (screen.z <= 0) continue;
                    float portDistance = Vector2.Distance(pointer, screen);
                    float projectedRadius = Vector2.Distance(screen,
                        view.WorldToScreenPoint(tip + view.transform.right * held.Spec.Bounds.extents.magnitude));
                    float reach = Mathf.Max(reachLimit, Mathf.Min(270 * scale, projectedRadius + tolerance));
                    if (portDistance > reach) continue;
                    if (Physics.Linecast(eye, tip, out RaycastHit blocker) &&
                        (!pickIds.TryGetValue(blocker.collider, out int blockingId) || blockingId != target.Id))
                        continue;

                    foreach (var (candidate, center) in SnapHeldAt(target.Id, i, mount))
                    {
                        Vector3 footing = center - Vector3.Dot(center - mount.Position, mount.Normal) * mount.Normal;
                        float centerDistance = Vector2.Distance(pointer, view.WorldToScreenPoint(footing));
                        bool current = snapped != null && snapped.Position == candidate.Position &&
                            Quaternion.Angle(snapped.Rotation, candidate.Rotation) < .01f;
                        float release = current ? (steady ? 24 : 15) * scale : 0;
                        if (Mathf.Min(portDistance, centerDistance) > tolerance + release) continue;
                        float score = (mount.HasPivot ? portDistance - 8 * scale : centerDistance + portDistance * .27f) -
                            (hitId == target.Id ? 12 * scale : 0) - release;
                        if (mount.IsClip && heldGroup == null)
                        {
                            // Prefer the center seat for a single claw, or both seats
                            // when two claws line up with the same handle.
                            assembly.PreviewConnections(candidate, null, clipPreview);
                            int clips = 0;
                            foreach (var link in clipPreview)
                                if (candidate.Spec.Mounts[link.MountB].IsClip) clips++;
                            score += (Mathf.Abs(Vector3.Dot(center - mount.Position, mount.Guide)) / PartSpec.Stud * 4
                                - Mathf.Max(0, clips - 1) * 12) * scale;
                        }
                        if (score >= bestScore || (!current && !assembly.CanPlace(candidate, heldGroup, mirrorX))) continue;
                        best = candidate;
                        bestScore = score;
                    }
                }
            }
            if (best == null || snapped == null || best.Position != snapped.Position || best.Rotation != snapped.Rotation)
                lastSnapPointer = pointer;
            return best;
        }

        bool PlaceHeld(bool repeat = false)
        {
            VehiclePart placed = snapped;
            VehicleAssembly previous = beforePickup ?? assembly.Copy();
            int firstLink = assembly.Connections.Count + (heldGroup?.Connections.Count ?? 0);
            int firstPart = assembly.Parts.Count;
            if (placed == null || !assembly.Place(placed, heldGroup, mirrorX)) return false;
            repeat &= heldGroup == null || heldGroup.Parts.Count == 1;
            // After undo a new part can reuse the ID of a hidden part.
            for (int i = firstPart; i < assembly.Parts.Count; i++)
            {
                int id = assembly.Parts[i].Id;
                hiddenParts.Remove(id);
                isolatedParts?.Add(id);
            }
            BrickAudio.Joint(true, assembly, heldGroup, firstLink, firstPart);
            Remember(previous);
            beforePickup = null;
            held = null;
            heldSourceId = 0;
            heldGroup = null;
            pointerDraggingPart = false;
            selectionBeforePointerDrag = null;
            previousPreviewPosition = null;
            if (pickedSelection != null) selectionIds.AddRange(pickedSelection);
            else selectionIds.Add(placed.Id);
            pickedSelection = null;
            copiedFromSelection = null;
            if (repeat)
                StartHolding(placed.WithId(assembly.NewPart(placed.Kind).Id).At(Vector3.zero, placed.Rotation), placed.Id);
            Rebuild();
            return true;
        }

        internal void FitCamera()
        {
            bool focus = SelectionCount > 0;
            Bounds bounds = focus ? SelectionBounds() : AssemblyBounds();
            float aspect = Screen.width * (1 - hud.SidebarFraction - hud.EngineeringFraction) / Mathf.Max(1, Screen.height);
            zoomTarget = Vector3.zero;
            zoomGoal = Mathf.Clamp(bounds.size.magnitude * 1.6f / Mathf.Min(1, aspect), focus ? 1.7f : 5.1f, 66);
        }

        void LateUpdate()
        {
            if (runner != null && !StrengthMode && !ImpactPlaybackActive && runner.Body.position.y < -10)
                ResetRun();
            TickImpactSequence();
            BrickAudio.Flush();
            UpdateCamera(false);
            ApplyImpactCamera();
            if (ImpactPlaybackActive) impactPlayback.Draw();
            if (StrengthMode) UpdateStrengthOverlay();
            else if (runner != null && !RampMode) UpdateDriveAnalysis();
            if (runner == null)
            {
                UpdateEngineering();
                DrawPositionTools();
            }
            if (runner == null && Selected != null && held == null)
            {
                Bounds bounds = SelectionBounds();
                Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
                Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector2 corner = view.WorldToScreenPoint(bounds.center +
                        Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                    min = Vector2.Min(min, corner);
                    max = Vector2.Max(max, corner);
                }
                hud.PositionSelection(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
            }
            if (workshopPadActive) hud.UpdatePadFocus();
        }

        void UpdateCamera(bool immediate)
        {
            if (runner == null)
            {
                UpdateWorkshopFocus(immediate);
                AnimateView(immediate);
                view.orthographic = parallelView;
                view.orthographicSize = orbitDistance * Mathf.Tan(20 * Mathf.Deg2Rad);
                view.fieldOfView = 40;
                view.farClipPlane = 145;
                float sidebar = hud.SidebarFraction;
                view.rect = new Rect(sidebar, 0, 1 - sidebar, 1);
                view.backgroundColor = WorkshopPalette.Sky;
                Quaternion rotation = Quaternion.Euler(pitch, yaw, 0);
                float distance = parallelView ? 70 : orbitDistance;
                // Keep rendering behind the floating panel, with the orbit pivot in the free area.
                float inset = hud.EngineeringFraction * Screen.width / Mathf.Max(1, Screen.height) * view.orthographicSize;
                view.transform.SetPositionAndRotation(orbitCenter + zoomShift +
                    rotation * new Vector3(inset, 0, -distance), rotation);
                hud.UpdateOrientation(rotation, parallelView);
                benchFloor.gameObject.SetActive(pitch >= 0);
                return;
            }
            view.orthographic = false;
            view.rect = new Rect(0, 0, 1, 1);
            if (RampMode || StrengthMode)
            {
                view.fieldOfView = 40;
                view.farClipPlane = 145;
            }
            view.backgroundColor = new Color(.61f, .72f, .76f);
            if (StrengthMode)
            {
                UpdateStrengthCamera(immediate);
                return;
            }
            if (RampMode)
            {
                UpdateRampCamera(immediate, Time.unscaledDeltaTime);
                return;
            }
            UpdateDriveCamera(immediate);
        }

        struct FragmentCameraFocus
        {
            int fragments;
            Transform anchor;
            Vector3 lastCenter, anchorLocalCenter, offset;

            public Vector3 Follow(TestVehicle vehicle, bool immediate)
            {
                Vector3 center = vehicle.GetFollowCenter(renderPose: true);
                if (immediate)
                    offset = Vector3.zero;
                else
                {
                    if (fragments != vehicle.FragmentCount)
                    {
                        // Carry the current framing forward in the moving body at the moment it splits.
                        Vector3 previous = anchor != null ? anchor.TransformPoint(anchorLocalCenter) : lastCenter;
                        offset += previous - center;
                    }
                    offset *= Mathf.Exp(-Time.unscaledDeltaTime * 13);
                }
                fragments = vehicle.FragmentCount;
                lastCenter = center;
                anchor = vehicle.Body.transform;
                anchorLocalCenter = anchor.InverseTransformPoint(center);
                return center + offset;
            }
        }

        static Transform Group(string name, Transform parent)
        {
            Transform child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        static void Discard(Transform item)
        {
            if (item == null) return;
            item.gameObject.SetActive(false);
            Destroy(item.gameObject);
        }
    }
}

