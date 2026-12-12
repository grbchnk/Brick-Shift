using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        const float PixelsPerNewton = 40;
        const float MinimumPullPixels = 6;

        Transform strengthFloor;
        Renderer floorRenderer;
        Transform strengthRoot;
        Scene strengthScene;
        PhysicsScene strengthPhysics;
        int trialNumber;
        int strikePart;
        PartKind strikeKind;
        Vector3 strikePoint;
        float strengthYaw, strengthPitch, strengthDistance;
        float shownYaw, shownPitch, shownDistance;
        bool strengthOrbitDrag;
        FragmentCameraFocus strengthFocus;
        bool aimingStrike, hasStrengthStrike, strengthLeftHeld;
        Vector2 aimOrigin, aimPull;
        Vector3 lastStrikePoint, lastStrikeTail;
        float aimForce, lastStrikeForce, showStrikeUntil;

        public bool StrengthMode => strengthFloor != null;
        public bool CanTestStrength => held == null && assembly.Parts.Count != 0;
        internal bool CanRepeatStrengthStrike => hasStrengthStrike && StrikeTarget != null;
        internal VehiclePart StrikeTarget => assembly.Find(strikePart) is VehiclePart part && part.Kind == strikeKind
            ? part : null;

        public void StartStrength()
        {
            if (runner != null || !CanTestStrength) return;
            BeginSimulation();
            shownYaw = strengthYaw = yaw;
            shownPitch = strengthPitch = pitch;
            shownDistance = strengthDistance = Mathf.Max(5.1f, orbitDistance);
            strengthOrbitDrag = false;
            strengthLeftHeld = Mouse.current?.leftButton.isPressed ?? false;
            ResetStrength();
            hud.Refresh();
        }

        void ResetStrength()
        {
            SpawnStrength(0, Quaternion.identity, waitingForStrike: true);
            hud.RefreshStrength(true);
        }

        internal void RepeatStrike(float newtons, Vector3 direction)
        {
            if (!StrengthMode || !CanRepeatStrengthStrike) return;
            SpawnStrength(0, Quaternion.identity, waitingForStrike: true);
            FireStrengthStrike(newtons, direction, ArrowLength(newtons));
        }

        void FireStrengthStrike(float newtons, Vector3 direction, float arrowLength)
        {
            hasStrengthStrike = true;
            lastStrikePoint = runner.WorldPoint(strikePart, strikePoint);
            lastStrikeTail = lastStrikePoint - runner.transform.TransformDirection(direction) * arrowLength;
            lastStrikeForce = newtons;
            showStrikeUntil = Time.unscaledTime + 1;
            runner.Strike(strikePart, strikePoint, direction, newtons);
            hud.RefreshStrength(true);
        }

        internal void DropStrength(float meters, float pitchDegrees, float rollDegrees)
        {
            if (!StrengthMode) return;
            SpawnStrength(meters, Quaternion.Euler(pitchDegrees, 0, rollDegrees));
            hud.RefreshStrength(true);
        }

        void SpawnStrength(float meters, Quaternion orientation, bool waitingForStrike = false)
        {
            EndStrength();
            // Start each trial with a fresh contact world and the same creation order.
            strengthScene = SceneManager.CreateScene($"Strength trial {++trialNumber}",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            strengthPhysics = strengthScene.GetPhysicsScene();
            strengthRoot = new GameObject("Strength trial").transform;
            SceneManager.MoveGameObjectToScene(strengthRoot.gameObject, strengthScene);
            strengthFloor = art.StrengthFloor(strengthRoot);
            strengthFloor.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
            floorRenderer = strengthFloor.GetComponent<Renderer>();
            aimingStrike = false;
            showStrikeUntil = 0;
            runner = Group("Strength test vehicle", strengthRoot).gameObject.AddComponent<TestVehicle>();
            runner.SimulatedSeparately = true;
            runner.Assemble(assembly, art, controlled: false, frozen: waitingForStrike,
                clearance: meters * SimulationScale.Active.WorldUnitsPerMeter,
                orientation: orientation);
            Physics.SyncTransforms();
            UpdateCamera(true);
        }

        void EndStrength()
        {
            if (!strengthScene.IsValid()) return;
            if (strengthRoot != null) strengthRoot.gameObject.SetActive(false);
            if (Application.isPlaying && strengthScene.isLoaded) SceneManager.UnloadSceneAsync(strengthScene);
            strengthScene = default;
            strengthPhysics = default;
            strengthRoot = null;
            strengthFloor = null;
            floorRenderer = null;
        }

        void FixedUpdate()
        {
            if (!StrengthMode)
            {
                if (runner != null && track.gameObject.activeSelf)
                    TickTrackLift();
                if (runner != null)
                    trackDebrisSleep.Tick(runner.Body, view);
                return;
            }
            runner.ApplyRollingResistance();
            strengthPhysics.Simulate(Time.fixedDeltaTime);
            runner.ResolvePendingImpacts();
        }

        void UpdateStrengthInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                aimingStrike = false;
                strengthLeftHeld = false;
                return;
            }
            Vector2 point = mouse.position.ReadValue();
            bool leftHeld = mouse.leftButton.isPressed;
            bool leftDown = mouse.leftButton.wasPressedThisFrame || (leftHeld && !strengthLeftHeld);
            bool leftUp = mouse.leftButton.wasReleasedThisFrame || (!leftHeld && strengthLeftHeld);
            strengthLeftHeld = leftHeld;
            if (aimingStrike)
            {
                UpdateStrikeDrag(mouse, point, leftHeld, leftUp);
                return;
            }
            bool overHud = hud.Covers(point);
            if (!mouse.rightButton.isPressed && !mouse.middleButton.isPressed)
                strengthOrbitDrag = false;
            else if (!overHud && (mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame))
                strengthOrbitDrag = true;
            if (strengthOrbitDrag)
            {
                Vector2 delta = GamePreferences.CameraMotion(mouse.delta.ReadValue());
                strengthYaw += delta.x * .24f;
                strengthPitch = Mathf.Clamp(strengthPitch - delta.y * .24f, -80, 80);
            }
            if (overHud) return;
            float scroll = mouse.scroll.ReadValue().y;
            float steps = Mathf.Abs(scroll) >= 12 ? scroll / 120 : scroll;
            strengthDistance = Mathf.Clamp(strengthDistance * Mathf.Pow(.78f, Mathf.Clamp(steps, -6, 6)), 1.1f, 66);
            if (strengthOrbitDrag || !leftDown) return;
            Ray ray = view.ScreenPointToRay(point);
            if (strengthPhysics.Raycast(ray.origin, ray.direction, out RaycastHit hit, view.farClipPlane) &&
                runner.TryPick(hit, out int id, out Vector3 localPoint, out Vector3 inward))
            {
                bool firstTarget = StrikeTarget == null;
                strikePart = id;
                strikeKind = assembly.Find(id).Kind;
                strikePoint = localPoint;
                if (firstTarget) hud.SetStrikeDirection(inward);
                aimingStrike = true;
                aimOrigin = point;
                aimPull = Vector2.zero;
                aimForce = 0;
                // Pause the orbit at the exact view the player clicked.
                strengthYaw = shownYaw;
                strengthPitch = shownPitch;
                strengthDistance = shownDistance;
                hud.RefreshStrength(true);
            }
        }

        void UpdateStrikeDrag(Mouse mouse, Vector2 cursor, bool leftHeld, bool leftUp)
        {
            if (mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame ||
                (!leftHeld && !leftUp))
            {
                aimingStrike = false;
                return;
            }

            aimPull = cursor - aimOrigin;
            float pixels = Mathf.Max(0, aimPull.magnitude / hud.UiScale - MinimumPullPixels);
            aimForce = Mathf.Min(500, Mathf.Round(pixels / PixelsPerNewton * 10) / 10) *
                SimulationScale.Active.ForceFactor;
            if (!leftUp) return;

            aimingStrike = false;
            if (aimForce <= 0) return;
            Vector3 point = runner.WorldPoint(strikePart, strikePoint);
            Vector3 pull = point - AimTail(point);
            Vector3 direction = runner.transform.InverseTransformDirection(pull.normalized);
            hud.SetStrikeParameters(aimForce, direction);
            FireStrengthStrike(aimForce, hud.StrikeDirection, pull.magnitude);
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused) return;
            FlushPreferences();
            pendingWorkshopClick = false;
            if (pointerDraggingPart) CancelHeld();
            aimingStrike = false;
            strengthOrbitDrag = false;
            rampOrbitDrag = rampOrbitHeld = false;
        }

        void UpdateStrengthCamera(bool immediate)
        {
            if (!immediate) strengthPhysics.InterpolateBodies();
            Vector3 center = strengthFocus.Follow(runner, immediate);
            if (!immediate)
            {
                float dt = Time.unscaledDeltaTime;
                float turn = 1 - Mathf.Exp(-dt * 28);
                shownYaw = Mathf.Lerp(shownYaw, strengthYaw, turn);
                shownPitch = Mathf.Lerp(shownPitch, strengthPitch, turn);
                shownDistance = Mathf.Lerp(shownDistance, strengthDistance, 1 - Mathf.Exp(-dt * 20));
            }

            // Derive both halves of the camera pose from the same orbit.
            Quaternion rotation = Quaternion.Euler(shownPitch, shownYaw, 0);
            Vector3 position = center - rotation * Vector3.forward * shownDistance;
            view.transform.SetPositionAndRotation(position, rotation);
            floorRenderer.enabled = position.y >= (floorRenderer.enabled ? -.04f : .04f);
        }

        void UpdateStrengthOverlay()
        {
            if (aimingStrike)
            {
                Vector3 target = runner.WorldPoint(strikePart, strikePoint);
                hud.DrawStrength(view, target, aimPull.sqrMagnitude > 4 ? AimTail(target) : null, aimForce);
                return;
            }

            if (Time.unscaledTime < showStrikeUntil)
            {
                hud.DrawStrength(view, lastStrikePoint, lastStrikeTail, lastStrikeForce);
                return;
            }

            Vector3? point = StrikeTarget != null ? runner.WorldPoint(strikePart, strikePoint) : null;
            float newtons = hud.StrikeForce;
            Vector3? tail = point.HasValue && CanRepeatStrengthStrike
                ? point.Value - runner.transform.TransformDirection(hud.StrikeDirection) * ArrowLength(newtons)
                : null;
            hud.DrawStrength(view, point, tail, newtons);
        }

        Vector3 AimTail(Vector3 point)
        {
            Vector3 screen = view.WorldToScreenPoint(point);
            return view.ScreenToWorldPoint(new Vector3(screen.x + aimPull.x, screen.y + aimPull.y, screen.z));
        }

        static float ArrowLength(float newtons) => Mathf.Clamp(newtons / SimulationScale.Active.ForceFactor * .12f, .3f, 4);
    }
}
