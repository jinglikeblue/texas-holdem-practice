using System;
using System.IO;
using System.IO.Compression;

namespace Holdem
{
    // The screen may only fit three ledger entries. Send complete RGB scanlines
    // from successive render bands into one PNG without allocating a tall texture.
    internal sealed class ScorePng : IDisposable
    {
        readonly int stride, height;
        public byte[] ClipboardDib { get; private set; }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        readonly int pitch;
#endif
        readonly byte[] row;
        readonly MemoryStream output = new MemoryStream();
        DeflateStream compressed;
        int written;
        uint sum1 = 1, sum2;
        readonly long lengthAt;
        static readonly uint[] Checksums = BuildTable();

        public ScorePng(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException();
            this.height = height;
            stride = checked(width * 3);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Reuse the same RGB rows for a standard, bottom-up 24-bit CF_DIB.
            // Cap only the optional bitmap. Large complete PNGs still stream.
            pitch = (stride + 3) & ~3;
            if ((long)pitch * height <= 96L * 1024 * 1024)
            {
                try
                {
                    ClipboardDib = new byte[40 + pitch * height];
                    BitConverter.GetBytes(40).CopyTo(ClipboardDib, 0);
                    BitConverter.GetBytes(width).CopyTo(ClipboardDib, 4);
                    BitConverter.GetBytes(height).CopyTo(ClipboardDib, 8);
                    ClipboardDib[12] = 1;
                    ClipboardDib[14] = 24;
                    BitConverter.GetBytes(pitch * height).CopyTo(ClipboardDib, 20);
                }
                catch (OutOfMemoryException) { ClipboardDib = null; }
            }
#endif
            row = new byte[stride + 1];
            byte[] signature = { 137,80,78,71,13,10,26,10 };
            output.Write(signature, 0, signature.Length);
            long header = Chunk("IHDR");
            BigEndian((uint)width);
            BigEndian((uint)height);
            byte[] format = { 8, 2, 0, 0, 0 }; // 8-bit RGB, no interlacing
            output.Write(format, 0, format.Length);
            EndChunk(header);
            lengthAt = Chunk("IDAT");
            // DeflateStream emits raw DEFLATE. PNG's IDAT adds the zlib envelope.
            output.WriteByte(0x78);
            output.WriteByte(0x01);
            compressed = new DeflateStream(output, CompressionLevel.Fastest, true);
        }

        public void AppendBand(byte[] rgb, int rows)
        {
            if (compressed == null || rows < 1 || rows > height - written || rgb.Length < checked(rows * stride))
                throw new InvalidDataException("Incomplete score band");
            for (int y = rows - 1; y >= 0; y--)
            {
                int src = y * stride;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (ClipboardDib != null)
                {
                    int at = 40 + (height - 1 - written) * pitch;
                    for (int i = 0; i < stride; i += 3)
                    {
                        ClipboardDib[at+i] = rgb[src+i+2];
                        ClipboardDib[at+i+1] = rgb[src+i+1];
                        ClipboardDib[at+i+2] = rgb[src+i];
                    }
                }
#endif
                row[0] = 1; // Sub filter keeps flat colours and antialiased text small.
                for (int i = 0; i < stride; ++i)
                    row[i+1] = unchecked((byte)(rgb[src+i] - (i < 3 ? 0 : rgb[src+i-3])));
                for (int i = 0; i < row.Length; i++)
                {
                    sum1 += row[i];
                    sum2 += sum1;
                }
                // At width <= 1080 each filtered row fits a 32-bit Adler update.
                sum1 %= 65521;
                sum2 %= 65521;
                compressed.Write(row, 0, row.Length);
                written++;
            }
        }

        public byte[] Finish()
        {
            if (written != height || compressed == null) throw new InvalidDataException("Missing score rows");
            compressed.Dispose();
            compressed = null;
            BigEndian((sum2 << 16) | sum1);
            EndChunk(lengthAt);
            EndChunk(Chunk("IEND"));
            return output.ToArray();
        }

        long Chunk(string name)
        {
            long pos = output.Position;
            BigEndian(0);
            foreach (char c in name) output.WriteByte((byte)c);
            return pos;
        }

        void EndChunk(long pos)
        {
            long end = output.Position;
            var bytes = output.GetBuffer();
            uint crc = uint.MaxValue;
            for (int i = checked((int)pos + 4); i < end; i++)
                crc = Checksums[(crc ^ bytes[i]) & 255] ^ (crc >> 8);
            BigEndian(~crc);
            output.Position = pos;
            BigEndian(checked((uint)(end - pos - 8)));
            output.Position = end + 4;
        }

        static uint[] BuildTable()
        {
            var values = new uint[256];
            for (uint i = 0; i < 256; ++i)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
                values[i] = value;
            }
            return values;
        }

        void BigEndian(uint value)
        {
            for (int shift = 24; shift >= 0; shift -= 8) output.WriteByte((byte)(value >> shift));
        }

        public void Dispose()
        {
            compressed?.Dispose();
            output.Dispose();
        }
    }
}
