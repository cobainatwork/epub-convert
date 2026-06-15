# 直排 EPUB/MOBI 轉換器 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把簡體 EPUB 轉成繁體（台灣正體）直排的 EPUB，並可經 kindlegen.exe 另輸出直排 MOBI，提供 WPF 拖曳上傳介面。

**Architecture:** 邏輯集中在無 UI 相依的 `EpubVerticalConverter.Core` 類別庫，採管線式處理（載入 EPUB → 逐 XHTML 轉文字＋正規化標點 → 子集化字型 → 注入直排 CSS 與改 OPF → 重新打包 →（選用）kindlegen 產 MOBI）。`EpubVerticalConverter.App`（WPF）只做介面，`EpubVerticalConverter.Tests`（xUnit）測試 Core。

**Tech Stack:** C# / .NET 10（x64）、WPF、AngleSharp（XHTML DOM）、隨附 `hb-subset.exe`（字型子集化）與 `kindlegen.exe`（MOBI），既有 OpenCC kit（P/Invoke）。

**對應規格：** `docs/superpowers/specs/2026-06-15-epub-vertical-converter-design.md`

---

## 前置事實（執行前必讀）

1. **未安裝 .NET SDK**：本機只有執行階段（含 `Microsoft.WindowsDesktop.App 10.0.9`）。Task 0 第一步須安裝 .NET 10 SDK，否則 `dotnet` 任何建置指令都會失敗。
2. **已就緒資產**（勿重新下載）：
   - `kindlegen.exe`（專案根目錄，KindleGen v2.9）
   - `opencc-data\`（OpenCC x64 DLL＋`s2twp_jieba.json`＋`jieba_dict\`）
   - `assets\fonts\NotoSerifCJKtc-Regular.otf`、`assets\fonts\NotoSansCJKtc-Regular.otf`（含直排表）
   - `assets\hb-subset\hb-subset.exe`＋7 個依賴 DLL
   - `OpenCCConverter.cs`（既有 P/Invoke 綁定，namespace `OpenCCSharp`）
3. **平台必須 x64**：opencc.dll 為 64 位元；所有可執行專案與測試專案設 `<PlatformTarget>x64</PlatformTarget>`。
4. **每完成一個 Task 後 commit**；commit 訊息結尾加 `Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>`。

---

## File Structure

```
EpubVerticalConverter.sln
src\
  EpubVerticalConverter.Core\            (net10.0, x64) — 邏輯
    OpenCCSharp\OpenCCConverter.cs        既有，移入
    Convert\ICharConverter.cs             簡繁轉換抽象（利於測試）
    Convert\OpenCcCharConverter.cs        OpenCC 實作
    Convert\TextConverter.cs              只轉 XHTML 文字節點
    Convert\Cjk.cs                        CJK 字元判斷工具
    Convert\PunctuationNormalizer.cs      標點轉全形、引號、tcy
    Epub\EpubPackage.cs                   解壓/解析 OPF/重新打包
    Epub\PathUtil.cs                      相對路徑工具
    Css\VerticalCssInjector.cs            vertical.css + OPF 修改
    Fonts\FontSubsetter.cs                呼叫 hb-subset.exe
    Mobi\MobiExporter.cs                  呼叫 kindlegen.exe
    Pipeline\ConversionOptions.cs         選項與工具路徑
    Pipeline\ConversionPipeline.cs        串接
  EpubVerticalConverter.App\             (net10.0-windows, x64) — WPF UI
    App.xaml(.cs)
    MainWindow.xaml(.cs)
  EpubVerticalConverter.Tests\           (net10.0, x64) — xUnit
    TextConverterTests.cs
    PunctuationNormalizerTests.cs
    EpubPackageTests.cs
    VerticalCssInjectorTests.cs
    FontSubsetterTests.cs
    OpenCcCharConverterTests.cs
    PipelineIntegrationTests.cs
    TestData\ (產生最小 EPUB 的輔助)
assets\fonts\ , assets\hb-subset\ , kindlegen.exe , opencc-data\   (既有)
```

每個檔案單一職責；Core 不參考 WPF；Tests 只參考 Core。

---

## Task 0：安裝 SDK 與建立方案骨架

**Files:**
- Create: `EpubVerticalConverter.sln`、三個 `.csproj`、`Directory.Build.props`

- [ ] **Step 1：安裝 .NET 10 SDK**

Run（PowerShell）：
```powershell
winget install --id Microsoft.DotNet.SDK.10 -e --source winget
```
若 winget 不可用，從 https://dotnet.microsoft.com/download/dotnet/10.0 下載安裝。完成後**開新終端**。

- [ ] **Step 2：驗證 SDK**

Run: `dotnet --list-sdks`
Expected: 列出 `10.0.xxx`（有任一 10.0 SDK 即可）。

- [ ] **Step 3：建立方案與三專案**

Run（在專案根目錄）：
```powershell
dotnet new sln -n EpubVerticalConverter
dotnet new classlib -n EpubVerticalConverter.Core   -o src\EpubVerticalConverter.Core   -f net10.0
dotnet new wpf      -n EpubVerticalConverter.App    -o src\EpubVerticalConverter.App    -f net10.0-windows
dotnet new xunit    -n EpubVerticalConverter.Tests  -o src\EpubVerticalConverter.Tests  -f net10.0
dotnet sln add src\EpubVerticalConverter.Core src\EpubVerticalConverter.App src\EpubVerticalConverter.Tests
dotnet add src\EpubVerticalConverter.App   reference src\EpubVerticalConverter.Core
dotnet add src\EpubVerticalConverter.Tests reference src\EpubVerticalConverter.Core
dotnet add src\EpubVerticalConverter.Core  package AngleSharp
```
刪除範本產生的 `src\EpubVerticalConverter.Core\Class1.cs`。

- [ ] **Step 4：設定 x64（建立 `Directory.Build.props` 於專案根目錄）**

```xml
<Project>
  <PropertyGroup>
    <Platforms>x64</Platforms>
    <PlatformTarget>x64</PlatformTarget>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

- [ ] **Step 5：移入既有 OpenCC 綁定**

把 `OpenCCConverter.cs` 移到 `src\EpubVerticalConverter.Core\OpenCCSharp\OpenCCConverter.cs`（namespace 維持 `OpenCCSharp`）。

Run: `git mv OpenCCConverter.cs src\EpubVerticalConverter.Core\OpenCCSharp\OpenCCConverter.cs`

- [ ] **Step 6：建置確認**

Run: `dotnet build`
Expected: 三專案建置成功（0 errors）。

- [ ] **Step 7：Commit**

```powershell
git add -A
git commit -m "chore: scaffold solution (Core/App/Tests, x64, AngleSharp)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 1：CJK 字元判斷工具

**Files:**
- Create: `src\EpubVerticalConverter.Core\Convert\Cjk.cs`
- Test: `src\EpubVerticalConverter.Tests\CjkTests.cs`

- [ ] **Step 1：寫失敗測試**

```csharp
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class CjkTests
{
    [Theory]
    [InlineData('中', true)]
    [InlineData('。', true)]   // CJK 標點 U+3002
    [InlineData('Ａ', true)]   // 全形 A U+FF21
    [InlineData('A', false)]
    [InlineData('1', false)]
    [InlineData(' ', false)]
    public void IsCjk_classifies(char c, bool expected)
        => Assert.Equal(expected, Cjk.IsCjk(c));
}
```

- [ ] **Step 2：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~CjkTests`
Expected: FAIL（`Cjk` 不存在，編譯錯誤）。

