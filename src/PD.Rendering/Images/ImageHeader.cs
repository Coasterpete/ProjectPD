using System.Buffers.Binary;

namespace PD.Rendering.Images;

internal readonly record struct ImageHeader(RasterImageFormat Format, int Width, int Height)
{
    internal static ImageHeader Read(ReadOnlySpan<byte> source)
    {
        if (source.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) { return Png(source); }
        if (source.StartsWith(new byte[] { 255, 216 })) { return Jpeg(source); }
        throw new AssetException(AssetFailure.UnsupportedFormat, "The image must be PNG or JPEG.");
    }

    private static ImageHeader Png(ReadOnlySpan<byte> source)
    {
        if (source.Length < 33 || !source[8..16].SequenceEqual(new byte[] { 0, 0, 0, 13, 73, 72, 68, 82 }))
        {
            throw Invalid();
        }

        uint width = BinaryPrimitives.ReadUInt32BigEndian(source[16..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(source[20..]);
        if (width > RasterImageDecoder.AxisLimit || height > RasterImageDecoder.AxisLimit)
        {
            throw new AssetException(AssetFailure.ResourceLimit, "PNG dimensions exceed the image limit.");
        }
        RasterImageDecoder.PixelBytes((int)width, (int)height);
        bool hasData = false;
        int offset = 8;
        while (source.Length - offset >= 12)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(source[offset..]);
            if (size > source.Length - offset - 12) { throw Invalid(); }
            int length = (int)size;
            ReadOnlySpan<byte> type = source.Slice(offset + 4, 4);
            uint expected = BinaryPrimitives.ReadUInt32BigEndian(source[(offset + 8 + length)..]);
            if (Crc(source.Slice(offset + 4, length + 4)) != expected) { throw Invalid(); }
            offset += length + 12;
            if (type.SequenceEqual("acTL"u8))
            {
                throw new AssetException(AssetFailure.UnsupportedFeature, "Animated PNG is outside the image subset.");
            }
            if (type.SequenceEqual("IDAT"u8)) { hasData = true; }
            if (type.SequenceEqual("IEND"u8))
            {
                if (length != 0 || !hasData || offset != source.Length) { throw Invalid(); }
                return new(RasterImageFormat.Png, (int)width, (int)height);
            }
        }
        throw Invalid();
    }

    private static ImageHeader Jpeg(ReadOnlySpan<byte> source)
    {
        int offset = 2;
        int width = 0, height = 0;
        bool scan = false, hasScan = false;
        while (offset < source.Length)
        {
            if (source[offset++] != 255)
            {
                if (scan) { continue; }
                throw Invalid();
            }
            while (offset < source.Length && source[offset] == 255) { offset++; }
            if (offset == source.Length) { throw Invalid(); }
            byte marker = source[offset++];
            if (scan && (marker == 0 || marker is >= 0xD0 and <= 0xD7)) { continue; }
            scan = false;
            if (marker == 0xD9)
            {
                if (!hasScan || width == 0 || offset != source.Length) { throw Invalid(); }
                return new(RasterImageFormat.Jpeg, width, height);
            }
            if (marker is 0 or 1 or >= 0xD0 and <= 0xD8 || source.Length - offset < 2) { throw Invalid(); }

            int length = BinaryPrimitives.ReadUInt16BigEndian(source[offset..]);
            if (length < 2 || length > source.Length - offset) { throw Invalid(); }
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (marker is not (0xC0 or 0xC1 or 0xC2))
                {
                    throw new AssetException(AssetFailure.UnsupportedFeature, "Unsupported JPEG frame coding.");
                }
                if (length < 8 || width != 0 || source[offset + 2] != 8) { throw Invalid(); }
                height = BinaryPrimitives.ReadUInt16BigEndian(source[(offset + 3)..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(source[(offset + 5)..]);
                RasterImageDecoder.PixelBytes(width, height);
            }
            if (marker == 0xDA)
            {
                if (width == 0 || length < 6) { throw Invalid(); }
                scan = hasScan = true;
            }
            offset += length;
        }
        throw Invalid();
    }

    private static AssetException Invalid() => new(AssetFailure.InvalidData, "Invalid or incomplete image container.");

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in data) { crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 255]; }
        return ~crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint entry = index;
            for (int bit = 0; bit < 8; bit++)
            {
                entry = (entry >> 1) ^ ((entry & 1) == 0 ? 0 : 0xEDB88320u);
            }
            table[index] = entry;
        }
        return table;
    }
}
