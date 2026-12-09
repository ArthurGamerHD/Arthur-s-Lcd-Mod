using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Adk.Compression.Zip;
using LcdMod;
using LcdMod.Common.Networking;
using Sandbox.ModAPI;

namespace ManagedDoom.SE
{
    /// <summary>
    /// Multiplayer bridge for one Doom surface. The client that opens the Doom input screen owns the surface and
    /// streams the tic commands its engine consumed; every other client in range replays them like a demo on its own
    /// engine. Joining, level changes and checksum mismatches re-base spectators on a snapshot.
    /// </summary>
    /// <remarks>
    /// Main-thread members are the public ones; <see cref="Step"/> and <see cref="TryFillSpectatorCmd"/> run on the
    /// Doom worker. The two sides only share atomics and the two locked queues.
    /// </remarks>
    public sealed class DoomNetSync
    {
        const int RoleLocal = 0;
        const int RoleOwner = 1;
        const int RoleSpectator = 2;

        // Doom's load menu lists slots 0-5, so this one is never shown.
        const int SnapshotSlot = 99;
        const string SnapshotFileName = "doomsav99.dsg";

        const int TicBytes = 5;
        const int TicsPerPacket = 4;
        const int MaxPacketDelayFrames = 6;
        const int HeartbeatFrames = 60;
        const int SpectatorTimeoutFrames = 60 * 6;
        const int SnapshotRequestCooldownFrames = 60 * 3;
        const int StartBufferTics = 3;
        const int CatchUpBacklogTics = 12;
        const int MaxStepsPerTic = 3;

        static readonly Dictionary<long, DoomNetSync> Registry = new Dictionary<long, DoomNetSync>();
        static int _sessionCounter;

        readonly long _blockEntityId;
        readonly int _surfaceIndex;
        readonly long _registryKey;
        readonly string _snapshotPath;

        // Shared between the main thread and the worker.
        readonly object _gate = new object();
        readonly Queue<StreamItem> _incoming = new Queue<StreamItem>();
        readonly List<StreamItem> _outgoing = new List<StreamItem>();
        int _role;
        int _snapshotRequested;
        int _needSnapshot;
        int _ownerInGame;

        // Main-thread only.
        readonly List<StreamItem> _drained = new List<StreamItem>();
        readonly List<byte> _pendingTics = new List<byte>();
        int _pendingStartTic;
        int _pendingChecksum;
        int _session;
        ulong _ownerSteamId;
        bool _remoteInGame;
        bool _lostControl;
        bool _announced;
        bool _disposed;
        int _framesSinceSend;
        int _framesSinceReceive;
        int _framesSinceRequest = SnapshotRequestCooldownFrames;

        // Worker only.
        int _workerRole;
        int _ticSequence;
        bool _synced;
        bool _buffering;
        bool _pauseCorrection;
        bool _enteringGame;
        bool _leavingGame;
        World _lastWorld;
        StreamItem _currentTic;

        public DoomNetSync(long blockEntityId, int surfaceIndex)
        {
            _blockEntityId = blockEntityId;
            _surfaceIndex = surfaceIndex;
            _registryKey = (blockEntityId * 397L) ^ surfaceIndex;
            _snapshotPath = Path.Combine(ConfigUtilities.GetExeDirectory(), SnapshotFileName);
            DoomUserProfileStorage.RegisterTransient(SnapshotFileName);
            if (blockEntityId != 0)
                Registry[_registryKey] = this;
        }

        static bool IsMultiplayer =>
            MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.MultiplayerActive;

        public bool IsSpectating => AtomicRead(ref _role) == RoleSpectator;

        /// <summary>Main thread: the server granted this client control, so it now drives the surface.</summary>
        public void TakeControl()
        {
            if (_disposed || _blockEntityId == 0 || !IsMultiplayer || AtomicRead(ref _role) == RoleOwner)
                return;

            _session = unchecked((int)DateTime.UtcNow.Ticks ^ (++_sessionCounter << 20));
            _ownerSteamId = MyAPIGateway.Multiplayer.MyId;
            _pendingTics.Clear();
            lock (_gate)
            {
                _incoming.Clear();
                _outgoing.Clear();
            }
            AtomicWrite(ref _snapshotRequested, 1);
            AtomicWrite(ref _role, RoleOwner);
            // Announce at once so the previous owner yields even before Doom reaches a level.
            _framesSinceSend = HeartbeatFrames;
        }

