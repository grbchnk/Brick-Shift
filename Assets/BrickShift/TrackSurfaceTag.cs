using UnityEngine;

namespace BrickShift
{
    public sealed class TrackSurfaceTag : MonoBehaviour
    {
        [SerializeField] TrackSurface surface;
        EntityId? groundId;

        public TrackSurface Surface
        {
            get => surface;
            internal set
            {
                surface = value;
                if (isActiveAndEnabled) PublishSurface();
            }
        }
        internal bool SupportsInversion { get; set; }

        void OnEnable() => PublishSurface();

        internal void PublishSurface()
        {
            Collider ground = GetComponent<Collider>();
            if (ground == null) return;
            groundId = ground.GetEntityId();
            Rigidbody body = ground.attachedRigidbody;
            BoxCollider box = ground as BoxCollider;
            TireContact.RoadPlane? plane = box != null && body == null ? new TireContact.RoadPlane(box) : null;
            Vector3 massOffset = Vector3.zero;
            if (body != null)
            {
                Vector3 shapeOrigin = box != null ? box.transform.TransformPoint(box.center) : ground.transform.position;
                massOffset = Quaternion.Inverse(ground.transform.rotation) * (body.worldCenterOfMass - shapeOrigin);
            }
            TireContact.Surfaces[groundId.Value] = (surface, plane, massOffset);
        }

        void OnDisable()
        {
            if (groundId is EntityId id) TireContact.Surfaces.TryRemove(id, out _);
            groundId = null;
        }
    }
}
