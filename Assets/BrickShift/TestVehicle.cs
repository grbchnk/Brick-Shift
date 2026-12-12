using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class TestVehicle : MonoBehaviour
    {
        const float MassTuningScale = .001f / .06f;
        const float TorqueUnitsPerMilliNewtonMeter = PartSpec.UnitsPerMeter * PartSpec.UnitsPerMeter / 1000;
        const float StandardTreadSpeedLimit = 320;
        const float SteeringDriveScale = 4 * MassTuningScale;
        const float StartClearance = PartSpec.Millimeter;
        const float ShiftSpeed = .1f * PartSpec.UnitsPerMeter;
        const float SteeringEffortRiseTime = .32f;
        const float InitialSteeringEffort = .12f;
        const float CenteringSteeringEffort = .55f;
        const float InitialSteeringTravelRate = .4f;

        readonly List<RunningWheel> wheels = new();
        WorkshopArt art;
        float trackCenter;
        float steeringPivot;
        float steeringTurn;
        bool parallelSteering;
        float driveDirection;
        float keyboardSteering;
        float steeringEffort;
        int steeringEffortDirection;
        readonly Dictionary<int, AxleDrive> axleDrives = new();

        public Rigidbody Body => main?.Body;
        public float Speed => Body == null ? 0 : Body.linearVelocity.magnitude;
        public int GroundedWheels
        {
            get
            {
                int count = 0;
                foreach (RunningWheel wheel in wheels)
                    if (wheel.Fragment == main && wheel.Contact.Touching) count++;
                return count;
            }
        }
        public float CameraDistance { get; private set; }
        internal float SteeringInput { get; private set; }

        sealed class AxleDrive
        {
            public AxleProfile Tuning;
            public int DrivenWheels;
            public float ShaftSpeed;
            public float TorquePerWheel, SumInverseInertia;
        }

        sealed class RunningWheel
        {
            public int Part;
            public int AxlePart;
            public Vector3 MountPoint;
            public Quaternion Upright;
            public Quaternion MountRotation = Quaternion.identity;
            public Vector3 MountOffset;
            public bool HubMoved;
            public Fragment Fragment;
            public Rigidbody Tire;
            public Transform View;
            public Transform WheelVisual;
            public Rigidbody Knuckle;
            public Vector3 AxleInKnuckle;
            public HingeJoint Axle;
            public ConfigurableJoint PassiveAxle;
            public Joint Bearing => Axle != null ? Axle : PassiveAxle;
            public ConfigurableJoint Steering;
            public TireContact Contact;
            public WheelRole Role;
            public float Radius;
            public float DriveSign, InverseSpinInertia, Station;
            public RunningWheel Partner;
            public float ShaftSpeed;
            public Vector3 Position;
            public AxleDrive Drive;
            public AxleProfile Tuning;
            public Collider Collider;
            public float ServiceBrakeScale = 1;
            public float ReverseBrakeScale = 1;
        }

        internal void Assemble(VehicleAssembly assembly, WorkshopArt art, bool controlled = true,
            bool frozen = false, float? clearance = null, Quaternion orientation = default, Vector3? supportNormal = null)
        {
            this.art = art;
            playerControlled = controlled;
            frozenAtStart = frozen;
            transform.rotation = orientation == default ? Quaternion.identity : orientation;
            Bounds bounds = assembly.Parts[0].Bounds;
            foreach (VehiclePart part in assembly.Parts)
                bounds.Encapsulate(part.Bounds);
            CameraDistance = Mathf.Max(6.7f, bounds.size.magnitude * 1.57f);
            Vector3 up = supportNormal ?? Vector3.up;
            if (!IsTrackStructure)
                transform.position += up * (LowestPointClearance(assembly, up) + (clearance ?? StartClearance));
            InitializeStrength(assembly);

            VehiclePart[] structure = assembly.Parts.Where(part => !part.IsWheel).ToArray();
            float structureMass = structure.Sum(part => part.Mass);
            Rigidbody body = JointBody("Chassis", Vector3.zero, Quaternion.identity, SimulationScale.Active.Kilograms(structureMass));
            if (IsTrackStructure)
            {
                // SetMassProperties supplies both from the part tensors after the last shape is attached.
                body.automaticCenterOfMass = false;
                body.automaticInertiaTensor = false;
            }
            body.linearDamping = .02f;
            body.angularDamping = .27f;
            main.Body = body;
            Listen(body);

            foreach (VehiclePart part in structure)
                RegisterPart(part.Id, IsTrackStructure
                    ? art.TrackBrick(body.transform, part) : art.Part(body.transform, part, solid: true));

            BuildArticulations();
            Collider[] chassisColliders = null;
            foreach (VehiclePart part in assembly.Parts.Where(part => part.IsWheel))
            {
                chassisColliders ??= body.GetComponentsInChildren<Collider>();
                VehiclePart axle = assembly.AxleFor(part.Id, out Mount pin);
                RunningWheel wheel = AttachWheel(part.WithRole(assembly.ResolveWheelRole(part)), axle?.Spec.AxleTuning ?? default,
                    axle == null ? part.Position : pin.Position);
                wheel.Part = partIndex[part.Id];
                wheel.AxlePart = axle == null ? -1 : partIndex[axle.Id];
                if (axle != null) wheel.Station = VehicleAssembly.AxleStation(axle, pin);
                wheel.Fragment = main;
                if (wheel.AxlePart >= 0) axleParts.Add(wheel.AxlePart);
                wheelsByPart[wheel.Part] = wheel;
                RegisterPart(part.Id, wheel.View);
                Listen(wheel.Tire);
                foreach (Collider own in chassisColliders)
                    Physics.IgnoreCollision(wheel.Collider, own);
                foreach (RunningWheel other in wheels)
                    Physics.IgnoreCollision(wheel.Collider, other.Collider);
                wheels.Add(wheel);
            }

            UpdateWheelGeometry();
            SetMassProperties(main);
            stackPlacementPending = IsTrackStructure;
            if (IsTrackStructure && DebrisSleep != null) TrackFragment(main);
        }

        RunningWheel AttachWheel(VehiclePart part, AxleProfile tuning, Vector3 pin)
        {
            float mass = SimulationScale.Active.Kilograms(part.Mass);
            Vector3 axis = part.Rotation * Vector3.right;
            Vector3 nominalForward = Vector3.Cross(axis, Vector3.up);
            art.TireCollisionMesh(part.Spec, out Vector2 tread);
            if (part.Mirrored) tread = new Vector2(-tread.y, -tread.x);
            var wheel = new RunningWheel
            {
                Role = part.Role,
                Radius = part.Spec.Radius,
                Position = part.Position,
                Tuning = tuning,
                DriveSign = nominalForward.z < -.5f || nominalForward.x < -.5f ? -1 : 1
            };
            Rigidbody hingedTo = Body;
            if ((part.Role & WheelRole.Steering) != 0)
            {
                if (nominalForward.sqrMagnitude < .01f) nominalForward = Vector3.forward;
                Quaternion upright = Quaternion.LookRotation(nominalForward, Vector3.up);
                wheel.Knuckle = JointBody($"Steering pivot #{part.Id}", pin, upright, mass * .32f);
                wheel.Knuckle.centerOfMass = Quaternion.Inverse(upright) * (part.MassCenter - pin);
                AssignWheelInertia(wheel.Knuckle, part, Quaternion.Inverse(upright) * part.Rotation);
                wheel.Knuckle.angularDamping = 1.1f;
                ConfigurableJoint steering = wheel.Knuckle.gameObject.AddComponent<ConfigurableJoint>();
                steering.connectedBody = Body;
                steering.autoConfigureConnectedAnchor = false;
                // Bring the steering pivot closer to the running band, retaining
                // some scrub radius so braking forces still act on the steering.
                Vector3 treadCenter = part.Position + axis * ((tread.x + tread.y) * .5f);
                Vector3 steeringOffset = Vector3.Project(treadCenter - pin, axis) * .75f;
                steering.anchor = Quaternion.Inverse(upright) * steeringOffset;
                steering.connectedAnchor = pin + steeringOffset;
                steering.xMotion = steering.yMotion = steering.zMotion = ConfigurableJointMotion.Locked;
                steering.angularXMotion = steering.angularZMotion = ConfigurableJointMotion.Locked;
                steering.angularYMotion = ConfigurableJointMotion.Limited;
                steering.angularYLimit = new SoftJointLimit { limit = tuning.SteeringDegrees };
                float steeringStrength = SteeringDriveScale * SimulationScale.Active.MassFactor;
                steering.angularYZDrive = new JointDrive
                {
                    positionSpring = 1380 * steeringStrength,
                    positionDamper = 27 * steeringStrength,
                    maximumForce = GamePreferences.Current.MaxSteeringTorque *
                        TorqueUnitsPerMilliNewtonMeter * SimulationScale.Active.MassFactor * CenteringSteeringEffort
                };
                wheel.Steering = steering;
                hingedTo = wheel.Knuckle;
                mass *= .68f;
            }

            wheel.Tire = JointBody($"Wheel #{part.Id}", part.Position, part.Rotation, mass);
            wheel.View = art.Part(wheel.Tire.transform, part.At(Vector3.zero, Quaternion.identity), solid: true);
            if (wheel.Knuckle != null)
            {
                Transform visual = new GameObject("Wheel visual").transform;
                visual.SetParent(wheel.View, false);
                while (wheel.View.childCount > 1)
                    wheel.View.GetChild(0).SetParent(visual, false);
                wheel.WheelVisual = visual;
                wheel.AxleInKnuckle = wheel.Knuckle.transform.InverseTransformDirection(transform.TransformDirection(axis));
            }
            wheel.Tire.centerOfMass = part.LocalVector(part.Spec.MassCenter);
            AssignWheelInertia(wheel.Tire, part, Quaternion.identity);
            wheel.InverseSpinInertia = TireContact.InverseSpinInertia(wheel.Tire);
            wheel.Tire.angularDamping = 0;
            wheel.Tire.maxAngularVelocity = Mathf.Max(200, StandardTreadSpeedLimit / wheel.Radius);
            wheel.Collider = wheel.View.GetComponent<Collider>();
            wheel.Collider.contactOffset = .55f * PartSpec.Millimeter;
            wheel.Contact = wheel.Tire.gameObject.AddComponent<TireContact>();
            wheel.Contact.Initialize(wheel.Collider, part.Spec.TireTuning, wheel.Radius, tread, wheel.Steering != null);
            wheel.Axle = wheel.Tire.gameObject.AddComponent<HingeJoint>();
            wheel.Axle.axis = Vector3.right;
            wheel.Axle.connectedBody = hingedTo;
            wheel.Axle.autoConfigureConnectedAnchor = false;
            wheel.Axle.anchor = Quaternion.Inverse(part.Rotation) * (pin - part.Position);
            wheel.Axle.connectedAnchor = wheel.Knuckle != null ? Vector3.zero : pin;
            wheel.MountPoint = wheel.Steering != null ? wheel.Steering.connectedAnchor : pin;
            wheel.Upright = wheel.Knuckle != null ? wheel.Knuckle.transform.localRotation : part.Rotation;
            return wheel;
        }

        static void AssignWheelInertia(Rigidbody body, VehiclePart part, Quaternion orientation)
        {
            part.UnitInertia.PrincipalAxes(out Vector3 moments, out Quaternion axes);
            body.inertiaTensorRotation = orientation * axes;
            body.inertiaTensor = moments * body.mass;
        }

        Rigidbody JointBody(string name, Vector3 position, Quaternion rotation, float mass)
        {
            Transform root = new GameObject(name).transform;
            root.SetParent(transform, false);
            root.SetLocalPositionAndRotation(position, rotation);
            return AddBody(root, mass);
        }

        Rigidbody AddBody(Transform root, float mass)
        {
            var rigidbody = root.gameObject.AddComponent<Rigidbody>();
            rigidbody.mass = mass;
            rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            rigidbody.collisionDetectionMode = frozenAtStart ? CollisionDetectionMode.Discrete : CollisionDetectionMode.ContinuousDynamic;
            rigidbody.solverIterations = 24;
            rigidbody.solverVelocityIterations = 12;
            rigidbody.isKinematic = frozenAtStart;
            return rigidbody;
        }

        internal void ReleaseFromStart()
        {
            if (!frozenAtStart) return;
            frozenAtStart = false;
            foreach (Rigidbody rigidbody in GetComponentsInChildren<Rigidbody>())
            {
                rigidbody.isKinematic = false;
                rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
        }

        bool stackPlacementPending;

        // Only generated upright masonry is eligible. Wait until the track transforms
        // have been synchronized, then verify the complete footprint on one static slab.
        void RestPlacedStack()
        {
            stackPlacementPending = false;
            Rigidbody body = main.Body;
            if (fragments.Count != 1 || body.linearVelocity != Vector3.zero ||
                body.angularVelocity != Vector3.zero || Physics.gravity.normalized != Vector3.down) return;
            Bounds bounds = solidColliders[0][0].bounds;
            foreach (Collider[] shapes in solidColliders)
            foreach (Collider shape in shapes) bounds.Encapsulate(shape.bounds);
            Vector3 point = bounds.center;
            point.y = bounds.min.y + .03f;
            if (!Physics.Raycast(point, Vector3.down, out RaycastHit hit, .065f,
                Physics.AllLayers, QueryTriggerInteraction.Ignore) ||
                hit.collider is not BoxCollider floor || hit.rigidbody != null ||
                hit.normal.y < .99999f || Physics.GetIgnoreLayerCollision(body.gameObject.layer, floor.gameObject.layer))
                return;
            float offset = hit.point.y - bounds.min.y;
            if (offset > .0005f) return;
            for (int corner = 0; corner < 4; corner++)
            {
                point.x = (corner & 1) == 0 ? bounds.min.x : bounds.max.x;
                point.z = (corner & 2) == 0 ? bounds.min.z : bounds.max.z;
                if (!floor.Raycast(new Ray(point, Vector3.down), out RaycastHit edge, .065f) ||
                    Mathf.Abs(edge.point.y - hit.point.y) > .0005f) return;
            }
            body.position += Vector3.up * offset;
            body.Sleep();
        }

        void FixedUpdate()
        {
            if (stackPlacementPending) RestPlacedStack();
            if (SimulatedSeparately || frozenAtStart) return;
            ResolvePendingImpacts();
            if (!playerControlled)
            {
                ApplyRollingResistance();
                return;
            }
            ReadDrivingInput(out float throttle, out float steering, out bool brake, out bool handbrake, out bool digital);
            if (GamePreferences.Current.ProgressiveKeyboard && digital)
            {
                float rate = steering == 0 ? 11 : 5;
                keyboardSteering = Mathf.MoveTowards(keyboardSteering, steering, rate * Time.fixedDeltaTime);
                steering = keyboardSteering * Mathf.Abs(keyboardSteering);
            }
            else keyboardSteering = 0;
            ApplyInput(throttle, steering, brake, handbrake);
        }

        void LateUpdate()
        {
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.WheelVisual == null || wheel.Knuckle == null) continue;
                // Preserve axle spin from the interpolated wheel pose while
                // rendering the rim on the knuckle's bearing axis.
                Vector3 bearing = wheel.Knuckle.transform.TransformDirection(wheel.AxleInKnuckle);
                Vector3 localBearing = wheel.View.InverseTransformDirection(bearing);
                Quaternion adjustment = Quaternion.FromToRotation(Vector3.right, localBearing);
                wheel.WheelVisual.localRotation = wheel.View.localScale.x < 0 ?
                    VehiclePart.ReflectRotation(adjustment) : adjustment;
            }
        }

        internal static void ReadDrivingInput(out float throttle, out float steering, out bool brake, out bool handbrake) =>
            ReadDrivingInput(out throttle, out steering, out brake, out handbrake, out _);

        static void ReadDrivingInput(out float throttle, out float steering, out bool brake, out bool handbrake,
            out bool digital)
        {
            Keyboard keys = Keyboard.current;
            Gamepad pad = Gamepad.current;
            throttle = keys == null ? 0 :
                Axis(keys.wKey.isPressed || keys.upArrowKey.isPressed, keys.sKey.isPressed || keys.downArrowKey.isPressed);
            steering = keys == null ? 0 :
                Axis(keys.dKey.isPressed || keys.rightArrowKey.isPressed, keys.aKey.isPressed || keys.leftArrowKey.isPressed);
            digital = steering != 0;
            if (pad != null)
            {
                if (throttle == 0) throttle = pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
                if (steering == 0) steering = GamePreferences.Steering(pad.leftStick.ReadValue().x);
            }
            digital |= steering == 0;
            brake = keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed);
            handbrake = (keys != null && keys.spaceKey.isPressed) || pad?.buttonSouth.isPressed == true;
        }

        public void ApplyInput(float throttle, float steering, bool brake, bool handbrake = false)
        {
            ApplyRollingResistance();
            Vector3 velocity = Body.linearVelocity;
            Vector3 gravity = Physics.gravity;
            float roadSpeed = Vector3.ProjectOnPlane(velocity, gravity).magnitude;
            GamePreferences settings = GamePreferences.Current;
            SteeringInput = Mathf.Clamp(steering, -1, 1);
            float effort = UpdateSteeringEffort(SteeringInput);
            // The rack starts moving gently, then reaches its configured travel
            // rate as the actuator builds effort. Centering can travel at full rate.
            float travelRate = SteeringInput == 0 || SteeringInput * steeringTurn < 0 ? 1 : Mathf.Lerp(InitialSteeringTravelRate, 1, steeringEffort);
            float forwardSpeed = Vector3.Dot(velocity, Body.rotation * Vector3.forward);
            // A small rack movement requests lateral acceleration v² / R.
            // Ease fine corrections at speed, keeping full lock and the original actuator.
            float limit = SteeringLimit(Mathf.Sign(SteeringInput));
            if (!parallelSteering && !handbrake && gravity.sqrMagnitude > 0)
            {
                float demand = forwardSpeed * forwardSpeed * limit / gravity.magnitude;
                float precision = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.6f, 2.5f, demand));
                SteeringInput *= 1 - .32f * precision * (1 - Mathf.Abs(SteeringInput));
            }
            UpdateSteeringTurn(SteeringInput * limit,
                settings.SteeringRate * travelRate * Time.fixedDeltaTime);
            float torqueUnits = TorqueUnitsPerMilliNewtonMeter * SimulationScale.Active.MassFactor;
            float steeringTorque = settings.MaxSteeringTorque * torqueUnits * effort;

            // Only a pedal reversal can request a direction change. The chassis
            // can yaw past its velocity or roll over while the pedal stays down.
            float requestedDirection = Mathf.Abs(throttle) > .01f ? Mathf.Sign(throttle) : 0;
            // A jump or a momentary loss of support must not shift into reverse.
            float opposingBrake = requestedDirection * driveDirection < 0 && roadSpeed > ShiftSpeed
                ? Mathf.Abs(throttle) : 0;
            float reverseBias = Mathf.InverseLerp(0, ShiftSpeed, -forwardSpeed);
            float driveInput = brake || handbrake || opposingBrake > 0 ? 0 : throttle;
            // Coast until landing. An explicit brake command still works in flight.
            if (opposingBrake > 0 && GroundedWheels == 0) opposingBrake = 0;
            if (driveInput != 0 && requestedDirection != 0) driveDirection = requestedDirection;
            UpdateAxleDrive(driveInput, torqueUnits);
            float shaftSpeed = 0;
            float brakingSound = 0;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Axle == null) continue;
                if (wheel.Fragment != main)
                {
                    wheel.Axle.useMotor = false;
                    continue;
                }
                if (wheel.Steering != null)
                {
                    ConfigurableJoint joint = wheel.Steering;
                    JointDrive steeringDrive = joint.angularYZDrive;
                    if (steeringDrive.maximumForce != steeringTorque)
                    {
                        steeringDrive.maximumForce = steeringTorque;
                        joint.angularYZDrive = steeringDrive;
                    }
                    joint.targetRotation = Quaternion.AngleAxis(-SteeringAngle(wheel, steeringTurn), Vector3.up);
                }

                Rigidbody carrier = wheel.Axle.connectedBody;
                if (carrier == null) continue;
                bool handbrakeActive = handbrake && wheel.Drive != null;
                bool stopping = wheel.Tuning.BrakeTorque > 0 && (handbrakeActive || brake || opposingBrake > .01f);
                if (wheel.Drive != null)
                    shaftSpeed = Mathf.Max(shaftSpeed, Mathf.Abs(wheel.Drive.ShaftSpeed));
                if (stopping && wheel.Contact.Touching)
                {
                    float brakeInput = handbrakeActive ? 1 : brake ? .55f : opposingBrake;
                    brakingSound = Mathf.Max(brakingSound, brakeInput);
                }
                // Let the hinge solve dry bearing friction against its carrier. The
                // motor's zero-speed constraint cannot drive a stationary wheel backwards.
                float bearing = wheel.Contact.BearingImpulse / Time.fixedDeltaTime;
                wheel.Axle.useMotor = stopping || bearing > 0;
                if (stopping || bearing > 0)
                {
                    float bias = Mathf.Lerp(wheel.ServiceBrakeScale, wheel.ReverseBrakeScale, reverseBias);
                    wheel.Axle.motor = new JointMotor
                    {
                        force = bearing + (stopping ? wheel.Tuning.BrakeTorque * torqueUnits *
                            (handbrakeActive ? 2 : (brake ? .5f : opposingBrake) * bias) : 0),
                        targetVelocity = 0
                    };
                }
                if (!stopping && wheel.Drive != null)
                {
                    AxleDrive drive = wheel.Drive;
                    float coupling = CouplingTorque(wheel, torqueUnits);
                    Vector3 torque = SpinAxis(wheel) *
                        ((drive.TorquePerWheel + coupling) * torqueUnits);
                    wheel.Tire.AddTorque(torque);
                    carrier.AddTorque(-torque);
                }
            }
            if (playerControlled)
                UpdateDriveAudio(shaftSpeed, axleDrives.Count > 0 ? Mathf.Abs(driveInput) : 0,
                    brakingSound * Mathf.InverseLerp(2, 45, roadSpeed));
        }

        internal void ApplyRollingResistance()
        {
            foreach (RunningWheel wheel in wheels)
                wheel.Contact.ApplyRollingResistance(wheel.Tire, Time.fixedDeltaTime);
        }

        static Vector3 SpinAxis(RunningWheel wheel) => wheel.Tire.rotation * Vector3.right * wheel.DriveSign;

        float UpdateSteeringEffort(float steering)
        {
            int direction = steering > 0 ? 1 : steering < 0 ? -1 : 0;
            if (direction != steeringEffortDirection)
            {
                steeringEffortDirection = direction;
                // Reversing a loaded rack retains effort while crossing neutral.
                steeringEffort = steering * steeringTurn < 0 ? Mathf.Min(Mathf.Abs(steering), .8f) : 0;
            }
            if (direction == 0) return CenteringSteeringEffort;
            steeringEffort = Mathf.MoveTowards(steeringEffort, Mathf.Abs(steering),
                Time.fixedDeltaTime / SteeringEffortRiseTime);
            return Mathf.SmoothStep(InitialSteeringEffort, 1, steeringEffort);
        }

        static float CouplingTorque(RunningWheel wheel, float torqueUnits)
        {
            RunningWheel partner = wheel.Partner;
            if (partner == null) return 0;
            AxleProfile tuning = wheel.Drive.Tuning;
            float delta = partner.ShaftSpeed - wheel.ShaftSpeed;
            // Each pair gets equal and opposite torque. Bound the viscous impulse
            // by the angular momentum needed to synchronize these two wheels.
            float inverseInertia = wheel.InverseSpinInertia + partner.InverseSpinInertia;
            float sync = 1 / (inverseInertia * Time.fixedDeltaTime * torqueUnits);
            float viscous = tuning.DifferentialLockTorque / Mathf.Max(tuning.LockSpeed, Mathf.Abs(delta));
            return delta * Mathf.Min(viscous, sync);
        }

        void UpdateAxleDrive(float throttle, float torqueUnits)
        {
            foreach (AxleDrive drive in axleDrives.Values) drive.ShaftSpeed = 0;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Drive == null) continue;
                Vector3 relativeSpin = wheel.Tire.angularVelocity - wheel.Axle.connectedBody.angularVelocity;
                wheel.ShaftSpeed = Vector3.Dot(relativeSpin, SpinAxis(wheel));
                wheel.Drive.ShaftSpeed += wheel.ShaftSpeed;
            }
            foreach (AxleDrive drive in axleDrives.Values)
            {
                // The input shaft runs at the mean hub speed in wheel-side units.
                drive.ShaftSpeed /= drive.DrivenWheels;
                float motor = drive.Tuning.MotorTorque(throttle, drive.ShaftSpeed);
                // A finite time step must not let the motor accelerate a light wheel
                // through its no-load speed. External contacts can still overrun it.
                float remaining = Mathf.Abs(throttle * drive.Tuning.FreeSpin - drive.ShaftSpeed);
                float perHub = remaining * drive.DrivenWheels / (drive.SumInverseInertia * Time.fixedDeltaTime * torqueUnits);
                drive.TorquePerWheel = Mathf.Clamp(motor / drive.DrivenWheels, -perHub, perHub);
                // Open-circuit motor + gears: viscous losses on the common input shaft.
                // Integrate implicitly so a light or airborne wheel cannot reverse in one tick.
                float drag = drive.Tuning.ShaftDrag / drive.DrivenWheels;
                float response = torqueUnits * Time.fixedDeltaTime * drive.SumInverseInertia / drive.DrivenWheels;
                drive.TorquePerWheel = (drive.TorquePerWheel - drag * drive.ShaftSpeed) / (1 + drag * response);
            }
        }

        static float SteeringDirection(RunningWheel wheel) =>
            (wheel.Role & WheelRole.InvertedSteering) == 0 ? 1 : -1;

        float SteeringLever(RunningWheel wheel) =>
            Mathf.Abs(wheel.Position.z - steeringPivot) * SteeringDirection(wheel);

        float SteeringAngle(RunningWheel wheel, float turn) => parallelSteering
            ? turn * SteeringDirection(wheel)
            : Mathf.Atan2(turn * SteeringLever(wheel), 1 - turn * (wheel.Position.x - trackCenter)) * Mathf.Rad2Deg;

        void UpdateSteeringTurn(float target, float maxAngleStep)
        {
            if (steeringTurn == target) return;
            float progress = 1;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Fragment != main || wheel.Axle == null || wheel.Steering == null) continue;
                float currentAngle = SteeringAngle(wheel, steeringTurn);
                float targetAngle = SteeringAngle(wheel, target);
                if (Mathf.Abs(targetAngle - currentAngle) <= maxAngleStep) continue;

                // Advance one shared steering command at the rate allowed by the
                // fastest-moving wheel. Both sides cross neutral together.
                float limitedAngle = Mathf.MoveTowards(currentAngle, targetAngle, maxAngleStep);
                float tangent = Mathf.Tan(limitedAngle * Mathf.Deg2Rad);
                float limited = parallelSteering ? limitedAngle * SteeringDirection(wheel) :
                    tangent / (SteeringLever(wheel) + tangent * (wheel.Position.x - trackCenter));
                progress = Mathf.Min(progress, (limited - steeringTurn) / (target - steeringTurn));
            }
            steeringTurn = Mathf.Lerp(steeringTurn, target, progress);
        }

        float SteeringLimit(float direction)
        {
            float limit = float.PositiveInfinity;
            foreach (RunningWheel wheel in wheels)
            {
                if (wheel.Fragment != main || wheel.Axle == null || wheel.Steering == null) continue;
                if (parallelSteering)
                {
                    limit = Mathf.Min(limit, wheel.Tuning.SteeringDegrees);
                    continue;
                }
                // All steered wheels share a turn radius. Solve the angle limit
                // at each hub, including the different lever arms of extra axles.
                float side = direction * (wheel.Position.x - trackCenter);
                float tangent = Mathf.Tan(wheel.Tuning.SteeringDegrees * Mathf.Deg2Rad);
                float denominator = Mathf.Abs(SteeringLever(wheel)) + tangent * side;
                if (denominator > 0)
                    limit = Mathf.Min(limit, tangent / denominator);
            }
            return float.IsPositiveInfinity(limit) ? 0 : limit;
        }

        internal float CameraTurnLead(float steering, float distance)
        {
            if (Mathf.Abs(steering) < .02f) return 0;
            float turn = steering * SteeringLimit(Mathf.Sign(steering));
            // A circular arc is seen from its start along the chord at half the total turn angle.
            if (!parallelSteering) turn *= distance * .5f * Mathf.Rad2Deg;
            else
            {
                RunningWheel front = wheels.Find(wheel => wheel.Fragment == main && wheel.Steering != null);
                if (front != null) turn *= SteeringDirection(front);
            }
            return Mathf.Clamp(turn, -24, 24);
        }

        static float Axis(bool positive, bool negative) => (positive ? 1 : 0) - (negative ? 1 : 0);
    }
}

