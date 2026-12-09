using System;
using System.Collections.Generic;
using Acrux.Core;
using Acrux.Core.Invalidation;
using Acrux.Core.PropertySystem;
using Acrux.Rendering;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>
    /// A ball-return rail holding one player's pocketed balls, in the order they dropped: one generated texture,
    /// repainted when the balls or its size change.
    /// </summary>
    internal sealed class PoolRailView : VisualElement
    {
        const int SLOTS = 8;
        const float SPACING = 2.12f;

        public static readonly StyledProperty<IReadOnlyList<int>> BallsProperty =
            StyledProperty.Register<PoolRailView, IReadOnlyList<int>>(nameof(Balls), null, UiInvalidation.Render);
        public static readonly StyledProperty<int> VersionProperty =
            StyledProperty.Register<PoolRailView, int>(nameof(Version), 0, UiInvalidation.Render);
        public static readonly StyledProperty<int> BallStyleProperty =
            StyledProperty.Register<PoolRailView, int>(nameof(BallStyle), 0, UiInvalidation.Render);

        static readonly Color Rim = new Color(70, 42, 24);
        static readonly Color Floor = new Color(26, 22, 20);

        readonly PoolBallPainter _painter = new PoolBallPainter();
        IDynamicTexture _texture;
        IDynamicTextureFactory _factory;
        byte[] _pixels;
        int _paintedVersion = -1;

        public IReadOnlyList<int> Balls
        {
            get { return GetValue(BallsProperty); }
            set { SetValue(BallsProperty, value); }
        }

        /// <summary>Bump to repaint after <see cref="Balls"/> changed in place.</summary>
        public int Version
        {
            get { return GetValue(VersionProperty); }
            set { SetValue(VersionProperty, value); }
        }

        /// <summary>How the balls look, as a <see cref="PoolBallStyle"/>; bump <see cref="Version"/> after changing it.</summary>
        public int BallStyle
        {
            get { return GetValue(BallStyleProperty); }
            set { SetValue(BallStyleProperty, value); }
        }

        // As wide as offered, and tall enough for a full rail of balls across that width.
        protected override Vector2 MeasureOverride(Vector2 availableSize)
        {
            var width = float.IsInfinity(availableSize.X) ? 180f : availableSize.X;
            var height = MathHelper.Clamp(width / (SLOTS * SPACING + 0.6f) * 2.5f, 10f, 36f);
            return new Vector2(width, Math.Min(height, availableSize.Y));
        }

        protected override void DrawSelf(RenderContext context)
        {
            if (Bounds.Width < 4f || Bounds.Height < 4f)
                return;
            var factory = context.DynamicTextures;
            if (factory == null)
                return;
            var size = factory.FitToSupportedSize(new Vector2I((int)Math.Ceiling(Bounds.Width), (int)Math.Ceiling(Bounds.Height)));
            if (size.X <= 0 || size.Y <= 0)
                return;

            var created = false;
            if (_texture == null || !_texture.IsAvailable || !ReferenceEquals(factory, _factory) || _texture.Size != size)
            {
                Release();
                _texture = factory.Create("PoolRail", size);
                _factory = factory;
                created = true;
            }
            if (_texture == null || !_texture.IsAvailable)
                return;

            if (_paintedVersion != Version || created)
            {
                Paint(size);
                if (_texture.Update(CopyPixels))
                    _paintedVersion = Version;
            }
            context.DrawTexture(_texture.Source, Bounds, Color.White);
            if (created)
                context.MarkVolatile();
        }

        void Paint(Vector2I size)
        {
            var length = size.X * size.Y * 4;
            if (_pixels == null || _pixels.Length != length)
                _pixels = new byte[length];
            _painter.Target(_pixels, size.X, size.Y);
            _painter.Clear();
            _painter.Trough(Rim, Floor);

            var balls = Balls;
            if (balls == null || balls.Count == 0 || !PoolBallAtlas.EnsureLoaded())
                return;
            var slots = Math.Max(SLOTS, balls.Count);
            var radius = Math.Min(size.Y * 0.38f, (size.X - size.Y * 0.3f) / (slots * SPACING));
            var x = size.Y * 0.5f;
            var y = size.Y * 0.5f;
            for (var i = 0; i < balls.Count; i++)
            {
                var number = balls[i];
                if (number <= 0 || number >= PoolBallAtlas.BallCount)
                    continue;
                var center = new Vector2(x + radius, y);
                _painter.Shadow(center, radius);
                _painter.Ball(number, center, radius, Matrix.Identity,
                    PoolRules.PlainColor((PoolBallStyle)BallStyle, number));
                x += radius * SPACING;
            }
        }

        void CopyPixels(PixelCanvas canvas)
        {
            var width = Math.Min(canvas.Width, _painter.Width);
            var height = Math.Min(canvas.Height, _painter.Height);
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                canvas.SetPixel(x, y, _painter.Read(x, y));
        }

        void Release()
        {
            if (_texture != null)
                _texture.Dispose();
            _texture = null;
            _factory = null;
            _paintedVersion = -1;
        }

        public override void Dispose()
        {
            Release();
            base.Dispose();
        }
    }
}