        /// <summary>Main thread: true once after another player took control away from this client.</summary>
        public bool ConsumeLostControl()
        {
            var lost = _lostControl;
            _lostControl = false;
            return lost;
        }

        /// <summary>Main thread, once per simulation frame.</summary>
        public void UpdateMainThread()
        {
            if (_disposed || _blockEntityId == 0 || !IsMultiplayer)
                return;

            if (!_announced)
            {
                // A surface that starts while someone else is already playing joins as a spectator.
                _announced = true;
                SendSnapshotRequest();
            }

            _framesSinceRequest++;
            switch (AtomicRead(ref _role))
            {
                case RoleOwner:
                    FlushOwnerStream();
                    break;
                case RoleSpectator:
                    if (++_framesSinceReceive > SpectatorTimeoutFrames)
                    {
                        BecomeLocal();
                        break;
                    }
                    if (AtomicRead(ref _needSnapshot) != 0 && _framesSinceRequest >= SnapshotRequestCooldownFrames)
                    {
                        AtomicWrite(ref _needSnapshot, 0);
                        SendSnapshotRequest();
                    }
                    break;
            }
        }

        /// <summary>Main thread: the Doom app is closing.</summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            DoomNetSync registered;
            if (Registry.TryGetValue(_registryKey, out registered) && ReferenceEquals(registered, this))
                Registry.Remove(_registryKey);

            if (AtomicRead(ref _role) == RoleOwner && IsMultiplayer)
                Send(new PacketDoomSync { Kind = DoomSyncKind.Release });
            AtomicWrite(ref _role, RoleLocal);
        }

        /// <summary>Main thread: routes a relayed packet to the matching surface.</summary>
        public static void Receive(PacketDoomSync packet)
        {
            if (packet == null)
                return;
            DoomNetSync sync;
            if (Registry.TryGetValue((packet.BlockEntityId * 397L) ^ packet.SurfaceIndex, out sync) &&
                sync._blockEntityId == packet.BlockEntityId && sync._surfaceIndex == packet.SurfaceIndex)
            {
                sync.OnPacket(packet);
            }
        }

        void OnPacket(PacketDoomSync packet)
        {
            if (_disposed || !IsMultiplayer)
                return;

            var role = AtomicRead(ref _role);
            switch (packet.Kind)
            {
                case DoomSyncKind.RequestSnapshot:
                    if (role == RoleOwner)
                    {
                        AtomicWrite(ref _snapshotRequested, 1);
                        _framesSinceSend = HeartbeatFrames;
                    }
                    return;

                case DoomSyncKind.Release:
                    if (role == RoleSpectator && packet.OwnerSteamId == _ownerSteamId)
                        BecomeLocal();
                    return;

                case DoomSyncKind.Tics:
                case DoomSyncKind.Snapshot:
                    break;

                default:
                    return;
            }

            if (packet.OwnerSteamId == 0 || packet.OwnerSteamId == MyAPIGateway.Multiplayer.MyId)
                return;

            if (role == RoleOwner)
                _lostControl = true;

            if (role != RoleSpectator || packet.Session != _session || packet.OwnerSteamId != _ownerSteamId)
            {
                _session = packet.Session;
                _ownerSteamId = packet.OwnerSteamId;
                _remoteInGame = true;
                _pendingTics.Clear();
                lock (_gate)
                {
                    _outgoing.Clear();
                    _incoming.Clear();
                    _incoming.Enqueue(StreamItem.Reset());
                }
                AtomicWrite(ref _role, RoleSpectator);
                if (packet.Kind == DoomSyncKind.Tics)
                    SendSnapshotRequest();
            }

            _framesSinceReceive = 0;
            if (packet.Kind == DoomSyncKind.Snapshot)
            {
                if (packet.Snapshot == null || packet.SnapshotLength <= 0)
                    return;
                _remoteInGame = true;
                lock (_gate)
                    _incoming.Enqueue(StreamItem.Snapshot(
                        packet.StartTic, packet.Snapshot, packet.SnapshotLength, packet.Paused));
                return;
            }

            var tics = packet.Tics;
            var count = tics == null ? 0 : tics.Length / TicBytes;
            lock (_gate)
            {
                for (var i = 0; i < count; i++)
                {
                    var cmd = new byte[TicBytes];
                    Buffer.BlockCopy(tics, i * TicBytes, cmd, 0, TicBytes);
                    _incoming.Enqueue(StreamItem.Tic(
                        packet.StartTic + i, cmd, i == count - 1 ? packet.Checksum : 0));
                }
                if (_remoteInGame && !packet.InGame)
                    _incoming.Enqueue(StreamItem.Idle());
            }
            _remoteInGame = packet.InGame;
        }

