# TranslateWindow

一款轻量的 Windows 桌面 UI **原位覆盖立即翻译**工具（C# / .NET 8 + WPF）。

在任意英文/外文软件窗口上按下全局快捷键，自动通过 Windows 内置 OCR 识别界面文字并批量翻译，在原文字坐标处渲染**自适应背景色、全程鼠标穿透**的中文译文覆盖层，不打断正常点击操作。

## 核心特性

- **原位覆盖 + 全程鼠标穿透**：翻译层置顶且不抢焦点（`WS_EX_NOACTIVATE` + `WS_EX_TRANSPARENT`），翻译后照常点击原软件按钮。
- **防自译截屏**：覆盖层启用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，刷新译文时自动排除覆盖层自身。
- **背景取色自适应**：采样每个文字块边缘像素，自动适配深色/浅色软件界面，提供高对比度文字与柔和圆角遮罩。
- **菜单栏智能切分**：基于词间距自动拆分同行水平菜单栏/表格列，避免整行误合并。
- **双引擎批量翻译 + 本地缓存**：
  - **LLM 通道（OpenAI 兼容接口）**：支持 DeepSeek / Gemini / OpenAI / 本地 Ollama，将整屏文本打包成单次 JSON 请求，结合窗口标题上下文输出地道软件 UI 译文。
  - **免费在线翻译兜底**：未配置 API Key 或 LLM 调用失败时自动降级，开箱即用。
  - **短语级内存缓存**：常见菜单与按钮二次触发几乎零延迟。
- **DPI 感知与窗口跟随**：支持 `PerMonitorV2` 多屏不同缩放比；切换窗口自动隐藏，拖动窗口同步跟随。

## 默认快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Alt + T` | 翻译当前活动窗口（若已显示则一键隐藏） |
| `Alt + R` | 强制重新识别并刷新当前窗口译文 |

> 可右键系统托盘图标打开「设置」自定义快捷键、LLM API、目标语言与遮罩透明度。

## 环境要求与构建

- Windows 10 (19041+) / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 构建 Release 版本
dotnet build TranslateWindow.sln -c Release

# 运行单元测试
dotnet test TranslateWindow.sln -c Release

# 启动应用
dotnet run --project src/TranslateWindow/TranslateWindow.csproj -c Release
```

## 英文 OCR 识别优化建议

工具默认使用 Windows 内置 `WinRT OCR`（免下载模型、极速识别）。若系统尚未安装英语语言包，可在 Windows **设置 → 时间和语言 → 语言和区域** 中添加「英语（美国）」，纯英文界面的小字识别率会进一步提升。
