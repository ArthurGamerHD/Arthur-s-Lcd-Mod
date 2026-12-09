using System;
using System.Collections.Generic;
using LcdMod.Common.Networking;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace LcdMod.Server.Games
{
    /// <summary>Tracks which player drives each Doom surface and relays its stream to nearby players.</summary>
    internal sealed class DoomSyncServerService
    {
        const double SyncRangeMeters = 500.0;
        const int MaxTicBytes = 16 * 1024;
        const int MaxSnapshotBytes = 4 * 1024 * 1024;

        readonly GameControlServerService _control;
        readonly Dictionary<GameScreenKey, ulong> _owners = new Dictionary<GameScreenKey, ulong>();
        readonly List<IMyPlayer> _players = new List<IMyPlayer>();

        public DoomSyncServerService(GameControlServerService control)
        {
            _control = control;
        }

        public void Unload()
        {
            _owners.Clear();
            _players.Clear();
        }

        public void Handle(ulong senderSteamId, PacketDoomSync packet)
        {
            if (senderSteamId == 0 || packet == null || packet.BlockEntityId == 0 || packet.SurfaceIndex < 0)
                return;

            var block = MyAPIGateway.Entities.GetEntityById(packet.BlockEntityId) as IMyTerminalBlock;
            if (block == null || block.Closed || block.MarkedForClose)
            {
                _owners.Remove(new GameScreenKey(packet.BlockEntityId, packet.SurfaceIndex));
                return;
            }

            var key = new GameScreenKey(packet.BlockEntityId, packet.SurfaceIndex);
            ulong owner;
            var hasOwner = _owners.TryGetValue(key, out owner);
            switch (packet.Kind)
            {
                case DoomSyncKind.RequestSnapshot:
                    if (!hasOwner || owner == senderSteamId)
                        return;
                    packet.OwnerSteamId = owner;
                    Send(packet, owner);
                    return;

                case DoomSyncKind.Release:
                    _control.Release(packet.BlockEntityId, packet.SurfaceIndex, senderSteamId);
                    if (!hasOwner || owner != senderSteamId)
                        return;
                    _owners.Remove(key);
                    packet.OwnerSteamId = senderSteamId;
                    Broadcast(packet, block, senderSteamId);
                    return;

                case DoomSyncKind.Tics:
                case DoomSyncKind.Snapshot:
                    if ((packet.Tics != null && packet.Tics.Length > MaxTicBytes) ||
                        (packet.Snapshot != null && packet.Snapshot.Length > MaxSnapshotBytes) ||
                        packet.SnapshotLength < 0 || packet.SnapshotLength > MaxSnapshotBytes)
                        return;
                    // Control changes hands only through the game control service; a former owner's late stream is dropped.
                    if (!_control.MayDrive(packet.BlockEntityId, packet.SurfaceIndex, senderSteamId))
                        return;
                    _owners[key] = senderSteamId;
                    packet.OwnerSteamId = senderSteamId;
                    Broadcast(packet, block, senderSteamId);
                    return;
            }
        }

        void Broadcast(PacketDoomSync packet, IMyTerminalBlock block, ulong senderSteamId)
        {
            _players.Clear();
            MyAPIGateway.Players.GetPlayers(_players);
            var position = block.GetPosition();
            var rangeSquared = SyncRangeMeters * SyncRangeMeters;
            for (var i = 0; i < _players.Count; i++)
            {
                var player = _players[i];
                if (player == null || player.IsBot || player.SteamUserId == 0 || player.SteamUserId == senderSteamId)
                    continue;
                var character = player.Character;
                if (character == null || character.Closed ||
                    Vector3D.DistanceSquared(character.GetPosition(), position) > rangeSquared)
                    continue;
                Send(packet, player.SteamUserId);
            }
            _players.Clear();
        }

        static void Send(PacketDoomSync packet, ulong steamId)
        {
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == steamId)
            {
                if (LcdModSessionComponent.Client != null)
                    LcdModSessionComponent.Client.HandleLocalDoomSync(packet);
                return;
            }

            LcdModSessionComponent.NetworkManager.TransmitToPlayer(packet, steamId);
        }
    }
}
