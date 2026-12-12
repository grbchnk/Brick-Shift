using UnityEngine;

namespace BrickShift
{
    sealed class VehicleImpactReceiver : MonoBehaviour
    {
        public TestVehicle Vehicle;

        void OnCollisionEnter(Collision collision)
        {
            BrickAudio.Impact(collision, TryGetComponent<TireContact>(out _) &&
                (collision.rigidbody == null || collision.rigidbody.isKinematic));
            Vehicle.RecordCollisionEnter(collision);
        }
        void OnCollisionStay(Collision collision) => Vehicle.RecordImpact(collision);
    }
}
