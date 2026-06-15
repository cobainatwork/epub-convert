# OpenCC 複用包（opencc-kit）

把本資料夾整包帶進任何新的 C# 專案，即可使用與 ConvertZZ 相同的 OpenCC 1.3.1 簡繁轉換引擎（含 Jieba 分詞）。引擎為官方 OpenCC 1.3.1，`opencc.dll` 由原始碼以 MSVC 自建（x64），`opencc-jieba.dll` 為官方外掛。

## 一、內含什麼

```
opencc-kit\
  OpenCCConverter.cs        ← P/Invoke 綁定類別（namespace OpenCCSharp），加入新專案原始碼即可
  README.md                 ← 本說明
  opencc-data\              ← 執行期資產，須複製到新專案並輸出到 exe 同層目錄
    opencc.dll              ← OpenCC 1.3.1 核心（x64）
    opencc-jieba.dll        ← Jieba 分詞外掛
    msvcp140.dll / msvcp140_1.dll / msvcp140_2.dll / vcruntime140.dll / vcruntime140_1.dll
                            ← VC++ 執行階段（給未安裝 VC++ Redistributable 的機器）
    *.json (19)             ← 轉換設定檔（含 *_jieba.json）
    *.ocd2 (16)             ← 二進位字典
    jieba_dict\ (5)         ← Jieba 字典資源（jieba.dict.utf8 等）
```

## 二、整合到新專案（4 步）

1. 把 `opencc-data\` 內的所有檔案複製到新專案根目錄（`jieba_dict\` 維持子資料夾）。
2. 把 `OpenCCConverter.cs` 加入新專案原始碼（可改 `namespace`）。
3. 在 `.csproj` 設定 x64 與輸出複製：

   ```xml
   <PropertyGroup>
     <PlatformTarget>x64</PlatformTarget>  <!-- 關鍵：opencc.dll 為 x64 -->
   </PropertyGroup>

   <ItemGroup>
     <None Update="*.dll">      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
     <None Update="*.json">     <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
     <None Update="*.ocd2">     <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
     <None Update="jieba_dict\**"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
   </ItemGroup>
   ```

   注意：上述 `*.dll` glob 假設專案根目錄只有本包的原生 DLL（NuGet 參考的受管 DLL 不是專案目錄裡的散檔，不受影響）。若你的專案根目錄另有其他散檔 DLL，請改為逐一列舉本包的 7 個 DLL。

4. 程式中呼叫：

   ```csharp
   using OpenCCSharp;

   var occ = new OpenCCConverter();
   if (!occ.Open("s2twp.json"))          // 解析為「程式目錄\s2twp.json」
       throw new Exception(occ.Error());

   occ.Convert("这个软件的质量很好", out string traditional);
   // traditional = "這個軟體的品質很好"（依設定檔而定）

   // 同一實例可重複轉換；整批結束再關閉
   occ.Close();
   ```

## 三、四個必踩的雷

1. **平台必須 x64**：`opencc.dll` 是 64 位元。專案若為 AnyCPU/x86，會在 `Open` 時載入失敗（`BadImageFormatException` 或回傳失敗）。WPF/WinForms 請設 `PlatformTarget=x64`。
2. **DLL 與字典必須同層**：`opencc.dll`、所有 `*.json`、`*.ocd2`、`jieba_dict\` 都要輸出到 exe 同一目錄。`Open` 會把相對檔名解析為程式目錄下的絕對路徑，OpenCC 再以設定檔目錄解析字典相對路徑。
3. **VC++ 執行階段**：`opencc.dll` 與 `opencc-jieba.dll` 動態連結 `MSVCP140 / VCRUNTIME140 / VCRUNTIME140_1`。乾淨機器需附上本包的 5 個 VC DLL，或要求安裝 VC++ Redistributable（x64）。UCRT（`api-ms-win-crt-*`）由 Windows 10/11 內建，免附。
4. **Jieba 外掛位置**：`opencc-jieba.dll` 必須與 `opencc.dll` 同層（或其下 `plugins\` 子目錄），否則 `*_jieba.json` 會找不到外掛而開啟失敗。

## 四、可用的轉換設定檔

簡 → 繁／正體（用於 `Open` 第一參數）：

- `s2t.json` 簡 → 繁（一般）
- `s2tw.json` 簡 → 台灣正體
- `s2twp.json` 簡 → 台灣正體（含慣用詞，如 软件→軟體）
- `s2hk.json` 簡 → 香港繁體

繁／正體 → 簡：

- `t2s.json`、`tw2s.json`、`tw2sp.json`、`hk2s.json`

其他（繁體間／日文）：

- `t2tw.json`、`tw2t.json`、`t2hk.json`、`hk2t.json`、`t2jp.json`、`jp2t.json`

Jieba 分詞版（斷詞品質較佳，OpenCC 標示為實驗性）：

- `s2t_jieba.json`、`s2tw_jieba.json`、`s2twp_jieba.json`、`s2hk_jieba.json`、`tw2sp_jieba.json`

## 五、只要基本簡繁、不要 Jieba 時

可省略以下檔案以縮小體積：

- `opencc-jieba.dll`
- `jieba_dict\` 整個資料夾
- 所有 `*_jieba.json`

保留 `opencc.dll` + 5 個 VC DLL + 其餘 `*.json` / `*.ocd2` 即可。

## 六、來源與版本

- OpenCC：1.3.1（https://github.com/BYVoid/OpenCC）。`opencc.dll` 由該版原始碼以 Visual Studio（MSVC x64）建置；`opencc-jieba.dll` 與字典取自官方 `OpenCC-1.3.1-windows-x64-portable.zip`，與宿主同版同 ABI。
- 綁定類別與資產源自 ConvertZZ 專案的升級成果。
