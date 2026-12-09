using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    // The whole board costs two sprites: the PoolTable texture (editable art) and one generated texture holding every
    // ball, painted on the CPU from the ball atlas whenever one moves, shaded as lit spheres that roll.
    public sealed partial class EightBallPoolGame
    {
        const int MAX_TEXTURE_SIDE = 1024;
        const string TABLE_SPRITE = "PoolTable";

        static int _textureCounter;

        readonly Matrix[] _ballSpin = new Matrix[BALL_COUNT];
        readonly Vector2[] _spinPositions = new Vector2[BALL_COUNT];
        readonly bool[] _spinTracked = new bool[BALL_COUNT];
        readonly Vector3[] _paintedBalls = new Vector3[BALL_COUNT];

        IMyGeneratedTexture _ballsTexture;
        RectangleF _paintedTableRect;
        bool _ballsPainted;
        PoolRules _paintedRules;
        bool _texturesFailed;

        readonly PoolBallPainter _painter = new PoolBallPainter();
        Vector2 _pixelScale;

        bool DrawBoardTextures(List<MySprite> sprites)
        {
            if (!EnsureBoardTextures()) return false;
            var position = _tableOuterRect.Center;
            var size = _tableOuterRect.Size;
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = TABLE_SPRITE, Position = position, Size = size,
                Color = Color.White, Alignment = TextAlignment.CENTER });
            DrawCueRespawnArea(sprites);
            DrawAimGuide(sprites);
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = _ballsTexture.Name, Position = position, Size = size,
                Color = Color.White, Alignment = TextAlignment.CENTER });
            return true;
        }

        bool EnsureBoardTextures()
        {
            if (_texturesFailed || _tableOuterRect.Width <= 0f || _tableOuterRect.Height <= 0f) return false;
            if (!PoolBallAtlas.EnsureLoaded()) return false;
            var textures = MyAPIGateway.GeneratedTextures;
            if (textures == null || !textures.IsSupported)
            {
                _texturesFailed = true;
                return false;
            }

            var size = FitTextureSize(new Vector2I((int)Math.Ceiling(_tableOuterRect.Width), (int)Math.Ceiling(_tableOuterRect.Height)),
                Math.Min(MAX_TEXTURE_SIDE, textures.MaxTextureSide));
            if (size.X <= 0 || size.Y <= 0) return false;
            if (_ballsTexture == null || !_ballsTexture.IsValid || _ballsTexture.Size != size)
            {
                ReleaseBoardTextures();
                _ballsTexture = textures.Create("LcdMod.EightBallPool.Balls." + ++_textureCounter, size, MyGeneratedTextureFormat.Srgb);
                if (_ballsTexture == null)
                {
                    ReleaseBoardTextures();
                    _texturesFailed = true;
                    return false;
                }
            }

            if (!_ballsPainted || _paintedTableRect != _tableOuterRect || !ReferenceEquals(_paintedRules, _rules) || BallsChanged())
            {
                _ballsPainted = Paint(_ballsTexture, PaintBalls);
                if (_ballsPainted)
                {
                    _paintedTableRect = _tableOuterRect;
                    _paintedRules = _rules;
                }
            }
            return true;
        }

        // The game always gives a generated texture mipmaps and miscounts them unless the longer side is a power of two,
        // which Direct3D 11 rejects; the longer side is rounded up to one and the shorter scaled to match.
        static Vector2I FitTextureSize(Vector2I requested, int maxSide)
        {
            if (maxSide <= 0 || requested.X <= 0 || requested.Y <= 0) return Vector2I.Zero;
            var longest = Math.Max(requested.X, requested.Y);
            var side = 1;
            while (side < longest && side <= maxSide / 2) side *= 2;
            if (side == longest) return requested;
            var scale = side / (double)longest;
            return new Vector2I(
                requested.X == longest ? side : Math.Max(1, (int)Math.Round(requested.X * scale)),
                requested.Y == longest ? side : Math.Max(1, (int)Math.Round(requested.Y * scale)));
        }

        bool Paint(IMyGeneratedTexture texture, Action painter)
        {
            var pixels = texture.BeginUpdate();
            if (pixels == null) return false;
            try
            {
                _painter.Target(pixels, texture.Size.X, texture.Size.Y);
                _pixelScale = new Vector2(texture.Size.X / _tableOuterRect.Width, texture.Size.Y / _tableOuterRect.Height);
                _painter.Clear();
                painter();
            }
            finally
            {
                _painter.Target(null, 0, 0);
                texture.EndUpdate(pixels);
            }
            // The screen skips uploading a frame whose sprites match the last one unless a texture they name reports
            // new pixels; ours keep their names and positions while the balls roll.
            Acrux.Lcd.LcdDynamicTexture.NotifyContentChanged(texture.Name);
            return true;
        }

        void ReleaseBoardTextures()
        {
            _ballsTexture?.Dispose();
            _ballsTexture = null;
            _paintedTableRect = default(RectangleF);
            _ballsPainted = false;
        }

        public void Dispose()
        {
            ReleaseBoardTextures();
        }

        Vector2 ToPixels(Vector2 screen)
        {
            return (screen - _tableOuterRect.Position) * _pixelScale;
        }

        // ---- Balls ----

        void ResetBallSpin(int number)
        {
            _ballSpin[number] = Matrix.Identity;
            _spinTracked[number] = false;
        }

        bool TryGetDrawnBall(int number, out Vector2 position, out float scale)
        {
            var ball = _balls[number];
            if (!ball.Pocketed)
            {
                position = ball.Position;
                scale = 1f;
                return true;
            }
            position = _pocketShrinkPositions[number];
            scale = MathHelper.Clamp(_pocketShrinkScales[number], 0f, 1f);
            return scale > 0f;
        }

        bool BallsChanged()
        {
            for (var i = 0; i < BALL_COUNT; i++)
            {
                Vector2 position;
                float scale;
                if (!TryGetDrawnBall(i, out position, out scale)) scale = 0f;
                if (_paintedBalls[i] != new Vector3(position, scale)) return true;
            }
            return false;
        }

        void PaintBalls()
        {
            for (var i = 0; i < BALL_COUNT; i++)
            {
                Vector2 position;
                float scale;
                if (!TryGetDrawnBall(i, out position, out scale))
                {
                    _paintedBalls[i] = Vector3.Zero;
                    continue;
                }
                _paintedBalls[i] = new Vector3(position, scale);
                Roll(i, position);
                _painter.Shadow(ToPixels(ToScreen(position)), GetBallScreenRadius(i) * scale * _pixelScale.X);
            }
            for (var i = BALL_COUNT - 1; i >= 0; i--)
            {
                if (_paintedBalls[i].Z <= 0f) continue;
                var position = new Vector2(_paintedBalls[i].X, _paintedBalls[i].Y);
                _painter.Ball(i, ToPixels(ToScreen(position)), GetBallScreenRadius(i) * _paintedBalls[i].Z * _pixelScale.X, _ballSpin[i],
                    _rules.PlainColor(i));
            }
        }

        // Rolling without slipping: the ball turns about the table-plane axis perpendicular to its travel, by the
        // distance over its radius. Screen axes are X right, Y down, Z into the table, so the viewer looks along +Z.
        // A jump of several radii is a placement (rack, respawn), not a roll.
        void Roll(int number, Vector2 position)
        {
            var previous = _spinPositions[number];
            var tracked = _spinTracked[number];
            _spinPositions[number] = position;
            _spinTracked[number] = true;
            if (!tracked) return;

            var delta = position - previous;
            var distance = delta.Length();
            var radius = GetBallPhysicsRadius(number);
            if (distance <= 1e-6f || distance > radius * 4f) return;

            var axis = new Vector3(delta.Y, -delta.X, 0f) / distance;
            var turned = _ballSpin[number] * Matrix.CreateFromAxisAngle(axis, distance / radius);
            var orientation = Quaternion.CreateFromRotationMatrix(turned);
            orientation.Normalize();
            _ballSpin[number] = Matrix.CreateFromQuaternion(orientation);
        }
    }
}
