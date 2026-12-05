using System;

namespace Y4NGZType05
{
    /// <summary>The host's decision on one voice pulse.</summary>
    internal enum Type05VoiceVerdict : byte
    {
        /// <summary>The pulse is heard as a voice noise.</summary>
        Accepted,

        /// <summary>No robot listens.</summary>
        NotListening,

        /// <summary>The sender has no player slot.</summary>
        NoPlayer,

        /// <summary>The sender's player is not controlled.</summary>
        NotControlled,

        /// <summary>The sender's player is dead.</summary>
        Dead,

        /// <summary>The sender does not own the slot's player.</summary>
        NotOwner,

        /// <summary>The slot's holder sent a pulse less than VoiceAcceptSeconds ago.</summary>
        Throttled,
    }

    /// <summary>The host's decision on each voice pulse, with the last accepted pulse per player slot and who sent it.</summary>
    internal sealed class Type05VoiceGate
    {
        private readonly ulong[] _senders;
        private readonly double[] _acceptedAt;

        /// <summary>The caller passes the game's player-slot count.</summary>
        public Type05VoiceGate(int slots)
        {
            _senders = new ulong[slots];
            _acceptedAt = new double[slots];
            Clear();
        }

        /// <summary>
        /// Checks in this order: not listening, NotListening; no player or a slot outside the slots, NoPlayer; not
        /// controlled, NotControlled; dead, Dead; the sender does not own the slot, NotOwner. Then a sender who is not
        /// the slot's recorded one is a new holder and the slot's time is forgotten. A pulse within VoiceAcceptSeconds of
        /// the slot's recorded time is Throttled and records nothing; otherwise the sender and now are recorded, Accepted.
        /// </summary>
        public Type05VoiceVerdict Decide(bool listening, bool found, int slot, bool controlled, bool dead, bool ownsSlot,
            ulong senderClientId, double now)
        {
            if (!listening)
            {
                return Type05VoiceVerdict.NotListening;
            }

            if (!found || (uint)slot >= (uint)_acceptedAt.Length)
            {
                return Type05VoiceVerdict.NoPlayer;
            }

            if (!controlled)
            {
                return Type05VoiceVerdict.NotControlled;
            }

            if (dead)
            {
                return Type05VoiceVerdict.Dead;
            }

            if (!ownsSlot)
            {
                return Type05VoiceVerdict.NotOwner;
            }

            if (_senders[slot] != senderClientId)
            {
                _acceptedAt[slot] = double.NegativeInfinity;
            }

            if (now < _acceptedAt[slot] + Type05SensesTuning.VoiceAcceptSeconds)
            {
                return Type05VoiceVerdict.Throttled;
            }

            _senders[slot] = senderClientId;
            _acceptedAt[slot] = now;
            return Type05VoiceVerdict.Accepted;
        }

        /// <summary>Forgets the slot's last accepted pulse and its sender.</summary>
        public void Forget(int slot)
        {
            if ((uint)slot < (uint)_acceptedAt.Length)
            {
                _senders[slot] = 0;
                _acceptedAt[slot] = double.NegativeInfinity;
            }
        }

        /// <summary>Forgets every slot's last accepted pulse and sender.</summary>
        public void Clear()
        {
            Array.Clear(_senders, 0, _senders.Length);
            Array.Fill(_acceptedAt, double.NegativeInfinity);
        }
    }
}
