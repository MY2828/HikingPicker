using System.Buffers.Binary;

namespace HikingPicker.DAL;

/// <summary>
/// 只读文件头拿图片像素尺寸，不解码整张图、不依赖任何 UI 框架。
/// 用来把搜索结果里的缩略图 / 错误页挡在「高清图片」之外。
/// </summary>
public static class ImageProbe
{
    public static (int Width, int Height) ReadSize(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[32];
            if (stream.Read(head) < 32) return (0, 0);
            stream.Position = 0;

            // PNG: 8 字节签名 + IHDR 里的两个大端 32 位
            if (head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47)
                return (ReadBE32(head[16..20]), ReadBE32(head[20..24]));

            // GIF / BMP
            if (head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46)
                return (BinaryPrimitives.ReadInt16LittleEndian(head[6..8]), BinaryPrimitives.ReadInt16LittleEndian(head[8..10]));
            if (head[0] == 0x42 && head[1] == 0x4D)
                return (BinaryPrimitives.ReadInt32LittleEndian(head[18..22]), Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(head[22..26])));

            // WEBP: RIFF....WEBP + chunk 名
            if (head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46 &&
                head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50)
            {
                var chunk = System.Text.Encoding.ASCII.GetString(head[12..16]);
                if (chunk == "VP8X")
                    return (ReadLE24(head[24..27]) + 1, ReadLE24(head[27..30]) + 1);
                if (chunk == "VP8 " && head[23] == 0x9d && head[24] == 0x01 && head[25] == 0x2a)
                    return (BinaryPrimitives.ReadUInt16LittleEndian(head[26..28]) & 0x3FFF,
                            BinaryPrimitives.ReadUInt16LittleEndian(head[28..30]) & 0x3FFF);
                if (chunk == "VP8L" && head[20] == 0x2f)
                {
                    uint bits = BinaryPrimitives.ReadUInt32LittleEndian(head[21..25]);
                    return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
                }
            }

            // JPEG: 逐段跳到 SOF 标记
            if (head[0] == 0xFF && head[1] == 0xD8) return ReadJpegSize(stream);
        }
        catch (Exception)
        {
            // 损坏文件一律当尺寸未知，由调用方跳过
        }
        return (0, 0);
    }

    private static (int Width, int Height) ReadJpegSize(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        reader.ReadByte(); reader.ReadByte();               // SOI
        while (stream.Position + 4 < stream.Length)
        {
            if (reader.ReadByte() != 0xFF) continue;
            int marker;
            do { marker = reader.ReadByte(); } while (marker == 0xFF);
            if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD9) continue;
            if (marker == 0xDA) break;                      // SOS 之后就是压缩数据

            var length = (reader.ReadByte() << 8) | reader.ReadByte();
            if (length < 2) break;
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                reader.ReadByte();                          // 精度
                int h = (reader.ReadByte() << 8) | reader.ReadByte();
                int w = (reader.ReadByte() << 8) | reader.ReadByte();
                return (w, h);
            }
            stream.Position += length - 2;
        }
        return (0, 0);
    }

    private static int ReadBE32(Span<byte> b) => (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    private static int ReadLE24(Span<byte> b) => b[0] | (b[1] << 8) | (b[2] << 16);
}
