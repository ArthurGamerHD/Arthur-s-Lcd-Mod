using System;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>
    /// Paints pool balls as lit spheres, from <see cref="PoolBallAtlas"/>, into an RGBA buffer that is drawn as
    /// premultiplied alpha (generated textures are).
    /// </summary>
    internal sealed class PoolBallPainter
    {
        static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(-0.4f, -0.5f, -0.75f));
        static readonly Vector3 HalfVector = Vector3.Normalize(LightDirection + new Vector3(0f, 0f, -1f));

        byte[] _pixels;
        int _width;
        int _height;

        public int Width => _width;
        public int Height => _height;

        /// <summary>Paints into <paramref name="pixels"/> (rows top to bottom) until the next call.</summary>
        public void Target(byte[] pixels, int width, int height)
        {
            _pixels = pixels;
            _width = width;
            _height = height;
        }

        public void Clear()
        {
            Array.Clear(_pixels, 0, Math.Min(_pixels.Length, _width * _height * 4));
        }

        /// <summary>Straight colour (0..255 channels) over the texel, by coverage.</summary>
        public void Blend(int x, int y, Vector3 color, float alpha)
        {
            if (alpha <= 0f || x < 0 || y < 0 || x >= _width || y >= _height) return;
            if (alpha > 1f) alpha = 1f;
            var index = (y * _width + x) * 4;
            var keep = 1f - alpha;
            _pixels[index] = ToByte(color.X * alpha + _pixels[index] * keep);
            _pixels[index + 1] = ToByte(color.Y * alpha + _pixels[index + 1] * keep);
            _pixels[index + 2] = ToByte(color.Z * alpha + _pixels[index + 2] * keep);
            _pixels[index + 3] = ToByte(255f * alpha + _pixels[index + 3] * keep);
        }

        /// <summary>The texel as straight colour and alpha (0..255).</summary>
        public Color Read(int x, int y)
        {
            var index = (y * _width + x) * 4;
            var alpha = _pixels[index + 3];
            if (alpha == 0) return new Color(0, 0, 0, 0);
            return new Color(_pixels[index] * 255 / alpha, _pixels[index + 1] * 255 / alpha, _pixels[index + 2] * 255 / alpha, alpha);
        }

        public void Shadow(Vector2 center, float radius)
        {
            if (radius <= 0.25f) return;
            var shadowCenter = center + new Vector2(radius * 0.2f, radius * 0.26f);
            var outer = radius * 1.05f;
            var softness = radius * 0.4f;
            var left = Math.Max(0, (int)Math.Floor(shadowCenter.X - outer));
            var top = Math.Max(0, (int)Math.Floor(shadowCenter.Y - outer));
            var right = Math.Min(_width, (int)Math.Ceiling(shadowCenter.X + outer));
            var bottom = Math.Min(_height, (int)Math.Ceiling(shadowCenter.Y + outer));
            for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var dx = x + 0.5f - shadowCenter.X;
                var dy = y + 0.5f - shadowCenter.Y;
                var fade = (outer - (float)Math.Sqrt(dx * dx + dy * dy)) / softness;
                if (fade > 0f) Blend(x, y, Vector3.Zero, 0.4f * Math.Min(1f, fade));
            }
        }

        /// <summary>
        /// Ball <paramref name="number"/> turned by <paramref name="spin"/> (body to screen; X right, Y down, Z into the
        /// screen); identity shows its number facing the viewer. A <paramref name="plain"/> colour replaces the atlas
        /// paint, for unnumbered balls.
        /// </summary>
        public void Ball(int number, Vector2 center, float radius, Matrix spin, Color? plain = null)
        {
            var plainPaint = plain.HasValue ? new Vector3(plain.Value.R, plain.Value.G, plain.Value.B) : Vector3.Zero;
            if (radius <= 0.25f) return;

            // The atlas copy whose texels come closest to one per pixel across the middle of the ball.
            var texelsPerPixel = PoolBallAtlas.CellWidth / MathHelper.TwoPi / radius;
            var level = 0;
            while (texelsPerPixel > 1.5f && level < PoolBallAtlas.LevelCount - 1)
            {
                texelsPerPixel *= 0.5f;
                level++;
            }

            var left = Math.Max(0, (int)Math.Floor(center.X - radius - 1f));
            var top = Math.Max(0, (int)Math.Floor(center.Y - radius - 1f));
            var right = Math.Min(_width, (int)Math.Ceiling(center.X + radius + 1f));
            var bottom = Math.Min(_height, (int)Math.Ceiling(center.Y + radius + 1f));
            for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var nx = (x + 0.5f - center.X) / radius;
                var ny = (y + 0.5f - center.Y) / radius;
                var distance = (float)Math.Sqrt(nx * nx + ny * ny);
                var coverage = (1f - distance) * radius + 0.5f;
                if (coverage <= 0f) continue;
                if (distance > 1f)
                {
                    nx /= distance;
                    ny /= distance;
                }
                var nz = -(float)Math.Sqrt(Math.Max(0f, 1f - nx * nx - ny * ny));
                var normal = new Vector3(nx, ny, nz);

                // The spin's transpose takes the visible point back onto the ball's own surface.
                var body = new Vector3(
                    nx * spin.M11 + ny * spin.M12 + nz * spin.M13,
                    nx * spin.M21 + ny * spin.M22 + nz * spin.M23,
                    nx * spin.M31 + ny * spin.M32 + nz * spin.M33);
                var paint = plain.HasValue ? plainPaint : PoolBallAtlas.Sample(number, level, body);

                var diffuse = Math.Max(0f, Vector3.Dot(normal, LightDirection));
                var gloss = Math.Max(0f, Vector3.Dot(normal, HalfVector));
                gloss *= gloss;
                gloss *= gloss;
                gloss *= gloss;
                gloss *= gloss;
                gloss *= gloss;
                Blend(x, y, paint * (0.3f + 0.8f * diffuse) + new Vector3(gloss * 0.6f * 255f), coverage);
            }
        }

        /// <summary>
        /// A ball-return trough filling the buffer: rounded ends, lit from above so its floor reads as a channel.
        /// </summary>
        public void Trough(Color rim, Color floor)
        {
            var radius = _height * 0.5f;
            for (var y = 0; y < _height; y++)
            for (var x = 0; x < _width; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;
                var nearestX = MathHelper.Clamp(px, radius, _width - radius);
                var dx = px - nearestX;
                var dy = py - radius;
                var distance = (float)Math.Sqrt(dx * dx + dy * dy);
                var coverage = radius - distance + 0.5f;
                if (coverage <= 0f) continue;

                // Rim to floor across the inner edge, the floor darker toward the top where the rim shades it.
                var depth = MathHelper.Clamp((radius - distance) / Math.Max(1f, radius * 0.28f), 0f, 1f);
                var shade = 0.7f + 0.3f * (py / _height);
                var color = Vector3.Lerp(Rgb(rim), Rgb(floor) * shade, depth);
                Blend(x, y, color, coverage);
            }
        }

        static Vector3 Rgb(Color color)
        {
            return new Vector3(color.R, color.G, color.B);
        }

        static byte ToByte(float value)
        {
            if (value <= 0f) return 0;
            if (value >= 255f) return 255;
            return (byte)(value + 0.5f);
        }
    }
}