- [ ] **Step 3：實作**

```csharp
namespace EpubVerticalConverter.Core.Convert;

/// <summary>判斷字元是否屬於「CJK 上下文」（用於標點轉全形的鄰接判斷）。</summary>
public static class Cjk
{
    public static bool IsCjk(char c)
    {
        // CJK 統一表意文字與擴充 A
        if (c >= '一' && c <= '鿿') return true;
        if (c >= '㐀' && c <= '䶿') return true;
        // 相容表意文字
        if (c >= '豈' && c <= '﫿') return true;
        // CJK 符號與標點（含 。「」（）等）U+3000–U+303F
        if (c >= '　' && c <= '〿') return true;
        // 全形 ASCII 與全形標點 U+FF00–U+FFEF
        if (c >= '＀' && c <= '￯') return true;
        return false;
    }
}
```

- [ ] **Step 4：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~CjkTests`
Expected: PASS。

- [ ] **Step 5：Commit**

```powershell
git add -A
git commit -m "feat: add CJK character classification util

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 2：ICharConverter 抽象與簡繁轉換實作

**Files:**
- Create: `src\EpubVerticalConverter.Core\Convert\ICharConverter.cs`
- Create: `src\EpubVerticalConverter.Core\Convert\OpenCcCharConverter.cs`
- Test: `src\EpubVerticalConverter.Tests\OpenCcCharConverterTests.cs`

說明：`ICharConverter` 讓 `TextConverter` 可用假物件單元測試；`OpenCcCharConverter` 包裝既有 `OpenCCConverter`，自身以整合測試驗證（需 opencc-data）。

- [ ] **Step 1：建立介面**

```csharp
namespace EpubVerticalConverter.Core.Convert;

/// <summary>純文字的簡→繁轉換抽象。</summary>
public interface ICharConverter
{
    string Convert(string input);
}
```

- [ ] **Step 2：寫整合測試（先失敗）**

```csharp
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class OpenCcCharConverterTests
{
    // opencc-data 由測試專案複製到輸出目錄（見 Step 5）
    private static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "opencc-data", "s2twp_jieba.json");

    [Fact]
    public void Converts_simplified_to_taiwan_traditional()
    {
        using var conv = new OpenCcCharConverter(ConfigPath);
        Assert.Equal("簡體軟體", conv.Convert("简体软件"));
    }
}
```

- [ ] **Step 3：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~OpenCcCharConverterTests`
Expected: FAIL（`OpenCcCharConverter` 不存在）。

- [ ] **Step 4：實作**

```csharp
using OpenCCSharp;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>以 OpenCC 實作簡→繁轉換；同一實例可重複轉換，用畢 Dispose。</summary>
public sealed class OpenCcCharConverter : ICharConverter, IDisposable
{
    private readonly OpenCCConverter _occ = new();

    public OpenCcCharConverter(string configPath)
    {
        if (!_occ.Open(configPath))
            throw new InvalidOperationException(
                $"OpenCC 開啟失敗（檢查 x64 與 opencc-data 同層）：{_occ.Error()}");
    }

    public string Convert(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        if (!_occ.Convert(input, out var output))
            throw new InvalidOperationException($"OpenCC 轉換失敗：{_occ.Error()}");
        return output;
    }

    public void Dispose() => _occ.Close();
}
```

- [ ] **Step 5：讓測試專案複製 opencc-data**

在 `src\EpubVerticalConverter.Tests\EpubVerticalConverter.Tests.csproj` 的 `<Project>` 內加入：
```xml
<ItemGroup>
  <None Include="..\..\opencc-data\**\*">
    <Link>opencc-data\%(RecursiveDir)%(Filename)%(Extension)</Link>
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

- [ ] **Step 6：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~OpenCcCharConverterTests`
Expected: PASS（`简体软件` → `簡體軟體`）。

- [ ] **Step 7：Commit**

```powershell
git add -A
git commit -m "feat: add ICharConverter and OpenCC-backed implementation

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 3：TextConverter（只轉 XHTML 文字節點）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Convert\TextConverter.cs`
- Test: `src\EpubVerticalConverter.Tests\TextConverterTests.cs`

- [ ] **Step 1：寫失敗測試（含假轉換器，驗證只動文字、保留標籤/屬性/實體）**

```csharp
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class TextConverterTests
{
    // 假轉換器：把「简」→「簡」、「体」→「體」，其餘原樣
    private sealed class FakeConv : ICharConverter
    {
        public string Convert(string input) =>
            input.Replace('简', '簡').Replace('体', '體');
    }

    private static string Run(string xhtml)
        => new TextConverter(new FakeConv()).ConvertHtml(xhtml);

    [Fact]
    public void Converts_text_but_preserves_tags_and_attributes()
    {
        var input = "<p class=\"简\">简体</p>";
        var output = Run(input);
        Assert.Contains("简体".Replace('简','簡').Replace('体','體'), output); // 「簡體」
        Assert.Contains("class=\"简\"", output);  // 屬性值不可被轉換
    }

    [Fact]
    public void Does_not_convert_script_or_style()
    {
        var input = "<style>.简{}</style><script>var 体=1;</script><p>简</p>";
        var output = Run(input);
        Assert.Contains(".简{}", output);        // style 內容不轉
        Assert.Contains("var 体=1;", output);    // script 內容不轉
        Assert.Contains("簡", output);            // 內文有轉
    }
}
```

- [ ] **Step 2：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~TextConverterTests`
Expected: FAIL（`TextConverter` 不存在）。

- [ ] **Step 3：實作**

```csharp
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>解析 XHTML，僅轉換文字節點（跳過 script/style），以 XHTML 形式序列化回字串。</summary>
public sealed class TextConverter
{
    private static readonly HashSet<string> Skip =
        new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    private readonly ICharConverter _conv;
    public TextConverter(ICharConverter conv) => _conv = conv;

    public string ConvertHtml(string xhtml)
    {
        var parser = new HtmlParser();
        var doc = parser.ParseDocument(xhtml);
        WalkAndConvert(doc.DocumentElement);
        return doc.ToHtml(XhtmlMarkupFormatter.Instance);
    }

    private void WalkAndConvert(INode node)
    {
        foreach (var child in node.ChildNodes.ToArray())
        {
            if (child.NodeType == NodeType.Text)
            {
                child.TextContent = _conv.Convert(child.TextContent);
            }
            else if (child.NodeType == NodeType.Element)
            {
                if (Skip.Contains(((IElement)child).LocalName)) continue;
                WalkAndConvert(child);
            }
        }
    }
}
```

- [ ] **Step 4：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~TextConverterTests`
Expected: PASS。

- [ ] **Step 5：Commit**

```powershell
git add -A
git commit -m "feat: TextConverter converts only XHTML text nodes

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 4：PunctuationNormalizer（標點轉全形＋引號＋tcy）

操作對象為 AngleSharp DOM 的文字節點。分三類規則（規格 4.3–4.6）：
- 引號：`“”‘’` → `「」『』`（apostrophe 守則：夾在拉丁字母間的 `’` 不轉）。
- 半形標點轉全形：僅當鄰接 CJK 且非數字/英文 token 內（`3.14`/`12:30`/`Mr.` 不轉）。
- 數字 tcy：連續 2–4 位數字以 `<span class="tcy">` 包裹（5 位以上與單一數字不包）。

