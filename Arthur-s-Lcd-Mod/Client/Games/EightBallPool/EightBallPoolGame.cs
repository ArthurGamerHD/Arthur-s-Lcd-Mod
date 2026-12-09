using System;
using System.Collections.Generic;
using System.Text;
using LcdMod.Client.SurfaceScripts;
using LcdMod.Client.Config;
using LcdMod.Client.Helpers;
using LcdMod.Client.Extensions;
using LcdMod.Client.Gui.Styling;
using LcdMod.Common.Config.Components;
using LcdMod.Common.Helpers;
using Acrux.Core.Input;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using static LcdMod.Common.Helpers.Constants;
using GameSurfaceScript = LcdMod.Client.SurfaceScripts.GameSurfaceScript;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace LcdMod.Client.Games.EightBallPool
{
    public sealed partial class EightBallPoolGame : IGame, IGameDragInput, IDisposable
    {
        const string CUSTOM_DATA_KEY = "EightBallPool";
        const int BALL_COUNT = 16;
        const int CUE_BALL = 0;
        const float TABLE_HEIGHT = 0.5f;
        const float BALL_RADIUS = 0.0185f;
        const float CUE_BALL_RADIUS = BALL_RADIUS * 1.10f;
        const float POCKET_RADIUS = BALL_RADIUS * 1.15f;
        const float POCKET_FUNNEL_DEPTH = BALL_RADIUS * 0.4f;
        const float POCKET_TRANSITION_ZONE_RADIUS = BALL_RADIUS * 0.35f;
        const float POCKET_FUNNEL_OPENING_ANGLE_DEGREES = 5f;
        const float FRICTION = 0.988f;
        const float MIN_SPEED = 0.00007f;
        const float MAX_SHOT_SPEED = 0.018f;
        const float POCKET_ATTRACTION_BIAS = 0.32f;
        const float POCKET_ATTRACTION_MIN_SPEED = MAX_SHOT_SPEED * 0.035f;
        const float POCKET_ATTRACTION_EXTRA_PULL = MAX_SHOT_SPEED * 0.012f;
        const float POCKET_SHRINK_STEP = 1f / 14f;
        const int MAX_PHYSICS_STEPS = 4;
        const int MAX_SUBSTEPS = 8;
        const float STRIPE_BAND_RATIO = 0.42f;
        const int PLAYER_ONE = 1;
        const int PLAYER_TWO = 2;
        const int GROUP_OPEN = PoolRules.GROUP_OPEN;
        const int GROUP_SOLIDS = PoolRules.GROUP_FIRST;
        const int GROUP_STRIPES = PoolRules.GROUP_SECOND;
        const float CUE_SPAWN_X = 0.25f;
        const float RACK_APEX_X = 0.70f;
        const float CUE_SPAWN_Y = TABLE_HEIGHT * 0.5f;
        const float CUE_RESPAWN_RADIUS = 0.126f;
        // The PoolTable texture is drawn with rails this fraction of the playfield width, so it scales with no slack.
        const float RAIL_RATIO = 0.04f;

        internal EightBallPoolViewModel Hud { get; } = new EightBallPoolViewModel();

        readonly IMyTextSurface _panel;
        readonly GameSurfaceScript _script;
        readonly List<MySprite> _sprites = new List<MySprite>();
        readonly Ball[] _balls = new Ball[BALL_COUNT];
        readonly int[] _capturedBy = new int[BALL_COUNT];
        readonly List<int> _captureOrder = new List<int>(BALL_COUNT);
        PoolRules _rules = PoolRules.BrazilianEightBall;
        readonly List<int> _playerOneBalls = new List<int>(BALL_COUNT);
        readonly List<int> _playerTwoBalls = new List<int>(BALL_COUNT);
        readonly bool[] _shotStartPocketed = new bool[BALL_COUNT];
        readonly List<int> _shotPocketedBalls = new List<int>(BALL_COUNT);
        readonly float[] _pocketShrinkScales = new float[BALL_COUNT];
        readonly Vector2[] _pocketShrinkPositions = new Vector2[BALL_COUNT];
        readonly Vector2[] _pockets =
        {
            new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(1f, 0f),
            new Vector2(0f, TABLE_HEIGHT), new Vector2(0.5f, TABLE_HEIGHT), new Vector2(1f, TABLE_HEIGHT)
        };

        readonly GameThemeContext _themeContext;

        public IVisualStyleScope StyleParent => _themeContext.StyleParent;

        public ResourceTree Resources => _themeContext.Resources;

        public bool IsDirty => _themeContext.IsDirty;

        public void MarkDirty()
        {
            _themeContext.MarkDirty();
        }

        readonly Color _feltColor = new Color(24, 105, 64);
        readonly Color _railColor = new Color(82, 43, 22);
        readonly Color _bevelLight = new Color(120, 127, 135);
        readonly Color _bevelDark = new Color(39, 46, 53);
        readonly Color _pocketColor = new Color(5, 5, 5);
        readonly Color _cueWoodColor = new Color(194, 156, 102);
        readonly Color _cueWoodAccentColor = new Color(124, 84, 48);
        readonly Color _cueGripColor = new Color(42, 22, 14);
        readonly Color _cueFerruleColor = new Color(240, 240, 240);

        readonly Color[] _ballColors =
        {
            new Color(245, 245, 245), new Color(241, 196, 15), new Color(52, 152, 219),
            new Color(231, 76, 60), new Color(155, 89, 182), new Color(230, 126, 34),
            new Color(39, 174, 96), new Color(128, 42, 42), new Color(15, 15, 15),
            new Color(241, 196, 15), new Color(52, 152, 219), new Color(231, 76, 60),
            new Color(155, 89, 182), new Color(230, 126, 34), new Color(39, 174, 96),
            new Color(128, 42, 42)
        };

        RectangleF _viewBox;
        RectangleF _tableOuterRect;
        RectangleF _playRect;
        RectangleF _tableArea;
        float _layoutScale;
        float _layoutFontScale;
        float _railThickness;
        float _ballScreenRadius;
        long _lastPhysicsFrame;
        bool _cueBallInHand;
        bool _wasMoving;
        bool _needsSaveWhenIdle;
        bool _selfUpdateQueued;
        bool _shotInProgress;
        bool _shotCueBallPocketed;
        // Some ball reached a cushion after the cue ball's first contact.
        bool _shotRailAfterContact;
        bool _gameOver;
        bool _cheatMode;
        int _shotCount;
        int _lastPocketedBall;
        int _firstHitBall;
        int _lastPlayer = PLAYER_ONE;
        int _currentPlayer = PLAYER_ONE;
        int _playerOneGroup = GROUP_OPEN;
        int _winner;
        string _lastStatusMessage = string.Empty;
        static readonly IReadOnlyList<GameRegion> NoRegions = new GameRegion[0];
        Vector2? _pointer;
        bool _dragging;
        bool _dragMoved;
        bool _dragPullsBack;
        Vector2 _dragStart;
        Vector2 _dragDirection;

        public GameSurfaceScript.GameEnum Id => GameSurfaceScript.GameEnum.EightBallPool;

        struct Ball
        {
            public int Number;
            public Vector2 Position;
            public Vector2 Velocity;
            public bool Pocketed;
        }

        public EightBallPoolGame(IMyTextSurface panel, GameSurfaceScript script)
        {
            _panel = panel;
            _script = script;
            _themeContext = new GameThemeContext(script);
            for (var i = 0; i < BALL_COUNT; i++) ResetBallSpin(i);
            InitializeBallNumbers();
            ReloadProgram();
            BuildGlobalMenu();
        }

        void InitializeBallNumbers()
        {
            for (var i = 0; i < _balls.Length; i++) _balls[i].Number = i;
        }

        void BuildGlobalMenu()
        {
            _script.SetGlobalMenu(new GlobalMenuEntry(MOD_PREFIX + "EightBallPool", new List<GlobalMenuEntry>
            {
                new GlobalMenuEntry(MOD_PREFIX + "NewGame", delegate { ShowNewGameMessageBox(); }),
                new GlobalMenuEntry(MOD_PREFIX + "RackBalls", delegate { RackObjectBalls(); _shotCount = 0; ResetMatchState(true); Save(); }),
                new GlobalMenuEntry(MOD_PREFIX + "ResetCueBall", delegate { ResetCueBall(); Save(); }),
                new GlobalMenuEntry
                {
                    MenuItem = FormatLoc(MOD_PREFIX + "EightBallPool_Rules", Loc(MOD_PREFIX + _rules.NameKey)),
                    Children = BuildRulesMenu()
                },
                new GlobalMenuEntry
                {
                    MenuItem = Loc(_bounceGuide ? MOD_PREFIX + "EightBallPool_BounceGuideOn" : MOD_PREFIX + "EightBallPool_BounceGuideOff"),
                    OnClick = delegate
                    {
                        _bounceGuide = !_bounceGuide;
                        BuildGlobalMenu();
                        Save();
                    }
                },
                new GlobalMenuEntry
                {
                    MenuItem = Loc(_cheatMode ? MOD_PREFIX + "EightBallPool_CheatModeOn" : MOD_PREFIX + "EightBallPool_CheatModeOff"),
                    OnClick = delegate
                    {
                        _cheatMode = !_cheatMode;
                        BuildGlobalMenu();
                        Save();
                    }
                }
            }));
        }

        List<GlobalMenuEntry> BuildRulesMenu()
        {
            var entries = new List<GlobalMenuEntry>();
            foreach (var rules in PoolRules.AllRules)
            {
                var choice = rules;
                entries.Add(new GlobalMenuEntry(MOD_PREFIX + choice.NameKey, delegate { ChangeRules(choice); }));
            }
            return entries;
        }

        // Groups, captures and fouls mean different things under each ruleset, so a switch racks a new game.
        void ChangeRules(PoolRules rules)
        {
            if (ReferenceEquals(rules, _rules)) return;
            Action apply = delegate
            {
                _rules = rules;
                NewGame();
                BuildGlobalMenu();
                Save();
            };
            if (_gameOver || _shotCount == 0) apply();
            else _script.ConfirmNewGame(apply);
        }

        void ShowNewGameMessageBox()
        {
            if (_gameOver)
                _script.OfferNewGame(StartNewGame);
            else
                _script.ConfirmNewGame(StartNewGame);
        }

        void StartNewGame()
        {
            NewGame();
            Save();
        }

        void ReloadProgram()
        {
            Load();
            BakeLayout();
        }

        public void Update()
        {
            var frame = GetCurrentGameplayFrame();
            if (_lastPhysicsFrame <= 0L) _lastPhysicsFrame = frame;
            var elapsed = Math.Max(1L, Math.Min(MAX_PHYSICS_STEPS, frame - _lastPhysicsFrame));
            _lastPhysicsFrame = frame;

            for (long step = 0; step < elapsed; step++) StepPhysics();

            var moving = AreBallsMoving();
            if (!moving && (_wasMoving || _shotInProgress))
            {
                if (_shotInProgress) ResolveCompletedShot();
                if (_needsSaveWhenIdle)
                {
                    _needsSaveWhenIdle = false;
                    Save();
                }
            }
            _wasMoving = moving;
            if (moving) QueueSelfUpdateIfNeeded();
        }

        public List<MySprite> GetSprites()
        {
            _sprites.Clear();
            if (_viewBox != _script.GameViewBox || _tableArea != Hud.TableArea || _layoutScale != SurfaceScale ||
                _layoutFontScale != SurfaceFontScale || _playRect.Width <= 0f) BakeLayout();
            if (!DrawBoardTextures(_sprites))
            {
                DrawTable(_sprites);
                DrawAimGuide(_sprites);
                DrawBalls(_sprites);
            }
            DrawSinucaCalledRing(_sprites);
            UpdateHud();
            return _sprites;
        }

        public void Save()
        {
            try
            {
                if (_script == null || _script.Config == null || _script.ProviderConfig == null) return;

                var terminalBlock = _script.Block as IMyTerminalBlock;
                if (terminalBlock == null || terminalBlock.MarkedForClose || terminalBlock.Closed) return;

                _script.GeneralComponent.SetCustomData(CUSTOM_DATA_KEY, MyAPIGateway.Utilities.SerializeToBinary(BuildConfig()));
                ConfigManager.Sync(terminalBlock, _script.ProviderConfig);
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
            }
        }

        public void Load()
        {
            try
            {
                var config = LoadConfig();
                if (config == null || config.Positions == null || config.Velocities == null || config.Pocketed == null ||
                    config.Positions.Length != BALL_COUNT * 2 || config.Velocities.Length != BALL_COUNT * 2 ||
                    config.Pocketed.Length != BALL_COUNT) throw new Exception("Corrupted 8-ball pool table.");
                _rules = PoolRules.FromId(config.Rules);
                LoadSnookerState(config);
                InitializeBallNumbers();
                for (var i = 0; i < BALL_COUNT; i++)
                {
                    var p = i * 2;
                    _balls[i].Position = new Vector2(config.Positions[p], config.Positions[p + 1]);
                    _balls[i].Velocity = new Vector2(config.Velocities[p], config.Velocities[p + 1]);
                    _balls[i].Pocketed = config.Pocketed[i];
                    _capturedBy[i] = config.CapturedBy != null && config.CapturedBy.Length == BALL_COUNT ? config.CapturedBy[i] : 0;
                }
                LoadCaptureOrder(config.CaptureOrder);
                _cueBallInHand = config.CueBallInHand || _balls[CUE_BALL].Pocketed;
                _shotCount = Math.Max(0, config.ShotCount);
                _lastPocketedBall = config.LastPocketedBall;
                _currentPlayer = config.CurrentPlayer == PLAYER_TWO ? PLAYER_TWO : PLAYER_ONE;
                _playerOneGroup = IsValidGroup(config.PlayerOneGroup) ? config.PlayerOneGroup : GROUP_OPEN;
                _gameOver = config.GameOver;
                _winner = config.Winner == PLAYER_ONE || config.Winner == PLAYER_TWO ? config.Winner : 0;
                _cheatMode = config.CheatMode;
                _bounceGuide = config.BounceGuide;
                _lastStatusMessage = string.IsNullOrEmpty(config.LastStatusMessage) ? (_rules.IsSinuca ? string.Empty : BuildTurnStatus()) : config.LastStatusMessage;
                ReconcileCapturedBalls();
                ClearPocketShrinkAnimations();

                _lastPlayer = config.LastPlayer == PLAYER_TWO ? PLAYER_TWO : PLAYER_ONE;
                if (config.LastPlayer != PLAYER_ONE && config.LastPlayer != PLAYER_TWO)
                    _lastPlayer = _currentPlayer;

                _shotInProgress = config.ShotInProgress;
                _shotCueBallPocketed = config.ShotCueBallPocketed;
                _firstHitBall = config.FirstHitBall;
                _shotRailAfterContact = config.ShotRailAfterContact;

                if (config.ShotStartPocketed != null && config.ShotStartPocketed.Length == BALL_COUNT)
                {
                    for (var i = 0; i < BALL_COUNT; i++) _shotStartPocketed[i] = config.ShotStartPocketed[i];
                }
                else
                {
                    for (var i = 0; i < BALL_COUNT; i++) _shotStartPocketed[i] = _balls[i].Pocketed;
                }

                _shotPocketedBalls.Clear();
                if (config.ShotPocketedBalls != null)
                    foreach (var t in config.ShotPocketedBalls)
                        AddShotPocketedBall(t);

                if (!_shotInProgress)
                {
                    _shotCueBallPocketed = false;
                    _firstHitBall = -1;
                    _shotRailAfterContact = false;
                    for (var i = 0; i < BALL_COUNT; i++) _shotStartPocketed[i] = _balls[i].Pocketed;
                    _shotPocketedBalls.Clear();
                }
                _wasMoving = AreBallsMoving();
                _needsSaveWhenIdle = false;
                _lastPhysicsFrame = GetCurrentGameplayFrame();
                BuildGlobalMenu();
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
                NewGame();
                Save();
            }
        }

        public void LayoutChanged()
        {
            BuildGlobalMenu();
            BakeLayout();
        }

        EightBallPoolGameConfig LoadConfig()
        {
            var data = _script.GeneralComponent.GetCustomData(CUSTOM_DATA_KEY);
            if (data == null || data.Length == 0) throw new Exception("Missing 8-ball pool config.");
            return MyAPIGateway.Utilities.SerializeFromBinary<EightBallPoolGameConfig>(data);
        }

        EightBallPoolGameConfig BuildConfig()
        {
            var positions = new float[BALL_COUNT * 2];
            var velocities = new float[BALL_COUNT * 2];
            var pocketed = new bool[BALL_COUNT];
            for (var i = 0; i < BALL_COUNT; i++)
            {
                var p = i * 2;
                positions[p] = _balls[i].Position.X;
                positions[p + 1] = _balls[i].Position.Y;
                velocities[p] = _balls[i].Velocity.X;
                velocities[p + 1] = _balls[i].Velocity.Y;
                pocketed[i] = _balls[i].Pocketed;
            }
            var capturedBy = new int[BALL_COUNT];
            for (var i = 0; i < BALL_COUNT; i++) capturedBy[i] = _capturedBy[i];
            var captureOrder = _captureOrder.ToArray();
            var shotStartPocketed = new bool[BALL_COUNT];
            for (var i = 0; i < BALL_COUNT; i++) shotStartPocketed[i] = _shotStartPocketed[i];
            var shotPocketedBalls = _shotPocketedBalls.ToArray();
            return new EightBallPoolGameConfig
            {
                Positions = positions,
                Velocities = velocities,
                Pocketed = pocketed,
                CueBallInHand = _cueBallInHand,
                ShotCount = _shotCount,
                LastPocketedBall = _lastPocketedBall,
                CurrentPlayer = _currentPlayer,
                PlayerOneGroup = _playerOneGroup,
                GameOver = _gameOver,
                Winner = _winner,
                CapturedBy = capturedBy,
                LastStatusMessage = _lastStatusMessage,
                ShotInProgress = _shotInProgress,
                ShotCueBallPocketed = _shotCueBallPocketed,
                FirstHitBall = _firstHitBall,
                ShotRailAfterContact = _shotRailAfterContact,
                ShotStartPocketed = shotStartPocketed,
                ShotPocketedBalls = shotPocketedBalls,
                LastPlayer = _lastPlayer,
                CheatMode = _cheatMode,
                BounceGuide = _bounceGuide,
                Rules = _rules.Id,
                SnookerScores = (int[])_snookerScores.Clone(),
                SnookerOnColour = _snookerOnColour,
                SinucaPhase = (int)_sinucaPhase,
                SinucaCalled = _sinucaCalled,
                CaptureOrder = captureOrder
            };
        }

        void NewGame()
        {
            InitializeBallNumbers();
            ResetCueBall();
            RackObjectBalls();
            _cueBallInHand = false;
            _shotCount = 0;
            ResetMatchState(true);
            ClearPocketShrinkAnimations();
            _wasMoving = false;
            _needsSaveWhenIdle = false;
            _selfUpdateQueued = false;
            _lastPhysicsFrame = GetCurrentGameplayFrame();
        }

        void ResetCueBall()
        {
            _balls[CUE_BALL].Position = new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y);
            _balls[CUE_BALL].Velocity = Vector2.Zero;
            _balls[CUE_BALL].Pocketed = false;
            ClearPocketShrinkAnimation(CUE_BALL);
            ResetBallSpin(CUE_BALL);
            _cueBallInHand = false;
            MoveCueBallToNearestLegalSpot();
        }

        void RackObjectBalls()
        {
            if (_rules.IsSnooker)
            {
                RackSnooker();
                return;
            }
            int[] rackOrder = { 1, 10, 3, 12, 8, 14, 5, 2, 11, 6, 15, 7, 13, 9, 4 };
            var gap = BALL_RADIUS * 2.08f;
            var startX = RACK_APEX_X;
            var centerY = TABLE_HEIGHT * 0.5f;
            var order = 0;
            for (var row = 0; row < 5; row++)
            {
                for (var col = 0; col <= row; col++)
                {
                    var number = rackOrder[order++];
                    var x = startX + row * gap * 0.88f;
                    var y = centerY + (col - row * 0.5f) * gap;
                    _balls[number].Position = new Vector2(x, y);
                    _balls[number].Velocity = Vector2.Zero;
                    _balls[number].Pocketed = false;
                    ClearPocketShrinkAnimation(number);
                    ResetBallSpin(number);
                }
            }

            // A ball the ruleset leaves out starts in a pocket, never drawn and never counted.
            for (var i = 1; i < BALL_COUNT; i++)
                if (!_rules.HasBall(i)) _balls[i].Pocketed = true;
        }

        void BakeLayout()
        {
            _viewBox = _script.GameViewBox;
            if (_viewBox.Width <= 0f || _viewBox.Height <= 0f) return;
            _layoutScale = SurfaceScale;
            _layoutFontScale = SurfaceFontScale;
            Hud.SetScale(_layoutScale, _layoutFontScale);
            var wide = _viewBox.Width > _viewBox.Height * 1.5f;
            var sidePanelWidth = Math.Min(_viewBox.Width * 0.45f, MathHelper.Clamp(_viewBox.Width * 0.22f, 118f, 240f) * _layoutScale);
            Hud.SetLayout(wide, wide ? sidePanelWidth : 0f);

            // Until the interface has been laid out there is no slot yet; the whole view stands in for one frame.
            _tableArea = Hud.TableArea;
            var area = _tableArea.Width > 0f && _tableArea.Height > 0f ? _tableArea : _viewBox;
            var playWidth = Math.Min(area.Width / (1f + RAIL_RATIO * 2f), area.Height / (TABLE_HEIGHT + RAIL_RATIO * 2f));
            playWidth = Math.Max(1f, playWidth);
            _railThickness = playWidth * RAIL_RATIO;
            var playHeight = playWidth * TABLE_HEIGHT;
            var outerWidth = playWidth + _railThickness * 2f;
            var outerHeight = playHeight + _railThickness * 2f;
            _tableOuterRect = new RectangleF(area.Center.X - outerWidth * 0.5f, area.Center.Y - outerHeight * 0.5f, outerWidth, outerHeight);
            _playRect = new RectangleF(_tableOuterRect.X + _railThickness, _tableOuterRect.Y + _railThickness, playWidth, playHeight);
            _ballScreenRadius = BALL_RADIUS * _playRect.Width;
        }

        float SurfaceScale
        {
            get
            {
                var scale = _script.GeneralComponent.GetScale();
                return scale > 0f ? scale : 1f;
            }
        }

        float SurfaceFontScale => _panel.FontSize > 0f ? _panel.FontSize : 1f;

        public IReadOnlyList<GameRegion> Regions => NoRegions;

        public void PointerMoved(Vector2? position)
        {
            _pointer = position;
        }

        public void PointerClicked(GamePointerButton button, Vector2 position)
        {
            if (!_playRect.Contains(position))
                return;
            _script.PlaySounds(AudioHelper.HudClick);
            if (button == GamePointerButton.Primary)
                ClickTable();
            else
                PlaceCueBallCheat();
        }

        // Dragging aims without needing room on the table: pressed away from the cue ball, the shot keeps that
        // direction; pressed on it, the ball is pulled back like a slingshot and goes the other way. Either way the
        // strength is the cursor's distance from the ball, so the cursor may go forward, backward or off the table.
        public void PointerPressed(Vector2 position)
        {
            _pointer = position;
            _dragging = false;
            if (!_playRect.Contains(position) || !CanAim()) return;
            var offset = ScreenToTable(position) - _balls[CUE_BALL].Position;
            var length = offset.Length();
            _dragPullsBack = length < GetBallPhysicsRadius(CUE_BALL) * 1.5f;
            _dragDirection = _dragPullsBack ? Vector2.Zero : offset / length;
            _dragStart = position;
            _dragMoved = false;
            _dragging = true;
        }

        public void PointerDragged(Vector2 position)
        {
            _pointer = position;
            if (_dragging && Vector2.Distance(position, _dragStart) > Math.Max(4f, _ballScreenRadius * 0.5f))
                _dragMoved = true;
        }

        public bool PointerDragReleased(Vector2 position)
        {
            _pointer = position;
            if (!_dragging || !_dragMoved)
            {
                _dragging = false;
                return false;
            }
            var direction = Vector2.Zero;
            var power = 0f;
            float length;
            // Read while the drag is still active: TryGetAim only uses the pinned direction during one.
            var aimed = CanAim() && TryGetAim(out direction, out power, out length);
            _dragging = false;
            if (aimed)
            {
                _script.PlaySounds(AudioHelper.HudClick);
                ShootCueBall(direction, power);
            }
            return true;
        }

        public void PointerDragCancelled()
        {
            _dragging = false;
        }

        bool CanAim()
        {
            return !_gameOver && !AreBallsMoving() && !_cueBallInHand && !_balls[CUE_BALL].Pocketed;
        }

        Vector2 ScreenToTable(Vector2 screen)
        {
            return new Vector2((screen.X - _playRect.X) / Math.Max(1f, _playRect.Width),
                (screen.Y - _playRect.Y) / Math.Max(1f, _playRect.Height) * TABLE_HEIGHT);
        }

        // The shot the pointer currently sets up: a drag's, or else the one toward the cursor on the table.
        // length is how far the guide reaches from the cue ball.
        bool TryGetAim(out Vector2 direction, out float power, out float length)
        {
            direction = Vector2.Zero;
            power = 0f;
            length = 0f;
            var cue = _balls[CUE_BALL].Position;
            Vector2 offset;
            if (_dragging && _dragMoved && _pointer.HasValue)
            {
                offset = ScreenToTable(_pointer.Value) - cue;
                length = offset.Length();
                if (_dragPullsBack)
                {
                    if (length < GetBallPhysicsRadius(CUE_BALL) * 1.5f) return false;
                    direction = -offset / length;
                }
                else direction = _dragDirection;
            }
            else
            {
                Vector2 target;
                if (!TryGetCursorTablePoint(out target)) return false;
                offset = target - cue;
                length = offset.Length();
                if (length < GetBallPhysicsRadius(CUE_BALL) * 1.5f) return false;
                direction = offset / length;
            }
            power = MathHelper.Clamp(length / 0.46f, 0f, 1f);
            length = Math.Min(length, 0.52f);
            return true;
        }

        public PointerCursor CursorAt(Vector2 position)
        {
            if (!_playRect.Contains(position)) return PointerCursor.Arrow;
            if (AreBallsMoving()) return PointerCursor.Wait;
            if (_gameOver) return PointerCursor.Hand;
            if (_cueBallInHand || _balls[CUE_BALL].Pocketed) return PointerCursor.DragMove;

            Vector2 tablePoint;
            if (!TryGetCursorTablePoint(out tablePoint)) return PointerCursor.Hand;
            if (_rules.IsSinuca && IsSinucaCallTarget(tablePoint)) return PointerCursor.Hand;
            if ((tablePoint - _balls[CUE_BALL].Position).Length() >= GetBallPhysicsRadius(CUE_BALL) * 1.5f)
                return PointerCursor.None;

            return PointerCursor.Hand;
        }

        void ClickTable()
        {
            if (_gameOver)
            {
                ShowNewGameMessageBox();
                return;
            }
            if (AreBallsMoving()) return;
            Vector2 tablePoint;
            if (!TryGetCursorTablePoint(out tablePoint)) return;
            if (_cueBallInHand || _balls[CUE_BALL].Pocketed)
            {
                if (PlaceCueBall(tablePoint)) Save();
                return;
            }
            if (_rules.IsSinuca && TryCallSinucaBall(tablePoint)) return;
            Vector2 direction;
            float power;
            float length;
            if (TryGetAim(out direction, out power, out length)) ShootCueBall(direction, power);
        }

        void PlaceCueBallCheat()
        {
            if (_gameOver || AreBallsMoving()) return;
            if (!_cheatMode)
            {
                _script.PlaySounds(AudioHelper.HudUnable);
                return;
            }
            Vector2 tablePoint;
            if (!TryGetCursorTablePoint(out tablePoint)) return;
            if (PlaceCueBall(tablePoint)) Save();
        }

        bool TryGetCursorTablePoint(out Vector2 tablePoint)
        {
            tablePoint = Vector2.Zero;
            if (!_pointer.HasValue || !_playRect.Contains(_pointer.Value)) return false;
            var cursor = _pointer.Value;
            var x = (cursor.X - _playRect.X) / Math.Max(1f, _playRect.Width);
            var y = (cursor.Y - _playRect.Y) / Math.Max(1f, _playRect.Height) * TABLE_HEIGHT;
            tablePoint = new Vector2(MathHelper.Clamp(x, BALL_RADIUS, 1f - BALL_RADIUS),
                MathHelper.Clamp(y, BALL_RADIUS, TABLE_HEIGHT - BALL_RADIUS));
            return true;
        }

        void ShootCueBall(Vector2 direction, float power)
        {
            if (_gameOver || _balls[CUE_BALL].Pocketed) return;
            if (_rules.IsSinuca && !BeginSinucaShot())
            {
                _script.PlaySounds(AudioHelper.HudUnable);
                return;
            }
            power = MathHelper.Clamp(power, 0.18f, 1f);
            BeginShotTracking();
            _balls[CUE_BALL].Velocity = direction * (MAX_SHOT_SPEED * power);
            _shotCount++;
            _lastPocketedBall = -1;
            _needsSaveWhenIdle = true;
            _wasMoving = true;
            Save();
            QueueSelfUpdateIfNeeded();
        }

        bool PlaceCueBall(Vector2 tablePoint)
        {
            var respawnRestricted = IsCueBallRespawning() && !_rules.BallInHandAnywhere;
            if (respawnRestricted && !IsInCueRespawnZone(tablePoint))
            {
                _script.PlaySounds(AudioHelper.HudUnable);
                return false;
            }

            var legalPosition = FindNearestLegalCuePosition(tablePoint, respawnRestricted);
            if (respawnRestricted && !IsInCueRespawnZone(legalPosition))
            {
                _script.PlaySounds(AudioHelper.HudUnable);
                return false;
            }

            var wasInHand = IsCueBallRespawning();
            _balls[CUE_BALL].Position = legalPosition;
            _balls[CUE_BALL].Velocity = Vector2.Zero;
            _balls[CUE_BALL].Pocketed = false;
            _cueBallInHand = false;
            if (wasInHand && _rules.BallInHandAnywhere) _lastStatusMessage = BuildTurnStatus();
            return true;
        }

        void MoveCueBallToNearestLegalSpot()
        {
            _balls[CUE_BALL].Position = FindNearestLegalCuePosition(_balls[CUE_BALL].Position, false);
        }

        Vector2 FindNearestLegalCuePosition(Vector2 desired, bool restrictToRespawnZone)
        {
            var cueRadius = GetBallPhysicsRadius(CUE_BALL);
            desired = ClampToTable(desired, cueRadius);
            if (IsCuePositionLegal(desired, restrictToRespawnZone)) return desired;
            var step = cueRadius * 2.15f;
            for (var ring = 1; ring < 10; ring++)
            {
                var samples = ring * 12;
                for (var i = 0; i < samples; i++)
                {
                    var a = Math.PI * 2.0 * i / samples;
                    var candidate = desired + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * step * ring;
                    candidate = ClampToTable(candidate, cueRadius);
                    if (IsCuePositionLegal(candidate, restrictToRespawnZone)) return candidate;
                }
            }
            return restrictToRespawnZone ? new Vector2(CUE_SPAWN_X - CUE_RESPAWN_RADIUS * 0.5f, CUE_SPAWN_Y) : new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y);
        }

        bool IsCuePositionLegal(Vector2 position, bool restrictToRespawnZone)
        {
            if (restrictToRespawnZone && !IsInCueRespawnZone(position)) return false;

            var cueRadius = GetBallPhysicsRadius(CUE_BALL);
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (_balls[i].Pocketed) continue;
                var minDistance = cueRadius + GetBallPhysicsRadius(i);
                if (Vector2.DistanceSquared(position, _balls[i].Position) < minDistance * minDistance * 1.08f) return false;
            }
            foreach (var t in _pockets)
            {
                var forbiddenRadius = Math.Max(POCKET_RADIUS * 0.85f, cueRadius * 0.85f);
                if (Vector2.DistanceSquared(position, t) < forbiddenRadius * forbiddenRadius) return false;
            }
            return true;
        }

        bool IsCueBallRespawning()
        {
            return _cueBallInHand || _balls[CUE_BALL].Pocketed;
        }

        float GetBallPhysicsRadius(int ballNumber)
        {
            return ballNumber == CUE_BALL ? CUE_BALL_RADIUS : BALL_RADIUS;
        }

        bool IsInCueRespawnZone(Vector2 position)
        {
            if (position.X > CUE_SPAWN_X + 0.0001f) return false;
            var spawn = new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y);
            return Vector2.DistanceSquared(position, spawn) <= CUE_RESPAWN_RADIUS * CUE_RESPAWN_RADIUS;
        }

        Vector2 ClampToTable(Vector2 position, float ballRadius)
        {
            return new Vector2(MathHelper.Clamp(position.X, ballRadius, 1f - ballRadius),
                MathHelper.Clamp(position.Y, ballRadius, TABLE_HEIGHT - ballRadius));
        }

        Vector2 ClampToTableOrPocketFunnel(Vector2 position, int ballNumber)
        {
            var ballRadius = GetBallPhysicsRadius(ballNumber);
            if (IsInsideRegularTableBounds(position) || IsInsideAnyPocketOpening(position, ballRadius))
                return position;

            Vector2 clampedToFunnel;
            if (TryClampToPocketFunnel(position, ballRadius, out clampedToFunnel))
                return clampedToFunnel;

            return ClampToTable(position, ballRadius);
        }

        bool IsInsideRegularTableBounds(Vector2 position)
        {
            return position.X >= 0f && position.X <= 1f &&
                   position.Y >= 0f && position.Y <= TABLE_HEIGHT;
        }

        bool TryClampToPocketFunnel(Vector2 position, float ballRadius, out Vector2 clamped)
        {
            clamped = position;
            var found = false;
            var bestOutside = float.MaxValue;

            for (var i = 0; i < _pockets.Length; i++)
            {
                var narrowCenter = GetPhysicsPocketCenter(i);
                var insideDirection = GetPocketInsideDirection(i);
                var perpendicular = new Vector2(-insideDirection.Y, insideDirection.X);
                var delta = position - narrowCenter;
                var along = Vector2.Dot(delta, insideDirection);
                var edgeAlong = GetPocketFunnelEdgeAlong(i);
                if (edgeAlong <= 0.0001f || along < 0f || along > edgeAlong) continue;

                var slope = GetPocketFunnelOpeningSlope();
                var wallHalf = POCKET_RADIUS + slope * along;
                var centerHalf = Math.Max(0f, wallHalf - ballRadius);
                var lateral = Vector2.Dot(delta, perpendicular);
                var outsideAmount = Math.Abs(lateral) - centerHalf;
                if (outsideAmount < 0f || outsideAmount > ballRadius * 2.25f) continue;

                var side = lateral >= 0f ? 1f : -1f;
                var candidate = narrowCenter + insideDirection * along + perpendicular * (side * centerHalf);
                if (outsideAmount < bestOutside)
                {
                    bestOutside = outsideAmount;
                    clamped = candidate;
                    found = true;
                }
            }

            return found;
        }

        void StepPhysics()
        {
            var movingBalls = ArePhysicalBallsMoving();
            var pocketAnimations = ArePocketShrinkAnimationsRunning();
            if (!movingBalls && !pocketAnimations) return;

            if (pocketAnimations)
                UpdatePocketShrinkAnimations();

            if (!movingBalls) return;

            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (_balls[i].Pocketed) continue;

                // A hard shot travels about a ball radius per frame, enough to cross a pocket jaw (a third of that)
                // between checks, so the move is split into steps no longer than a quarter radius.
                var substeps = Math.Max(1, Math.Min(MAX_SUBSTEPS,
                    (int)Math.Ceiling(_balls[i].Velocity.Length() / (GetBallPhysicsRadius(i) * 0.25f))));
                for (var step = 0; step < substeps && !_balls[i].Pocketed; step++)
                {
                    // The pull toward a pocket's centre is tuned per frame, so only the last step applies it.
                    var steer = step == substeps - 1;
                    _balls[i].Position += _balls[i].Velocity / substeps;
                    var centerInsidePocketHole = ApplyPocketCapture(i, steer);
                    if (_balls[i].Pocketed || centerInsidePocketHole) continue;
                    ApplyRailBounce(i);
                    ApplyPocketCapture(i, steer);
                }
                if (_balls[i].Pocketed) continue;

                _balls[i].Velocity *= FRICTION;
                if (_balls[i].Velocity.LengthSquared() < MIN_SPEED * MIN_SPEED) _balls[i].Velocity = Vector2.Zero;
            }
            for (var pass = 0; pass < 3; pass++) ResolveBallCollisions();
        }

        void ApplyRailBounce(int index)
        {
            var ball = _balls[index];
            if (ball.Pocketed) return;

            var position = ball.Position;
            var velocity = ball.Velocity;
            var ballRadius = GetBallPhysicsRadius(index);
            var bounced = false;

            for (var pass = 0; pass < 2; pass++)
            {
                ApplyStraightRailWallBounces(ref position, ref velocity, ref bounced, ballRadius);
                ApplyPocketFunnelWallBounces(ref position, ref velocity, ref bounced, ballRadius);
                ApplyPocketTransitionZoneBounces(ref position, ref velocity, ref bounced, ballRadius);
            }

            if (bounced)
            {
                if (_shotInProgress && _firstHitBall > 0) _shotRailAfterContact = true;
                _balls[index].Position = position;
                _balls[index].Velocity = velocity;
                _needsSaveWhenIdle = true;
            }
        }

        void ApplyStraightRailWallBounces(ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius)
        {
            Vector2 a;
            Vector2 b;

            AddHorizontalWallFromPocketSpans(0, 1, 0f, ref position, ref velocity, ref bounced, ballRadius, new Vector2(0f, 1f));
            AddHorizontalWallFromPocketSpans(1, 2, 0f, ref position, ref velocity, ref bounced, ballRadius, new Vector2(0f, 1f));

            AddHorizontalWallFromPocketSpans(3, 4, TABLE_HEIGHT, ref position, ref velocity, ref bounced, ballRadius, new Vector2(0f, -1f));
            AddHorizontalWallFromPocketSpans(4, 5, TABLE_HEIGHT, ref position, ref velocity, ref bounced, ballRadius, new Vector2(0f, -1f));

            GetPocketMouthEndpoints(0, out a, out b);
            var leftTopEnd = Math.Max(a.Y, b.Y);
            GetPocketMouthEndpoints(3, out a, out b);
            var leftBottomStart = Math.Min(a.Y, b.Y);
            ApplyWallSegmentBounce(new Vector2(0f, leftTopEnd), new Vector2(0f, leftBottomStart), new Vector2(1f, 0f),
                ref position, ref velocity, ref bounced, ballRadius, 0.92f, 1f);

            GetPocketMouthEndpoints(2, out a, out b);
            var rightTopEnd = Math.Max(a.Y, b.Y);
            GetPocketMouthEndpoints(5, out a, out b);
            var rightBottomStart = Math.Min(a.Y, b.Y);
            ApplyWallSegmentBounce(new Vector2(1f, rightTopEnd), new Vector2(1f, rightBottomStart), new Vector2(-1f, 0f),
                ref position, ref velocity, ref bounced, ballRadius, 0.92f, 1f);
        }

        void AddHorizontalWallFromPocketSpans(int leftPocketIndex, int rightPocketIndex, float y,
            ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius, Vector2 inwardNormal)
        {
            Vector2 a;
            Vector2 b;
            GetPocketMouthEndpoints(leftPocketIndex, out a, out b);
            var startX = Math.Max(a.X, b.X);
            GetPocketMouthEndpoints(rightPocketIndex, out a, out b);
            var endX = Math.Min(a.X, b.X);

            ApplyWallSegmentBounce(new Vector2(startX, y), new Vector2(endX, y), inwardNormal,
                ref position, ref velocity, ref bounced, ballRadius, 0.92f, 1f);
        }

        void ApplyPocketFunnelWallBounces(ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius)
        {
            for (var i = 0; i < _pockets.Length; i++)
            {
                if (!IsOnPocketSideOfMouth(position, i, ballRadius * 0.03f))
                    continue;

                Vector2 narrowLeft;
                Vector2 narrowRight;
                Vector2 mouthLeft;
                Vector2 mouthRight;
                Vector2 centerAtMiddle;
                GetPocketFunnelWallGeometry(i, out narrowLeft, out narrowRight, out mouthLeft, out mouthRight, out centerAtMiddle);

                var leftNormal = BuildInwardNormal(narrowLeft, mouthLeft, centerAtMiddle);
                var rightNormal = BuildInwardNormal(narrowRight, mouthRight, centerAtMiddle);

                ApplyWallSegmentBounce(narrowLeft, mouthLeft, leftNormal,
                    ref position, ref velocity, ref bounced, ballRadius, 0.92f, 0.965f);
                ApplyWallSegmentBounce(narrowRight, mouthRight, rightNormal,
                    ref position, ref velocity, ref bounced, ballRadius, 0.92f, 0.965f);
            }
        }

        void ApplyPocketTransitionZoneBounces(ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius)
        {
            var transitionRadius = POCKET_TRANSITION_ZONE_RADIUS;

            // Checked from both sides: the straight rails stop where these rounded jaws begin, so from the table side
            // nothing else catches a ball that clips one.
            for (var i = 0; i < _pockets.Length; i++)
            {
                Vector2 transitionLeft;
                Vector2 transitionRight;
                GetPocketTransitionZoneCenters(i, out transitionLeft, out transitionRight);

                ApplyCircleWallBounce(transitionLeft, transitionRadius,
                    ref position, ref velocity, ref bounced, ballRadius, 0.92f, 0.965f);
                ApplyCircleWallBounce(transitionRight, transitionRadius,
                    ref position, ref velocity, ref bounced, ballRadius, 0.92f, 0.965f);
            }
        }

        bool IsOnPocketSideOfMouth(Vector2 position, int pocketIndex, float margin)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var insideDirection = GetPocketInsideDirection(pocketIndex);
            var along = Vector2.Dot(position - narrowCenter, insideDirection);
            var edgeAlong = GetPocketFunnelEdgeAlong(pocketIndex);
            return edgeAlong > 0.0001f && along <= edgeAlong + margin;
        }

        void ApplyWallSegmentBounce(Vector2 start, Vector2 end, Vector2 inwardNormal,
            ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius, float restitution, float damping)
        {
            var segment = end - start;
            var segmentLengthSquared = segment.LengthSquared();
            if (segmentLengthSquared <= 0.0000001f) return;

            if (inwardNormal.LengthSquared() <= 0.000001f) return;
            inwardNormal.Normalize();

            var t = Vector2.Dot(position - start, segment) / segmentLengthSquared;
            if (t < 0f || t > 1f) return;
            var closest = start + segment * t;

            var signedDistance = Vector2.Dot(position - closest, inwardNormal);
            if (signedDistance >= ballRadius) return;

            var penetration = ballRadius - signedDistance + 0.0001f;
            position += inwardNormal * penetration;

            var inwardSpeed = Vector2.Dot(velocity, inwardNormal);
            if (inwardSpeed < 0f)
            {
                velocity -= inwardNormal * (inwardSpeed * (1f + restitution));
                velocity *= damping;
            }

            bounced = true;
        }

        void ApplyCircleWallBounce(Vector2 center, float wallRadius,
            ref Vector2 position, ref Vector2 velocity, ref bool bounced, float ballRadius, float restitution, float damping)
        {
            var minDistance = wallRadius + ballRadius;
            var delta = position - center;
            var distanceSquared = delta.LengthSquared();
            if (distanceSquared >= minDistance * minDistance) return;

            Vector2 normal;
            var distance = (float)Math.Sqrt(Math.Max(0f, distanceSquared));
            if (distance > 0.00001f) normal = delta / distance;
            else normal = Vector2.UnitX;

            position = center + normal * (minDistance + 0.0001f);

            var outwardSpeed = Vector2.Dot(velocity, normal);
            if (outwardSpeed < 0f)
            {
                velocity -= normal * (outwardSpeed * (1f + restitution));
                velocity *= damping;
            }

            bounced = true;
        }

        void GetPocketMouthEndpoints(int pocketIndex, out Vector2 mouthLeft, out Vector2 mouthRight)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var mouthCenter = GetPocketFunnelMouthCenter(pocketIndex);
            var direction = mouthCenter - narrowCenter;
            if (direction.LengthSquared() <= 0.000001f)
                direction = GetPocketInsideDirection(pocketIndex);
            else
                direction.Normalize();

            var perpendicular = new Vector2(-direction.Y, direction.X);
            var mouthHalf = GetPocketFunnelMouthHalfWidth(pocketIndex);
            mouthLeft = mouthCenter + perpendicular * mouthHalf;
            mouthRight = mouthCenter - perpendicular * mouthHalf;
        }

        void GetPocketTransitionZoneCenters(int pocketIndex, out Vector2 transitionLeft, out Vector2 transitionRight)
        {
            Vector2 mouthLeft;
            Vector2 mouthRight;
            GetPocketMouthEndpoints(pocketIndex, out mouthLeft, out mouthRight);

            var transitionRadius = POCKET_TRANSITION_ZONE_RADIUS;
            transitionLeft = mouthLeft + GetPocketTransitionOutwardNormal(pocketIndex, mouthLeft) * transitionRadius;
            transitionRight = mouthRight + GetPocketTransitionOutwardNormal(pocketIndex, mouthRight) * transitionRadius;
        }

        Vector2 GetPocketTransitionOutwardNormal(int pocketIndex, Vector2 mouthEndpoint)
        {
            const float edgeEpsilon = 0.00075f;

            if (mouthEndpoint.Y <= edgeEpsilon) return new Vector2(0f, -1f);
            if (mouthEndpoint.Y >= TABLE_HEIGHT - edgeEpsilon) return new Vector2(0f, 1f);
            if (mouthEndpoint.X <= edgeEpsilon) return new Vector2(-1f, 0f);
            if (mouthEndpoint.X >= 1f - edgeEpsilon) return new Vector2(1f, 0f);

            var fallback = -GetPocketInsideDirection(pocketIndex);
            if (fallback.LengthSquared() <= 0.000001f) return Vector2.Zero;
            fallback.Normalize();
            return fallback;
        }

        void GetPocketFunnelWallGeometry(int pocketIndex, out Vector2 narrowLeft, out Vector2 narrowRight,
            out Vector2 mouthLeft, out Vector2 mouthRight, out Vector2 centerAtMiddle)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var mouthCenter = GetPocketFunnelMouthCenter(pocketIndex);
            var direction = mouthCenter - narrowCenter;
            if (direction.LengthSquared() <= 0.000001f)
                direction = GetPocketInsideDirection(pocketIndex);
            else
                direction.Normalize();

            var perpendicular = new Vector2(-direction.Y, direction.X);
            var narrowHalf = POCKET_RADIUS;
            var mouthHalf = GetPocketFunnelMouthHalfWidth(pocketIndex);

            narrowLeft = narrowCenter + perpendicular * narrowHalf;
            narrowRight = narrowCenter - perpendicular * narrowHalf;

            var nominalMouthLeft = mouthCenter + perpendicular * mouthHalf;
            var nominalMouthRight = mouthCenter - perpendicular * mouthHalf;

            Vector2 transitionLeft;
            Vector2 transitionRight;
            GetPocketTransitionZoneCenters(pocketIndex, out transitionLeft, out transitionRight);

            var transitionRadius = POCKET_TRANSITION_ZONE_RADIUS;
            mouthLeft = MoveWallEndToCircleTangent(narrowLeft, nominalMouthLeft, transitionLeft, transitionRadius);
            mouthRight = MoveWallEndToCircleTangent(narrowRight, nominalMouthRight, transitionRight, transitionRadius);

            centerAtMiddle = Vector2.Lerp(narrowCenter, mouthCenter, 0.5f);
        }

        Vector2 MoveWallEndToCircleTangent(Vector2 start, Vector2 nominalEnd, Vector2 circleCenter, float circleRadius)
        {
            var segment = nominalEnd - start;
            var a = segment.LengthSquared();
            if (a <= 0.0000001f || circleRadius <= 0.00001f) return nominalEnd;

            var fromCenter = start - circleCenter;
            var c = fromCenter.LengthSquared() - circleRadius * circleRadius;
            if (c <= 0f)
                return start;

            var b = 2f * Vector2.Dot(fromCenter, segment);
            var discriminant = b * b - 4f * a * c;
            if (discriminant < 0f) return nominalEnd;

            var sqrt = (float)Math.Sqrt(discriminant);
            var inv = 1f / (2f * a);
            var t1 = (-b - sqrt) * inv;
            var t2 = (-b + sqrt) * inv;
            var best = 2f;

            if (t1 > 0.0001f && t1 < 0.9999f) best = t1;
            if (t2 > 0.0001f && t2 < 0.9999f && t2 < best) best = t2;

            if (best <= 1f) return start + segment * best;
            return nominalEnd;
        }

        Vector2 BuildInwardNormal(Vector2 wallStart, Vector2 wallEnd, Vector2 insidePoint)
        {
            var wall = wallEnd - wallStart;
            if (wall.LengthSquared() <= 0.000001f) return Vector2.UnitX;

            var normal = new Vector2(-wall.Y, wall.X);
            var wallMid = (wallStart + wallEnd) * 0.5f;
            if (Vector2.Dot(insidePoint - wallMid, normal) < 0f)
                normal = -normal;

            normal.Normalize();
            return normal;
        }
        
        bool ApplyPocketCapture(int index, bool steer)
        {
            var ballRadius = GetBallPhysicsRadius(index);

            for (var i = 0; i < _pockets.Length; i++)
            {
                var pocketCenter = GetPhysicsPocketCenter(i);
                var toCenter = pocketCenter - _balls[index].Position;
                var distanceSquared = toCenter.LengthSquared();
                var pocketRadius = POCKET_RADIUS;
                if (distanceSquared > pocketRadius * pocketRadius)
                    continue;

                var distance = (float)Math.Sqrt(Math.Max(0f, distanceSquared));
                if (distance + ballRadius <= pocketRadius)
                {
                    PocketBallWithShrinkAnimation(index, pocketCenter);
                    return true;
                }

                if (steer) ApplyPocketCenterBias(index, toCenter, distance, pocketRadius);
                return true;
            }

            return false;
        }

        void ApplyPocketCenterBias(int index, Vector2 toCenter, float distance, float pocketRadius)
        {
            if (distance <= 0.000001f) return;

            var direction = toCenter / distance;
            var velocity = _balls[index].Velocity;
            var speed = velocity.Length();
            var normalizedDepth = 1f - MathHelper.Clamp(distance / Math.Max(0.0001f, pocketRadius), 0f, 1f);
            var targetSpeed = Math.Max(speed, POCKET_ATTRACTION_MIN_SPEED + POCKET_ATTRACTION_EXTRA_PULL * normalizedDepth);
            var targetVelocity = direction * targetSpeed;
            var bias = MathHelper.Clamp(POCKET_ATTRACTION_BIAS + normalizedDepth * 0.28f, 0f, 0.72f);

            velocity = Vector2.Lerp(velocity, targetVelocity, bias);

            // Ensure there is always a small inward component once the center is in
            // the hole. This prevents a slow ball from stopping on the lip.
            var inwardSpeed = Vector2.Dot(velocity, direction);
            var minimumInwardSpeed = Math.Max(MIN_SPEED * 8f, POCKET_ATTRACTION_MIN_SPEED * 0.45f);
            if (inwardSpeed < minimumInwardSpeed)
                velocity += direction * (minimumInwardSpeed - inwardSpeed);

            _balls[index].Velocity = velocity;
            _needsSaveWhenIdle = true;
        }

        void PocketBallWithShrinkAnimation(int index, Vector2 pocketCenter)
        {
            _balls[index].Pocketed = true;
            _balls[index].Velocity = Vector2.Zero;
            _balls[index].Position = pocketCenter;
            _pocketShrinkPositions[index] = pocketCenter;
            _pocketShrinkScales[index] = 1f;
            _needsSaveWhenIdle = true;

            if (_shotInProgress)
            {
                if (index == CUE_BALL) _shotCueBallPocketed = true;
                AddShotPocketedBall(index);
            }

            if (index == CUE_BALL) _cueBallInHand = true;
            else _lastPocketedBall = index;
        }

        void UpdatePocketShrinkAnimations()
        {
            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (_pocketShrinkScales[i] <= 0f) continue;
                _pocketShrinkScales[i] = Math.Max(0f, _pocketShrinkScales[i] - POCKET_SHRINK_STEP);
            }
        }

        bool ArePocketShrinkAnimationsRunning()
        {
            for (var i = 0; i < BALL_COUNT; i++)
                if (_pocketShrinkScales[i] > 0f) return true;
            return false;
        }

        void ClearPocketShrinkAnimation(int index)
        {
            if (index < 0 || index >= BALL_COUNT) return;
            _pocketShrinkScales[index] = 0f;
            _pocketShrinkPositions[index] = Vector2.Zero;
        }

        void ClearPocketShrinkAnimations()
        {
            for (var i = 0; i < BALL_COUNT; i++)
                ClearPocketShrinkAnimation(i);
        }

        bool IsInsideAnyPocketOpening(Vector2 position, float ballRadius)
        {
            for (var i = 0; i < _pockets.Length; i++)
            {
                if (IsInsidePocketHole(position, i) || IsInsidePocketFunnelWithMargin(position, i, ballRadius * 0.02f)) return true;
            }
            return false;
        }

        bool IsInsidePocketHole(Vector2 position, int pocketIndex)
        {
            var pocketCenter = GetPhysicsPocketCenter(pocketIndex);
            var radius = POCKET_RADIUS;
            return Vector2.DistanceSquared(position, pocketCenter) <= radius * radius;
        }

        bool IsInsidePocketFunnelWithMargin(Vector2 position, int pocketIndex, float margin)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var insideDirection = GetPocketInsideDirection(pocketIndex);
            var delta = position - narrowCenter;
            var along = Vector2.Dot(delta, insideDirection);
            var edgeAlong = GetPocketFunnelEdgeAlong(pocketIndex);
            if (edgeAlong <= 0.0001f || along < -margin || along > edgeAlong + margin) return false;

            var clampedAlong = MathHelper.Clamp(along, 0f, edgeAlong);
            var allowedHalf = POCKET_RADIUS + GetPocketFunnelOpeningSlope() * clampedAlong + margin;
            var lateral = Math.Abs(delta.X * insideDirection.Y - delta.Y * insideDirection.X);
            return lateral <= allowedHalf;
        }

        Vector2 GetPhysicsPocketCenter(int pocketIndex)
        {
            var insideDirection = GetPocketInsideDirection(pocketIndex);
            return _pockets[pocketIndex] - insideDirection * POCKET_FUNNEL_DEPTH;
        }

        float GetPocketFunnelOpeningSlope()
        {
            return (float)Math.Tan(MathHelper.ToRadians(MathHelper.Clamp(POCKET_FUNNEL_OPENING_ANGLE_DEGREES, 0f, 35f)));
        }

        float GetPocketFunnelBaseAlong(int pocketIndex)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var insideDirection = GetPocketInsideDirection(pocketIndex);
            return Math.Max(0.0001f, Vector2.Dot(_pockets[pocketIndex] - narrowCenter, insideDirection));
        }

        float GetPocketFunnelMouthHalfWidth(int pocketIndex)
        {
            var baseAlong = GetPocketFunnelBaseAlong(pocketIndex);
            var slope = GetPocketFunnelOpeningSlope();

            if (IsCornerPocket(pocketIndex))
            {
                return Math.Max(POCKET_RADIUS, (POCKET_RADIUS + slope * baseAlong) / Math.Max(0.0001f, 1f - slope));
            }

            return Math.Max(POCKET_RADIUS, POCKET_RADIUS + slope * baseAlong);
        }

        Vector2 GetPocketFunnelMouthCenter(int pocketIndex)
        {
            var pocket = _pockets[pocketIndex];
            if (!IsCornerPocket(pocketIndex))
                return pocket;

            var insideDirection = GetPocketInsideDirection(pocketIndex);
            return pocket + insideDirection * GetPocketFunnelMouthHalfWidth(pocketIndex);
        }

        float GetPocketFunnelEdgeAlong(int pocketIndex)
        {
            var narrowCenter = GetPhysicsPocketCenter(pocketIndex);
            var insideDirection = GetPocketInsideDirection(pocketIndex);
            var mouthCenter = GetPocketFunnelMouthCenter(pocketIndex);
            return Vector2.Dot(mouthCenter - narrowCenter, insideDirection);
        }

        Vector2 GetPocketInsideDirection(int pocketIndex)
        {
            var pocket = _pockets[pocketIndex];
            var left = pocket.X <= 0.001f;
            var right = pocket.X >= 1f - 0.001f;
            var top = pocket.Y <= 0.001f;
            var bottom = pocket.Y >= TABLE_HEIGHT - 0.001f;

            Vector2 direction;
            if ((left || right) && (top || bottom))
                direction = new Vector2(left ? 1f : -1f, top ? 1f : -1f);
            else if (top || bottom)
                direction = new Vector2(0f, top ? 1f : -1f);
            else
                direction = new Vector2(left ? 1f : -1f, 0f);

            direction.Normalize();
            return direction;
        }

        static bool IsCornerPocket(int pocketIndex)
        {
            return pocketIndex == 0 || pocketIndex == 2 || pocketIndex == 3 || pocketIndex == 5;
        }

        void ResolveBallCollisions()
        {
            for (var a = 0; a < BALL_COUNT - 1; a++)
            {
                if (_balls[a].Pocketed) continue;
                for (var b = a + 1; b < BALL_COUNT; b++)
                {
                    if (_balls[b].Pocketed) continue;
                    var radiusA = GetBallPhysicsRadius(a);
                    var radiusB = GetBallPhysicsRadius(b);
                    var minDistance = radiusA + radiusB;
                    var minDistanceSquared = minDistance * minDistance;
                    var delta = _balls[b].Position - _balls[a].Position;
                    var distSquared = delta.LengthSquared();
                    if (distSquared <= 0f || distSquared >= minDistanceSquared) continue;
                    if (_shotInProgress && _firstHitBall <= 0)
                    {
                        if (a == CUE_BALL && b != CUE_BALL) _firstHitBall = b;
                        else if (b == CUE_BALL && a != CUE_BALL) _firstHitBall = a;
                    }
                    var distance = (float)Math.Sqrt(distSquared);
                    var normal = distance > 0f ? delta / distance : Vector2.UnitX;
                    var overlap = minDistance - distance;
                    var correction = normal * (overlap * 0.5f + 0.0001f);
                    _balls[a].Position -= correction;
                    _balls[b].Position += correction;
                    _balls[a].Position = ClampToTableOrPocketFunnel(_balls[a].Position, a);
                    _balls[b].Position = ClampToTableOrPocketFunnel(_balls[b].Position, b);
                    var relativeSpeed = Vector2.Dot(_balls[a].Velocity - _balls[b].Velocity, normal);
                    if (relativeSpeed <= 0f) continue;
                    var impulse = normal * relativeSpeed;
                    _balls[a].Velocity -= impulse;
                    _balls[b].Velocity += impulse;
                    _balls[a].Velocity *= 0.985f;
                    _balls[b].Velocity *= 0.985f;
                    _needsSaveWhenIdle = true;
                }
            }
        }

        void ResetMatchState(bool clearCapturedBalls)
        {
            if (clearCapturedBalls)
            {
                for (var i = 0; i < _capturedBy.Length; i++) _capturedBy[i] = 0;
                _captureOrder.Clear();
            }

            _lastPocketedBall = -1;
            _currentPlayer = PLAYER_ONE;
            _playerOneGroup = GROUP_OPEN;
            _winner = 0;
            _gameOver = false;
            _shotInProgress = false;
            _shotCueBallPocketed = false;
            _firstHitBall = -1;
            _shotRailAfterContact = false;
            _lastPlayer = PLAYER_ONE;
            for (var i = 0; i < BALL_COUNT; i++) _shotStartPocketed[i] = _balls[i].Pocketed;
            _shotPocketedBalls.Clear();
            ResetSnookerState();
            _lastStatusMessage = _rules.IsSinuca ? string.Empty : FormatLoc(MOD_PREFIX + "EightBallPool_PlayerBreak", PLAYER_ONE);
        }

        void LoadCaptureOrder(int[] savedOrder)
        {
            _captureOrder.Clear();
            if (savedOrder != null)
            {
                foreach (var ball in savedOrder)
                {
                    if (ball > 0 && ball < BALL_COUNT && CanCapture(ball) && _capturedBy[ball] != 0 && !_captureOrder.Contains(ball))
                        _captureOrder.Add(ball);
                }
            }

            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (!CanCapture(i)) continue;
                if (_capturedBy[i] != 0 && !_captureOrder.Contains(i))
                    _captureOrder.Add(i);
            }
        }

        void RegisterCapturedBall(int ball, int player)
        {
            if (ball <= 0 || ball >= BALL_COUNT || !CanCapture(ball)) return;
            if (player != PLAYER_ONE && player != PLAYER_TWO) return;
            _capturedBy[ball] = player;
            if (!_captureOrder.Contains(ball)) _captureOrder.Add(ball);
        }

        // A final 8 ends the game instead of joining anyone's balls; a ball the ruleset leaves out is nobody's.
        bool CanCapture(int ball)
        {
            return _rules.HasBall(ball) && !IsFinalBall(ball);
        }

        void ReconcileCapturedBalls()
        {
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (!CanCapture(i)) continue;

                if (!_balls[i].Pocketed)
                {
                    _capturedBy[i] = 0;
                    _captureOrder.Remove(i);
                    continue;
                }

                if (_capturedBy[i] == PLAYER_ONE || _capturedBy[i] == PLAYER_TWO) continue;

                if (_playerOneGroup == GROUP_OPEN) continue;

                if (GetBallGroup(i) == GetPlayerGroup(PLAYER_ONE)) RegisterCapturedBall(i, PLAYER_ONE);
                else if (GetBallGroup(i) == GetPlayerGroup(PLAYER_TWO)) RegisterCapturedBall(i, PLAYER_TWO);
            }
        }

        void BeginShotTracking()
        {
            _shotInProgress = true;
            _shotCueBallPocketed = false;
            _firstHitBall = -1;
            _shotRailAfterContact = false;
            _lastPlayer = _currentPlayer;
            _shotPocketedBalls.Clear();
            for (var i = 0; i < BALL_COUNT; i++) _shotStartPocketed[i] = _balls[i].Pocketed;
        }

        void AddShotPocketedBall(int ball)
        {
            if (ball < 0 || ball >= BALL_COUNT) return;
            if (!_shotPocketedBalls.Contains(ball)) _shotPocketedBalls.Add(ball);
        }

        void CollectPocketedBallsSinceShotStart()
        {
            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (!_shotStartPocketed[i] && _balls[i].Pocketed)
                    AddShotPocketedBall(i);
            }

            if (!_shotStartPocketed[CUE_BALL] && _balls[CUE_BALL].Pocketed)
                _shotCueBallPocketed = true;
        }

        void ResolveCompletedShot()
        {
            var shooter = _lastPlayer == PLAYER_TWO ? PLAYER_TWO : PLAYER_ONE;
            var opponent = OtherPlayer(shooter);
            var foul = false;
            var capturedOwnBall = false;
            var capturedEightBall = false;
            string foulReason;

            CollectPocketedBallsSinceShotStart();
            _shotInProgress = false;

            if (_rules.IsSnooker)
            {
                ResolveSnookerShot(shooter, opponent);
                return;
            }

            if (_shotCueBallPocketed || _balls[CUE_BALL].Pocketed)
            {
                foul = true;
                foulReason = Loc(MOD_PREFIX + "EightBallPool_Scratch");
            }
            else foulReason = null;

            string firstHitReason;
            if (IsIllegalFirstHit(shooter, out firstHitReason))
            {
                foul = true;
                if (string.IsNullOrEmpty(foulReason)) foulReason = firstHitReason;
            }

            if (!foul && _rules.RailAfterContact && !_shotRailAfterContact && !PocketedObjectBallThisShot())
            {
                foul = true;
                foulReason = Loc(MOD_PREFIX + "EightBallPool_NoRailAfterContact");
            }

            if (!_rules.UsesGroups)
            {
                ResolveStraightShot(shooter, opponent, foul, foulReason);
                return;
            }

            var breakShot = _shotCount == 1;
            if (breakShot && _rules.WpaOpenTable && _shotPocketedBalls.Remove(8)) RespotEightBall();
            if (!_rules.WpaOpenTable || !breakShot && !foul) AssignGroupsFromFirstPocketedObjectBall(shooter);

            foreach (var ball in _shotPocketedBalls)
            {
                if (ball == CUE_BALL) continue;
                if (IsFinalBall(ball))
                {
                    capturedEightBall = true;
                    continue;
                }

                var owner = GetPocketedObjectBallOwner(shooter, ball);
                if (owner == shooter) capturedOwnBall = true;
                else if (owner == opponent && !_rules.OpponentBallsLegal)
                {
                    foul = true;
                    if (string.IsNullOrEmpty(foulReason))
                        foulReason = _rules.BallStyle == PoolBallStyle.RedYellow
                            ? Loc(MOD_PREFIX + "EightBallPool_PocketedOpponentBallPlain")
                            : FormatLoc(MOD_PREFIX + "EightBallPool_PocketedOpponentBall", ball);
                }

                if (owner == PLAYER_ONE || owner == PLAYER_TWO) RegisterCapturedBall(ball, owner);
            }

            ReconcileCapturedBalls();

            if (capturedEightBall)
            {
                if (!foul && PlayerHadClearedGroupAtShotStart(shooter))
                    SetGameOver(shooter, FormatLoc(MOD_PREFIX + "EightBallPool_WinEightBall", shooter));
                else
                    SetGameOver(opponent, FormatLoc(MOD_PREFIX + "EightBallPool_WinEarlyEightBall", opponent, shooter));

                _needsSaveWhenIdle = true;
                _shotPocketedBalls.Clear();
                return;
            }

            // Without a final 8, clearing a group ends the game: a clean shot wins it, a foul on that shot loses it,
            // and pocketing the opponent's last ball hands them the win.
            if (!_rules.EightIsFinal && (PlayerHasClearedGroup(shooter) || PlayerHasClearedGroup(opponent)))
            {
                if (PlayerHasClearedGroup(shooter) && !foul)
                    SetGameOver(shooter, FormatLoc(MOD_PREFIX + "EightBallPool_WinGroupCleared", shooter));
                else if (PlayerHasClearedGroup(shooter))
                    SetGameOver(opponent, FormatLoc(MOD_PREFIX + "EightBallPool_WinLastBallFoul", opponent, shooter));
                else
                    SetGameOver(opponent, FormatLoc(MOD_PREFIX + "EightBallPool_WinGroupCleared", opponent));

                _needsSaveWhenIdle = true;
                _shotPocketedBalls.Clear();
                return;
            }

            if (foul)
            {
                _currentPlayer = opponent;
                if (!_rules.FoulAwardsBall)
                {
                    _cueBallInHand = true;
                    _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_FoulBallInHand",
                        string.IsNullOrEmpty(foulReason) ? Loc(MOD_PREFIX + "EightBallPool_IllegalShot") : foulReason,
                        _currentPlayer);
                }
                else if (_playerOneGroup == GROUP_OPEN)
                {
                    _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_FoulOpen",
                        string.IsNullOrEmpty(foulReason) ? Loc(MOD_PREFIX + "EightBallPool_IllegalShot") : foulReason,
                        _currentPlayer);
                }
                else
                {
                    // Brazilian 8-ball: a foul against a player already on the 8 (no group ball left to award) wins it for them.
                    var awarded = AwardLowestRemainingBall(opponent);
                    ReconcileCapturedBalls();
                    if (awarded <= 0)
                    {
                        SetGameOver(opponent, FormatLoc(MOD_PREFIX + "EightBallPool_WinNoFreeBall", opponent));
                    }
                    else
                    {
                        _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_FoulAward",
                            string.IsNullOrEmpty(foulReason) ? Loc(MOD_PREFIX + "EightBallPool_IllegalShot") : foulReason,
                            BuildAwardText(awarded),
                            _currentPlayer);
                    }
                }
            }
            else if (capturedOwnBall)
            {
                _currentPlayer = shooter;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_PlayerShootsAgain", shooter);
            }
            else
            {
                _currentPlayer = opponent;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_NoBallPocketed", _currentPlayer);
            }

            _shotPocketedBalls.Clear();
            _needsSaveWhenIdle = true;
        }

        void ResolveStraightShot(int shooter, int opponent, bool foul, string foulReason)
        {
            var pocketed = false;
            foreach (var ball in _shotPocketedBalls)
            {
                if (ball == CUE_BALL) continue;
                RegisterCapturedBall(ball, shooter);
                pocketed = true;
            }
            ReconcileCapturedBalls();
            _shotPocketedBalls.Clear();
            _needsSaveWhenIdle = true;

            if (RemainingObjectBalls() == 0)
            {
                var one = CountCapturedBalls(PLAYER_ONE);
                var two = CountCapturedBalls(PLAYER_TWO);
                var winner = one > two ? PLAYER_ONE : two > one ? PLAYER_TWO : shooter;
                SetGameOver(winner, FormatLoc(MOD_PREFIX + "EightBallPool_WinStraight", winner, Math.Max(one, two)));
                return;
            }

            if (foul)
            {
                _currentPlayer = opponent;
                _cueBallInHand = true;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_FoulBallInHand",
                    string.IsNullOrEmpty(foulReason) ? Loc(MOD_PREFIX + "EightBallPool_IllegalShot") : foulReason,
                    _currentPlayer);
            }
            else if (pocketed)
            {
                _currentPlayer = shooter;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_PlayerShootsAgain", shooter);
            }
            else
            {
                _currentPlayer = opponent;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_NoBallPocketed", _currentPlayer);
            }
        }

        bool PocketedObjectBallThisShot()
        {
            foreach (var ball in _shotPocketedBalls)
                if (ball != CUE_BALL) return true;
            return false;
        }

        // On the foot spot (the rack's apex), or as near it as it fits.
        void RespotEightBall()
        {
            var spot = new Vector2(RACK_APEX_X, TABLE_HEIGHT * 0.5f);
            _balls[8].Position = IsSnookerSpotFree(8, spot) ? spot : NearestFreeSnookerSpot(8, spot);
            _balls[8].Velocity = Vector2.Zero;
            _balls[8].Pocketed = false;
            ClearPocketShrinkAnimation(8);
            ResetBallSpin(8);
        }

        int CountCapturedBalls(int player)
        {
            var count = 0;
            for (var i = 1; i < BALL_COUNT; i++)
                if (_capturedBy[i] == player) count++;
            return count;
        }

        void AssignGroupsFromFirstPocketedObjectBall(int shooter)
        {
            if (_playerOneGroup != GROUP_OPEN) return;

            foreach (var ball in _shotPocketedBalls)
            {
                var group = GetBallGroup(ball);
                if (!IsObjectGroup(group)) continue;
                AssignGroups(shooter, group);
                return;
            }
        }

        int GetPocketedObjectBallOwner(int shooter, int ball)
        {
            var opponent = OtherPlayer(shooter);
            if (BallBelongsToPlayer(ball, shooter)) return shooter;
            if (BallBelongsToPlayer(ball, opponent)) return opponent;
            return shooter;
        }

        bool IsIllegalFirstHit(int shooter, out string reason)
        {
            reason = null;
            if (_firstHitBall <= 0)
            {
                reason = Loc(MOD_PREFIX + "EightBallPool_NoObjectBallHit");
                return true;
            }
            if (!_rules.UsesGroups) return false;

            var playerGroup = GetPlayerGroup(shooter);
            if (playerGroup == GROUP_OPEN)
            {
                if (IsFinalBall(_firstHitBall) && RemainingObjectBalls() > 1)
                {
                    reason = Loc(MOD_PREFIX + "EightBallPool_HitEightBallBeforeGroups");
                    return true;
                }
                return false;
            }

            // As the table stood when the shot began: sinking the last group ball does not put the shooter on the 8
            // for that same shot.
            if (_rules.EightIsFinal && PlayerHadClearedGroupAtShotStart(shooter))
            {
                if (_firstHitBall == 8) return false;
                reason = Loc(MOD_PREFIX + "EightBallPool_HitOpponentBeforeEight");
                return true;
            }

            if (GetBallGroup(_firstHitBall) != playerGroup)
            {
                reason = Loc(IsFinalBall(_firstHitBall)
                    ? MOD_PREFIX + "EightBallPool_HitEightBallBeforeClearing"
                    : MOD_PREFIX + "EightBallPool_HitOpponentFirst");
                return true;
            }

            return false;
        }

        int AwardLowestRemainingBall(int player)
        {
            var group = GetPlayerGroup(player);

            if (group == GROUP_OPEN)
            {
                return -1;
            }

            var ball = FindLowestRemainingBall(group);

            if (ball <= 0) return -1;
            PocketBallForPlayer(ball, player);
            return ball;
        }

        int FindLowestRemainingBall(int group)
        {
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (IsFinalBall(i) || _balls[i].Pocketed) continue;
                if (GetBallGroup(i) == group) return i;
            }
            return -1;
        }

        void PocketBallForPlayer(int ball, int player)
        {
            if (ball <= 0 || ball >= BALL_COUNT || !CanCapture(ball)) return;
            _balls[ball].Pocketed = true;
            _balls[ball].Velocity = Vector2.Zero;
            ClearPocketShrinkAnimation(ball);
            RegisterCapturedBall(ball, player);
            _lastPocketedBall = ball;
            _needsSaveWhenIdle = true;
        }

        string BuildAwardText(int awardedBall)
        {
            if (awardedBall > 0) return FormatLoc(MOD_PREFIX + "EightBallPool_AwardFreeBall", _currentPlayer, BallName(awardedBall));
            return Loc(MOD_PREFIX + "EightBallPool_NoFreeBallAvailable");
        }

        void SetGameOver(int winner, string message)
        {
            _gameOver = true;
            _winner = winner;
            _currentPlayer = winner;
            _lastStatusMessage = message;
            ShowNewGameMessageBox();
        }

        void AssignGroups(int player, int group)
        {
            if (!IsObjectGroup(group) || _playerOneGroup != GROUP_OPEN) return;
            _playerOneGroup = player == PLAYER_ONE ? group : OppositeGroup(group);
            _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_PlayerGroupsAssigned",
                GroupLabel(GetPlayerGroup(PLAYER_ONE)),
                GroupLabel(GetPlayerGroup(PLAYER_TWO)));
        }

        bool PlayerHadClearedGroupAtShotStart(int player)
        {
            var group = GetPlayerGroup(player);
            if (!IsObjectGroup(group)) return false;
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (_shotStartPocketed[i]) continue;
                if (GetBallGroup(i) == group) return false;
            }
            return true;
        }

        bool BallBelongsToPlayer(int ball, int player)
        {
            var group = GetBallGroup(ball);
            return IsObjectGroup(group) && group == GetPlayerGroup(player);
        }

        int GetPlayerGroup(int player)
        {
            if (_playerOneGroup == GROUP_OPEN) return GROUP_OPEN;
            return player == PLAYER_ONE ? _playerOneGroup : OppositeGroup(_playerOneGroup);
        }

        static int OtherPlayer(int player)
        {
            return player == PLAYER_ONE ? PLAYER_TWO : PLAYER_ONE;
        }

        static int OppositeGroup(int group)
        {
            if (group == GROUP_SOLIDS) return GROUP_STRIPES;
            if (group == GROUP_STRIPES) return GROUP_SOLIDS;
            return GROUP_OPEN;
        }

        int GetBallGroup(int ball)
        {
            return _rules.GroupOf(ball);
        }

        /// <summary>The 8 when it ends the game rather than counting as an ordinary ball.</summary>
        bool IsFinalBall(int ball)
        {
            return ball == 8 && _rules.EightIsFinal;
        }

        /// <summary>A player's group, once assigned, has no ball left on the table.</summary>
        bool PlayerHasClearedGroup(int player)
        {
            var group = GetPlayerGroup(player);
            if (!IsObjectGroup(group)) return false;
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (GetBallGroup(i) == group && !_balls[i].Pocketed) return false;
            }
            return true;
        }

        static bool IsObjectGroup(int group)
        {
            return group == GROUP_SOLIDS || group == GROUP_STRIPES;
        }

        static bool IsValidGroup(int group)
        {
            return group == GROUP_OPEN || group == GROUP_SOLIDS || group == GROUP_STRIPES;
        }

        string BuildTurnStatus()
        {
            if (_gameOver) return FormatLoc(MOD_PREFIX + "EightBallPool_GameOverWinner", _winner);
            if (_rules.IsSnooker) return BuildSnookerTurnStatus();
            return FormatLoc(MOD_PREFIX + "EightBallPool_PlayerToShoot", _currentPlayer);
        }

        bool AreBallsMoving()
        {
            return ArePhysicalBallsMoving() || ArePocketShrinkAnimationsRunning();
        }

        bool ArePhysicalBallsMoving()
        {
            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (!_balls[i].Pocketed && _balls[i].Velocity.LengthSquared() >= MIN_SPEED * MIN_SPEED) return true;
            }
            return false;
        }

        void QueueSelfUpdateIfNeeded()
        {
            if (_selfUpdateQueued || !AreBallsMoving() || !CanSelfUpdate())
                return;

            _selfUpdateQueued = true;
            LcdModClientComponent.RunNextFrame.Add(RunQueuedSelfUpdate);
        }

        void RunQueuedSelfUpdate()
        {
            _selfUpdateQueued = false;

            try
            {
                if (!CanSelfUpdate() || !AreBallsMoving())
                    return;

                _script.Run();
            }
            catch (Exception e)
            {
                LogHelper.LogInfo(e.ToString());
            }
        }

        bool CanSelfUpdate()
        {
            try
            {
                if (_script == null)
                    return false;

                var block = _script.Block;
                if (block == null || block.MarkedForClose || block.Closed)
                    return false;

                var grid = block.CubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed)
                    return false;

                var gameScript = _script as GameSurfaceScript;
                return gameScript == null || gameScript.IsCurrentGame(this);
            }
            catch
            {
                return false;
            }
        }

        void DrawTable(List<MySprite> sprites)
        {
            var border = Math.Max(1f, _railThickness * 0.22f);
            DrawBevelBorder(sprites, _tableOuterRect, border, _bevelLight, _bevelDark);
            sprites.Add(RectSprite(Inset(_tableOuterRect, border), _railColor));
            var playBorder = GetInnerBevelScreenThickness();
            sprites.Add(RectSprite(_playRect, _feltColor));
            DrawBevelBorder(sprites, _playRect, playBorder, GetInnerBevelTopLeftColor(), GetInnerBevelBottomRightColor());
            DrawPocketFunnels(sprites);
            DrawHeadString(sprites);
            DrawCueRespawnArea(sprites);
            DrawFootSpot(sprites);
            DrawRackTriangle(sprites);
            DrawPockets(sprites);
        }

        Color GetInnerBevelTopLeftColor()
        {
            // The inner bevel belongs to the felt/playfield, so derive it from
            // the felt color instead of using the fixed outer-board bevel colors.
            return _feltColor.MulValue(0.9f);
        }

        Color GetInnerBevelBottomRightColor()
        {
            // Match the existing inner-bevel orientation: top/left is darker,
            // bottom/right is lighter.
            return _feltColor.MulValue(1.1f);
        }

        float GetInnerBevelScreenThickness()
        {
            // Keep the funnel side strips the exact same thickness as the
            // inner playfield bevel rectangles drawn around _playRect.
            var outerBevelBorder = Math.Max(1f, _railThickness * 0.22f);
            return Math.Max(1f, outerBevelBorder * 0.82f);
        }

        Color GetInnerBevelColorForPocketMouthEndpoint(int pocketIndex, bool leftEndpoint)
        {
            Vector2 mouthLeft;
            Vector2 mouthRight;
            GetPocketMouthEndpoints(pocketIndex, out mouthLeft, out mouthRight);
            var endpoint = leftEndpoint ? mouthLeft : mouthRight;
            var outwardNormal = GetPocketTransitionOutwardNormal(pocketIndex, endpoint);

            // Top and left edges use the top-left inner bevel color; bottom and
            // right edges use the bottom-right inner bevel color. Corner-pocket
            // side fills can therefore inherit different colors on different sides.
            if (outwardNormal.X < -0.1f || outwardNormal.Y < -0.1f)
                return GetInnerBevelTopLeftColor();

            return GetInnerBevelBottomRightColor();
        }

        void DrawHeadString(List<MySprite> sprites)
        {
            var x = _playRect.X + _playRect.Width * CUE_SPAWN_X;
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "SquareSimple", Position = new Vector2(x, _playRect.Center.Y),
                Size = new Vector2(Math.Max(1f, _playRect.Width * 0.003f), _playRect.Height), Color = new Color(255, 255, 255, 42), Alignment = TextAlignment.CENTER });
        }

        void DrawCueRespawnArea(List<MySprite> sprites)
        {
            var center = ToScreen(new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y));
            var radius = CUE_RESPAWN_RADIUS * _playRect.Width;
            var warning = GetWarningColor(58);
            var outline = new Color(255, 255, 255, 150);
            var thickness = Math.Max(1.5f, _ballScreenRadius * 0.12f);

            if (!_gameOver && IsCueBallRespawning() && !_rules.BallInHandAnywhere)
            {
                var clip = ToClipRect(new RectangleF(center.X - radius, center.Y - radius, radius, radius * 2f));
                if (clip.Width > 0 && clip.Height > 0)
                {
                    sprites.Add(MySprite.CreateClipRect(clip));
                    sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(radius * 2f),
                        Color = warning, Alignment = TextAlignment.CENTER });
                    sprites.Add(MySprite.CreateClearClipRect());
                }
            }

            DrawArc(sprites, center, radius, (float)(Math.PI * 0.5), (float)(Math.PI * 1.5), 24, thickness, outline);
            DrawLine(sprites, center + new Vector2(0f, -radius), center + new Vector2(0f, radius), thickness, outline);
        }

        void DrawFootSpot(List<MySprite> sprites)
        {
            var center = ToScreen(new Vector2(0.75f, TABLE_HEIGHT * 0.5f));
            var size = Math.Max(3f, _ballScreenRadius * 0.35f);
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(size),
                Color = new Color(255, 255, 255, 92), Alignment = TextAlignment.CENTER });
        }

        void DrawRackTriangle(List<MySprite> sprites)
        {
            var gap = BALL_RADIUS * 2.08f;
            var centerY = TABLE_HEIGHT * 0.5f;
            var rackOffsetX = -BALL_RADIUS * 0.5f;
            var apexX = RACK_APEX_X - BALL_RADIUS * 1.55f + rackOffsetX;
            var baseX = RACK_APEX_X + 4f * gap * 0.88f + BALL_RADIUS * 1.55f + rackOffsetX;
            var halfHeight = 2f * gap + BALL_RADIUS * 1.35f;
            var apex = ToScreen(new Vector2(apexX, centerY));
            var top = ToScreen(new Vector2(baseX, centerY - halfHeight));
            var bottom = ToScreen(new Vector2(baseX, centerY + halfHeight));
            var thickness = Math.Max(1.5f, _ballScreenRadius * 0.15f);
            var color = new Color(255, 255, 255, 115);

            DrawLine(sprites, apex, top, thickness, color);
            DrawLine(sprites, top, bottom, thickness, color);
            DrawLine(sprites, bottom, apex, thickness, color);
        }

        void DrawPockets(List<MySprite> sprites)
        {
            var pocketDiameter = GetPocketScreenRadius() * 2f;
            for (var i = 0; i < _pockets.Length; i++)
            {
                var center = GetVisualPocketCenter(i);
                sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(pocketDiameter),
                    Color = _pocketColor, Alignment = TextAlignment.CENTER });
            }
        }

        void DrawPocketFunnels(List<MySprite> sprites)
        {
            for (var i = 0; i < _pockets.Length; i++)
                DrawPocketFunnel(sprites, i);
        }

        float GetPocketScreenRadius()
        {
            return POCKET_RADIUS * _playRect.Width;
        }

        float GetBallScreenRadius(int number)
        {
            return GetBallPhysicsRadius(number) * _playRect.Width;
        }

        Vector2 GetVisualPocketCenter(int pocketIndex)
        {
            return ToScreen(GetPhysicsPocketCenter(pocketIndex));
        }

        void DrawPocketFunnel(List<MySprite> sprites, int pocketIndex)
        {
            var narrowCenter = GetVisualPocketCenter(pocketIndex);
            var mouthCenter = ToScreen(GetPocketFunnelMouthCenter(pocketIndex));
            var direction = mouthCenter - narrowCenter;
            if (direction.LengthSquared() <= 0.0001f) return;
            direction.Normalize();

            var perpendicular = new Vector2(-direction.Y, direction.X);
            var narrowHalf = Math.Max(1f, GetPocketScreenRadius());
            var wideHalf = Math.Max(narrowHalf, GetPocketFunnelMouthHalfWidth(pocketIndex) * _playRect.Width);

            var narrowLeft = narrowCenter + perpendicular * narrowHalf;
            var narrowRight = narrowCenter - perpendicular * narrowHalf;
            var mouthLeft = mouthCenter + perpendicular * wideHalf;
            var mouthRight = mouthCenter - perpendicular * wideHalf;

            var clip = ToClipRect(GetFunnelDrawClipRect(narrowLeft, narrowRight, mouthLeft, mouthRight, Math.Max(narrowHalf, wideHalf) + 2f));
            if (clip.Width <= 0 || clip.Height <= 0) return;

            sprites.Add(MySprite.CreateClipRect(clip));

            var funnelFillColor = _feltColor;

            var centerFillWidth = Math.Max(2f, narrowHalf * 2f);
            DrawLine(sprites, narrowCenter, mouthCenter, centerFillWidth, funnelFillColor);

            var sideOpening = Math.Max(0f, wideHalf - narrowHalf);
            if (sideOpening > 0.5f)
            {
                var sideFillWidth = GetInnerBevelScreenThickness();
                var sideInset = sideFillWidth * 0.5f;

                var leftEdgeStart = narrowCenter + perpendicular * narrowHalf;
                var leftEdgeEnd = mouthCenter + perpendicular * wideHalf;
                var rightEdgeStart = narrowCenter - perpendicular * narrowHalf;
                var rightEdgeEnd = mouthCenter - perpendicular * wideHalf;

                var leftSideStart = leftEdgeStart - perpendicular * sideInset;
                var leftSideEnd = leftEdgeEnd - perpendicular * sideInset;
                var rightSideStart = rightEdgeStart + perpendicular * sideInset;
                var rightSideEnd = rightEdgeEnd + perpendicular * sideInset;

                var leftSideColor = GetInnerBevelColorForPocketMouthEndpoint(pocketIndex, true);
                var rightSideColor = GetInnerBevelColorForPocketMouthEndpoint(pocketIndex, false);

                DrawLine(sprites, leftSideStart, leftSideEnd, sideFillWidth, leftSideColor);
                DrawLine(sprites, rightSideStart, rightSideEnd, sideFillWidth, rightSideColor);
            }

            sprites.Add(MySprite.CreateClearClipRect());
        }

        RectangleF GetFunnelDrawClipRect(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float padding)
        {
            var left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) - padding;
            var top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) - padding;
            var right = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + padding;
            var bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + padding;

            left = Math.Max(left, _tableOuterRect.X);
            top = Math.Max(top, _tableOuterRect.Y);
            right = Math.Min(right, _tableOuterRect.Right);
            bottom = Math.Min(bottom, _tableOuterRect.Bottom);

            return new RectangleF(left, top, Math.Max(0f, right - left), Math.Max(0f, bottom - top));
        }

        void DrawAimGuide(List<MySprite> sprites)
        {
            if (!CanAim()) return;
            Vector2 direction;
            float power;
            float length;
            if (!TryGetAim(out direction, out power, out length)) return;
            var cue = _balls[CUE_BALL];
            var clip = ToClipRect(_viewBox);
            if (clip.Width > 0 && clip.Height > 0) sprites.Add(MySprite.CreateClipRect(clip));
            DrawCueStick(sprites, cue.Position, direction, power);
            var cueRadius = GetBallPhysicsRadius(CUE_BALL);
            var start = ToScreen(cue.Position + direction * cueRadius * 1.4f);
            var end = ToScreen(cue.Position + direction * length);
            var playerColor = GetCurrentPlayerCueTipColor();
            var lineColor = new Color(playerColor.R, playerColor.G, playerColor.B, 190);
            var ghostColor = new Color(playerColor.R, playerColor.G, playerColor.B, 82);
            if (_bounceGuide) DrawBounceGuide(sprites, direction, lineColor, ghostColor);
            else
            {
                DrawLine(sprites, start, end, Math.Max(1.5f, _ballScreenRadius * 0.08f), lineColor);
                var ghost = cue.Position + direction * length;
                sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = ToScreen(ghost), Size = new Vector2(GetBallScreenRadius(CUE_BALL) * 2f),
                    Color = ghostColor, Alignment = TextAlignment.CENTER });
            }
            if (clip.Width > 0 && clip.Height > 0) sprites.Add(MySprite.CreateClearClipRect());
        }

        void DrawCueStick(List<MySprite> sprites, Vector2 cueBallPosition, Vector2 aimDirection, float power)
        {
            var reverseDirection = -aimDirection;
            var cueRadius = GetBallPhysicsRadius(CUE_BALL);
            var baseGap = cueRadius * 1.18f;
            var pullBack = MathHelper.Lerp(cueRadius * 0.25f, cueRadius * 5.8f, power);
            var tipLength = cueRadius * 0.32f;
            var ferruleLength = cueRadius * 0.48f;
            var shaftLength = cueRadius * 8.2f;
            var buttLength = cueRadius * 3.8f;

            var tipStart = cueBallPosition + reverseDirection * (baseGap + pullBack);
            var tipEnd = tipStart + reverseDirection * tipLength;
            var ferruleEnd = tipEnd + reverseDirection * ferruleLength;
            var shaftEnd = ferruleEnd + reverseDirection * shaftLength;
            var buttEnd = shaftEnd + reverseDirection * buttLength;

            var tipThickness = Math.Max(2f, _ballScreenRadius * 0.12f);
            var ferruleThickness = Math.Max(2.5f, _ballScreenRadius * 0.18f);
            var shaftThickness = Math.Max(3.5f, _ballScreenRadius * 0.26f);
            var buttThickness = Math.Max(4.5f, _ballScreenRadius * 0.34f);

            var tipColor = GetCurrentPlayerCueTipColor();

            DrawLine(sprites, ToScreen(tipStart), ToScreen(tipEnd), tipThickness, tipColor);
            DrawLine(sprites, ToScreen(tipEnd), ToScreen(ferruleEnd), ferruleThickness, _cueFerruleColor);
            DrawLine(sprites, ToScreen(ferruleEnd), ToScreen(shaftEnd), shaftThickness, _cueWoodColor);
            DrawLine(sprites, ToScreen(shaftEnd), ToScreen(buttEnd), buttThickness, _cueGripColor);

            var wrapStart = Vector2.Lerp(shaftEnd, buttEnd, 0.2f);
            var wrapEnd = Vector2.Lerp(shaftEnd, buttEnd, 0.85f);
            DrawLine(sprites, ToScreen(wrapStart), ToScreen(wrapEnd), Math.Max(2f, _ballScreenRadius * 0.12f), _cueWoodAccentColor);
        }

        void DrawBalls(List<MySprite> sprites)
        {
            for (var i = BALL_COUNT - 1; i >= 0; i--)
            {
                if (!_balls[i].Pocketed) DrawBall(sprites, _balls[i]);
                else if (_pocketShrinkScales[i] > 0f) DrawPocketShrinkBall(sprites, i);
            }
        }

        void DrawPocketShrinkBall(List<MySprite> sprites, int ballIndex)
        {
            var ball = _balls[ballIndex];
            ball.Position = _pocketShrinkPositions[ballIndex];
            DrawBall(sprites, ball, MathHelper.Clamp(_pocketShrinkScales[ballIndex], 0f, 1f));
        }

        void DrawBall(List<MySprite> sprites, Ball ball) => DrawBall(sprites, ball, 1f);

        void DrawBall(List<MySprite> sprites, Ball ball, float scale)
        {
            var center = ToScreen(ball.Position);
            var number = ball.Number;
            var radius = GetBallScreenRadius(number) * MathHelper.Clamp(scale, 0f, 1f);
            if (radius <= 0.25f) return;
            if (number == CUE_BALL)
            {
                DrawCircle(sprites, center, radius, new Color(245, 245, 235));
                DrawBallHighlight(sprites, center, radius);
                DrawBallOutline(sprites, center, radius);
                return;
            }
            var plain = _rules.PlainColor(number);
            if (plain.HasValue)
            {
                DrawCircle(sprites, center, radius, plain.Value);
                DrawBallHighlight(sprites, center, radius);
                DrawBallOutline(sprites, center, radius);
                return;
            }
            var stripe = number >= 9;
            var color = _ballColors[Math.Min(number, _ballColors.Length - 1)];
            if (stripe)
            {
                DrawCircle(sprites, center, radius, new Color(245, 245, 235));
                DrawEquatorStripe(sprites, center, radius, color);
            }
            else DrawCircle(sprites, center, radius, color);
            DrawBallHighlight(sprites, center, radius);
            DrawNumberBadge(sprites, center, radius, number, number == 8 ? Color.White : Color.Black);
            DrawBallOutline(sprites, center, radius);
        }

        void DrawNumberBadge(List<MySprite> sprites, Vector2 center, float radius, int number, Color numberColor)
        {
            var badgeDiameter = radius * 0.92f;
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(badgeDiameter),
                Color = number == 8 ? new Color(15, 15, 15) : new Color(250, 250, 245), Alignment = TextAlignment.CENTER });
            var label = number.ToString();
            var scale = MathHelper.Clamp(radius * (number >= 10 ? 0.032f : 0.042f), 0.18f, 0.48f);
            var size = _panel.MeasureStringInPixels(new StringBuilder(label), "White", scale);
            sprites.Add(new MySprite { Type = SpriteType.TEXT, Data = label, Position = new Vector2(center.X, center.Y - size.Y * 0.5f),
                Color = numberColor, FontId = "White", Alignment = TextAlignment.CENTER, RotationOrScale = scale });
        }

        void DrawBallHighlight(List<MySprite> sprites, Vector2 center, float radius)
        {
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center + new Vector2(-radius * 0.32f, -radius * 0.34f),
                Size = new Vector2(radius * 0.52f), Color = new Color(255, 255, 255, 70), Alignment = TextAlignment.CENTER });
        }

        void DrawBallOutline(List<MySprite> sprites, Vector2 center, float radius)
        {
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "CircleHollow", Position = center, Size = new Vector2(radius * 2.08f),
                Color = new Color(0, 0, 0, 120), Alignment = TextAlignment.CENTER });
        }

        void DrawEquatorStripe(List<MySprite> sprites, Vector2 center, float radius, Color stripeColor)
        {
            var diameter = radius * 2f;
            var stripeHeight = diameter * STRIPE_BAND_RATIO;
            var halfStripe = stripeHeight * 0.5f;
            var boardArea = GetBoardClipArea();
            var bandTop = Math.Max((int)Math.Floor(boardArea.Y), (int)Math.Floor(center.Y - halfStripe));
            var bandBottom = Math.Min((int)Math.Ceiling(boardArea.Bottom), (int)Math.Ceiling(center.Y + halfStripe));
            var bandLeft = Math.Max((int)Math.Floor(boardArea.X), (int)Math.Floor(center.X - radius));
            var bandRight = Math.Min((int)Math.Ceiling(boardArea.Right), (int)Math.Ceiling(center.X + radius));
            if (bandBottom <= bandTop || bandRight <= bandLeft) return;
            var bandClip = new Rectangle(bandLeft, bandTop, bandRight - bandLeft, bandBottom - bandTop);
            sprites.Add(MySprite.CreateClipRect(bandClip));
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(diameter),
                Color = stripeColor, Alignment = TextAlignment.CENTER });
            sprites.Add(MySprite.CreateClearClipRect());
        }

        void UpdateHud()
        {
            Vector2 direction;
            float length;
            var power = 0f;
            var aiming = CanAim() && TryGetAim(out direction, out power, out length);
            Hud.Update(GetStatusText(), FormatLoc(MOD_PREFIX + "EightBallPool_Shots", _shotCount), power, aiming);

            ReconcileCapturedBalls();
            UpdatePlayer(Hud.PlayerOne, PLAYER_ONE, _playerOneBalls);
            UpdatePlayer(Hud.PlayerTwo, PLAYER_TWO, _playerTwoBalls);
        }

        void UpdatePlayer(EightBallPoolPlayerViewModel view, int player, List<int> balls)
        {
            balls.Clear();
            foreach (var ball in _captureOrder)
            {
                if (ball > 0 && ball < BALL_COUNT && _capturedBy[ball] == player) balls.Add(ball);
            }

            var color = GetPlayerColor(player);
            var active = !_gameOver && _currentPlayer == player;
            var winner = _gameOver && _winner == player;
            var detail = _rules.IsSnooker ? FormatLoc(MOD_PREFIX + "EightBallPool_SnookerPoints", _snookerScores[player])
                : _rules.UsesGroups ? GroupLabel(GetPlayerGroup(player)) : string.Empty;
            var label = FormatLoc(MOD_PREFIX + "EightBallPool_FooterPlayerLabel", player, detail).TrimEnd();
            if (winner) label += "  " + Loc(MOD_PREFIX + "EightBallPool_Winner");
            view.Update(label, color, active || winner, (int)_rules.BallStyle, balls);
        }

        string GetStatusText()
        {
            if (_gameOver) return FormatLoc(MOD_PREFIX + "EightBallPool_GameOverNewGameHint", _lastStatusMessage);
            if (AreBallsMoving()) return Loc(MOD_PREFIX + "EightBallPool_BallsRolling");
            if (_cueBallInHand || _balls[CUE_BALL].Pocketed)
            {
                // The foul message already says who has the cue ball and why.
                if (_rules.BallInHandAnywhere && !string.IsNullOrEmpty(_lastStatusMessage)) return _lastStatusMessage;
                return FormatLoc(MOD_PREFIX + (_rules.BallInHandAnywhere ? "EightBallPool_CueBallInHandAnywhere" : "EightBallPool_CueBallInHand"), _currentPlayer);
            }
            if (RemainingObjectBalls() == 0) return Loc(MOD_PREFIX + "EightBallPool_TableClearedNewRack");
            if (_rules.IsSinuca) return BuildSinucaStatusText();
            if (!string.IsNullOrEmpty(_lastStatusMessage)) return _lastStatusMessage;
            return BuildTurnStatus();
        }

        int RemainingObjectBalls()
        {
            var remaining = 0;
            for (var i = 1; i < BALL_COUNT; i++)
            {
                if (!_balls[i].Pocketed) remaining++;
            }
            return remaining;
        }

        string BallName(int number)
        {
            if (_rules.BallStyle == PoolBallStyle.RedYellow && number > 0 && number != 8)
                return Loc(MOD_PREFIX + (number < 8 ? "EightBallPool_BallNameRed" : "EightBallPool_BallNameYellow"));
            if (number == 8) return Loc(MOD_PREFIX + "EightBallPool_BallNameEight");
            if (number > 8) return FormatLoc(MOD_PREFIX + "EightBallPool_BallNameStripe", number);
            if (number > 0) return FormatLoc(MOD_PREFIX + "EightBallPool_BallNameSolid", number);
            return FormatLoc(MOD_PREFIX + "EightBallPool_BallNameGeneric", number);
        }

        string GroupLabel(int group)
        {
            if (_rules.BallStyle == PoolBallStyle.RedYellow)
            {
                if (group == GROUP_SOLIDS) return Loc(MOD_PREFIX + "EightBallPool_GroupReds");
                if (group == GROUP_STRIPES) return Loc(MOD_PREFIX + "EightBallPool_GroupYellows");
            }
            if (_rules.Grouping == PoolGrouping.EvenOdd)
            {
                if (group == GROUP_SOLIDS) return Loc(MOD_PREFIX + "EightBallPool_GroupOdds");
                if (group == GROUP_STRIPES) return Loc(MOD_PREFIX + "EightBallPool_GroupEvens");
            }
            if (group == GROUP_SOLIDS) return Loc(MOD_PREFIX + "EightBallPool_GroupSolids");
            if (group == GROUP_STRIPES) return Loc(MOD_PREFIX + "EightBallPool_GroupStripes");
            return Loc(MOD_PREFIX + "EightBallPool_GroupOpen");
        }

        Color GetPlayerColor(int player)
        {
            var colors = _script?.ColorComponent;
            if (player == PLAYER_ONE)
                return colors == null
                    ? new Color(86, 151, 255)
                    : colors.ResolveHeaderColor(_script.Block as IMyTerminalBlock);

            return colors == null ? new Color(160, 48, 48) : colors.ResolveErrorColor();
        }

        Color GetWarningColor(byte alpha)
        {
            var colors = _script?.ColorComponent;
            var warning = colors == null ? new Color(224, 160, 16) : colors.ResolveWarningColor();
            return new Color(warning.R, warning.G, warning.B, alpha);
        }

        Color GetCurrentPlayerCueTipColor()
        {
            return GetPlayerColor(_currentPlayer);
        }

        Vector2 ToScreen(Vector2 tablePoint)
        {
            return new Vector2(_playRect.X + tablePoint.X * _playRect.Width, _playRect.Y + tablePoint.Y / TABLE_HEIGHT * _playRect.Height);
        }

        void DrawCircle(List<MySprite> sprites, Vector2 center, float radius, Color color)
        {
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = center, Size = new Vector2(radius * 2f), Color = color, Alignment = TextAlignment.CENTER });
        }

        void DrawLine(List<MySprite> sprites, Vector2 start, Vector2 end, float thickness, Color color)
        {
            var delta = end - start;
            var length = delta.Length();
            if (length <= 0f) return;
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "SquareSimple", Position = (start + end) * 0.5f,
                Size = new Vector2(length, thickness), Color = color, Alignment = TextAlignment.CENTER, RotationOrScale = (float)Math.Atan2(delta.Y, delta.X) });
        }

        void DrawArc(List<MySprite> sprites, Vector2 center, float radius, float startAngle, float endAngle, int segments, float thickness, Color color)
        {
            if (radius <= 0f || segments <= 0) return;
            var previous = center + new Vector2((float)Math.Cos(startAngle), (float)Math.Sin(startAngle)) * radius;
            for (var i = 1; i <= segments; i++)
            {
                var t = i / (float)segments;
                var angle = MathHelper.Lerp(startAngle, endAngle, t);
                var current = center + new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * radius;
                DrawLine(sprites, previous, current, thickness, color);
                previous = current;
            }
        }

        void DrawBevelBorder(List<MySprite> sprites, RectangleF rect, float border, Color topLeftColor, Color bottomRightColor)
        {
            if (border <= 0f || rect.Width <= 0f || rect.Height <= 0f) return;
            border = Math.Min(border, Math.Min(rect.Width, rect.Height) * 0.5f);
            if (border <= 0f) return;

            AddRectangleIfVisible(sprites, new RectangleF(rect.X + border, rect.Y, Math.Max(0f, rect.Width - border * 2f), border), topLeftColor);
            AddRectangleIfVisible(sprites, new RectangleF(rect.X, rect.Y + border, border, Math.Max(0f, rect.Height - border * 2f)), topLeftColor);
            AddRectangleIfVisible(sprites, new RectangleF(rect.Right - border, rect.Y + border, border, Math.Max(0f, rect.Height - border * 2f)), bottomRightColor);
            AddRectangleIfVisible(sprites, new RectangleF(rect.X + border, rect.Bottom - border, Math.Max(0f, rect.Width - border * 2f), border), bottomRightColor);

            var topLeftCorner = new RectangleF(rect.X, rect.Y, border, border);
            var topRightCorner = new RectangleF(rect.Right - border, rect.Y, border, border);
            var bottomLeftCorner = new RectangleF(rect.X, rect.Bottom - border, border, border);
            var bottomRightCorner = new RectangleF(rect.Right - border, rect.Bottom - border, border, border);

            AddRectangleIfVisible(sprites, topLeftCorner, topLeftColor);
            AddRectangleIfVisible(sprites, bottomRightCorner, bottomRightColor);
            DrawSplitBevelCorner(sprites, topRightCorner, topLeftColor, bottomRightColor);
            DrawSplitBevelCorner(sprites, bottomLeftCorner, topLeftColor, bottomRightColor);
        }

        static void DrawSplitBevelCorner(List<MySprite> sprites, RectangleF rect, Color topLeftColor, Color bottomRightColor)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            sprites.Add(DrawRightTriangle(rect, topLeftColor, Math.PI / 2));
            sprites.Add(DrawRightTriangle(rect, bottomRightColor, Math.PI / 2 * 3));
        }

        static void AddRectangleIfVisible(List<MySprite> sprites, RectangleF rect, Color color)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            sprites.Add(RectSprite(rect, color));
        }

        static MySprite DrawRightTriangle(RectangleF rect, Color color, double rotation)
        {
            var sprite = MySprite.CreateSprite("RightTriangle", rect.Center, new Vector2(rect.Height, rect.Width));
            sprite.Color = color;
            sprite.RotationOrScale = (float)rotation;
            return sprite;
        }

        RectangleF GetBoardClipArea()
        {
            // Striped ball bands must remain visible while balls are in the funnel/pocket openings,
            // which live in the rail area outside _playRect.  Use the whole table board area
            // rather than only the visible felt rectangle.
            var board = _tableOuterRect;
            var left = Math.Max(board.X, _viewBox.X);
            var top = Math.Max(board.Y, _viewBox.Y);
            var right = Math.Min(board.Right, _viewBox.Right);
            var bottom = Math.Min(board.Bottom, _viewBox.Bottom);
            return new RectangleF(left, top, Math.Max(0f, right - left), Math.Max(0f, bottom - top));
        }

        static RectangleF Inset(RectangleF rect, float amount)
        {
            return new RectangleF(rect.X + amount, rect.Y + amount, Math.Max(0f, rect.Width - amount * 2f), Math.Max(0f, rect.Height - amount * 2f));
        }

        static Rectangle ToClipRect(RectangleF rect)
        {
            var left = (int)Math.Floor(rect.X);
            var top = (int)Math.Floor(rect.Y);
            var right = (int)Math.Ceiling(rect.Right);
            var bottom = (int)Math.Ceiling(rect.Bottom);
            return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        static MySprite RectSprite(RectangleF rect, Color color)
        {
            var sprite = MySprite.CreateSprite("SquareSimple", rect.Center, rect.Size);
            sprite.Color = color;
            return sprite;
        }

        long GetCurrentGameplayFrame()
        {
            return MyAPIGateway.Session.GameplayFrameCounter;
        }

        static string Loc(string key)
        {
            return LocHelper.GetLoc(key);
        }

        static string FormatLoc(string key, params object[] args)
        {
            return string.Format(Loc(key), args);
        }

        public bool HasVisibleItems()
        {
            return true;
        }

        public void OnMouseScroll(int delta, ref bool handled)
        {
        }
    }
}
