using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZType05.World
{
    /// <summary>On the dormant body's HitBox: melee weapons find it there and hand the hit to the body.</summary>
    public sealed class Type05BodyHit : MonoBehaviour, IHittable
    {
        /// <summary>The body on the prefab root; set on the prefab.</summary>
        public Type05Body Body;

        /// <summary>Counts as a hit for the weapon; the body sparks and reports the hit to the host.</summary>
        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            if (Body != null)
                Body.OnHit(playerWhoHit);
            return true;
        }
    }
}