**Files:**
- Create: `src\EpubVerticalConverter.Core\Convert\PunctuationNormalizer.cs`
- Test: `src\EpubVerticalConverter.Tests\PunctuationNormalizerTests.cs`

- [ ] **Step 1：寫失敗測試（引號）**

```csharp
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class PunctuationNormalizerTests
{
    private static string Run(string bodyHtml, bool fullWidth = true,
        bool tcy = true, bool quotes = true)
    {
        var doc = new HtmlParser().ParseDocument($"<body>{bodyHtml}</body>");
        new PunctuationNormalizer(fullWidth, tcy, quotes).Normalize(doc.Body!);
        return doc.Body!.InnerHtml;
    }

    [Fact]
    public void Converts_curly_quotes_to_corner_brackets()
    {
        Assert.Equal("他說「你好」。", Run("他說“你好”。", fullWidth:false, tcy:false));
    }

    [Fact]
    public void Keeps_apostrophe_between_latin_letters()
    {
        Assert.Equal("don't", Run("don't", fullWidth:false, tcy:false));
    }
}
```

- [ ] **Step 2：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~PunctuationNormalizerTests`
Expected: FAIL（`PunctuationNormalizer` 不存在）。

- [ ] **Step 3：實作（引號＋標點轉全形）**

```csharp
using System.Text;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直排標點正規化：引號改直角引號、半形標點上下文式轉全形、連續數字包 tcy。</summary>
public sealed class PunctuationNormalizer
{
    private readonly bool _fullWidth, _tcy, _quotes;

    public PunctuationNormalizer(bool fullWidthPunctuation, bool tcyDigits, bool normalizeQuotes)
    {
        _fullWidth = fullWidthPunctuation;
        _tcy = tcyDigits;
        _quotes = normalizeQuotes;
    }

    private static readonly Dictionary<char, char> HalfToFull = new()
    {
        ['!'] = '！', ['?'] = '？', [','] = '，', [':'] = '：',
        [';'] = '；', ['('] = '（', [')'] = '）', ['.'] = '。',
    };

    public void Normalize(INode root)
    {
        // 先處理文字（引號、標點轉全形），再做 tcy（會插入元素）
        foreach (var text in CollectTextNodes(root))
            text.TextContent = TransformText(text.TextContent);

        if (_tcy)
            foreach (var text in CollectTextNodes(root))
                WrapDigits(text);
    }

