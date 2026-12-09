using System;
using LcdMod.Common.Helpers;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>
    /// The printed surface of every pool ball, read from an editable texture and sampled by direction on the CPU.
    /// </summary>
    /// <remarks>
    /// Source: Assets/Textures/CpuAtlases/PoolBalls.png, shipped as an uncompressed RGBA8 DDS by the convert.sh next to
    /// it. Balls sit in a 4x4 grid in number order, cue ball first. Each cell is the ball unwrapped around its stripe
    /// axis: longitude across (the badge facing the viewer at rest in the middle, the far badge split over the left and
    /// right edges), latitude down (top edge = the ball's top as seen on screen). Halved copies are made on load so
    /// small balls do not shimmer when the full map is minified.
    /// </remarks>
    internal static class PoolBallAtlas
    {
        const string FILE_PATH = "Data/Atlases/PoolBalls.dds";
        const int GRID = 4;
        const int MAX_LEVELS = 4;
        const int DDS_HEADER_SIZE = 128;
        const int DX10_HEADER_SIZE = 20;
        const uint FOURCC_DX10 = 0x30315844;
        const uint DXGI_R8G8B8A8_UNORM = 28;
        const uint DXGI_R8G8B8A8_UNORM_SRGB = 29;
        const uint DXGI_B8G8R8A8_UNORM = 87;
        const uint DXGI_B8G8R8A8_UNORM_SRGB = 91;

        static byte[][] _levels;
        static int _cellWidth;
        static int _cellHeight;
        static int _levelCount;
        static bool _loadFailed;

        public const int BallCount = GRID * GRID;

        public static int CellWidth => _cellWidth;
        public static int LevelCount => _levelCount;

        /// <summary>Loads the atlas on first use; false when it is missing or unreadable.</summary>
        public static bool EnsureLoaded()
        {
            if (_levels != null) return true;
            if (_loadFailed) return false;
            try
            {
                int width, height;
                var pixels = ReadDds(out width, out height);
                if (pixels == null || width < GRID * 2 || height < GRID * 2 || width % GRID != 0 || height % GRID != 0)
                    throw new Exception("Unsupported " + FILE_PATH + "; expected an uncompressed RGBA8 DDS in a 4x4 grid.");

                _cellWidth = width / GRID;
                _cellHeight = height / GRID;
                var levels = new byte[MAX_LEVELS][];
                levels[0] = SplitCells(pixels, width);
                var count = 1;
                while (count < MAX_LEVELS && (_cellWidth >> count) >= 2 && (_cellHeight >> count) >= 2)
                {
                    levels[count] = Downsample(levels[count - 1], _cellWidth >> (count - 1), _cellHeight >> (count - 1));
                    count++;
                }
                _levelCount = count;
                _levels = levels;
                return true;
            }
            catch (Exception e)
            {
                _loadFailed = true;
                LogHelper.LogInfo("Pool ball atlas: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Bilinear sample of ball <paramref name="ball"/> at body direction <paramref name="body"/> (unit length), from
        /// copy <paramref name="level"/>; channels are 0..255.
        /// </summary>
        public static Vector3 Sample(int ball, int level, Vector3 body)
        {
            var map = _levels[level];
            var width = _cellWidth >> level;
            var height = _cellHeight >> level;
            var longitude = Math.Atan2(body.X, -body.Z);
            var latitude = Math.Asin(MathHelper.Clamp(body.Y, -1f, 1f));
            var u = (float)((longitude / (Math.PI * 2.0) + 0.5) * width - 0.5);
            var v = (float)((latitude / Math.PI + 0.5) * height - 0.5);

            var x0 = (int)Math.Floor(u);
            var y0 = (int)Math.Floor(v);
            var fx = u - x0;
            var fy = v - y0;
            var x1 = Wrap(x0 + 1, width);
            x0 = Wrap(x0, width);
            var y1 = Math.Min(height - 1, Math.Max(0, y0 + 1));
            y0 = Math.Min(height - 1, Math.Max(0, y0));

            var origin = ball * width * height;
            var a = Texel(map, (origin + y0 * width + x0) * 3);
            var b = Texel(map, (origin + y0 * width + x1) * 3);
            var c = Texel(map, (origin + y1 * width + x0) * 3);
            var d = Texel(map, (origin + y1 * width + x1) * 3);
            return Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, d, fx), fy);
        }

        static int Wrap(int value, int size)
        {
            value %= size;
            return value < 0 ? value + size : value;
        }

        static Vector3 Texel(byte[] map, int index)
        {
            return new Vector3(map[index], map[index + 1], map[index + 2]);
        }

        // Returns RGB rows top to bottom; null when the file is absent.
        static byte[] ReadDds(out int width, out int height)
        {
            width = 0;
            height = 0;
            var modItem = LcdModSessionComponent.ModItem;
            if (modItem == null) return null;
            var mod = (MyObjectBuilder_Checkpoint.ModItem)modItem;
            var utilities = MyAPIGateway.Utilities;
            if (!utilities.FileExistsInModLocation(FILE_PATH, mod)) return null;

            byte[] file;
            using (var reader = utilities.ReadBinaryFileInModLocation(FILE_PATH, mod))
                file = reader.ReadBytes((int)reader.BaseStream.Length);
            if (file.Length < DDS_HEADER_SIZE || ReadUInt(file, 0) != 0x20534444) return null;

            height = (int)ReadUInt(file, 12);
            width = (int)ReadUInt(file, 16);
            var fourCc = ReadUInt(file, 84);
            var bitCount = ReadUInt(file, 88);
            var redMask = ReadUInt(file, 92);
            var offset = DDS_HEADER_SIZE;
            bool bgra;
            if (fourCc == FOURCC_DX10)
            {
                if (file.Length < DDS_HEADER_SIZE + DX10_HEADER_SIZE) return null;
                var format = ReadUInt(file, DDS_HEADER_SIZE);
                if (format != DXGI_R8G8B8A8_UNORM && format != DXGI_R8G8B8A8_UNORM_SRGB &&
                    format != DXGI_B8G8R8A8_UNORM && format != DXGI_B8G8R8A8_UNORM_SRGB) return null;
                bgra = format == DXGI_B8G8R8A8_UNORM || format == DXGI_B8G8R8A8_UNORM_SRGB;
                offset += DX10_HEADER_SIZE;
            }
            else
            {
                if (fourCc != 0 || bitCount != 32 || (redMask != 0xFF && redMask != 0xFF0000)) return null;
                bgra = redMask == 0xFF0000;
            }

            var count = width * height;
            if (width <= 0 || height <= 0 || file.Length < offset + count * 4) return null;
            var rgb = new byte[count * 3];
            for (var i = 0; i < count; i++)
            {
                var source = offset + i * 4;
                rgb[i * 3] = file[source + (bgra ? 2 : 0)];
                rgb[i * 3 + 1] = file[source + 1];
                rgb[i * 3 + 2] = file[source + (bgra ? 0 : 2)];
            }
            return rgb;
        }

        static uint ReadUInt(byte[] data, int index)
        {
            return (uint)(data[index] | data[index + 1] << 8 | data[index + 2] << 16 | data[index + 3] << 24);
        }

        // Reorders the grid so each ball's cell is contiguous.
        static byte[] SplitCells(byte[] pixels, int atlasWidth)
        {
            var cells = new byte[pixels.Length];
            var rowBytes = _cellWidth * 3;
            for (var ball = 0; ball < BallCount; ball++)
            {
                var left = ball % GRID * _cellWidth;
                var top = ball / GRID * _cellHeight;
                for (var y = 0; y < _cellHeight; y++)
                    Array.Copy(pixels, ((top + y) * atlasWidth + left) * 3, cells, (ball * _cellHeight + y) * rowBytes, rowBytes);
            }
            return cells;
        }

        static byte[] Downsample(byte[] source, int sourceWidth, int sourceHeight)
        {
            var width = sourceWidth / 2;
            var height = sourceHeight / 2;
            var map = new byte[BallCount * width * height * 3];
            for (var ball = 0; ball < BallCount; ball++)
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            for (var channel = 0; channel < 3; channel++)
            {
                var origin = ball * sourceWidth * sourceHeight;
                var top = (origin + y * 2 * sourceWidth + x * 2) * 3 + channel;
                var bottom = top + sourceWidth * 3;
                var sum = source[top] + source[top + 3] + source[bottom] + source[bottom + 3];
                map[((ball * height + y) * width + x) * 3 + channel] = (byte)((sum + 2) / 4);
            }
            return map;
        }
    }
}
