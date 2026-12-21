using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>測試共用：目錄攤成「依深度縮排＋標題」，上層章節加「*」，用來看目錄的巢狀。</summary>
public static class TocTree
{
    public static List<string> Of(IEnumerable<TocEntry> entries) => [.. Lines(entries, 0)];

    private static IEnumerable<string> Lines(IEnumerable<TocEntry> entries, int depth) =>
        entries.SelectMany(e => Lines(e.Children, depth + 1).Prepend(new string(' ', depth * 2) + e.Title + (e.Chapter?.IsUpper == true ? "*" : "")));
}
