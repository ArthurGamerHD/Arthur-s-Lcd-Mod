using ProtoBuf;

namespace LcdMod.Client.Games.Game2048
{
    /// <summary>
    /// The synced 2048 board. Besides the grid it carries the last move, so every client replays the same
    /// slide, merge and spawn animation.
    /// </summary>
    [ProtoContract]
    public sealed class Game2048GameConfig
    {
        [ProtoMember(1)] public int Size { get; set; }

        /// <summary>One exponent per cell (0 = empty, 1 = 2, 2 = 4...), row by row.</summary>
        [ProtoMember(2)] public byte[] Cells { get; set; }

        [ProtoMember(3)] public int Score { get; set; }
        [ProtoMember(4)] public bool GameOver { get; set; }
        [ProtoMember(5)] public bool Won { get; set; }
        [ProtoMember(6)] public bool Endless { get; set; }
        [ProtoMember(7)] public int GameId { get; set; }
        [ProtoMember(8)] public int MoveCount { get; set; }

        /// <summary>Six values per tile of the last move: from x, from y, to x, to y, exponent, merged (0/1).</summary>
        [ProtoMember(9)] public int[] LastMoves { get; set; }

        /// <summary>The cell the last move spawned a tile in, or -1.</summary>
        [ProtoMember(10)] public int LastSpawn { get; set; }
    }
}
