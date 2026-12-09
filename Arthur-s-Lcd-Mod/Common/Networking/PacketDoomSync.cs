using Generated;
using ProtoBuf;

namespace LcdMod.Common.Networking
{
    public enum DoomSyncKind
    {
        Tics = 1,
        Snapshot = 2,
        Release = 3,
        RequestSnapshot = 4
    }

    /// <summary>
    /// Lockstep Doom replication for one LCD surface. The controlling client streams its tic commands; spectators
    /// replay them on their own engine, re-basing on a full snapshot when joining or after a checksum mismatch.
    /// </summary>
    [ProtoContract]
    [NetworkPayload(27)]
    public sealed partial class PacketDoomSync
    {
        [ProtoMember(1)] public DoomSyncKind Kind;
        [ProtoMember(2)] public long BlockEntityId;
        [ProtoMember(3)] public int SurfaceIndex;
        [ProtoMember(4)] public ulong OwnerSteamId;
        [ProtoMember(5)] public int Session;
        [ProtoMember(6)] public int StartTic;
        [ProtoMember(7)] public byte[] Tics;
        [ProtoMember(8)] public int Checksum;
        [ProtoMember(9)] public bool InGame;
        [ProtoMember(10)] public bool Paused;
        [ProtoMember(11)] public byte[] Snapshot;
        [ProtoMember(12)] public int SnapshotLength;
    }
}
