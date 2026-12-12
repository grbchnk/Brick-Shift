using UnityEngine;

namespace BrickShift
{
    sealed class TrackBridge : MonoBehaviour
    {
        internal Rigidbody[] Planks { get; set; }
        internal LineRenderer[] Cables { get; set; }
        internal float RestHeight { get; set; }
        internal float Span { get; set; }
        internal float HalfWidth { get; set; }
        internal float CenterZ { get; set; }
        Transform[] plankViews;
        Vector3[][] cableAnchors, cablePoints;

        internal void InitializeCables()
        {
            plankViews = new Transform[Planks.Length];
            for (int i = 0; i < Planks.Length; i++) plankViews[i] = Planks[i].transform;
            cableAnchors = new Vector3[Cables.Length][];
            cablePoints = new Vector3[Cables.Length][];
            for (int side = 0; side < Cables.Length; side++)
            {
                float z = (side == 0 ? -1 : 1) * (HalfWidth + .55f);
                var anchors = cableAnchors[side] = new Vector3[Planks.Length];
                var points = cablePoints[side] = new Vector3[Planks.Length + 2];
                points[0] = new Vector3(-Span / 2, RestHeight + 4.5f, CenterZ + z);
                points[^1] = new Vector3(Span / 2, RestHeight + 4.5f, CenterZ + z);
                for (int i = 0; i < Planks.Length; i++)
                {
                    float t = (i + .5f) / Planks.Length;
                    anchors[i] = new Vector3(0, .95f + 3.55f * Mathf.Pow(2 * t - 1, 4), z);
                }
            }
        }

        internal void ResetSpan()
        {
            foreach (Rigidbody plank in Planks)
            {
                plank.position = new Vector3(plank.position.x, RestHeight, CenterZ);
                plank.rotation = Quaternion.identity;
                plank.mass = SimulationScale.Active.Kilograms(110);
                plank.linearVelocity = Vector3.zero;
                plank.angularVelocity = Vector3.zero;
            }
        }

        void FixedUpdate()
        {
            float gravity = Physics.gravity.magnitude;
            const float support = 240;
            const float coupling = 380;
            for (int i = 0; i < Planks.Length; i++)
            {
                Rigidbody body = Planks[i];
                float height = body.position.y;
                float before = i == 0 ? RestHeight : Planks[i - 1].position.y;
                float after = i == Planks.Length - 1 ? RestHeight : Planks[i + 1].position.y;
                float velocity = body.linearVelocity.y;
                float spring = support * (RestHeight - height) + coupling * (before + after - 2 * height);
                body.AddForce(Vector3.up * (spring - velocity * 29 + gravity * .78f), ForceMode.Acceleration);

                // Follow the sag of neighboring boards and let off-center wheel loads roll the deck.
                Vector3 angles = body.rotation.eulerAngles;
                float roll = Mathf.DeltaAngle(0, angles.x) * Mathf.Deg2Rad;
                float pitch = Mathf.DeltaAngle(0, angles.z) * Mathf.Deg2Rad;
                float slope = Mathf.Atan2(after - before, Span * 2 / Planks.Length);
                var rotationSpring = new Vector3(-roll * 230, 0, (slope - pitch) * 275);
                body.AddTorque(rotationSpring - body.angularVelocity * 19, ForceMode.Acceleration);
            }
        }

        void LateUpdate()
        {
            for (int side = 0; side < Cables.Length; side++)
            {
                Vector3[] points = cablePoints[side], anchors = cableAnchors[side];
                for (int i = 0; i < Planks.Length; i++)
                    points[i + 1] = plankViews[i].TransformPoint(anchors[i]);
                Cables[side].SetPositions(points);
            }
        }
    }

    sealed partial class WorkshopArt
    {
        TrackBridge BuildSuspensionBridge(Transform parent)
        {
            const int count = 14;
            const float span = 68, width = 22, centerZ = -209, depth = .68f;
            float height = TrackTopHeight - depth / 2;
            Transform bridge = TrackGroup(parent, "Physical suspension bridge");
            var deck = bridge.gameObject.AddComponent<TrackBridge>();
            deck.RestHeight = height;
            deck.Span = span;
            deck.CenterZ = centerZ;
            deck.HalfWidth = width / 2;
            deck.Planks = new Rigidbody[count];
            deck.Cables = new LineRenderer[2];
            float spacing = span / count;
            for (int i = 0; i < count; i++)
            {
                var point = new Vector3(-span / 2 + (i + .5f) * spacing, height, centerZ);
                Transform segment = TrackGroup(bridge, "Suspended deck panel");
                segment.localPosition = point;
                Transform panel = SurfaceBox(segment, "Bridge panel", Vector3.zero, new Vector3(spacing - .12f, depth, width),
                    i % 2 == 0 ? DeckBlue : RampSurface);
                foreach (int side in new[] { -1, 1 })
                    Box(segment, "Panel curb", new Vector3(0, .93f, side * (width / 2 - .32f)),
                        new Vector3(spacing - .14f, 1.18f, .64f), WorkshopPalette.Gold, solid: true);

                Rigidbody body = segment.gameObject.AddComponent<Rigidbody>();
                body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                    RigidbodyConstraints.FreezeRotationY;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.maxAngularVelocity = 3;
                panel.GetComponent<TrackSurfaceTag>().PublishSurface();
                deck.Planks[i] = body;
            }

            for (int side = 0; side < deck.Cables.Length; side++)
            {
                float z = centerZ + (side == 0 ? -1 : 1) * (width / 2 + .55f);
                foreach (int end in new[] { -1, 1 })
                    Box(bridge, "Cable tower", new Vector3(end * (span / 2 + .55f), TrackTopHeight + 2.45f, z),
                        new Vector3(1.05f, 4.9f, 1.05f), DeckBlue, solid: true);
                var cable = TrackGroup(bridge, "Suspension cable").gameObject.AddComponent<LineRenderer>();
                cable.sharedMaterial = MaterialFor(WorkshopPalette.Gold, true, false);
                cable.widthMultiplier = .27f;
                cable.positionCount = count + 2;
                cable.numCornerVertices = 2;
                deck.Cables[side] = cable;
            }
            deck.InitializeCables();
            return deck;
        }
    }
}
