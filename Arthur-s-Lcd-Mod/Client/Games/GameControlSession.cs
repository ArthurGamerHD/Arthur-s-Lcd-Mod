using System.Collections.Generic;
using LcdMod.Client.Helpers;
using LcdMod.Common.Helpers;
using LcdMod.Common.Networking;
using Sandbox.ModAPI;

namespace LcdMod.Client.Games
{
    public enum GameControlEvent
    {
        None,
        Granted,
        Denied,
        Revoked
    }

    /// <summary>
    /// Asks the server for control of one game surface before the local player drives it. Single player and
    /// unsynced surfaces are granted at once.
    /// </summary>
    /// <remarks>Main thread only.</remarks>
    public sealed class GameControlSession
    {
        const int HeartbeatFrames = 60;

        static readonly Dictionary<long, GameControlSession> Registry = new Dictionary<long, GameControlSession>();

        readonly long _blockEntityId;
        readonly int _surfaceIndex;
        readonly long _registryKey;
        bool _requested;
        bool _holding;
        bool _disposed;
        long _lastHeartbeatFrame;
        GameControlEvent _event;

        public GameControlSession(long blockEntityId, int surfaceIndex)
        {
            _blockEntityId = blockEntityId;
            _surfaceIndex = surfaceIndex;
            _registryKey = (blockEntityId * 397L) ^ surfaceIndex;
            if (blockEntityId != 0)
                Registry[_registryKey] = this;
        }

        bool IsSynced => _blockEntityId != 0 && MyAPIGateway.Multiplayer != null &&
                         MyAPIGateway.Multiplayer.MultiplayerActive;

        public bool IsHolding => _holding;

        /// <summary>
        /// True when the local player may drive the surface now; otherwise the server answers later through
        /// <see cref="ConsumeEvent"/>. A denial also shows the "another player is controlling" notification.
        /// </summary>
        public bool RequestControl()
        {
            if (_disposed)
                return false;
            if (!IsSynced)
            {
                _holding = true;
                return true;
            }

            _requested = true;
            Send(GameControlKind.Request);
            return false;
        }

        /// <summary>The local player stopped driving the surface, so others may take control.</summary>
        public void EndControl()
        {
            _requested = false;
            if (!_holding)
                return;
            _holding = false;
            if (!_disposed && IsSynced)
                Send(GameControlKind.End);
        }

        /// <summary>The latest server answer, or a loss of control, reported once.</summary>
        public GameControlEvent ConsumeEvent()
        {
            var value = _event;
            _event = GameControlEvent.None;
            return value;
        }

        /// <summary>Sends the holder heartbeat when due; safe to call any number of times per frame.</summary>
        public void Update()
        {
            if (!_holding || _disposed || !IsSynced)
                return;
            var frame = MyAPIGateway.Session.GameplayFrameCounter;
            if (frame - _lastHeartbeatFrame < HeartbeatFrames)
                return;
            _lastHeartbeatFrame = frame;
            Send(GameControlKind.Heartbeat);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            EndControl();
            _disposed = true;
            GameControlSession registered;
            if (Registry.TryGetValue(_registryKey, out registered) && ReferenceEquals(registered, this))
                Registry.Remove(_registryKey);
        }

        public static void Receive(PacketGameControl packet)
        {
            if (packet == null)
                return;
            GameControlSession session;
            if (Registry.TryGetValue((packet.BlockEntityId * 397L) ^ packet.SurfaceIndex, out session) &&
                session._blockEntityId == packet.BlockEntityId && session._surfaceIndex == packet.SurfaceIndex)
            {
                session.OnPacket(packet);
            }
        }

        void OnPacket(PacketGameControl packet)
        {
            if (_disposed)
                return;
            switch (packet.Kind)
            {
                case GameControlKind.Granted:
                    if (!_requested)
                        return;
                    _requested = false;
                    _holding = true;
                    _lastHeartbeatFrame = MyAPIGateway.Session.GameplayFrameCounter;
                    _event = GameControlEvent.Granted;
                    return;

                case GameControlKind.Denied:
                    if (!_requested)
                        return;
                    _requested = false;
                    _event = GameControlEvent.Denied;
                    MyAPIGateway.Utilities.ShowNotification(
                        LocHelper.GetLoc(Constants.MOD_PREFIX + "Games_ControlBusy"), 3000);
                    return;

                case GameControlKind.Revoked:
                    _requested = false;
                    _holding = false;
                    _event = GameControlEvent.Revoked;
                    return;
            }
        }

        void Send(GameControlKind kind)
        {
            var packet = new PacketGameControl
            {
                Kind = kind,
                BlockEntityId = _blockEntityId,
                SurfaceIndex = _surfaceIndex
            };
            if (MyAPIGateway.Session.IsServer && LcdModSessionComponent.Server != null)
                LcdModSessionComponent.Server.HandleLocalGameControl(packet);
            else
                LcdModSessionComponent.NetworkManager.TransmitToServer(packet, false);
        }
    }
}
