# TranslateWindow

一款轻量的 Windows 桌面 UI **原位覆盖 + 框选立即翻译**工具（C# / .NET 8 + WPF）。

在任意英文/外文软件窗口上按下全局快捷键，自动通过 Windows 内置 OCR 识别界面文字并批量翻译，在原文字坐标处渲染**自适应背景色、全程鼠标穿透**的中文译文覆盖层；也可随时拉框截取局部报错、菜单或图片弹出可复制浮窗。

## 核心特性

- **活动窗口原位翻译（`Alt + T`）**：译文直接贴合在原 UI 按钮/菜单坐标处，置顶且全程鼠标穿透（`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`），不打断点击操作。
- **框选局部区域翻译（`Alt + S`）**：类似截图工具拖拽选区，即时识别并弹出可拖动、可置顶、可对比原文、可一键复制的译文浮窗，还支持点击 **「原位贴图」** 直接覆盖回原位置。
- **防自译截屏**：覆盖层启用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，刷新译文时系统自动排除译文层自身。
- **4 种覆盖层配色风格 + 实时预览**：支持「自动跟随原软件取色」「深色磨砂」「浅色卡片」「高对比醒目」，并可自由调节不透明度、字体缩放与圆角，在设置面板内实时预览深/浅软件效果。
- **双引擎批量翻译 + 自定义术语表**：
  - **LLM 通道（OpenAI 兼容接口）**：内置 DeepSeek / Gemini / OpenAI / 硅基流动 / 本地 Ollama 预设，支持附加自定义提示词与单次 JSON 整屏批量翻译。
  - **免费在线翻译兜底**：未配置 API Key 或 LLM 调用失败时自动降级，开箱即用。
  - **自定义术语表**：按 `原文=译文` 配置专业词典，精确项 0ms 直接命中并同步注入 LLM 上下文。
- **现代 Fluent 深色设置面板**：左侧导航分栏、Windows 11 原生深色标题栏、按键录制框、开机自启开关与本次运行翻译历史回看/复制。

## 默认快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Alt + T` | 翻译当前活动窗口（若已显示则一键隐藏） |
| `Alt + S` | 拖拽框选屏幕局部区域翻译（浮窗 / 原位贴图） |
| `Alt + R` | 绕过缓存强制重新识别并刷新当前窗口译文 |

> 右键或双击系统托盘蓝色「译」图标可打开设置，支持直接按下组合键录制自定义快捷键。

## 环境要求与构建

- Windows 10 (19041+) / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 构建 Release 版本
dotnet build TranslateWindow.sln -c Release

# 运行单元测试
dotnet test TranslateWindow.sln -c Release

# 直接启动 Release 可执行文件
.\src\TranslateWindow\bin\Release\net8.0-windows10.0.19041.0\TranslateWindow.exe
```
