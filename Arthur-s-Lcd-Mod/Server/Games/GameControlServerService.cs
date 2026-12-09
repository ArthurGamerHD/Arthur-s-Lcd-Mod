using System;
using System.Collections.Generic;
using LcdMod.Common.Networking;
using Sandbox.ModAPI;

namespace LcdMod.Server.Games
{
    /// <summary>Decides which player drives each game surface.</summary>
    internal sealed class GameControlServerService
    {
        // Holders heartbeat every second; one that goes quiet this long (crash, disconnect) loses its claim.
        static readonly TimeSpan HolderTimeout = TimeSpan.FromSeconds(6);

        readonly Dictionary<GameScreenKey, ScreenOwner> _owners = new Dictionary<GameScreenKey, ScreenOwner>();

        public void Unload() => _owners.Clear();

        /// <summary>True when the player controls the surface, or nobody does.</summary>
        public bool MayDrive(long blockEntityId, int surfaceIndex, ulong steamId)
        {
            ScreenOwner owner;
            return !_owners.TryGetValue(new GameScreenKey(blockEntityId, surfaceIndex), out owner) ||
                   owner.SteamId == steamId;
        }

        /// <summary>The player left the game surface entirely.</summary>
        public void Release(long blockEntityId, int surfaceIndex, ulong steamId)
        {
            var key = new GameScreenKey(blockEntityId, surfaceIndex);
            ScreenOwner owner;
            if (_owners.TryGetValue(key, out owner) && owner.SteamId == steamId)
                _owners.Remove(key);
        }

        public void Handle(ulong senderSteamId, PacketGameControl packet)
        {
            if (senderSteamId == 0 || packet == null || packet.BlockEntityId == 0 || packet.SurfaceIndex < 0)
                return;

            var key = new GameScreenKey(packet.BlockEntityId, packet.SurfaceIndex);
            var block = MyAPIGateway.Entities.GetEntityById(packet.BlockEntityId) as IMyTerminalBlock;
            if (block == null || block.Closed || block.MarkedForClose)
            {
                _owners.Remove(key);
                return;
            }

            ScreenOwner owner;
            var hasOwner = _owners.TryGetValue(key, out owner);
            var now = DateTime.UtcNow;
            switch (packet.Kind)
            {
                case GameControlKind.Request:
                    if (hasOwner && owner.SteamId != senderSteamId && owner.Holding &&
                        now - owner.LastSeen < HolderTimeout)
                    {
                        Send(Reply(packet, GameControlKind.Denied, owner.SteamId), senderSteamId);
                        return;
                    }
                    _owners[key] = new ScreenOwner(senderSteamId, true, now);
                    Send(Reply(packet, GameControlKind.Granted, senderSteamId), senderSteamId);
                    if (hasOwner && owner.SteamId != senderSteamId)
                        Send(Reply(packet, GameControlKind.Revoked, senderSteamId), owner.SteamId);
                    return;

                case GameControlKind.Heartbeat:
                    if (hasOwner && owner.SteamId == senderSteamId)
                        _owners[key] = new ScreenOwner(senderSteamId, owner.Holding, now);
                    return;

                case GameControlKind.End:
                    if (hasOwner && owner.SteamId == senderSteamId)
                        _owners[key] = new ScreenOwner(senderSteamId, false, now);
                    return;
            }
        }

        static PacketGameControl Reply(PacketGameControl request, GameControlKind kind, ulong ownerSteamId) =>
            new PacketGameControl
            {
                Kind = kind,
                BlockEntityId = request.BlockEntityId,
                SurfaceIndex = request.SurfaceIndex,
                OwnerSteamId = ownerSteamId
            };

        static void Send(PacketGameControl packet, ulong steamId)
        {
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == steamId)
            {
                if (LcdModSessionComponent.Client != null)
                    LcdModSessionComponent.Client.HandleLocalGameControl(packet);
                return;
            }

            LcdModSessionComponent.NetworkManager.TransmitToPlayer(packet, steamId);
        }

        struct ScreenOwner
        {
            public readonly ulong SteamId;
            public readonly bool Holding;
            public readonly DateTime LastSeen;

            public ScreenOwner(ulong steamId, bool holding, DateTime lastSeen)
            {
                SteamId = steamId;
                Holding = holding;
                LastSeen = lastSeen;
            }
        }
    }

    internal struct GameScreenKey : IEquatable<GameScreenKey>
    {
        readonly long _blockId;
        readonly int _surfaceIndex;

        public GameScreenKey(long blockId, int surfaceIndex)
        {
            _blockId = blockId;
            _surfaceIndex = surfaceIndex;
        }

        public bool Equals(GameScreenKey other) => _blockId == other._blockId && _surfaceIndex == other._surfaceIndex;
        public override bool Equals(object obj) => obj is GameScreenKey && Equals((GameScreenKey)obj);
        public override int GetHashCode() => (_blockId.GetHashCode() * 397) ^ _surfaceIndex;
    }
}