        void BecomeLocal()
        {
            AtomicWrite(ref _role, RoleLocal);
            lock (_gate)
                _incoming.Clear();
            _session = 0;
            _ownerSteamId = 0;
        }

        void FlushOwnerStream()
        {
            _drained.Clear();
            lock (_gate)
            {
                _drained.AddRange(_outgoing);
                _outgoing.Clear();
            }

            for (var i = 0; i < _drained.Count; i++)
            {
                var item = _drained[i];
                if (item.Kind == StreamItemKind.Tic)
                {
                    if (_pendingTics.Count == 0)
                        _pendingStartTic = item.TicNumber;
                    _pendingTics.AddRange(item.Data);
                    _pendingChecksum = item.Checksum;
                    if (_pendingTics.Count >= TicsPerPacket * TicBytes)
                        SendTics();
                }
                else if (item.Kind == StreamItemKind.Snapshot)
                {
                    // Spectators apply the snapshot between the same two tics, so the tics before it go first.
                    if (_pendingTics.Count > 0)
                        SendTics();
                    Send(new PacketDoomSync
                    {
                        Kind = DoomSyncKind.Snapshot,
                        StartTic = item.TicNumber,
                        Snapshot = item.Data,
                        SnapshotLength = item.SnapshotLength,
                        Paused = item.Paused,
                        InGame = true
                    });
                    _framesSinceSend = 0;
                }
            }
            _drained.Clear();

            _framesSinceSend++;
            if ((_pendingTics.Count > 0 && _framesSinceSend >= MaxPacketDelayFrames) ||
                _framesSinceSend >= HeartbeatFrames)
            {
                SendTics();
            }
        }

        void SendTics()
        {
            Send(new PacketDoomSync
            {
                Kind = DoomSyncKind.Tics,
                StartTic = _pendingStartTic,
                Tics = _pendingTics.ToArray(),
                Checksum = _pendingChecksum,
                InGame = AtomicRead(ref _ownerInGame) != 0
            });
            _pendingTics.Clear();
            _pendingChecksum = 0;
            _framesSinceSend = 0;
        }

        void SendSnapshotRequest()
        {
            _framesSinceRequest = 0;
            Send(new PacketDoomSync { Kind = DoomSyncKind.RequestSnapshot });
        }

        void Send(PacketDoomSync packet)
        {
            packet.BlockEntityId = _blockEntityId;
            packet.SurfaceIndex = _surfaceIndex;
            packet.Session = _session;
            if (MyAPIGateway.Session.IsServer && LcdModSessionComponent.Server != null)
                LcdModSessionComponent.Server.HandleLocalDoomSync(packet);
            else
                LcdModSessionComponent.NetworkManager.TransmitToServer(packet, false);
        }

        /// <summary>Worker: advances Doom by one tic period, replaying the owner's stream when spectating.</summary>
        public UpdateResult Step(Doom doom)
        {
            var role = AtomicRead(ref _role);
            if (role != _workerRole)
                ResetWorkerState(role);

            if (role == RoleSpectator)
                return StepSpectator(doom);

            var ticBefore = doom.Game.GameTic;
            var result = doom.Update();
            if (role == RoleOwner)
                AfterOwnerUpdate(doom, ticBefore);
            return result;
        }

        /// <summary>
        /// Worker, from <see cref="SEDoomUserInput.BuildTicCmd"/>: replaces local input with the owner's command.
        /// </summary>
        internal bool TryFillSpectatorCmd(TicCmd cmd)
        {
            if (_workerRole != RoleSpectator)
                return false;

            cmd.Clear();
            var item = _currentTic;
            if (item == null)
            {
                AtomicWrite(ref _needSnapshot, 1);
                return true;
            }

            var data = item.Data;
            cmd.ForwardMove = (sbyte)data[0];
            cmd.SideMove = (sbyte)data[1];
            cmd.AngleTurn = (short)(data[2] | (data[3] << 8));
            var buttons = data[4];

            if (_pauseCorrection)
            {
                // A snapshot does not carry the pause flag; toggle it on the first tic to match the owner.
                _pauseCorrection = false;
                var isPauseToggle = (buttons & TicCmdButtons.Special) != 0 &&
                                    (buttons & TicCmdButtons.SpecialMask) == TicCmdButtons.Pause;
                buttons = isPauseToggle
                    ? (byte)0
                    : (byte)(TicCmdButtons.Special | TicCmdButtons.Pause);
            }

            cmd.Buttons = buttons;
            return true;
        }

