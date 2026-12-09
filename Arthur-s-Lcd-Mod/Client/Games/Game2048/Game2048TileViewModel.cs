using Adk.Mvvm;
using VRageMath;

namespace LcdMod.Client.Games.Game2048
{
    /// <summary>One numbered tile on the 2048 board, placed in board pixels.</summary>
    internal sealed class Game2048TileViewModel : ObservableObject
    {
        bool _isVisible;
        Vector4 _margin;
        float _size;
        Vector4 _cornerRadius;
        Vector4 _padding;
        Color _background;
        Color _foreground;
        string _text = string.Empty;

        [PreviewWith(true, true, true, false)]
        public bool IsVisible => _isVisible;
        [PreviewWith("6 6 0 0", "62 6 0 0", "62 62 0 0", "0 0 0 0")]
        public Vector4 Margin => _margin;
        [PreviewWith(44f)]
        public float Size => _size;
        [PreviewWith("4 4 4 4")]
        public Vector4 CornerRadius => _cornerRadius;
        [PreviewWith("7 7 7 7")]
        public Vector4 Padding => _padding;
        [PreviewWith("#EFEDDE", "#EDEECC", "#EDC22E", "#EFEDDE")]
        public Color Background => _background;
        [PreviewWith("#706C60", "#706C60", "#FFECDC", "#706C60")]
        public Color Foreground => _foreground;
        [PreviewWith("2", "4", "2048", "")]
        public string Text => _text;

        public void Hide()
        {
            Set(ref _isVisible, false, nameof(IsVisible));
        }

        public void Show(Vector4 margin, float size, Vector4 cornerRadius, Vector4 padding, Color background,
            Color foreground, string text)
        {
            Set(ref _margin, margin, nameof(Margin));
            Set(ref _size, size, nameof(Size));
            Set(ref _cornerRadius, cornerRadius, nameof(CornerRadius));
            Set(ref _padding, padding, nameof(Padding));
            Set(ref _background, background, nameof(Background));
            Set(ref _foreground, foreground, nameof(Foreground));
            Set(ref _text, text ?? string.Empty, nameof(Text));
            Set(ref _isVisible, true, nameof(IsVisible));
        }

        void Set<T>(ref T field, T value, string propertyName)
        {
            if (Equals(field, value))
                return;
            field = value;
            RaisePropertyChanged<T>(propertyName);
        }
    }
}
