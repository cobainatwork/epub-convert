namespace EpubVerticalConverter.Core.Txt;

/// <summary>TXT 旁與來源檔名（去副檔名）相同的封面圖。<see cref="MediaType"/> 依檔頭判斷，不看副檔名。</summary>
internal sealed record TxtCover(string ImagePath, string MediaType)
{
    // 多張並存時依此順序取第一個（規格 §7.2）
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];

    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>書裡的封面圖檔名，副檔名依實際格式。</summary>
    public string FileName => MediaType == "image/png" ? "cover.png" : "cover.jpg";

    /// <summary>找不到同名圖片，或圖片讀不到、不是 JPEG 或 PNG 時回傳 null；後兩者會在記錄區提示。</summary>
    public static TxtCover? Find(string txtPath, IProgress<string> progress)
    {
        var image = SameNamedImage(txtPath);
        if (image is null)
            return null;

        var name = Path.GetFileName(image);
        byte[] header;
        try
        {
            header = ReadHeader(image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            progress.Report($"  提示：封面圖「{name}」讀不到（{ex.Message}），這本不使用封面。");
            return null;
        }

        if (header.AsSpan().StartsWith(JpegSignature))
            return new TxtCover(image, "image/jpeg");
        if (header.AsSpan().StartsWith(PngSignature))
            return new TxtCover(image, "image/png");
        progress.Report($"  提示：封面圖「{name}」不是 JPEG 或 PNG，這本不使用封面。");
        return null;
    }

    private static string? SameNamedImage(string txtPath)
    {
        var stem = Path.GetFileNameWithoutExtension(txtPath);
        var sameName = Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(txtPath))!)
            .Where(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Extensions
            .Select(ext => sameName.FirstOrDefault(f => Path.GetExtension(f).Equals(ext, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(f => f is not null);
    }

    private static byte[] ReadHeader(string path)
    {
        using var stream = File.OpenRead(path);
        var header = new byte[PngSignature.Length];
        return header[..stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false)];
    }
}