    private static List<IText> CollectTextNodes(INode node)
    {
        var list = new List<IText>();
        void Recurse(INode n)
        {
            foreach (var c in n.ChildNodes)
            {
                if (c is IText t) list.Add(t);
                else if (c is IElement e &&
                         !e.LocalName.Equals("script", StringComparison.OrdinalIgnoreCase) &&
                         !e.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
                    Recurse(c);
            }
        }
        Recurse(node);
        return list;
    }

    private string TransformText(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char? prev = i > 0 ? s[i - 1] : (char?)null;
            char? next = i + 1 < s.Length ? s[i + 1] : (char?)null;

            if (_quotes && TryQuote(c, prev, next, out char q)) { sb.Append(q); continue; }
            if (_fullWidth && TryFullWidth(c, prev, next, out char f)) { sb.Append(f); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool TryQuote(char c, char? prev, char? next, out char result)
    {
        result = c switch
        {
            '“' => '「', // “
            '”' => '」', // ”
            '‘' => '『', // ‘
            '’' => '』', // ’
            _ => '\0'
        };
        if (result == '\0') return false;
        // apostrophe 守則：’ 夾在拉丁字母間視為省略符，不轉
        if (c == '’' && IsLatin(prev) && IsLatin(next)) { result = c; return false; }
        return true;
    }

    private bool TryFullWidth(char c, char? prev, char? next, out char result)
    {
        result = '\0';
        if (!HalfToFull.TryGetValue(c, out var full)) return false;
        // 數字守則：. , : 兩側皆數字 → 視為小數/千分位/時間，不轉
        if ((c == '.' || c == ',' || c == ':') && IsDigit(prev) && IsDigit(next)) return false;
        // 上下文：至少一側鄰接 CJK 才轉；否則屬拉丁/數字 run，不轉
        if (!(IsCjkCtx(prev) || IsCjkCtx(next))) return false;
        result = full;
        return true;
    }

    private static bool IsLatin(char? c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    private static bool IsDigit(char? c) => c is >= '0' and <= '9';
    private static bool IsCjkCtx(char? c) => c.HasValue && Cjk.IsCjk(c.Value);

    // tcy 實作見 Step 6
    private void WrapDigits(IText text) => DigitWrapper.Wrap(text);
}
```

- [ ] **Step 4：執行確認引號測試通過**

Run: `dotnet test --filter FullyQualifiedName~PunctuationNormalizerTests`
Expected: 引號兩測試 PASS（tcy 測試尚未加；`DigitWrapper` 尚未實作會編譯失敗——下一步補）。

- [ ] **Step 5：加 tcy 失敗測試**

在 `PunctuationNormalizerTests` 增加：
```csharp
    [Fact]
    public void Wraps_two_to_four_digit_runs_with_tcy()
    {
        // 2024 為 4 位 → 包 tcy
        Assert.Equal("<span class=\"tcy\">2024</span>年", Run("2024年", fullWidth:false, quotes:false));
    }

    [Fact]
    public void Does_not_wrap_single_or_long_digits()
    {
        Assert.Equal("第5章", Run("第5章", fullWidth:false, quotes:false));        // 單一數字不包
        Assert.Equal("12345", Run("12345", fullWidth:false, quotes:false));        // 5 位不包
    }
```

- [ ] **Step 6：實作 DigitWrapper**

Create `src\EpubVerticalConverter.Core\Convert\DigitWrapper.cs`：
```csharp
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>把文字節點中連續 2–4 位數字以 &lt;span class="tcy"&gt; 包裹（縱中橫）。</summary>
internal static class DigitWrapper
{
    private static readonly Regex Run = new(@"\d{2,4}(?!\d)", RegexOptions.Compiled);

    public static void Wrap(IText text)
    {
        var s = text.TextContent;
        var matches = Run.Matches(s);
        if (matches.Count == 0) return;

        var doc = text.Owner!;
        var parent = text.Parent!;
        var frag = doc.CreateDocumentFragment();
        int pos = 0;
        foreach (Match m in matches)
        {
            if (m.Index > pos)
                frag.AppendChild(doc.CreateTextNode(s[pos..m.Index]));
            var span = doc.CreateElement("span");
            span.SetAttribute("class", "tcy");
            span.TextContent = m.Value;
            frag.AppendChild(span);
            pos = m.Index + m.Length;
        }
        if (pos < s.Length)
            frag.AppendChild(doc.CreateTextNode(s[pos..]));

        parent.ReplaceChild(frag, text);
    }
}
```
備註：正則 `\d{2,4}(?!\d)` 確保只配 2–4 位、且其後非數字（5 位以上整串不被截成 4 位）。單一數字（`\d{1}`）不配。

- [ ] **Step 7：執行確認全部通過**

Run: `dotnet test --filter FullyQualifiedName~PunctuationNormalizerTests`
Expected: 全 PASS（引號、apostrophe、tcy 2–4 位、單一/5 位不包）。

- [ ] **Step 8：加標點轉全形測試並確認**

增加：
```csharp
    [Fact]
    public void FullWidth_punctuation_only_next_to_cjk()
    {
        Assert.Equal("你好，世界！", Run("你好,世界!", tcy:false, quotes:false));   // 鄰接 CJK → 轉
        Assert.Equal("3.14", Run("3.14", tcy:false, quotes:false));                 // 小數不轉
        Assert.Equal("12:30", Run("12:30", tcy:false, quotes:false));               // 時間不轉
    }
```
Run: `dotnet test --filter FullyQualifiedName~PunctuationNormalizerTests`
Expected: 全 PASS。

- [ ] **Step 9：Commit**

```powershell
git add -A
git commit -m "feat: PunctuationNormalizer (quotes, context full-width, tcy digits)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 5：EpubPackage（解壓 / 解析 OPF / 重新打包）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Epub\PathUtil.cs`
- Create: `src\EpubVerticalConverter.Core\Epub\EpubPackage.cs`
- Test: `src\EpubVerticalConverter.Tests\EpubPackageTests.cs`
- Test helper: `src\EpubVerticalConverter.Tests\TestData\MinimalEpub.cs`

- [ ] **Step 1：建立最小 EPUB 產生器（測試輔助）**

Create `src\EpubVerticalConverter.Tests\TestData\MinimalEpub.cs`：
```csharp
using System.IO.Compression;
using System.Text;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>產生一個含一個內文檔與一張圖的最小合法 EPUB，回傳檔案路徑。</summary>
public static class MinimalEpub
{
    public static string Create(string dir, string bodyHtml = "<p>简体</p>")
    {
        var path = Path.Combine(dir, "sample.epub");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        Add(zip, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        Add(zip, "META-INF/container.xml",
            """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Add(zip, "OEBPS/content.opf",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="bid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="bid">urn:uuid:test</dc:identifier>
                <dc:title>樣本</dc:title><dc:language>zh-Hant</dc:language>
              </metadata>
              <manifest>
                <item id="c1" href="text/ch1.xhtml" media-type="application/xhtml+xml"/>
                <item id="img1" href="images/p.png" media-type="image/png"/>
              </manifest>
              <spine><itemref idref="c1"/></spine>
            </package>
            """);
        Add(zip, "OEBPS/text/ch1.xhtml",
            $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE html>
            <html xmlns="http://www.w3.org/1999/xhtml"><head><title>ch1</title></head>
            <body>{{bodyHtml}}</body></html>
            """);
        // 1x1 PNG
        var png = System.Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M8AAAMEAYHcuOEAAAAASUVORK5CYII=");
        var e = zip.CreateEntry("OEBPS/images/p.png");
        using (var s = e.Open()) s.Write(png);
        return path;
    }

    private static void Add(ZipArchive zip, string name, string content,
        CompressionLevel level = CompressionLevel.Optimal)
    {
        var e = zip.CreateEntry(name, level);
        using var s = e.Open();
        s.Write(Encoding.UTF8.GetBytes(content));
    }
}
```

- [ ] **Step 2：寫失敗測試**

```csharp
using System.IO.Compression;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class EpubPackageTests
{
    [Fact]
    public void Loads_opf_and_lists_content_documents_in_spine_order()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        using var pkg = EpubPackage.Load(epub);

        Assert.Single(pkg.ContentDocumentPaths);
        Assert.EndsWith("ch1.xhtml", pkg.ContentDocumentPaths[0].Replace('\\','/'));
        Assert.True(File.Exists(pkg.OpfPath));
    }

    [Fact]
    public void Save_repackages_with_mimetype_first_and_uncompressed()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        var outPath = Path.Combine(dir, "out.epub");
        using (var pkg = EpubPackage.Load(epub)) pkg.Save(outPath);

        using var zip = ZipFile.OpenRead(outPath);
        var first = zip.Entries[0];
        Assert.Equal("mimetype", first.FullName);
        Assert.Equal(first.Length, first.CompressedLength); // 未壓縮
        Assert.Contains(zip.Entries, e => e.FullName == "OEBPS/images/p.png"); // 圖片保留
    }
}
```

- [ ] **Step 3：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~EpubPackageTests`
Expected: FAIL（`EpubPackage` 不存在）。

- [ ] **Step 4：實作 PathUtil**

```csharp
namespace EpubVerticalConverter.Core.Epub;

internal static class PathUtil
{
    /// <summary>計算從 fromFile 所在目錄到 toFile 的 POSIX 相對路徑（用於 href）。</summary>
    public static string RelativeHref(string fromFile, string toFile)
    {
        var fromDir = Path.GetDirectoryName(Path.GetFullPath(fromFile))!;
        var rel = Path.GetRelativePath(fromDir, Path.GetFullPath(toFile));
        return rel.Replace('\\', '/');
    }
}
```

- [ ] **Step 5：實作 EpubPackage**

```csharp
using System.IO.Compression;
using System.Xml.Linq;

namespace EpubVerticalConverter.Core.Epub;

/// <summary>載入 EPUB 至暫存工作目錄、解析 OPF、列舉內文，並可重新打包。用畢 Dispose 清暫存。</summary>
public sealed class EpubPackage : IDisposable
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Cnt = "urn:oasis:names:tc:opendocument:xmlns:container";

    public string WorkDir { get; }
    public string OpfPath { get; }
    public XDocument OpfDoc { get; }
    public IReadOnlyList<string> ContentDocumentPaths { get; }

    private EpubPackage(string workDir, string opfPath, XDocument opf, List<string> content)
    {
        WorkDir = workDir; OpfPath = opfPath; OpfDoc = opf; ContentDocumentPaths = content;
    }

    public static EpubPackage Load(string epubPath)
    {
        var work = Directory.CreateTempSubdirectory("epubvc_").FullName;
        ZipFile.ExtractToDirectory(epubPath, work, overwriteFiles: true);

        var container = Path.Combine(work, "META-INF", "container.xml");
        if (!File.Exists(container))
            throw new InvalidDataException("非法 EPUB：缺少 META-INF/container.xml。");
        var cdoc = XDocument.Load(container);
        var full = cdoc.Descendants(Cnt + "rootfile").FirstOrDefault()?.Attribute("full-path")?.Value
                   ?? throw new InvalidDataException("非法 EPUB：container.xml 無 rootfile。");
        var opfPath = Path.Combine(work, full.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(opfPath))
            throw new InvalidDataException($"非法 EPUB：找不到 OPF（{full}）。");

        var opf = XDocument.Load(opfPath);
        var opfDir = Path.GetDirectoryName(opfPath)!;

        // manifest: id -> (href, mediaType)
        var items = opf.Descendants(Opf + "item")
            .ToDictionary(
                i => i.Attribute("id")!.Value,
                i => (href: i.Attribute("href")!.Value, type: i.Attribute("media-type")?.Value ?? ""));

        var content = new List<string>();
        foreach (var idref in opf.Descendants(Opf + "itemref")
                                  .Select(r => r.Attribute("idref")?.Value)
                                  .Where(v => v != null))
        {
            if (items.TryGetValue(idref!, out var it) && it.type == "application/xhtml+xml")
                content.Add(Path.GetFullPath(Path.Combine(opfDir, it.href.Replace('/', Path.DirectorySeparatorChar))));
        }
        return new EpubPackage(work, opfPath, opf, content);
    }

    /// <summary>把資源寫入 OPF 同層目錄並加入 manifest。回傳寫入檔的絕對路徑。</summary>
    public string AddResource(string fileName, byte[] data, string mediaType, string id)
    {
        var opfDir = Path.GetDirectoryName(OpfPath)!;
        var dest = Path.Combine(opfDir, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllBytes(dest, data);

        var manifest = OpfDoc.Descendants(Opf + "manifest").First();
        manifest.Add(new XElement(Opf + "item",
            new XAttribute("id", id),
            new XAttribute("href", fileName.Replace('\\', '/')),
            new XAttribute("media-type", mediaType)));
        return dest;
    }

    public void SaveOpf() => OpfDoc.Save(OpfPath);

    public void Save(string outputEpubPath)
    {
        if (File.Exists(outputEpubPath)) File.Delete(outputEpubPath);
        using var zip = ZipFile.Open(outputEpubPath, ZipArchiveMode.Create);

        // mimetype 必須第一且不壓縮
        var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var s = mime.Open())
            s.Write(System.Text.Encoding.ASCII.GetBytes("application/epub+zip"));

        foreach (var file in Directory.EnumerateFiles(WorkDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(WorkDir, file).Replace('\\', '/');
            if (rel == "mimetype") continue;
            zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    public void Dispose()
    {
        try { if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, recursive: true); }
        catch { /* 暫存清理失敗不致命 */ }
    }
}
```

- [ ] **Step 6：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~EpubPackageTests`
Expected: PASS（spine 順序、mimetype 第一且未壓縮、圖片保留）。

- [ ] **Step 7：Commit**

```powershell
git add -A
git commit -m "feat: EpubPackage load/parse-OPF/repackage with mimetype-first

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 6：VerticalCssInjector（vertical.css ＋ OPF 改寫）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Css\VerticalCssInjector.cs`
- Test: `src\EpubVerticalConverter.Tests\VerticalCssInjectorTests.cs`

- [ ] **Step 1：寫失敗測試**

```csharp
using System.Xml.Linq;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class VerticalCssInjectorTests
{
    [Fact]
    public void Sets_rtl_spine_primary_writing_mode_and_links_css()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        using var pkg = EpubPackage.Load(MinimalEpub.Create(dir));

        new VerticalCssInjector().Apply(pkg, fontFileName: "embedded.otf");

        // OPF：spine rtl + primary-writing-mode
        var opf = XDocument.Load(pkg.OpfPath);
        XNamespace o = "http://www.idpf.org/2007/opf";
        Assert.Equal("rtl", opf.Descendants(o + "spine").First().Attribute("page-progression-direction")?.Value);
        Assert.Contains(opf.Descendants(o + "meta"),
            m => m.Attribute("name")?.Value == "primary-writing-mode"
              && m.Attribute("content")?.Value == "vertical-rl");

        // 每個內文檔都 link 了 vertical.css
        var html = File.ReadAllText(pkg.ContentDocumentPaths[0]);
        Assert.Contains("vertical.css", html);
        // vertical.css 內含 writing-mode 與 @font-face
        var css = File.ReadAllText(Path.Combine(Path.GetDirectoryName(pkg.OpfPath)!, "vertical.css"));
        Assert.Contains("writing-mode: vertical-rl", css);
        Assert.Contains("embedded.otf", css);
    }
}
```

- [ ] **Step 2：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~VerticalCssInjectorTests`
Expected: FAIL（`VerticalCssInjector` 不存在）。

- [ ] **Step 3：實作**

```csharp
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;
using EpubVerticalConverter.Core.Epub;

namespace EpubVerticalConverter.Core.Css;

/// <summary>注入直排 vertical.css 並修改 OPF（spine rtl、primary-writing-mode、manifest）。</summary>
public sealed class VerticalCssInjector
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private static string Css(string fontFileName) =>
        $$"""
        html {
          -epub-writing-mode: vertical-rl;
          -webkit-writing-mode: vertical-rl;
          writing-mode: vertical-rl !important;
          -webkit-text-orientation: mixed;
          text-orientation: mixed;
          line-height: 1.7 !important;
          font-family: "EmbeddedTC", serif;
        }
        .tcy {
          -webkit-text-combine: horizontal;
          -epub-text-combine: horizontal;
          text-combine-upright: all;
        }
        img, svg { max-block-size: 100%; max-inline-size: 100%; height: auto; }
        @font-face { font-family: "EmbeddedTC"; src: url("{{fontFileName}}"); }
        """;

    public void Apply(EpubPackage pkg, string fontFileName)
    {
        var opfDir = Path.GetDirectoryName(pkg.OpfPath)!;

        // 1) 寫 vertical.css 並加入 manifest
        var cssPath = Path.Combine(opfDir, "vertical.css");
        File.WriteAllText(cssPath, Css(fontFileName));
        var manifest = pkg.OpfDoc.Descendants(Opf + "manifest").First();
        if (!manifest.Elements(Opf + "item").Any(i => i.Attribute("href")?.Value == "vertical.css"))
            manifest.Add(new XElement(Opf + "item",
                new XAttribute("id", "verticalcss"),
                new XAttribute("href", "vertical.css"),
                new XAttribute("media-type", "text/css")));

        // 2) spine page-progression-direction="rtl"
        pkg.OpfDoc.Descendants(Opf + "spine").First()
            .SetAttributeValue("page-progression-direction", "rtl");

        // 3) primary-writing-mode（EPUB3 property + Kindle 相容 name）
        var metadata = pkg.OpfDoc.Descendants(Opf + "metadata").First();
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("property", "primary-writing-mode"), "vertical-rl"));
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("name", "primary-writing-mode"),
            new XAttribute("content", "vertical-rl")));

        pkg.SaveOpf();

        // 4) 每個內文檔 head 末尾加 <link>（相對路徑）
        var parser = new HtmlParser();
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            var href = PathUtilProxy.RelativeHref(docPath, cssPath);
            var doc = parser.ParseDocument(File.ReadAllText(docPath));
            var head = doc.Head!;
            var link = doc.CreateElement("link");
            link.SetAttribute("rel", "stylesheet");
            link.SetAttribute("type", "text/css");
            link.SetAttribute("href", href);
            head.AppendChild(link);
            File.WriteAllText(docPath, doc.ToHtml(XhtmlMarkupFormatter.Instance));
        }
    }
}
```
備註：`PathUtilProxy.RelativeHref` 為 `Epub.PathUtil.RelativeHref` 的 internal 轉呼叫；因 `PathUtil` 為 internal，於 Core 內可直接呼叫 `EpubVerticalConverter.Core.Epub.PathUtil.RelativeHref`。實作時直接 `using EpubVerticalConverter.Core.Epub;` 後呼叫 `PathUtil.RelativeHref(...)`，刪除 `PathUtilProxy` 字樣。

- [ ] **Step 4：修正命名（移除 proxy 佔位）**

把上一步的 `PathUtilProxy.RelativeHref(docPath, cssPath)` 改為 `PathUtil.RelativeHref(docPath, cssPath)`，並在檔頭加 `using EpubVerticalConverter.Core.Epub;`。

- [ ] **Step 5：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~VerticalCssInjectorTests`
Expected: PASS。

