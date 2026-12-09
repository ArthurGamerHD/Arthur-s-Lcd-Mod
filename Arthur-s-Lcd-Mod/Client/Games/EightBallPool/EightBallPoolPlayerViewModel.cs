using System.Collections.Generic;
using Adk.Mvvm;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>One 8-ball player's panel: who they are, whether it is their turn, and the balls they have pocketed.</summary>
    internal sealed class EightBallPoolPlayerViewModel : ObservableObject
    {
        readonly List<int> _balls = new List<int>();
        string _label = string.Empty;
        static readonly Color Muted = new Color(140, 140, 140);

        Color _color = Color.White;
        bool _isActive;
        int _ballStyle;
        bool _isEmpty = true;
        int _ballsVersion;
        float _scale = 1f;
        float _textScale = 1f;

        [PreviewWith("Player 1 - Solids")]
        public string Label => _label;
        /// <summary>The player's colour while it is their turn (or they won), faded toward grey otherwise.</summary>
        [PreviewWith("#3498DB")]
        public Color Color => _color;
        /// <summary>Whose turn it is, or who won once the game is over.</summary>
        [PreviewWith(true)]
        public bool IsActive => _isActive;
        [PreviewWith(false)]
        public bool IsEmpty => _isEmpty;
        /// <summary>How the pocketed balls look, as a <see cref="PoolBallStyle"/>.</summary>
        [PreviewWith(0)]
        public int BallStyle => _ballStyle;
        /// <summary>Pocketed ball numbers in the order they dropped.</summary>
        public IReadOnlyList<int> Balls => _balls;
        /// <summary>Bumped whenever <see cref="Balls"/> changes, so the rail repaints.</summary>
        [PreviewWith(1)]
        public int BallsVersion => _ballsVersion;

        [PreviewWith(0.55f)]
        public float FontSize => 0.55f * _textScale;
        [PreviewWith(0.42f)]
        public float SmallFontSize => 0.42f * _textScale;
        [PreviewWith("6 3 6 5")]
        public Vector4 Padding => new Vector4(6f, 3f, 6f, 5f) * _scale;
        [PreviewWith(3f)]
        public float Spacing => 3f * _scale;
        [PreviewWith(22f)]
        public float RailHeight => 22f * _scale;

        public void SetScale(float scale, float fontScale)
        {
            var textScale = scale * fontScale;
            if (scale == _scale && textScale == _textScale)
                return;
            _scale = scale;
            _textScale = textScale;
            RaisePropertyChanged<float>(nameof(FontSize));
            RaisePropertyChanged<float>(nameof(SmallFontSize));
            RaisePropertyChanged<Vector4>(nameof(Padding));
            RaisePropertyChanged<float>(nameof(Spacing));
            RaisePropertyChanged<float>(nameof(RailHeight));
        }

        public void Update(string label, Color color, bool isActive, int ballStyle, IReadOnlyList<int> balls)
        {
            var styleChanged = RaiseAndSetIfChanged(ref _ballStyle, ballStyle, nameof(BallStyle));
            RaiseAndSetIfChanged(ref _label, label ?? string.Empty, nameof(Label));
            RaiseAndSetIfChanged(ref _color, isActive ? color : Color.Lerp(color, Muted, 0.6f), nameof(Color));
            RaiseAndSetIfChanged(ref _isActive, isActive, nameof(IsActive));
            if (styleChanged || !SameBalls(balls))
            {
                _balls.Clear();
                for (var i = 0; i < balls.Count; i++) _balls.Add(balls[i]);
                RaisePropertyChanged<IReadOnlyList<int>>(nameof(Balls));
                RaiseAndSetIfChanged(ref _ballsVersion, _ballsVersion + 1, nameof(BallsVersion));
            }
            RaiseAndSetIfChanged(ref _isEmpty, _balls.Count == 0, nameof(IsEmpty));
        }

        bool SameBalls(IReadOnlyList<int> balls)
        {
            if (balls.Count != _balls.Count) return false;
            for (var i = 0; i < balls.Count; i++)
                if (balls[i] != _balls[i]) return false;
            return true;
        }
    }
}
