using System.Collections.Generic;
using Adk.Mvvm;
using VRageMath;

namespace LcdMod.Client.Games.Game2048
{
    /// <summary>
    /// The 2048 board in board pixels: the empty slots, and a fixed pool of tiles the game moves while it animates.
    /// </summary>
    [PreviewWith("Cells", 16)]
    [PreviewWith("Tiles", 4)]
    internal sealed class Game2048BoardViewModel : ObservableObject
    {
        readonly List<Game2048CellViewModel> _cells = new List<Game2048CellViewModel>();
        readonly List<Game2048TileViewModel> _tiles = new List<Game2048TileViewModel>();
        int _columns;
        float _side;
        Vector4 _cornerRadius;

        [PreviewWith(4)]
        public int Columns => _columns;
        [PreviewWith(224f)]
        public float Side => _side;
        [PreviewWith("6 6 6 6")]
        public Vector4 CornerRadius => _cornerRadius;
        public IReadOnlyList<Game2048CellViewModel> Cells => _cells;
        public IReadOnlyList<Game2048TileViewModel> Tiles => _tiles;

        /// <summary>Sizes the board; the slot and tile lists are rebuilt only when the column count changes.</summary>
        public void Layout(int columns, float side, Vector4 cornerRadius, Vector4 cellMargin, Vector4 cellCornerRadius)
        {
            if (_columns != columns)
            {
                _columns = columns;
                _cells.Clear();
                _tiles.Clear();
                for (var i = 0; i < columns * columns; i++)
                {
                    _cells.Add(new Game2048CellViewModel());
                    _tiles.Add(new Game2048TileViewModel());
                }
                RaisePropertyChanged<int>(nameof(Columns));
                RaisePropertyChanged<IReadOnlyList<Game2048CellViewModel>>(nameof(Cells));
                RaisePropertyChanged<IReadOnlyList<Game2048TileViewModel>>(nameof(Tiles));
            }
            if (_side != side)
            {
                _side = side;
                RaisePropertyChanged<float>(nameof(Side));
            }
            if (_cornerRadius != cornerRadius)
            {
                _cornerRadius = cornerRadius;
                RaisePropertyChanged<Vector4>(nameof(CornerRadius));
            }
            for (var i = 0; i < _cells.Count; i++)
                _cells[i].Update(cellMargin, cellCornerRadius);
        }
    }
}
