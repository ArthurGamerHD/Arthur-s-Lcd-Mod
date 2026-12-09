using System;
using System.Collections.Generic;
using Acrux.Core.Input;
using LcdMod.Client.Apps.Dialogs;
using LcdMod.Client.Config;
using LcdMod.Client.Gui.Styling;
using LcdMod.Client.Helpers;
using LcdMod.Client.SurfaceScripts;
using LcdMod.Common.Config.Components;
using LcdMod.Common.Helpers;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Input;
using VRageMath;
using static LcdMod.Common.Helpers.Constants;
using IMyInput = VRage.ModAPI.IMyInput;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace LcdMod.Client.Games.Game2048
{
    /// <summary>
    /// 2048, played through the Game Control screen. Each move saves the grid and the move itself to the block
    /// config, and every client replays the move's animation from it.
    /// </summary>
    internal sealed class Game2048Game : IControllableGame, IDisposable
    {
        const string CUSTOM_DATA_KEY = "Game2048";
        const int DEFAULT_SIZE = 4;
        const int MIN_SIZE = 3;
        const int MAX_SIZE = 6;
        const int WIN_EXPONENT = 11;
        const int MOVE_STRIDE = 6;
        const long SLIDE_FRAMES = 7;
        const long POP_FRAMES = 7;
        const float TILE_MARGIN_RATIO = 0.06f;
        const float TILE_CORNER_RATIO = 0.15f;
        const float BOARD_SIDE = 400f;

        static readonly IReadOnlyList<GameRegion> NoRegions = new GameRegion[0];
        static readonly List<MySprite> NoSprites = new List<MySprite>();
        static readonly Random SpawnRandom = new Random();

        readonly GameSurfaceScript _script;
        readonly GameThemeContext _theme;
        readonly GameControl _control;
        readonly List<TileMove> _moves = new List<TileMove>();
        readonly Game2048BoardViewModel _board = new Game2048BoardViewModel();

        readonly Color _darkText = new Color(112, 108, 96);
        readonly Color _lightText = new Color(255, 236, 220);
        readonly Color[] _tileColors =
        {
            new Color(150, 142, 131),
            new Color(239, 237, 222), new Color(237, 238, 204), new Color(254, 188, 122),
            new Color(245, 151, 97), new Color(245, 126, 86), new Color(246, 94, 57),
            new Color(237, 207, 114), new Color(237, 204, 97), new Color(237, 200, 80),
            new Color(237, 197, 63), new Color(237, 194, 46)
        };

        int _size = DEFAULT_SIZE;
        byte[] _cells = new byte[DEFAULT_SIZE * DEFAULT_SIZE];
        int _score;
        bool _gameOver;
        bool _won;
        bool _endless;
        int _gameId;
        int _retiredGameId;
        int _moveCount;
        int _spawn = -1;
        bool _loaded;

        bool _animating;
        long _animationStart;
        bool _selfUpdateQueued;

        int _gameOverShownFor;
        float _pitch;
        float _margin;
        float _tileSize;

        struct TileMove
        {
            public int From;
            public int To;
            public int Exponent;
            public bool Merged;
        }

        public Game2048Game(IMyTextSurface panel, GameSurfaceScript script)
        {
            _script = script;
            _theme = new GameThemeContext(script);
            _control = new GameControl(script, this);
            Load();
            BakeLayout();
            BuildGlobalMenu();
        }

        /// <summary>The local player slid the tiles.</summary>
        public event Action Moved;

        public bool IsGameOver => _gameOver;

        /// <summary>What the games view draws for this game.</summary>
        public Game2048BoardViewModel Board => _board;

        public GameSurfaceScript.GameEnum Id => GameSurfaceScript.GameEnum.Game2048;
        public IVisualStyleScope StyleParent => _theme.StyleParent;
        public ResourceTree Resources => _theme.Resources;
        public bool IsDirty => _theme.IsDirty;
        public void MarkDirty() => _theme.MarkDirty();
        public IReadOnlyList<GameRegion> Regions => NoRegions;
        public bool HasVisibleItems() => true;
        public void OnMouseScroll(int delta, ref bool handled) { }
        public void PointerMoved(Vector2? position) { }
        public PointerCursor CursorAt(Vector2 position) => PointerCursor.Hand;

        void BuildGlobalMenu()
        {
            var sizes = new List<GlobalMenuEntry>();
            for (var size = MIN_SIZE; size <= MAX_SIZE; size++)
            {
                var chosen = size;
                sizes.Add(new GlobalMenuEntry(size + "x" + size, delegate { StartNewGame(chosen); }));
            }

            _script.SetGlobalMenu(new GlobalMenuEntry("2048", new List<GlobalMenuEntry>
            {
                new GlobalMenuEntry(MOD_PREFIX + "NewGame", delegate
                {
                    if (_gameOver)
                        StartNewGame(_size);
                    else
                        _script.ConfirmNewGame(() => StartNewGame(_size));
                }),
                new GlobalMenuEntry(MOD_PREFIX + "Game2048_BoardSize", sizes),
                new GlobalMenuEntry(MOD_PREFIX + (_endless ? "Game2048_EndlessOn" : "Game2048_EndlessOff"),
                    delegate { ToggleEndless(); })
            }));
        }

        public void Update()
        {
            _control.Update();
            if (_animating && Frame - _animationStart >= SLIDE_FRAMES + POP_FRAMES)
                _animating = false;
            RefreshBoard();
        }

        public void LayoutChanged()
        {
            BuildGlobalMenu();
            BakeLayout();
        }

        public void PointerClicked(GamePointerButton button, Vector2 position)
        {
            if (button != GamePointerButton.Primary)
                return;
            if (_gameOver)
                ShowGameOverDialog();
            else
                _control.Open();
        }

        public void HandleControlInput(IMyInput input, bool cursorVisible, IList<char> typed)
        {
            if (_gameOver)
            {
                if (input.IsNewKeyPressed(MyKeys.Space) || input.IsNewKeyPressed(MyKeys.Enter))
                    StartNewGame(_size);
                return;
            }

            if (input.IsNewKeyPressed(MyKeys.Up) || input.IsNewKeyPressed(MyKeys.W))
                TryMove(0, -1);
            else if (input.IsNewKeyPressed(MyKeys.Down) || input.IsNewKeyPressed(MyKeys.S))
                TryMove(0, 1);
            else if (input.IsNewKeyPressed(MyKeys.Left) || input.IsNewKeyPressed(MyKeys.A))
                TryMove(-1, 0);
            else if (input.IsNewKeyPressed(MyKeys.Right) || input.IsNewKeyPressed(MyKeys.D))
                TryMove(1, 0);
        }

        public void ControlPointerPressed(Vector2 position) { }

        public void ControlScreenClosed() { }

        public void Dispose()
        {
            _control.Dispose();
        }

        void StartNewGame(int size)
        {
            NewGame(size);
            Save();
            _script.RequestRedraw();
        }

        void NewGame(int size)
        {
            _size = MathHelper.Clamp(size, MIN_SIZE, MAX_SIZE);
            _cells = new byte[_size * _size];
            _score = 0;
            _gameOver = false;
            _won = false;
            _retiredGameId = _gameId;
            do _gameId = SpawnRandom.Next(); while (_gameId == 0 || _gameId == _retiredGameId);
            _moveCount = 0;
            _moves.Clear();
            _animating = false;
            Spawn();
            _spawn = Spawn();
        }

        void ToggleEndless()
        {
            _endless = !_endless;
            if (_won)
                _gameOver = !_endless || !CanMove();
            BuildGlobalMenu();
            Save();
        }

        void TryMove(int dx, int dy)
        {
            var merged = new bool[_cells.Length];
            var moves = new List<TileMove>();
            var gained = 0;
            var moved = false;

            for (var line = 0; line < _size; line++)
            {
                for (var step = 0; step < _size; step++)
                {
                    var x = dx == 0 ? line : dx > 0 ? _size - 1 - step : step;
                    var y = dy == 0 ? line : dy > 0 ? _size - 1 - step : step;
                    var from = x + y * _size;
                    var exponent = _cells[from];
                    if (exponent == 0)
                        continue;

                    var cx = x;
                    var cy = y;
                    while (InBounds(cx + dx, cy + dy) && _cells[cx + dx + (cy + dy) * _size] == 0)
                    {
                        cx += dx;
                        cy += dy;
                    }

                    var to = cx + cy * _size;
                    var next = cx + dx + (cy + dy) * _size;
                    var merge = InBounds(cx + dx, cy + dy) && _cells[next] == exponent && !merged[next];
                    if (merge)
                    {
                        to = next;
                        merged[to] = true;
                        _cells[to] = (byte)(exponent + 1);
                        gained += 1 << (exponent + 1);
                    }
                    else
                    {
                        _cells[to] = exponent;
                    }

                    if (to != from)
                    {
                        _cells[from] = 0;
                        moved = true;
                    }

                    moves.Add(new TileMove { From = from, To = to, Exponent = exponent, Merged = merge });
                }
            }

            if (!moved)
                return;

            _score += gained;
            for (var i = 0; i < _cells.Length; i++)
                if (_cells[i] >= WIN_EXPONENT && !_won)
                {
                    _won = true;
                    if (!_endless)
                        _gameOver = true;
                }

            _spawn = Spawn();
            if (!CanMove())
                _gameOver = true;

            _moveCount++;
            _moves.Clear();
            _moves.AddRange(moves);
            StartAnimation();
            Save();
            Moved?.Invoke();
        }

        int Spawn()
        {
            var empty = 0;
            for (var i = 0; i < _cells.Length; i++)
                if (_cells[i] == 0)
                    empty++;
            if (empty == 0)
                return -1;

            var pick = SpawnRandom.Next(empty);
            for (var i = 0; i < _cells.Length; i++)
            {
                if (_cells[i] != 0)
                    continue;
                if (pick-- > 0)
                    continue;
                _cells[i] = (byte)(SpawnRandom.NextDouble() < 0.9 ? 1 : 2);
                return i;
            }
            return -1;
        }

        bool CanMove()
        {
            for (var y = 0; y < _size; y++)
            for (var x = 0; x < _size; x++)
            {
                var value = _cells[x + y * _size];
                if (value == 0)
                    return true;
                if (x + 1 < _size && _cells[x + 1 + y * _size] == value)
                    return true;
                if (y + 1 < _size && _cells[x + (y + 1) * _size] == value)
                    return true;
            }
            return false;
        }

        bool InBounds(int x, int y) => x >= 0 && x < _size && y >= 0 && y < _size;

        public void Save()
        {
            try
            {
                var block = _script.Block as Sandbox.ModAPI.IMyTerminalBlock;
                if (_script.Config == null || _script.ProviderConfig == null || block == null || block.MarkedForClose)
                    return;
                _script.GeneralComponent.SetCustomData(CUSTOM_DATA_KEY,
                    MyAPIGateway.Utilities.SerializeToBinary(BuildConfig()));
                ConfigManager.Sync(block, _script.ProviderConfig);
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
            }
        }

        Game2048GameConfig BuildConfig()
        {
            var moves = new int[_moves.Count * MOVE_STRIDE];
            for (var i = 0; i < _moves.Count; i++)
            {
                var move = _moves[i];
                var o = i * MOVE_STRIDE;
                moves[o] = move.From % _size;
                moves[o + 1] = move.From / _size;
                moves[o + 2] = move.To % _size;
                moves[o + 3] = move.To / _size;
                moves[o + 4] = move.Exponent;
                moves[o + 5] = move.Merged ? 1 : 0;
            }

            var cells = new byte[_cells.Length];
            _cells.CopyTo(cells, 0);
            return new Game2048GameConfig
            {
                Size = _size,
                Cells = cells,
                Score = _score,
                GameOver = _gameOver,
                Won = _won,
                Endless = _endless,
                GameId = _gameId,
                MoveCount = _moveCount,
                LastMoves = moves,
                LastSpawn = _spawn
            };
        }

        public void Load()
        {
            try
            {
                var data = _script.GeneralComponent.GetCustomData(CUSTOM_DATA_KEY);
                if (data == null || data.Length == 0)
                    throw new Exception("Missing 2048 board.");
                var config = MyAPIGateway.Utilities.SerializeFromBinary<Game2048GameConfig>(data);
                if (config == null || config.Size < MIN_SIZE || config.Size > MAX_SIZE || config.Cells == null ||
                    config.Cells.Length != config.Size * config.Size)
                    throw new Exception("Corrupted 2048 board.");

                // The block config replicates back to the player who saved it; an echo older than the board on
                // screen must not undo the moves made since.
                if (_loaded && config.GameId == _retiredGameId)
                    return;
                var sameGame = _loaded && config.GameId == _gameId;
                if (sameGame && config.MoveCount < _moveCount)
                    return;
                var animate = sameGame && config.MoveCount == _moveCount + 1;
                var unchanged = sameGame && config.MoveCount == _moveCount;

                _size = config.Size;
                _cells = new byte[config.Cells.Length];
                config.Cells.CopyTo(_cells, 0);
                _score = Math.Max(0, config.Score);
                _gameOver = config.GameOver;
                _won = config.Won;
                var endlessChanged = _endless != config.Endless;
                _endless = config.Endless;
                _gameId = config.GameId;
                _moveCount = config.MoveCount;
                _spawn = config.LastSpawn >= 0 && config.LastSpawn < _cells.Length ? config.LastSpawn : -1;

                if (!unchanged)
                {
                    ReadMoves(config.LastMoves);
                    if (animate && _moves.Count > 0)
                        StartAnimation();
                    else
                        _animating = false;
                }

                _loaded = true;
                if (endlessChanged)
                    BuildGlobalMenu();
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
                _loaded = true;
                NewGame(DEFAULT_SIZE);
                Save();
            }
        }

        void ReadMoves(int[] data)
        {
            _moves.Clear();
            if (data == null || data.Length % MOVE_STRIDE != 0)
                return;
            for (var o = 0; o < data.Length; o += MOVE_STRIDE)
            {
                if (!InBounds(data[o], data[o + 1]) || !InBounds(data[o + 2], data[o + 3]))
                {
                    _moves.Clear();
                    return;
                }
                _moves.Add(new TileMove
                {
                    From = data[o] + data[o + 1] * _size,
                    To = data[o + 2] + data[o + 3] * _size,
                    Exponent = MathHelper.Clamp(data[o + 4], 1, 31),
                    Merged = data[o + 5] != 0
                });
            }
        }

        void StartAnimation()
        {
            _animating = true;
            _animationStart = Frame;
            QueueSelfUpdate();
        }

        void QueueSelfUpdate()
        {
            if (_selfUpdateQueued)
                return;
            _selfUpdateQueued = true;
            LcdModClientComponent.RunNextFrame.Add(RunQueuedSelfUpdate);
        }

        void RunQueuedSelfUpdate()
        {
            _selfUpdateQueued = false;
            try
            {
                var block = _script.Block;
                if (!_animating || block == null || block.MarkedForClose || block.Closed ||
                    !_script.IsCurrentGame(this))
                    return;
                _script.Run();
                if (_animating)
                    QueueSelfUpdate();
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
            }
        }

        static long Frame => MyAPIGateway.Session.GameplayFrameCounter;

        void BakeLayout()
        {
            var side = BOARD_SIDE;
            _pitch = side / _size;
            _margin = _pitch * TILE_MARGIN_RATIO;
            _tileSize = _pitch - _margin * 2f;
            _board.Layout(_size, side, new Vector4(side * 0.02f), new Vector4(_margin),
                new Vector4(_tileSize * TILE_CORNER_RATIO * 0.5f));
        }

        public List<MySprite> GetSprites()
        {
            return NoSprites;
        }

        void RefreshBoard()
        {
            if (_board.Columns != _size)
                BakeLayout();

            var elapsed = Frame - _animationStart;
            var used = 0;
            if (_animating && elapsed < SLIDE_FRAMES)
            {
                var t = Ease((float)elapsed / SLIDE_FRAMES);
                for (var i = 0; i < _moves.Count; i++)
                {
                    var move = _moves[i];
                    var origin = Vector2.Lerp(CellOrigin(move.From), CellOrigin(move.To), t);
                    ShowTile(used++, origin, _tileSize, move.Exponent);
                }
            }
            else
            {
                var pop = _animating ? (float)(elapsed - SLIDE_FRAMES) / POP_FRAMES : 1f;
                var bounce = 1f + 0.2f * (1f - Math.Abs(Ease(pop) * 2f - 1f));
                for (var i = 0; i < _cells.Length; i++)
                {
                    var exponent = _cells[i];
                    if (exponent == 0)
                        continue;
                    var scale = 1f;
                    if (pop < 1f)
                    {
                        if (i == _spawn)
                            scale = Ease(pop);
                        else if (IsMergeTarget(i))
                            scale = bounce;
                    }
                    if (scale <= 0.01f)
                        continue;
                    var size = _tileSize * scale;
                    var offset = (_tileSize - size) * 0.5f;
                    ShowTile(used++, CellOrigin(i) + new Vector2(offset), size, exponent);
                }
            }

            var tiles = _board.Tiles;
            for (var i = used; i < tiles.Count; i++)
                tiles[i].Hide();

            if (_gameOver && !_animating && _gameOverShownFor != _gameId)
            {
                _gameOverShownFor = _gameId;
                ShowGameOverDialog();
            }
        }

        Vector2 CellOrigin(int cell) =>
            new Vector2(cell % _size * _pitch + _margin, cell / _size * _pitch + _margin);

        void ShowTile(int slot, Vector2 origin, float size, int exponent)
        {
            var tiles = _board.Tiles;
            if (slot >= tiles.Count)
                return;
            tiles[slot].Show(new Vector4(origin.X, origin.Y, 0f, 0f), size,
                new Vector4(size * TILE_CORNER_RATIO * 0.5f), new Vector4(size * 0.15f), TileColor(exponent),
                exponent < 3 ? _darkText : _lightText, ValueText(exponent));
        }

        bool IsMergeTarget(int cell)
        {
            for (var i = 0; i < _moves.Count; i++)
                if (_moves[i].Merged && _moves[i].To == cell)
                    return true;
            return false;
        }

        void ShowGameOverDialog()
        {
            var title = _won && !_endless ? Loc("Game2048_YouWon") : Loc("Games_GameOver");
            _script.ShowMessageBox(title, Loc("Game2048_Score") + ": " + _score,
                new DialogButton(Loc("Common_Button_Cancel")),
                new DialogButton(Loc("NewGame"), () => StartNewGame(_size), true));
        }

        static string Loc(string key) => LocHelper.GetLoc(MOD_PREFIX + key);

        static string ValueText(int exponent) =>
            exponent < 31 ? (1 << exponent).ToString() : "2^" + exponent;

        Color TileColor(int exponent)
        {
            if (exponent < _tileColors.Length)
                return _tileColors[exponent];
            if (exponent <= 16)
                return Color.Lerp(_tileColors[WIN_EXPONENT], Color.Green, (exponent - 11f) / 5f);
            if (exponent <= 21)
                return Color.Lerp(Color.Green, Color.Purple, (exponent - 16f) / 5f);
            if (exponent <= 26)
                return Color.Lerp(Color.Purple, Color.Red, (exponent - 21f) / 5f);
            return Color.Lerp(Color.Red, Color.Black, Math.Min(1f, (exponent - 26f) / 5f));
        }

        static float Ease(float t)
        {
            t = MathHelper.Clamp(t, 0f, 1f);
            return 1f - (1f - t) * (1f - t) * (1f - t);
        }
    }
}
