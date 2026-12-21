using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>測試共用：章節預覽清單的所有列，跨分組依閱讀順序（不含左側另列的簡介）。</summary>
public static class PreviewRows
{
    public static List<TxtPreviewRow> Of(TxtPreviewBrowser browser) =>
        [.. browser.Groups.SelectMany((_, group) => browser.List(PreviewFilter.All, "", group).Items.OfType<TxtPreviewRow>())];
}
