using System;
using Unity.Netcode;

namespace Y4NGZType05
{
    /// <summary>The network wrapper of <see cref="Type05BodyState"/>; field order is the wire format and every field is listed.</summary>
    internal struct Type05BodyNetState : INetworkSerializable, IEquatable<Type05BodyNetState>
    {
        internal Type05BodyState Value;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte mode = (byte)Value.Mode;
            serializer.SerializeValue(ref mode);
            if (serializer.IsReader)
                Value.Mode = (Type05BodyMode)mode;
            serializer.SerializeValue(ref Value.Generation);
            serializer.SerializeValue(ref Value.HasPose);
            serializer.SerializeValue(ref Value.X);
            serializer.SerializeValue(ref Value.Y);
            serializer.SerializeValue(ref Value.Z);
            serializer.SerializeValue(ref Value.Yaw);
            serializer.SerializeValue(ref Value.ClipStart);
            serializer.SerializeValue(ref Value.Plate);
            serializer.SerializeValue(ref Value.BloodLevel);
        }

        public bool Equals(Type05BodyNetState other) => Value.Equals(other.Value);

        public override bool Equals(object obj) => obj is Type05BodyNetState other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();
    }
}
