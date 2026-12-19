# LazyTyper 中文字幕

在 Windows 上把 Chrome 播放的英文语音转成悬浮的简体中文字幕。程序用 WASAPI 读取 Chrome 进程树的播放声音，分段交给 LazyTyper 本地听写，再用 llama.cpp 在本机加载 Qwen GGUF 翻译。

## 使用

1. 打开 LazyTyper，选择本地听写模型。在“思考模型 → 本地”下载 Qwen3.5-4B。可以保留日常使用的思考模型设置。
2. 用 Chrome 播放英文视频，启动 `bin\Release\LazyTyper中文字幕.exe`。旁边的 `engine` 目录需一起保留。
3. 点击左侧的型号切换翻译模型。每次展开都会扫描已下载的兼容模型。也可选择其他可信的本地 GGUF 文件。首次使用优先选择 Qwen3.5-4B，以后恢复上次成功加载的型号。
4. 点击“双语”切换英文原文，拖动字幕移动浮窗。暂停会停止读取播放声音，退出会释放翻译模型的显存。

浮窗在同一条水平中线上绘制左右控件。字幕区使用左右相等的边距，双语和单语切换时保持底边固定。翻译模型热切换时先释放当前模型，加载失败时尝试恢复上一次可用的模型。切换时可能中断几秒。

## 模型和数据

- 自动发现目录为 `%APPDATA%\com.lazytyper.desktop\local-models\polish-qwen*`。只识别型号开头的完整单文件文本模型。已实测 Qwen3.5-4B 和 Qwen3-4B 的 Q4_K_M 版本。代码也识别 Qwen2.5 Instruct、Qwen3、Qwen3.5 的其他常规稠密型号，具体兼容性取决于 GGUF 架构和显存。
- 听写通过 LazyTyper 附带的 `lazytyper-mcp.exe` 完成，沿用 LazyTyper 的本地听写选择。每次转写前检查本地模式。若改成云端听写，浮窗停止发送语音。翻译不读取云端 API 密钥。
- 浮窗只在 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json` 保存双语开关和翻译模型路径。音频、字幕和云端凭据不写入该文件。
- Chrome 的多个有声标签页会混音。应用不使用麦克风。分段听写有数秒延迟，音乐、多人同时说话、口音和俚语会影响准确度。

## 构建

需要 Windows 11 x64、.NET Framework 4.8 及以上。运行时需要 Chrome、LazyTyper 及所选模型。已在 LazyTyper 1.9.4、Qwen3-ASR 1.7B 和 RTX 5070 Ti 上验证。

```powershell
.\scripts\build.ps1
```

也可在 Visual Studio 中打开 `LazyTyperSubtitles.csproj`，使用 x64 配置。引擎 DLL 不进入 Git。脚本首次构建时从 [llama.cpp b13494](https://github.com/ggml-org/llama.cpp/releases/tag/b13494) 下载 Windows Vulkan x64 包，并校验归档及各 DLL 的 SHA-256。之后可使用本地缓存。已有发布包时可离线构建。

```powershell
.\scripts\build.ps1 -ArchivePath 'D:\packages\llama-b13494-bin-win-vulkan-x64.zip'
```

## 测试

```powershell
.\scripts\test.ps1 -SettingsOnly
.\scripts\test.ps1
```

第一条离线检查模型发现、优先级、重复项、缺失文件和热词提示过滤。完整测试需要本机英语语音、正在运行的 LazyTyper 本地听写，以及默认目录内的 Qwen3.5-4B。也可用 `-ModelPath` 指定测试模型。测试使用合成语音和固定短句，不采集浏览器或麦克风声音。

## 源码结构

| 文件 | 职责 |
| --- | --- |
| Subtitles、CaptionButton、ModelMenuRenderer | 浮窗、矢量图标、模型菜单 |
| TranslationModel | 识别模型文件、读取和保存偏好 |
| CaptionService | 采集、听写、翻译及切换模型 |
| ChromeAudio、Utterances | 进程回环采集和断句 |
| LazySpeech | LazyTyper MCP 本地听写 |
| LocalQwen | llama.cpp 绑定与本地翻译 |

原生引擎的许可文本位于 `vendor/engine`。代码中的本机接口结构对应 b13494，升级引擎时需同步核对接口布局。模型文件由使用者在 LazyTyper 中另行管理。
