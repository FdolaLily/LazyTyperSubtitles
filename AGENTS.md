# LazyTyper 字幕项目协作指南

本文件适用于整个仓库。面向用户的界面和说明用简体中文。操作前在仓库根目录查看 `git status --short --branch`，保留已有改动。使用方式见 [README.md](README.md)，随安装包分发的说明见 [installer/QuickStart.txt](installer/QuickStart.txt)。

## 开发环境

- 目标为 Windows 11 x64、.NET Framework 4.8、WinForms。使用 **C# 5** 语法，保持系统自带的 x64 `csc.exe` 可编译。新增应用源码直接放在 `src\`，测试放在 `tests\`。
- 从仓库根目录运行 PowerShell 命令。使用 UTF-8，按 `.gitattributes` 保留换行规范。含中文的 PowerShell 脚本保留 UTF-8 BOM，兼容 Windows PowerShell 5.1。
- 运行 `.\scripts\build.ps1` 生成 `bin\Release\LazyTyper中文字幕.exe` 和同级 `engine\`。首次缺少原生库时会联网获取并校验。离线恢复方法见 README 的“构建”。
- 运行中的浮窗是单实例。再次启动会唤回旧进程。验证新版本前先核对可执行文件路径，避免把旧实例的表现当作新版本结果。

## 按任务定位代码

| 改动 | 主要入口 | 需要保留的行为 |
| --- | --- | --- |
| 音频与断句 | `ChromeAudio.cs`、`SpeechGate.cs`、`StreamSegments.cs` | 通过 WASAPI 采集 Chrome 进程树的播放音频，不使用麦克风。 |
| 流式听写与翻译 | `CaptionService.cs`、`Streaming.cs`、`R2Encoder.cs`、`R2Decoder.cs`、`LocalQwen.cs` | 后台线程管理原生模型。切换模型、语言、模式或暂停后，丢弃旧会话的回调。保留 CPU 路径。 |
| 过滤与停留 | `SpeechCleanup.cs`、`PhrasePacer.cs` | 在副本上精简原文，保留解码上下文。流式可修订，平衡按短语更新，整句只显示定稿。静音遵循保留末句设置。 |
| 设置与浮窗 | `CaptionSettings.cs`、`AppearanceSettings.cs`、`Subtitles.cs`、`OverlaySurface.cs`、`OverlayBounds.cs`、`Tray.cs` | 原文和译文样式独立。背景透明度仅作用于背景。窗口恢复需覆盖负坐标和显示器断开。 |
| 模型与语言 | `ModelSetup.cs`、`ModelMenu.cs`、`ModelSources.cs`、`ModelDownloads.cs`、`CaptionLanguages.cs` | 支持下载、导入和仅原文。按模型展示语言选项。手动选择的听写目录失效时提示重新选择，避免静默切换来源。 |

新增设置时同步检查 `TranslationModel.cs` 中的 `Preferences` 默认值、字段校验、逐项读取和保存。设置窗口编辑副本，取消不写入，保存后再应用。仅修改外观时保持听写连续。用旧版配置和含异常字段的配置验证迁移。

## 模型与数据边界

- 安装版和便携版均通过 `portable.flag` 启用独立模式。配置位于程序同级的 `settings.json`，目录内模型路径保存为相对路径。听写目录 `models\asr` 需同时有 R2T2 和 mmproj，翻译目录 `models\translation` 放单文件 Qwen GGUF。
- 无标记的源码构建版读取 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json`，也能复用 LazyTyper 的本地模型。分段听写兼容逻辑在 `LazySpeech.cs`。独立模式应能在未安装 LazyTyper 的环境工作。
- 听写和翻译在本机处理。模型下载由用户发起，保留断点续传、SHA-256 校验和校验成功后再替换文件的流程。更新推荐模型时核对固定版本、字节数、哈希、许可链接和界面文案。
- 测试使用临时配置、合成语音和隔离目录。避免覆盖真实配置或改动用户模型。不要将个人路径、凭据、音频、字幕内容、GGUF、下载缓存或构建产物写入 Git 或发布包。

## 按改动选择验证

| PowerShell 命令 | 覆盖范围和前提 |
| --- | --- |
| `.\scripts\test.ps1 -SettingsOnly` | 六组离线检查，覆盖偏好、口语清理、节奏、语言、模型发现和模拟下载。无需真实模型。 |
| `.\scripts\test.ps1 -Dialog` | 包含上述检查，另测设置、浮窗和模型向导。需要 Windows 桌面会话。 |
| `.\scripts\test.ps1 -Streaming` | 需要可发现的 R2T2 模型对。检查人声检测、流式预览、稳定前缀和定稿。缺中文合成语音时跳过中文用例。 |
| `.\scripts\test.ps1 -PortableDirectory $dir` | 单独使用。将 `$dir` 设为已配置模型、可写且带完整引擎的解压目录。仅测独立听写和翻译，不自动下载依赖。 |
| `.\scripts\test.ps1` | 基础检查、LazyTyper 本地 MCP 听写及 Qwen 翻译。需运行 LazyTyper。`-ModelPath` 仅指定翻译模型。 |

语音测试需要可用的 `System.Speech` 英文合成语音。合成测试不覆盖真实 Chrome 采集。改动时延时按 README 的实测步骤使用 `--measure` 和 `scripts\summarize-latency.ps1`，区分首条预览与定稿，记录模式、样本数和缺失数。只改文档时核对路径、参数和差异即可。

## 发布和交付

- 自动发布入口为 `.github/workflows/release.yml`。推送 `v1.2.3` 一类标签发布正式版，`v1.2.3-rc.1` 一类标签发布预发布版。验证工作流时优先手动运行，仅生成测试包。保留安装版和 ZIP 的固定文件名，确保 README 的下载链接可用。
- `.\scripts\package.ps1` 会重新构建，在 `bin\Packages\` 生成安装程序和便携 ZIP。维护打包白名单，保留引擎、Silero VAD、许可证、使用说明和独立模式标记。升级安装应保留模型和偏好。
- 变更原生引擎时同步核对 `scripts\restore-engine.ps1`、`LazyTyperSubtitles.csproj`、原生绑定结构和 `vendor\engine\` 许可。发布前检查空目录首次启动、已有模型导入及中文和空格路径下的迁移。
- 用户可见行为变化时同步更新 README 和随包说明。提交前检查 `git diff --cached --check` 和暂存文件范围。交付时说明实际验证、跳过项及原因，区分源码提交、打包和本机程序更新。
