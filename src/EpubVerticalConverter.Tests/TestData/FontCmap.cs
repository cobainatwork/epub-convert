using System.Buffers.Binary;
using System.Text;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>讀出 TrueType 字型實際收錄的碼位，供測試確認子集字型沒有缺字。</summary>
public static class FontCmap
{
    private const int SegmentedCoverageFormat = 12;   // 唯一能表示 BMP 以外碼位的常用 cmap 格式

    /// <summary>字型 cmap（format 12）涵蓋的全部碼位。字型沒有 format 12 子表時丟例外，避免把「讀不到」誤判成「缺字」。</summary>
    public static HashSet<int> CodePoints(byte[] font)
    {
        // cmap 表：version(2) numTables(2)，接著每筆 8 位元組的編碼紀錄 platformID(2) encodingID(2) offset(4)
        var cmap = TableOffset(font, "cmap");
        int subtableCount = U16(font, cmap + 2);
        for (var i = 0; i < subtableCount; i++)
        {
            var encodingRecord = cmap + 4 + i * 8;
            var subtable = cmap + (int)U32(font, encodingRecord + 4);
            if (U16(font, subtable) == SegmentedCoverageFormat)
                return GroupedCodePoints(font, subtable);
        }
        throw new InvalidDataException("字型沒有 cmap format 12 子表。");
    }

    private static HashSet<int> GroupedCodePoints(byte[] font, int subtable)
    {
        // format 12 子表：16 位元組表頭（numGroups 在 +12），接著每筆 12 位元組的 startCharCode(4) endCharCode(4) startGlyphID(4)
        var codePoints = new HashSet<int>();
        var groupCount = (int)U32(font, subtable + 12);
        for (var g = 0; g < groupCount; g++)
        {
            var group = subtable + 16 + g * 12;
            uint first = U32(font, group), last = U32(font, group + 4);
            for (var codePoint = first; codePoint <= last; codePoint++)
                codePoints.Add((int)codePoint);
        }
        return codePoints;
    }

    private static int TableOffset(byte[] font, string tag)
    {
        // 字型檔頭 12 位元組（numTables 在 +4），接著每筆 16 位元組的表紀錄 tag(4) checksum(4) offset(4) length(4)
        int tableCount = U16(font, 4);
        for (var i = 0; i < tableCount; i++)
        {
            var record = 12 + i * 16;
            if (Encoding.ASCII.GetString(font, record, 4) == tag)
                return (int)U32(font, record + 8);
        }
        throw new InvalidDataException($"字型沒有 {tag} 表。");
    }

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
}