- [ ] **Step 6：Commit**

```powershell
git add -A
git commit -m "feat: VerticalCssInjector (vertical.css + OPF rtl/primary-writing-mode)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 7：FontSubsetter（呼叫 hb-subset.exe）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Fonts\FontSubsetter.cs`
- Test: `src\EpubVerticalConverter.Tests\FontSubsetterTests.cs`

- [ ] **Step 1：讓測試專案複製 assets（fonts + hb-subset）**

在 `EpubVerticalConverter.Tests.csproj` 加：
```xml
<ItemGroup>
  <None Include="..\..\assets\**\*">
    <Link>assets\%(RecursiveDir)%(Filename)%(Extension)</Link>
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

- [ ] **Step 2：寫失敗測試（整合：實際跑 hb-subset 並斷言保留直排表）**

```csharp
using System.Text;
using EpubVerticalConverter.Core.Fonts;
using Xunit;

public class FontSubsetterTests
{
    private static string HbSubset => Path.Combine(AppContext.BaseDirectory, "assets", "hb-subset", "hb-subset.exe");
    private static string Serif => Path.Combine(AppContext.BaseDirectory, "assets", "fonts", "NotoSerifCJKtc-Regular.otf");

    [Fact]
    public void Subset_is_small_and_retains_vertical_tables()
    {
        var chars = new HashSet<char>("繁體中文「」。，2024".ToCharArray());
        var bytes = new FontSubsetter(HbSubset).Subset(Serif, chars);

        Assert.True(bytes.Length < 200_000, $"子集過大：{bytes.Length}");
        Assert.Equal(new byte[]{0x4F,0x54,0x54,0x4F}, bytes[..4]); // OTTO

        var blob = Encoding.Latin1.GetString(bytes);
        foreach (var tag in new[] { "vert", "vmtx", "VORG" })
            Assert.Contains(tag, blob); // 直排表存在
    }
}
```

- [ ] **Step 3：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~FontSubsetterTests`
Expected: FAIL（`FontSubsetter` 不存在）。

