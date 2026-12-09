using Adk.Mvvm;
using VRageMath;

namespace LcdMod.Client.Games.Game2048
{
    /// <summary>One empty slot of the 2048 board, under the tiles.</summary>
    internal sealed class Game2048CellViewModel : ObservableObject
    {
        Vector4 _margin;
        Vector4 _cornerRadius;

        [PreviewWith("6 6 6 6")]
        public Vector4 Margin => _margin;
        [PreviewWith("4 4 4 4")]
        public Vector4 CornerRadius => _cornerRadius;

        public void Update(Vector4 margin, Vector4 cornerRadius)
        {
            if (_margin != margin)
            {
                _margin = margin;
                RaisePropertyChanged<Vector4>(nameof(Margin));
            }
            if (_cornerRadius != cornerRadius)
            {
                _cornerRadius = cornerRadius;
                RaisePropertyChanged<Vector4>(nameof(CornerRadius));
            }
        }
    }
}
