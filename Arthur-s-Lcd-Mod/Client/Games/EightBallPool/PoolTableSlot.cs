using Acrux.Core;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>
    /// Holds the space the pool table's sprites are drawn into and hands its bounds to the data context, during
    /// layout, so the table fits the room the rest of the interface leaves.
    /// </summary>
    internal sealed class PoolTableSlot : VisualElement
    {
        // Takes whatever its row gives it; it must not size that row itself, or the table would size its own room.
        protected override Vector2 MeasureOverride(Vector2 availableSize)
        {
            return Vector2.Zero;
        }

        protected override void ArrangeChildren(RectangleF bounds)
        {
            var area = DataContext as IPoolTableArea;
            if (area != null)
                area.SetTableArea(bounds);
        }
    }
}
