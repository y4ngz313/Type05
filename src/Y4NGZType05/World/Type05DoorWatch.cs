using UnityEngine;

namespace Y4NGZType05.World
{
    /// <summary>
    /// On the robot's Collision child, which carries the kinematic Rigidbody: on the host, hands the robot the closed,
    /// unlocked, unheld door whose trigger the box enters, for its door wait, and tells it when the box leaves that
    /// trigger. Vanilla's DoorLock opens the door.
    /// </summary>
    public sealed class Type05DoorWatch : MonoBehaviour
    {
        private Type05AI _ai;
        private DoorLock _door;

        private void Awake()
        {
            _ai = GetComponentInParent<Type05AI>();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_door != null || _ai == null || !_ai.IsServer)
                return;

            DoorLock door = other.GetComponent<DoorLock>();
            if (door == null || door.isLocked || Type05WeldHold.Holds(door) || Type05WeldHold.Of(door).DoorOpened)
                return;

            if (_ai.DoorContact(door))
                _door = door;
        }

        /// <summary>Host: clears the tracked door when Type05AI ends a door wait internally before OnTriggerExit fires.</summary>
        internal void ClearContact(DoorLock door = null)
        {
            if (_door == null)
                return;
            if (door == null || _door == door)
                _door = null;
        }

        private void OnTriggerExit(Collider other)
        {
            if (_door == null || other.GetComponent<DoorLock>() != _door)
                return;

            _ai.DoorContactEnded(_door);
            _door = null;
        }
    }
}