- [ ] **Step 4：實作**

```csharp
using System.Diagnostics;
using System.Text;

namespace EpubVerticalConverter.Core.Fonts;

/// <summary>以 hb-subset.exe 子集化字型，保留直排版面特性。</summary>
public sealed class FontSubsetter
{
    private readonly string _hbSubsetExe;
    public FontSubsetter(string hbSubsetExePath) => _hbSubsetExe = hbSubsetExePath;

    /// <summary>回傳子集化後字型的位元組。chars 為全書使用到的字元集合。</summary>
    public byte[] Subset(string sourceFontPath, IReadOnlyCollection<char> chars)
    {
        if (!File.Exists(_hbSubsetExe))
            throw new FileNotFoundException($"找不到 hb-subset.exe：{_hbSubsetExe}");

        // 字元寫成 UTF-8（無 BOM）text-file，避免命令列過長
        var textFile = Path.GetTempFileName();
        var outFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(textFile, new string(chars.ToArray()), new UTF8Encoding(false));

            var psi = new ProcessStartInfo(_hbSubsetExe)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(sourceFontPath);
            psi.ArgumentList.Add($"--text-file={textFile}");
            psi.ArgumentList.Add("--layout-features=*");
            psi.ArgumentList.Add($"--output-file={outFile}");

            using var p = Process.Start(psi)!;
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException($"hb-subset 失敗（exit {p.ExitCode}）：{stderr}");

            return File.ReadAllBytes(outFile);
        }
        finally
        {
            File.Delete(textFile);
            File.Delete(outFile);
        }
    }
}
```

- [ ] **Step 5：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~FontSubsetterTests`
Expected: PASS（子集 < 200 KB、OTTO、含 vert/vmtx/VORG）。

- [ ] **Step 6：Commit**

```powershell
git add -A
git commit -m "feat: FontSubsetter via bundled hb-subset.exe (retains vertical tables)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 8：MobiExporter（呼叫 kindlegen.exe）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Mobi\MobiExporter.cs`
- Test: `src\EpubVerticalConverter.Tests\MobiExporterTests.cs`

- [ ] **Step 1：寫失敗測試（整合：用 kindlegen 把最小 EPUB 轉 mobi）**

kindlegen.exe 在專案根目錄；測試以相對路徑定位（從測試輸出目錄回推三層到專案根）。
```csharp
using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class MobiExporterTests
{
    private static string KindleGen()
    {
        // bin\Debug\net10.0 → 專案根
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return Path.Combine(root, "kindlegen.exe");
    }

    [Fact]
    public void Produces_mobi_from_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        var mobi = new MobiExporter(KindleGen()).Convert(epub);

        Assert.True(File.Exists(mobi));
        Assert.True(new FileInfo(mobi).Length > 0);
    }
}
```

- [ ] **Step 2：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~MobiExporterTests`
Expected: FAIL（`MobiExporter` 不存在）。

- [ ] **Step 3：實作**

```csharp
using System.Diagnostics;

namespace EpubVerticalConverter.Core.Mobi;

/// <summary>以 kindlegen.exe 把 EPUB 轉為 MOBI。</summary>
public sealed class MobiExporter
{
    private readonly string _kindleGenExe;
    public MobiExporter(string kindleGenExePath) => _kindleGenExe = kindleGenExePath;

    /// <summary>回傳產生的 .mobi 路徑（與輸入 EPUB 同目錄、同檔名）。</summary>
    public string Convert(string epubPath)
    {
        if (!File.Exists(_kindleGenExe))
            throw new FileNotFoundException($"找不到 kindlegen.exe：{_kindleGenExe}");

        var outName = Path.GetFileNameWithoutExtension(epubPath) + ".mobi";
        var psi = new ProcessStartInfo(_kindleGenExe)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(epubPath);
        psi.ArgumentList.Add("-c1");          // 標準壓縮
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outName);        // 注意：kindlegen 要求 -o 僅檔名，輸出於輸入同目錄

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();

        var mobiPath = Path.Combine(Path.GetDirectoryName(epubPath)!, outName);
        // kindlegen 對警告回傳 exit 1 但仍產出檔案；僅在「無輸出檔」時視為失敗
        if (!File.Exists(mobiPath))
            throw new InvalidOperationException(
                $"kindlegen 未產生 MOBI（exit {p.ExitCode}）。\n{stdout}\n{stderr}");
        return mobiPath;
    }
}
```
備註：KindleGen 對警告（如缺 cover）回傳 exit code 1 但仍產生檔案，故以「輸出檔是否存在」判定成敗，而非僅看 exit code。

- [ ] **Step 4：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~MobiExporterTests`
Expected: PASS（產生非空 .mobi）。

- [ ] **Step 5：Commit**

```powershell
git add -A
git commit -m "feat: MobiExporter via bundled kindlegen.exe

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 9：ConversionOptions ＋ ConversionPipeline（串接）

**Files:**
- Create: `src\EpubVerticalConverter.Core\Pipeline\ConversionOptions.cs`
- Create: `src\EpubVerticalConverter.Core\Pipeline\ConversionPipeline.cs`
- Test: `src\EpubVerticalConverter.Tests\PipelineIntegrationTests.cs`

- [ ] **Step 1：建立 ConversionOptions**

```csharp
namespace EpubVerticalConverter.Core.Pipeline;

public enum FontChoice { Serif, Sans }

/// <summary>轉換行為選項。</summary>
public sealed class ConversionOptions
{
    public bool OutputEpub { get; init; } = true;
    public bool OutputMobi { get; init; } = false;
    public FontChoice Font { get; init; } = FontChoice.Serif;
    public bool FullWidthPunctuation { get; init; } = true;
    public bool TcyDigits { get; init; } = true;
    public bool NormalizeQuotes { get; init; } = true;
}

