using Adk.Mvvm;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>Receives the area a view leaves for the pool table, which the game then fills with its sprites.</summary>
    internal interface IPoolTableArea
    {
        void SetTableArea(RectangleF area);
    }

    /// <summary>
    /// The 8-ball interface around the table: turn status, shot count, the power of the shot being aimed and both
    /// players. On wide screens the players stand beside the table instead of below it.
    /// </summary>
    internal sealed class EightBallPoolViewModel : ObservableObject, IPoolTableArea
    {
        string _status = string.Empty;
        string _shots = string.Empty;
        float _power;
        bool _showPower;
        bool _isWide;
        float _sidePanelWidth = 140f;
        RectangleF _tableArea;
        float _scale = 1f;
        float _textScale = 1f;

        [PreviewWith("Player 1: break the rack")]
        public string Status => _status;
        [PreviewWith("Shots: 3")]
        public string Shots => _shots;
        [PreviewWith(0.6f)]
        public float Power => _power;
        [PreviewWith(true)]
        public bool ShowPower => _showPower;
        [PreviewWith(false)]
        public bool IsWide => _isWide;
        [PreviewWith(true)]
        public bool IsNarrow => !_isWide;
        [PreviewWith(140f)]
        public float SidePanelWidth => _sidePanelWidth;
        [PreviewWith(0.6f)]
        public float FontSize => 0.6f * _textScale;
        [PreviewWith("6 4 6 6")]
        public Vector4 OuterMargin => Scaled(6f, 4f, 6f, 6f);
        [PreviewWith("10 0 0 0")]
        public Vector4 ShotsMargin => Scaled(10f, 0f, 0f, 0f);
        [PreviewWith(8f)]
        public float PowerRowHeight => 8f * _scale;
        [PreviewWith("0 3 0 0")]
        public Vector4 PowerRowPadding => Scaled(0f, 3f, 0f, 0f);
        [PreviewWith(140f)]
        public float PowerBarWidth => 140f * _scale;
        [PreviewWith(5f)]
        public float PowerBarHeight => 5f * _scale;
        [PreviewWith("0 4 0 4")]
        public Vector4 TableMargin => Scaled(0f, 4f, 0f, 4f);
        [PreviewWith("0 0 3 0")]
        public Vector4 LeftPanelMargin => Scaled(0f, 0f, 3f, 0f);
        [PreviewWith("3 0 0 0")]
        public Vector4 RightPanelMargin => Scaled(3f, 0f, 0f, 0f);
        [PreviewWith("6 0 0 0")]
        public Vector4 SidePanelMargin => Scaled(6f, 0f, 0f, 0f);
        [PreviewWith(6f)]
        public float SidePanelSpacing => 6f * _scale;
        public EightBallPoolPlayerViewModel PlayerOne { get; } = new EightBallPoolPlayerViewModel();
        public EightBallPoolPlayerViewModel PlayerTwo { get; } = new EightBallPoolPlayerViewModel();

        /// <summary>Where the table goes, in the game's sprite space; empty until the view is laid out.</summary>
        public RectangleF TableArea => _tableArea;

        public void SetTableArea(RectangleF area)
        {
            _tableArea = area;
        }

        public void Update(string status, string shots, float power, bool showPower)
        {
            RaiseAndSetIfChanged(ref _status, status ?? string.Empty, nameof(Status));
            RaiseAndSetIfChanged(ref _shots, shots ?? string.Empty, nameof(Shots));
            RaiseAndSetIfChanged(ref _power, showPower ? power : 0f, nameof(Power));
            RaiseAndSetIfChanged(ref _showPower, showPower, nameof(ShowPower));
        }

        /// <summary>
        /// <paramref name="scale"/> sizes the layout (the surface's Scale setting); text also follows
        /// <paramref name="fontScale"/>, the surface's font size.
        /// </summary>
        public void SetScale(float scale, float fontScale)
        {
            PlayerOne.SetScale(scale, fontScale);
            PlayerTwo.SetScale(scale, fontScale);
            var textScale = scale * fontScale;
            if (scale == _scale && textScale == _textScale)
                return;
            _scale = scale;
            _textScale = textScale;
            RaisePropertyChanged<float>(nameof(FontSize));
            RaisePropertyChanged<Vector4>(nameof(OuterMargin));
            RaisePropertyChanged<Vector4>(nameof(ShotsMargin));
            RaisePropertyChanged<float>(nameof(PowerRowHeight));
            RaisePropertyChanged<Vector4>(nameof(PowerRowPadding));
            RaisePropertyChanged<float>(nameof(PowerBarWidth));
            RaisePropertyChanged<float>(nameof(PowerBarHeight));
            RaisePropertyChanged<Vector4>(nameof(TableMargin));
            RaisePropertyChanged<Vector4>(nameof(LeftPanelMargin));
            RaisePropertyChanged<Vector4>(nameof(RightPanelMargin));
            RaisePropertyChanged<Vector4>(nameof(SidePanelMargin));
            RaisePropertyChanged<float>(nameof(SidePanelSpacing));
        }

        Vector4 Scaled(float left, float top, float right, float bottom)
        {
            return new Vector4(left, top, right, bottom) * _scale;
        }

        public void SetLayout(bool wide, float sidePanelWidth)
        {
            if (RaiseAndSetIfChanged(ref _isWide, wide, nameof(IsWide)))
                RaisePropertyChanged<bool>(nameof(IsNarrow));
            RaiseAndSetIfChanged(ref _sidePanelWidth, sidePanelWidth, nameof(SidePanelWidth));
        }
    }
}
