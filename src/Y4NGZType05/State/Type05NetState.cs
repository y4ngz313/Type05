using System;
using Unity.Netcode;

namespace Y4NGZType05
{
    /// <summary>The network wrapper of <see cref="Type05State"/>; field order is the wire format and every field is listed.</summary>
    internal struct Type05NetState : INetworkSerializable, IEquatable<Type05NetState>
    {
        internal Type05State Value;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte phase = (byte)Value.Phase;
            serializer.SerializeValue(ref phase);
            if (serializer.IsReader)
                Value.Phase = (Type05Phase)phase;
            serializer.SerializeValue(ref Value.Clip);
            serializer.SerializeValue(ref Value.ClipStartTime);
            serializer.SerializeValue(ref Value.FromClip);
            serializer.SerializeValue(ref Value.FromTime);
            serializer.SerializeValue(ref Value.WalkPhase);
            serializer.SerializeValue(ref Value.WalkAnchorTime);
            serializer.SerializeValue(ref Value.WalkRate);
            serializer.SerializeValue(ref Value.TurnYaw);
            serializer.SerializeValue(ref Value.TurnStep);
            serializer.SerializeValue(ref Value.HasLookTarget);
            serializer.SerializeValue(ref Value.LookX);
            serializer.SerializeValue(ref Value.LookY);
            serializer.SerializeValue(ref Value.LookZ);
            serializer.SerializeValue(ref Value.TargetSlot);
            serializer.SerializeValue(ref Value.BodyIndex);
            byte sense = (byte)Value.SensePhase;
            serializer.SerializeValue(ref sense);
            if (serializer.IsReader)
                Value.SensePhase = (Type05SensePhase)sense;
            serializer.SerializeValue(ref Value.VerifyStartTime);
            serializer.SerializeValue(ref Value.HeadLampOn);
            serializer.SerializeValue(ref Value.HeadLampRange);
            serializer.SerializeValue(ref Value.HeadLampBeamWidth);
            serializer.SerializeValue(ref Value.ScanMovie);
            serializer.SerializeValue(ref Value.ScanBrightness);
            serializer.SerializeValue(ref Value.PlateHealth);
            serializer.SerializeValue(ref Value.ReactorHealth);
            serializer.SerializeValue(ref Value.ElectricalFault);
            serializer.SerializeValue(ref Value.PlateDebris);
            serializer.SerializeValue(ref Value.CatchSerial);
            serializer.SerializeValue(ref Value.CatchSlot);
            serializer.SerializeValue(ref Value.CatchClientId);
            byte catchStage = (byte)Value.CatchStage;
            serializer.SerializeValue(ref catchStage);
            if (serializer.IsReader)
                Value.CatchStage = (Type05CatchStage)catchStage;
            serializer.SerializeValue(ref Value.SearchScanStartTime);
            serializer.SerializeValue(ref Value.DoorOpDoor);
            serializer.SerializeValue(ref Value.DoorOpEpoch);
            byte doorMode = (byte)Value.DoorOpMode;
            serializer.SerializeValue(ref doorMode);
            if (serializer.IsReader)
                Value.DoorOpMode = (Type05DoorMode)doorMode;
            serializer.SerializeValue(ref Value.DoorOpStartTime);
            serializer.SerializeValue(ref Value.DoorOpDuration);
            serializer.SerializeValue(ref Value.TransferGeneration);
            serializer.SerializeValue(ref Value.TransferX);
            serializer.SerializeValue(ref Value.TransferY);
            serializer.SerializeValue(ref Value.TransferZ);
            serializer.SerializeValue(ref Value.TransferYaw);
            serializer.SerializeValue(ref Value.BloodLevel);
            serializer.SerializeValue(ref Value.BloodKillAt);
        }

        public bool Equals(Type05NetState other) => Value.Equals(other.Value);

        public override bool Equals(object obj) => obj is Type05NetState other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();
    }
}
