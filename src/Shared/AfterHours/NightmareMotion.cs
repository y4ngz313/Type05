#if !ENSEMBLE
using UnityEngine;

namespace AfterHours
{
    internal sealed class NightmareMotion
    {
        private readonly int role;
        private readonly Animation actor;
        private readonly Transform body, spine, head, jaw, other, otherJaw, left, right, ear, forearm, hand;

        internal NightmareMotion(int role, Transform body, Animation actor)
        {
            this.role = role;
            this.body = body;
            this.actor = actor;
            var bones = actor.GetComponentsInChildren<Transform>(true);
            Transform Find(string name) => System.Array.Find(bones, bone => bone.name == name);
            bool spider = role == 4;
            spine = Find(spider ? "ValveBiped_Bip01_Spine" : "bip_spine_0");
            head = Find(spider ? "MangleHead" : "bip_head");
            jaw = Find(spider ? "MJaw" : role == 5 ? "Control_Jaw" : "controller_jaw");
            other = Find("EndoHead");
            otherJaw = Find("EndoJaw");
            left = Find(spider ? "ValveBiped_Bip01_L_UpperArm" : role == 5 ? "bip_upperArm_L" : "bip_upperarm_L");
            right = Find(spider ? "ValveBiped_Bip01_R_UpperArm" : role == 5 ? "bip_upperArm_R" : "bip_upperarm_R");
            forearm = Find("bip_lowerarm_R");
            hand = Find("bip_hand_R");
            ear = Find(spider ? "MLEar" : role == 5 ? "Control_REar" : "controller_ear_L_0");
        }

        private void Turn(Transform joint, float pitch, float yaw = 0, float roll = 0)
        {
            if (joint)
                joint.rotation = body.rotation * Quaternion.Euler(pitch, yaw, roll) *
                    Quaternion.Inverse(body.rotation) * joint.rotation;
        }

        private static float Ease(float t, float start, float duration) =>
            Mathf.SmoothStep(0, 1, (t - start) / duration);

        internal void Sample(Act state, float t, float distance, float roof, float amount)
        {
            bool run = Rules.Running(state);
            bool walk = state == Act.Stalk;
            bool listen = state == Act.Listen || state == Act.Ready;
            var clip = actor.GetClip(listen ? "crouch" : state == Act.Reveal ? "special" :
                run || (role == 4 && walk) ? "run" : walk ? "walk" : "idle");
            float sample = state switch
            {
                Act.Listen => Mathf.Min(t, .89f),
                Act.Ready => .89f + t * 2.1f,
                Act.Reveal => .94f + t * 1.18f,
                _ => run || walk ? distance * clip.length / (run ? 2.3f : 1.44f) : t
            };
            clip.SampleAnimation(actor.gameObject, sample % clip.length);

            // Rotate about Mangle's centre. A pivot at the feet clips through the roof mid-turn.
            float slump = state == Act.Dead ? Ease(t, role == 4 ? .48f : 0, .58f) : 0;
            float reach = state == Act.Strike ? Ease(t, 0, .28f) - Ease(t, 1.04f, .57f) : 0;
            Vector3 pivot = Vector3.up * .825f;
            Quaternion flip = Quaternion.Euler(0, 0, 180 * amount);
            body.localPosition = Vector3.up * ((roof - 1.65f) * amount + slump * .24f)
                + (pivot - flip * pivot) + Vector3.forward * (reach * (role == 4 ? .25f : .14f));
            body.localRotation = flip * Quaternion.Euler(84 * slump, 0, 0);

            if (state == Act.Strike)
            {
                Catch(t, reach);
                return;
            }
            if (Rules.Stunned(state))
            {
                float recoil = Ease(t, 0, .09f) - Ease(t, .09f, .38f);
                float sag = Ease(t, .11f, .39f);
                Turn(spine, -19 * recoil + 15 * sag);
                Turn(head, 17 * sag, 14 * recoil, state == Act.Blinded ? 38 * sag : -16 * recoil);
                Turn(other, 28 * sag, -34 * recoil);
                Turn(ear, 29 * recoil);
                return;
            }
            if (state == Act.Windup || state == Act.Drop)
            {
                float ready = Ease(t, 0, state == Act.Drop ? .21f : .46f);
                Turn(spine, -11 * ready, role == 6 ? -24 * ready : 0);
                Turn(head, 9 * ready, role == 6 ? 22 * ready : 0, 13 * ready);
                Turn(other, -8 * ready, -25 * ready);
                Turn(jaw, 24 * ready);
                Turn(ear, -26 * ready);
                if (role == 6) Reach(ready, 0);
            }
            if (role == 4 && walk)
            {
                float look = Mathf.Sin(t * 3);
                Turn(other, 8 * look, 29 * look);
                Turn(otherJaw, 19 * Mathf.Abs(look));
                Turn(head, -6 * look, -13 * look);
            }
            else if (state == Act.Listen)
            {
                float swivel = Mathf.Sin(t * 2.4f);
                Turn(head, 5, 26 * swivel, 12 * swivel);
                Turn(ear, 19 * Mathf.Sin(11 * t));
            }
        }

        // The bent elbow in the stalking pose would sweep the hand into the chest.
        private void Reach(float ready, float extend)
        {
            Vector3 upper = new Vector3(.93f - .82f * extend, -.35f + .29f * extend, .2f + .8f * extend);
            Vector3 lower = new Vector3(-.13f - .36f * extend, .62f - .5f * extend, 1);
            Aim(right, forearm, upper);
            Aim(forearm, hand, lower);

            void Aim(Transform joint, Transform next, Vector3 direction)
            {
                var delta = Quaternion.FromToRotation(next.position - joint.position, body.rotation * direction);
                joint.rotation = Quaternion.Slerp(Quaternion.identity, delta, ready) * joint.rotation;
            }
        }

        private void Catch(float t, float reach)
        {
            float bite = Ease(t, 0, .19f) - Ease(t, .34f, .12f);
            float shake = Mathf.Sin(30 * t) * (Ease(t, .4f, .11f) - Ease(t, 1, .36f));
            if (role == 4)
            {
                Turn(spine, 13 * reach);
                Turn(head, -15 * reach, 19 * bite - 12 * shake);
                Turn(jaw, 39 * bite);
                Turn(other, -14 * reach, -26 * bite + 15 * shake);
                Turn(otherJaw, 31 * (Ease(t, .13f, .16f) - Ease(t, .45f, .1f)));
            }
            else if (role == 5)
            {
                Turn(spine, 27 * reach);
                Turn(head, -26 * bite - 6 * reach, 7 * shake);
                Turn(jaw, 43 * bite);
                Turn(left, -74 * reach, 0, -9 * bite);
                Turn(right, -74 * reach, 0, 9 * bite);
            }
            else
            {
                Turn(spine, 18 * reach, -22 + 45 * reach);
                Turn(head, -13 * reach, 22 - 39 * reach, 14 * shake);
                Reach(1, reach);
                Turn(left, -61 * reach);
                Turn(ear, 29 * bite);
                Turn(jaw, 25 * bite);
            }
        }
    }
}
#endif
