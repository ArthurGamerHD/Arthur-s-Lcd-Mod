using System;
using System.Collections.Generic;
using Acrux.ScreenSpace;
using LcdMod.Client.Gui;
using LcdMod.Client.Gui.ControlsTemplates;
using LcdMod.Client.SurfaceScripts;
using Sandbox.ModAPI;
using VRage.Input;
using IMyInput = VRage.ModAPI.IMyInput;
using VRageMath;

namespace LcdMod.Client.Games
{
    /// <summary>A game that the local player drives through the <see cref="GameControlScreen"/>.</summary>
    internal interface IControllableGame : IGame
    {
        /// <summary>Once per frame while the screen is open. Holding Alt shows the surface cursor.</summary>
        void HandleControlInput(IMyInput input, bool cursorVisible, IList<char> typed);

        /// <summary>A left click at the surface cursor, while it is visible.</summary>
        void ControlPointerPressed(Vector2 position);

        /// <summary>The screen closed and its captured input must be released.</summary>
        void ControlScreenClosed();
    }

    /// <summary>
    /// Gives one game the local player's controls. In multiplayer the server first grants control of the surface,
    /// so only one player drives it at a time; a denied request shows a notification instead.
    /// </summary>
    internal sealed class GameControl : IDisposable
    {
        readonly GameSurfaceScript _surface;
        readonly IControllableGame _game;
        readonly GameControlSession _session;
        readonly Action _granted;

        /// <param name="granted">Runs when control is granted, before the screen opens.</param>
        public GameControl(GameSurfaceScript surface, IControllableGame game, Action granted = null)
        {
            _surface = surface;
            _game = game;
            _granted = granted;
            _session = new GameControlSession(surface.Block == null ? 0L : surface.Block.EntityId, surface.SurfaceIndex);
        }

        public bool IsOpen => GameControlScreen.IsOpenFor(_game);

        public void Open()
        {
            if (_session.RequestControl())
                OnGranted();
        }

        public void Close() => GameControlScreen.CloseFor(_game);

        /// <summary>From the game's update.</summary>
        public void Update()
        {
            _session.Update();
            switch (_session.ConsumeEvent())
            {
                case GameControlEvent.Granted:
                    OnGranted();
                    break;
                case GameControlEvent.Revoked:
                    Close();
                    break;
            }
        }

        void OnGranted()
        {
            _granted?.Invoke();
            GameControlScreen.OpenFor(_surface, _game, _session);
        }

        public void Dispose()
        {
            Close();
            _session.Dispose();
        }
    }

    /// <summary>Captures a game's controls in a native input screen, releasing them with Escape or F10.</summary>
    internal sealed class GameControlScreen : MyModScreen
    {
        static GameControlScreen _current;

        // Tells other Acrux mods (map hotkeys...) that the keyboard is ours while a game holds the controls: this
        // screen hides the cursor, so they cannot see it any other way.
        const string KeyboardOwner = "LcdMod.GameControl";
        readonly GameSurfaceScript _surface;
        readonly IControllableGame _game;
        readonly GameControlSession _session;
        readonly KeyTextTranslator _translator = new KeyTextTranslator();
        readonly List<MyKeys> _keys = new List<MyKeys>();
        readonly List<char> _typed = new List<char>();
        Vector2 _pointer;
        bool _cursorVisible;

        GameControlScreen(GameSurfaceScript surface, IControllableGame game, GameControlSession session)
            : base("LcdGameControl")
        {
            _surface = surface;
            _game = game;
            _session = session;
            _pointer = surface.CursorPosition;
            CloseOnEscape = false;
            CloseButtonEnabled = false;
            EnabledBackgroundFade = false;
            PausesGameInSinglePlayer = false;
            DrawMouseCursor = false;
            SkipTransition = true;
        }

        internal static bool IsOpenFor(IControllableGame game) =>
            _current != null && _current.IsOpen && ReferenceEquals(_current._game, game);

        internal static void OpenFor(GameSurfaceScript surface, IControllableGame game, GameControlSession session)
        {
            if (_current != null && _current.IsOpen)
                return;
            _current = new GameControlScreen(surface, game, session);
            _current.Open();
        }

        internal static void CloseFor(IControllableGame game)
        {
            if (_current != null && ReferenceEquals(_current._game, game))
                _current.CloseNow();
        }

        protected override void OnOpened()
        {
            KeyboardCapture.Acquire(KeyboardOwner);
        }

        protected override void OnHandleInput()
        {
            var input = MyAPIGateway.Input;
            if (!_surface.IsCurrentGame(_game) ||
                _surface.Block == null || _surface.Block.MarkedForClose ||
                input.IsNewKeyPressed(MyKeys.Escape) || input.IsNewKeyPressed(MyKeys.F10))
            {
                CloseNow();
                return;
            }
            _session.Update();
            bool cursorVisible = input.IsAnyAltKeyPressed();
            _keys.Clear();
            input.GetPressedKeys(_keys);
            _typed.Clear();
            _translator.Collect(_keys, input.IsAnyShiftKeyPressed(), input.IsAnyCtrlKeyPressed(), _typed);
            // Prefer the game's text stream when it is available (keyboard layouts/IME),
            // with the same key translator fallback as the LCD text-entry screen.
            if (input.TextInput.Count > 0)
            {
                _typed.Clear();
                foreach (char character in input.TextInput)
                    _typed.Add(character);
            }
            _game.HandleControlInput(input, cursorVisible, _typed);
            if (cursorVisible)
            {
                SurfacePointer.Move(_surface, ref _pointer, input);
                _surface.SetPointerButtonState(ControlClickButton.Primary, input.IsLeftMousePressed());
                _surface.SetPointerButtonState(ControlClickButton.Secondary, input.IsRightMousePressed());
                if (input.IsNewLeftMousePressed())
                    _game.ControlPointerPressed(_pointer);
            }
            else if (_cursorVisible)
            {
                _surface.HideControlCursor();
            }
            _cursorVisible = cursorVisible;
        }

        protected override void OnClosed(bool isUnloading)
        {
            if (_cursorVisible)
                _surface.HideControlCursor();
            _game.ControlScreenClosed();
            _session.EndControl();
            if (ReferenceEquals(_current, this))
            {
                _current = null;
                KeyboardCapture.Release(KeyboardOwner);
            }
        }
    }
}
