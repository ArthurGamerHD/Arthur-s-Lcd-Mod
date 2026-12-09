using Generated;
using ProtoBuf;

namespace LcdMod.Common.Networking
{
    public enum GameControlKind
    {
        Request = 1,
        Granted = 2,
        Denied = 3,
        Revoked = 4,
        Heartbeat = 5,
        End = 6
    }

    /// <summary>
    /// Server-arbitrated control of one game surface: one player drives it at a time, and a request while another
    /// player holds it is denied by the server.
    /// </summary>
    [ProtoContract]
    [NetworkPayload(28)]
    public sealed partial class PacketGameControl
    {
        [ProtoMember(1)] public GameControlKind Kind;
        [ProtoMember(2)] public long BlockEntityId;
        [ProtoMember(3)] public int SurfaceIndex;
        [ProtoMember(4)] public ulong OwnerSteamId;
    }
}