        /// <summary>Worker: local input must not reach a replaying engine (menus could start their own game).</summary>
        internal bool IsReplaying => _workerRole == RoleSpectator;

        void ResetWorkerState(int role)
        {
            _workerRole = role;
            _ticSequence = 0;
            _synced = false;
            _buffering = true;
            _pauseCorrection = false;
            _enteringGame = false;
            _leavingGame = false;
            _lastWorld = null;
            _currentTic = null;
        }

        void AfterOwnerUpdate(Doom doom, int ticBefore)
        {
            var game = doom.Game;
            var inGame = doom.State == DoomState.Game;
            AtomicWrite(ref _ownerInGame, inGame ? 1 : 0);

            if (game.GameTic != ticBefore)
            {
                _ticSequence++;
                var cmd = doom.Options.Players[doom.Options.ConsolePlayer].Cmd;
                var data = new byte[TicBytes];
                data[0] = (byte)cmd.ForwardMove;
                data[1] = (byte)cmd.SideMove;
                data[2] = (byte)cmd.AngleTurn;
                data[3] = (byte)(cmd.AngleTurn >> 8);
                data[4] = cmd.Buttons;
                lock (_gate)
                    _outgoing.Add(StreamItem.Tic(_ticSequence, data, ComputeChecksum(doom)));
            }

            if (!inGame)
            {
                _lastWorld = null;
                return;
            }
            if (game.State != GameState.Level)
                return;
            if (ReferenceEquals(game.World, _lastWorld) && AtomicRead(ref _snapshotRequested) == 0)
                return;

            AtomicWrite(ref _snapshotRequested, 0);
            TakeOwnerSnapshot(doom);
        }

        void TakeOwnerSnapshot(Doom doom)
        {
            var game = doom.Game;
            try
            {
                SaveAndLoad.Save(game, "NETSYNC", _snapshotPath);
                var raw = DoomUserProfileStorage.ReadAllBytes(_snapshotPath);
                // Doom saves drop monster targets and the random index, so the owner reloads its own save too:
                // from here on both sides run from byte-identical state.
                SaveAndLoad.Load(game, _snapshotPath);

                var length = raw.Length;
                while (length > 0 && raw[length - 1] == 0)
                    length--;
                var trimmed = new byte[length];
                Buffer.BlockCopy(raw, 0, trimmed, 0, length);
                var compressed = Zlib.DeflateZlib(trimmed, DeflateLevel.Fast);

                lock (_gate)
                    _outgoing.Add(StreamItem.Snapshot(_ticSequence, compressed, length, game.Paused));
            }
            finally
            {
                _lastWorld = game.World;
            }
        }

        UpdateResult StepSpectator(Doom doom)
        {
            var result = UpdateResult.None;
            for (var step = 0; step < MaxStepsPerTic; step++)
            {
                ApplyStreamControlItems(doom);

                var consumesTic = !doom.Wiping && !_leavingGame &&
                                  (doom.State == DoomState.Game || _enteringGame);
                if (consumesTic)
                {
                    if (!_synced)
                    {
                        AtomicWrite(ref _needSnapshot, 1);
                        return result;
                    }
                    if (!TryTakeNextTic())
                        return result;
                }

                result = doom.Update();
                _enteringGame = false;
                _leavingGame = false;

                if (consumesTic)
                    AfterSpectatorTic(doom);

                if (result == UpdateResult.Completed || !consumesTic || IncomingCount() <= CatchUpBacklogTics)
                    break;
            }
            return result;
        }

        void ApplyStreamControlItems(Doom doom)
        {
            while (true)
            {
                StreamItem item;
                lock (_gate)
                {
                    if (_incoming.Count == 0)
                        return;
                    item = _incoming.Peek();
                    if (item.Kind == StreamItemKind.Tic && _synced)
                        return;
                    _incoming.Dequeue();
                }

                switch (item.Kind)
                {
                    case StreamItemKind.Reset:
                        _synced = false;
                        _currentTic = null;
                        break;

                    case StreamItemKind.Idle:
                        // The owner went back to the title screen; follow it and wait for its next game.
                        _synced = false;
                        _currentTic = null;
                        if (doom.State == DoomState.Game)
                        {
                            doom.EndGame();
                            _leavingGame = true;
                        }
                        break;

                    case StreamItemKind.Snapshot:
                        ApplySnapshot(doom, item);
                        break;

                    case StreamItemKind.Tic:
                        // Not synced yet: these tics belong to a state this client never had.
                        AtomicWrite(ref _needSnapshot, 1);
                        break;
                }
            }
        }