/// <summary>外部工具與資產的絕對路徑（由 App 注入；測試指向輸出目錄下的 assets）。</summary>
public sealed record Toolset(
    string OpenCcConfigPath,
    string HbSubsetExePath,
    string KindleGenExePath,
    string SerifFontPath,
    string SansFontPath);
```

- [ ] **Step 2：建立結果型別與失敗測試**

```csharp
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using System.IO.Compression;
using Xunit;

public class PipelineIntegrationTests
{
    private static Toolset Tools()
    {
        var bin = AppContext.BaseDirectory;
        var root = Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", ".."));
        return new Toolset(
            OpenCcConfigPath: Path.Combine(bin, "opencc-data", "s2twp_jieba.json"),
            HbSubsetExePath:  Path.Combine(bin, "assets", "hb-subset", "hb-subset.exe"),
            KindleGenExePath: Path.Combine(root, "kindlegen.exe"),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.otf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.otf"));
    }

    [Fact]
    public void Full_pipeline_produces_vertical_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>他说“简体软件”2024年。</p>");
        var outEpub = Path.Combine(dir, "out.epub");

        var opts = new ConversionOptions { OutputEpub = true, OutputMobi = false };
        new ConversionPipeline(Tools()).Run(epub, outEpub, opts, new Progress<string>());

        using var zip = ZipFile.OpenRead(outEpub);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("embedded.otf"));

        // 內文：簡轉繁 + 直角引號 + tcy
        var ch1 = zip.Entries.First(e => e.FullName.EndsWith("ch1.xhtml"));
        using var r = new StreamReader(ch1.Open());
        var html = r.ReadToEnd();
        Assert.Contains("簡體軟體", html);
        Assert.Contains("「", html);
        Assert.Contains("class=\"tcy\">2024", html);
    }
}
```

- [ ] **Step 3：執行確認失敗**

Run: `dotnet test --filter FullyQualifiedName~PipelineIntegrationTests`
Expected: FAIL（`ConversionPipeline` 不存在）。

- [ ] **Step 4：實作 ConversionPipeline**

```csharp
using System.Text;
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Core.Fonts;
using EpubVerticalConverter.Core.Mobi;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>串接整個直排轉換流程。</summary>
public sealed class ConversionPipeline
{
    private readonly Toolset _tools;
    public ConversionPipeline(Toolset tools) => _tools = tools;

    public void Run(string inputEpub, string outputEpub, ConversionOptions opts, IProgress<string> progress)
    {
        progress.Report("載入 EPUB…");
        using var pkg = EpubPackage.Load(inputEpub);

        using var conv = new OpenCcCharConverter(_tools.OpenCcConfigPath);
        var textConv = new TextConverter(conv);
        var punct = new PunctuationNormalizer(opts.FullWidthPunctuation, opts.TcyDigits, opts.NormalizeQuotes);
        var parser = new HtmlParser();
        var usedChars = new HashSet<char>();

        progress.Report("轉換內文…");
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            // 1) 簡轉繁（只動文字節點）
            var converted = textConv.ConvertHtml(File.ReadAllText(docPath));
            // 2) 標點正規化（在 DOM 上做，含 tcy 插入 span）
            var doc = parser.ParseDocument(converted);
            punct.Normalize(doc.Body!);
            var finalHtml = doc.ToHtml(XhtmlMarkupFormatter.Instance);
            File.WriteAllText(docPath, finalHtml);
            // 3) 蒐集字碼
            foreach (var ch in doc.Body!.TextContent) usedChars.Add(ch);
        }

        progress.Report("子集化字型…");
        var srcFont = opts.Font == FontChoice.Serif ? _tools.SerifFontPath : _tools.SansFontPath;
        var subset = new FontSubsetter(_tools.HbSubsetExePath).Subset(srcFont, usedChars);
        pkg.AddResource("embedded.otf", subset, "font/otf", "embeddedfont");
        pkg.SaveOpf();

        progress.Report("注入直排樣式…");
        new VerticalCssInjector().Apply(pkg, "embedded.otf");

        progress.Report("打包 EPUB…");
        pkg.Save(outputEpub);

        if (opts.OutputMobi)
        {
            progress.Report("產生 MOBI…");
            new MobiExporter(_tools.KindleGenExePath).Convert(outputEpub);
        }
        progress.Report("完成。");
    }
}
```
備註：字碼蒐集用各內文檔的 `Body.TextContent`，已涵蓋轉換後的全部字元（含全形標點與數字）。`AddResource` 已加 manifest，`VerticalCssInjector` 不再重複加字型項目。

- [ ] **Step 5：執行確認通過**

Run: `dotnet test --filter FullyQualifiedName~PipelineIntegrationTests`
Expected: PASS（輸出 EPUB 含 vertical.css、embedded.otf；內文「簡體軟體」「「」」「tcy 2024」）。

- [ ] **Step 6：加 MOBI 整合測試並確認**

增加：
```csharp
    [Fact]
    public void Pipeline_with_mobi_produces_mobi_file()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体2024</p>");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputMobi = true }, new Progress<string>());
        Assert.True(File.Exists(Path.Combine(dir, "out.mobi")));
    }
```
Run: `dotnet test --filter FullyQualifiedName~PipelineIntegrationTests`
Expected: 全 PASS。

- [ ] **Step 7：Commit**

```powershell
git add -A
git commit -m "feat: ConversionPipeline wiring end-to-end (epub + optional mobi)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 10：WPF UI（拖曳上傳、選項、進度、結果）

UI 不做 TDD，完成後以 Task 11 人工驗證。

**Files:**
- Modify: `src\EpubVerticalConverter.App\EpubVerticalConverter.App.csproj`（複製資產到輸出）
- Replace: `src\EpubVerticalConverter.App\MainWindow.xaml`(.cs)

- [ ] **Step 1：App 複製資產到輸出目錄**

在 `EpubVerticalConverter.App.csproj` 加：
```xml
<ItemGroup>
  <None Include="..\..\opencc-data\**\*"><Link>opencc-data\%(RecursiveDir)%(Filename)%(Extension)</Link><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
  <None Include="..\..\assets\**\*"><Link>assets\%(RecursiveDir)%(Filename)%(Extension)</Link><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
  <None Include="..\..\kindlegen.exe"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
</ItemGroup>
```

- [ ] **Step 2：MainWindow.xaml**