        void ApplySnapshot(Doom doom, StreamItem item)
        {
            var raw = Zlib.Inflate(item.Data, item.SnapshotLength);
            DoomUserProfileStorage.WriteAllBytes(_snapshotPath, raw);

            var game = doom.Game;
            SaveAndLoad.Load(game, _snapshotPath);
            if (doom.State != DoomState.Game)
            {
                // Only Doom.LoadGame switches the engine into its Game state. Its deferred load reads the same
                // bytes again before the next tic, which leaves the state unchanged.
                doom.LoadGame(SnapshotSlot);
                _enteringGame = true;
            }

            _leavingGame = false;
            _ticSequence = item.TicNumber;
            _synced = true;
            _buffering = true;
            _currentTic = null;
            _pauseCorrection = item.Paused != game.Paused;
            AtomicWrite(ref _needSnapshot, 0);
        }

        bool TryTakeNextTic()
        {
            lock (_gate)
            {
                if (_buffering && _incoming.Count < StartBufferTics)
                    return false;
                _buffering = false;

                while (_incoming.Count > 0)
                {
                    var item = _incoming.Peek();
                    if (item.Kind != StreamItemKind.Tic)
                        return false;
                    if (item.TicNumber <= _ticSequence)
                    {
                        _incoming.Dequeue();
                        continue;
                    }
                    if (item.TicNumber != _ticSequence + 1)
                    {
                        // A gap means a lost or reordered packet: only a fresh snapshot can recover.
                        _synced = false;
                        AtomicWrite(ref _needSnapshot, 1);
                        return false;
                    }
                    _currentTic = _incoming.Dequeue();
                    return true;
                }

                _buffering = true;
                return false;
            }
        }

        void AfterSpectatorTic(Doom doom)
        {
            var item = _currentTic;
            _currentTic = null;
            if (item == null)
                return;

            _ticSequence = item.TicNumber;
            if (item.Checksum == 0)
                return;
            var local = ComputeChecksum(doom);
            if (local != 0 && local != item.Checksum)
                AtomicWrite(ref _needSnapshot, 1);
        }

        int IncomingCount()
        {
            lock (_gate)
                return _incoming.Count;
        }

        static int ComputeChecksum(Doom doom)
        {
            var game = doom.Game;
            if (doom.State != DoomState.Game || game.State != GameState.Level || game.World == null)
                return 0;

            var world = game.World;
            var player = world.ConsolePlayer;
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + world.LevelTime;
                hash = hash * 31 + (game.Paused ? 1 : 0);
                hash = hash * 31 + player.Health;
                hash = hash * 31 + player.KillCount;
                hash = hash * 31 + player.ItemCount;
                var mobj = player.Mobj;
                if (mobj != null)
                {
                    hash = hash * 31 + mobj.X.Data;
                    hash = hash * 31 + mobj.Y.Data;
                    hash = hash * 31 + mobj.Z.Data;
                    hash = hash * 31 + (int)mobj.Angle.Data;
                }
                return hash == 0 ? 1 : hash;
            }
        }

        static int AtomicRead(ref int value)
        {
            return Interlocked.CompareExchange(ref value, 0, 0);
        }

        static void AtomicWrite(ref int location, int value)
        {
            Interlocked.Exchange(ref location, value);
        }

        enum StreamItemKind
        {
            Tic,
            Snapshot,
            Idle,
            Reset
        }

        sealed class StreamItem
        {
            public StreamItemKind Kind;
            public int TicNumber;
            public byte[] Data;
            public int Checksum;
            public int SnapshotLength;
            public bool Paused;

            public static StreamItem Tic(int ticNumber, byte[] cmd, int checksum) =>
                new StreamItem { Kind = StreamItemKind.Tic, TicNumber = ticNumber, Data = cmd, Checksum = checksum };

            public static StreamItem Snapshot(int ticNumber, byte[] data, int length, bool paused) =>
                new StreamItem
                {
                    Kind = StreamItemKind.Snapshot,
                    TicNumber = ticNumber,
                    Data = data,
                    SnapshotLength = length,
                    Paused = paused
                };

            public static StreamItem Idle() => new StreamItem { Kind = StreamItemKind.Idle };
            public static StreamItem Reset() => new StreamItem { Kind = StreamItemKind.Reset };
        }
    }
}