```xml
<Window x:Class="EpubVerticalConverter.App.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="直排 EPUB/MOBI 轉換器" Height="520" Width="640">
  <Grid Margin="16" AllowDrop="True" Drop="OnDrop" DragOver="OnDragOver">
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto"/><RowDefinition Height="Auto"/>
      <RowDefinition Height="Auto"/><RowDefinition Height="Auto"/>
      <RowDefinition Height="*"/><RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>

    <Border Grid.Row="0" BorderBrush="#888" BorderThickness="2" Padding="24"
            Background="#FAFAFA" CornerRadius="6">
      <StackPanel>
        <TextBlock Text="把簡體 EPUB 拖曳到這裡，或點「瀏覽」" HorizontalAlignment="Center"/>
        <TextBlock x:Name="FileLabel" Text="（尚未選擇檔案）" HorizontalAlignment="Center"
                   Margin="0,8,0,0" FontWeight="Bold"/>
        <Button Content="瀏覽…" Width="100" Margin="0,12,0,0" Click="OnBrowse"/>
      </StackPanel>
    </Border>

    <StackPanel Grid.Row="1" Orientation="Horizontal" Margin="0,16,0,0">
      <TextBlock Text="輸出：" VerticalAlignment="Center"/>
      <CheckBox x:Name="ChkEpub" Content="EPUB" IsChecked="True" Margin="8,0"/>
      <CheckBox x:Name="ChkMobi" Content="MOBI" Margin="8,0"/>
      <TextBlock Text="字型：" VerticalAlignment="Center" Margin="24,0,0,0"/>
      <RadioButton x:Name="RbSerif" Content="宋體" IsChecked="True" Margin="8,0" GroupName="font"/>
      <RadioButton x:Name="RbSans"  Content="黑體" Margin="8,0" GroupName="font"/>
    </StackPanel>

    <StackPanel Grid.Row="2" Orientation="Horizontal" Margin="0,8,0,0">
      <CheckBox x:Name="ChkFullWidth" Content="標點轉全形" IsChecked="True" Margin="0,0,12,0"/>
      <CheckBox x:Name="ChkTcy" Content="數字縱中橫" IsChecked="True" Margin="0,0,12,0"/>
      <CheckBox x:Name="ChkQuotes" Content="引號正規化" IsChecked="True"/>
    </StackPanel>

    <Button Grid.Row="3" x:Name="BtnConvert" Content="開始轉換" Height="36"
            Margin="0,16,0,0" Click="OnConvert" IsEnabled="False"/>

    <TextBox Grid.Row="4" x:Name="Log" Margin="0,12,0,0" IsReadOnly="True"
             VerticalScrollBarVisibility="Auto" TextWrapping="Wrap"/>

    <Button Grid.Row="5" x:Name="BtnOpenFolder" Content="開啟輸出資料夾"
            Margin="0,8,0,0" Click="OnOpenFolder" IsEnabled="False" HorizontalAlignment="Left"/>
  </Grid>
</Window>
```

- [ ] **Step 3：MainWindow.xaml.cs**

```csharp
using System.Diagnostics;
using System.IO;
using System.Windows;
using EpubVerticalConverter.Core.Pipeline;
using Microsoft.Win32;

namespace EpubVerticalConverter.App;

public partial class MainWindow : Window
{
    private string? _input;
    private string? _outputDir;

    public MainWindow() => InitializeComponent();

    private static string Base => AppContext.BaseDirectory;
    private static Toolset Tools() => new(
        OpenCcConfigPath: Path.Combine(Base, "opencc-data", "s2twp_jieba.json"),
        HbSubsetExePath:  Path.Combine(Base, "assets", "hb-subset", "hb-subset.exe"),
        KindleGenExePath: Path.Combine(Base, "kindlegen.exe"),
        SerifFontPath:    Path.Combine(Base, "assets", "fonts", "NotoSerifCJKtc-Regular.otf"),
        SansFontPath:     Path.Combine(Base, "assets", "fonts", "NotoSansCJKtc-Regular.otf"));

    private void OnDragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            SetInput(files[0]);
    }

    private void OnBrowse(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "EPUB 檔 (*.epub)|*.epub" };
        if (dlg.ShowDialog() == true) SetInput(dlg.FileName);
    }

    private void SetInput(string path)
    {
        if (!path.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("請選擇 .epub 檔。"); return;
        }
        _input = path;
        FileLabel.Text = Path.GetFileName(path);
        BtnConvert.IsEnabled = true;
    }

    private async void OnConvert(object s, RoutedEventArgs e)
    {
        if (_input is null) return;
        BtnConvert.IsEnabled = false;
        Log.Clear();

        var opts = new ConversionOptions
        {
            OutputEpub = ChkEpub.IsChecked == true,
            OutputMobi = ChkMobi.IsChecked == true,
            Font = RbSans.IsChecked == true ? FontChoice.Sans : FontChoice.Serif,
            FullWidthPunctuation = ChkFullWidth.IsChecked == true,
            TcyDigits = ChkTcy.IsChecked == true,
            NormalizeQuotes = ChkQuotes.IsChecked == true,
        };
        var dir = Path.GetDirectoryName(_input)!;
        var outEpub = Path.Combine(dir, Path.GetFileNameWithoutExtension(_input) + ".vertical.epub");
        var progress = new Progress<string>(m => Log.AppendText(m + Environment.NewLine));

        try
        {
            await Task.Run(() => new ConversionPipeline(Tools()).Run(_input, outEpub, opts, progress));
            _outputDir = dir;
            BtnOpenFolder.IsEnabled = true;
            Log.AppendText("輸出完成於：" + dir + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Log.AppendText("\nStatus：失敗\nRoot Cause：" + ex.Message + "\n");
        }
        finally { BtnConvert.IsEnabled = true; }
    }

    private void OnOpenFolder(object s, RoutedEventArgs e)
    {
        if (_outputDir is not null) Process.Start("explorer.exe", _outputDir);
    }
}
```

- [ ] **Step 4：建置並執行**

Run: `dotnet build`
Expected: 成功。
Run: `dotnet run --project src\EpubVerticalConverter.App`
Expected: 視窗開啟。

- [ ] **Step 5：Commit**

```powershell
git add -A
git commit -m "feat: WPF UI (drag-drop, options, progress)

Co-Authored-By: Claude Opus 4.8 (1M context) <noreply@anthropic.com>"
```

---

## Task 11：人工驗證（規格 8.3）

- [ ] **Step 1：用真實簡體 EPUB 跑一次**，勾選 EPUB＋MOBI、宋體。
- [ ] **Step 2：以直排相容閱讀器**（如 Thorium / Apple Books）開啟輸出 EPUB，確認：
  - 文字為繁體；直排、由右向左翻頁。
  - 標點直立（句號、引號、括號不躺下）。
  - 連續數字（年份）橫向並排（縱中橫）。
  - 英文單字旋轉（符合預期）。
  - 圖片正常顯示、不溢出。
  - 行距正常（無過寬直行）。
- [ ] **Step 3：以 Kindle Previewer 3 開啟 .mobi**，確認直排、右翻頁、圖片。
- [ ] **Step 4：把任何 UI/CSS 微調補成新 Task** 或直接修正後 commit。

---

## Self-Review 紀錄（撰寫者自查）

- **Spec coverage**：規格 3–9 節皆有對應 Task（簡繁 Task 2、文字保留 Task 3、標點/引號/tcy Task 4、EPUB 解析打包/圖片保留 Task 5、直排 CSS/OPF Task 6、字型子集保留直排表 Task 7、MOBI Task 8、串接 Task 9、UI Task 10、人工驗證 Task 11）。
- **Placeholder scan**：Task 6 曾出現 `PathUtilProxy` 佔位，已於 Step 4 明確要求改為 `PathUtil.RelativeHref` 並補 using，非殘留 TODO。
- **Type consistency**：`Toolset`、`ConversionOptions`、`FontChoice`、`EpubPackage.AddResource/SaveOpf/Save`、`VerticalCssInjector.Apply(pkg, fontFileName)`、`FontSubsetter.Subset`、`MobiExporter.Convert` 在各 Task 間簽章一致。
- **已知待執行確認**：`AngleSharp.Xhtml.XhtmlMarkupFormatter.Instance` 與 `font/otf` media-type 於 Task 3/6/9 使用；若該型別命名於所用 AngleSharp 版本有出入，於 Task 3 Step 4 首次失敗時依編譯訊息修正（屬執行期微調，不影響架構）。
