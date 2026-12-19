# LazyTyper 中文字幕

在 Windows 11 x64 上为 Chrome 播放的声音生成原文或双语悬浮字幕。通过 WASAPI 采集 Chrome 进程树音频，在本机进行人声检测、听写和翻译。支持独立运行，也可在源码构建版中沿用已有的 LazyTyper 本地模型。

**[下载安装版 EXE（推荐）](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest/download/LazyTyperSubtitles-Setup.exe)** · [下载便携版 ZIP](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest/download/LazyTyperSubtitles-Win64.zip) · [查看版本说明和校验值](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest)

安装版与便携版任选其一。首次启动可在程序内下载推荐模型（约 4.92 GB），也可以导入本地模型。

## 在新电脑上开始使用

1. **安装版**　运行 `LazyTyperSubtitles-Setup.exe`，点“安装并打开”。默认创建桌面快捷方式，安装到 `%LOCALAPPDATA%\Programs\LazyTyperSubtitles`。升级前从托盘退出字幕，重新运行安装程序即可保留模型和设置。
2. **便携版**　也可选用 `LazyTyperSubtitles-Win64.zip`，完整解压到可写的本地目录，双击 `LazyTyper中文字幕.exe`。保留同目录的 `engine`、`models` 和 `portable.flag`。
3. **准备模型**　首次打开可点“下载并启用”。默认组合下载约 4.92 GB，建议预留至少 6 GB 磁盘空间。只看原文可取消勾选“下载翻译”。如已有模型，点“选择听写目录”和“选择翻译文件”，再点“使用现有模型”。浮窗左侧型号和托盘菜单都有“下载或导入模型…”入口。
4. **播放**　在 Chrome 中播放带人声的视频。第一次加载和预热需要一些时间。多标签页有声时会混音。程序不使用麦克风。识别效果受音乐、同时讲话、口音和俚语影响。

两个发布包都带有模型引擎和人声检测组件，运行无需安装 LazyTyper、Python 或配置云端密钥。需要 .NET Framework 4.8 及以上。缺少 Visual C++ x64 运行库时，按提示从[微软官方页面](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist/)安装最新 v14 x64，再重新打开程序。支持 Vulkan 显卡加速，也可用 CPU，实际速度取决于硬件和内存。

## 外观和操作

- 点“双语”左侧的滑杆图标，打开“外观”。译文与原文可分别设置字号（10 至 64）和颜色。背景透明度从 0% 到 100%，文字和按钮保持清晰。设置页有实时预览，保存后应用，取消保留原设置。仅原文时使用原文字体。
- 按住文字或空白区域移动浮窗，拖动边缘或右下角调整大小。松开时自动保存位置和大小。过大或已移出屏幕的浮窗会移回可用区域。右键绿色声波托盘图标可以“重置浮窗位置和大小”。
- 点“双语”切换原文显示。右键浮窗或托盘图标可切换模式、置顶、隐藏、暂停或退出。左键点托盘图标或再次启动可找回浮窗。任务栏不单独显示应用按钮。隐藏后仍会听写，暂停会停止采集，点 × 退出。
- 在“字幕”页调整显示模式、过滤强度、听写语言和字幕语言。改动这些选项后会重新开始当前语段。只改外观会保留当前字幕。

## 字幕设置

| 显示模式 | 何时更新 | 自动最短停留 |
| --- | --- | --- |
| 流式 | 跟随新词，允许修订 | 约 0.2 秒 |
| 平衡（默认） | 按有意义的短语合并预览 | 约 0.8 至 1.4 秒 |
| 整句 | 仅显示停顿或分段结束后的定稿 | 约 0.8 至 1.4 秒 |

- 取消“自动”可用 0.1 秒为步长设置最短停留，范围 0.1 至 8 秒。较长的停留会推迟下一条字幕，快语速时会合并或跳过部分内容。默认静音时保留末句。取消勾选后，定稿在停留期满后清空。不会出现等待播放的提示。
- 过滤可选关闭、轻度、标准和强力。关闭时保留识别原话，轻度主要去掉犹豫声，标准额外处理重复起句和称呼，强力会进一步压缩口头禅。规则主要针对中英文，其他语言依靠翻译指令精简。强力有时会损失语气或细节。
- 听写语言根据当前听写模型列出。[R2T2](https://huggingface.co/netease-youdao/Confucius4-R2T2#supported-languages) 可自动识别或指定 11 种语言。[Qwen3-ASR](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) 等分段模型通过 MCP 传语言提示，是否采纳由对应后端决定。模型未知时只显示自动识别。分段听写只提供定稿，保留所选模式以便切回 R2T2 使用。
- 字幕语言按 Qwen 系列列出常用选项，覆盖简繁中文、英语、日语、韩语等。清单是按 [Qwen2.5](https://qwenlm.github.io/blog/qwen2.5/)、[Qwen3](https://qwenlm.github.io/blog/qwen3/) 和 [Qwen3.5](https://huggingface.co/Qwen/Qwen3.5-4B) 整理的子集，实际表现取决于权重。选择“仅原文”或指定相同的输入和输出语言，会停用翻译模型和双语按钮。模型切换后新模型不支持的输入语言会暂用自动识别，不支持的译文语言会暂用简体中文。

## 下载、迁移和数据

| 推荐模型 | 放置位置（相对程序目录） | 大小 |
| --- | --- | --- |
| [R2T2 Q8](https://huggingface.co/netease-youdao/Confucius4-R2T2-GGUF) | `models\asr\Confucius4-R2T2-Q8_0.gguf` 和同目录 `mmproj-Confucius4-R2T2-Q8_0.gguf` | 共约 2.18 GB |
| [Qwen3.5-4B Q4_K_M](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF) | `models\translation\Qwen3.5-4B-Q4_K_M.gguf` | 约 2.74 GB |

- 仅在点击下载后向 Hugging Face 请求模型。版本、文件大小和 SHA-256 固定在 `src/ModelDownloads.cs`。支持选择存放位置、断点续传和校验。取消后保留 `.partial`，在同一位置重试即可。请遵守模型作者的使用许可。
- 无法访问模型站点时，可在联网电脑准备好 `models` 再拷贝到目标机器。也可直接选择已有模型，程序会使用原文件。仅导入来源可信的完整 GGUF。翻译模型支持常见的 Qwen2.5 Instruct、Qwen3、Qwen3.5 单文件稠密文本模型，具体支持取决于架构和可用内存。切换失败时会尝试恢复上次可用的模型。
- 安装版和便携版都在程序目录保存 `settings.json`，程序目录内的模型使用相对路径。退出后可整体复制到新电脑。存放在外部的文件需单独复制并重新指定。分享给他人时建议发送原安装包或 ZIP，避免带上自己的设置和外部路径。
- 源码构建版（无 `portable.flag`）保留旧版习惯，使用 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json` 和可选的 `%APPDATA%\com.lazytyper.desktop\local-models`。听写优先读取手动指定的目录，其次读取程序旁的 `models\asr`，自动发现模式再尝试 LazyTyper 本地配置。若手动指定目录失效，请从模型菜单重新选择。
- 设置文件保存窗口、字幕偏好和模型路径。音频、字幕内容和云端密钥不会写入设置。卸载时先退出，备份需要的模型与设置，再删除程序目录及快捷方式。

## 流式路径

- **断句**　使用发布包内的 ONNX Runtime 和 Silero VAD，按 32 毫秒一帧计算人声概率。保留最多 192 毫秒的前置声音。短句等待约 256 毫秒静音，长句遇到较短的停顿也会定稿。连续说话时单个窗口上限为 5.6 秒。人声检测不可用时回退到音量判断。
- **识别**　首个预览请求在检测到语音约 256 毫秒后发出，开始阶段每 128 毫秒更新，随后放宽到 256 或 320 毫秒。使用 [R2T2 官方流式方案](https://github.com/netease-youdao/Confucius4-R2T2) 的稳定前缀策略。双向音频编码器重新编码当前话段，解码器接续前一次已确认的词元，预留最后一个词元供修订。窗口结束才清空状态。没有向 MCP 反复发送短录音来模拟流式识别。
- **精简**　两条听写路径都在翻译前清理原文副本，保留 R2T2 的完整解码上下文。原文行和翻译使用同一份精简文本。翻译后再按目标语言做相应处理。
- **阅读节奏**　平衡模式的首条预览通常等到两三个词。短答可以提前显示，悬空的冠词、连词会暂缓显示。后续预览通常等到增加至少三个词，且距上一次翻译约 980 毫秒，使用稳定前缀。定稿可以随时进入显示队列，覆盖尚未显示的同段预览。平衡模式使用自动停留时，每次换字后给读者留出约 0.8 至 1.4 秒，长句停得更久。相同定稿不会触发重绘。若输入远快于阅读速度，队列最多保留两个语段，超出时优先跟上最新对白。
- **翻译**　本机 Qwen 翻译短语和定稿，后续信息可能导致译文重排。点浮窗左侧型号即可查看当前听写方式。仅当来源为 LazyTyper 本地配置且其进程在运行时，R2T2 加载失败可回退到 LazyTyper 分段接口。
- **模型来源**　已测试本地 R2T2 Q8，代码也识别 Q4 目录。可在程序内下载或导入模型，仓库没有打包 R2T2 或 Qwen 权重。[Silero VAD v6.3 的固定版本](https://github.com/snakers4/silero-vad/tree/63d4a2a7bfce8cd9bb39ed8fa0afcb5236d73e01) 中的 silero_vad_16k_op15.onnx 以 silero_vad.onnx 文件名随程序提供，附 MIT 许可。

## 构建

在 Windows 11 x64 上使用 .NET Framework 4.8 或更高版本自带的 C# 编译器。也可在 Visual Studio 中打开 `LazyTyperSubtitles.csproj`，选择 x64。

```powershell
.\scripts\build.ps1
.\scripts\package.ps1
```

构建输出在 `bin\Release`。打包脚本会重新构建并将安装包、便携 ZIP 和 `SHA256SUMS.txt` 输出到 `bin\Packages`，可用 `-OutputDirectory` 指定其他目录。仅打包白名单文件，不附带模型权重、个人配置或测试日志。

引擎 DLL 不进入 Git。首次构建从 [llama.cpp b13494](https://github.com/ggml-org/llama.cpp/releases/tag/b13494) 和 [Microsoft.ML.OnnxRuntime 1.32.0](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) 获取原生库，检查归档和各 DLL 的 SHA-256。离线构建前可先用本地归档填充缓存。

```powershell
.\scripts\restore-engine.ps1 -ArchivePath 'D:\packages\llama-b13494-bin-win-vulkan-x64.zip' -OnnxArchivePath 'D:\packages\microsoft.ml.onnxruntime.1.32.0.nupkg'
.\scripts\package.ps1
```

## 通过 GitHub Actions 发布

[Windows Release](https://github.com/FdolaLily/LazyTyperSubtitles/actions/workflows/release.yml) 在版本标签推送到 GitHub 时运行。先确认当前提交就是准备发布的版本。从仓库根目录执行以下命令，将示例版本号换成尚未使用的版本。

```powershell
git push origin main
git tag -a v1.0.1 -m "发布 v1.0.1"
git push origin refs/tags/v1.0.1
```

- `v1.0.1` 一类的 `v主版本.次版本.修订号` 发布为正式版。带后缀的 `v1.1.0-rc.1` 发布为预发布版，首页的下载链接继续指向最新正式版。
- Windows 运行器会执行六组离线检查，编译并验证安装包、便携 ZIP 和 `SHA256SUMS.txt`。通过后发布到对应标签的 Release，附下载链接和自动生成的更新说明。无需额外配置个人令牌或提供模型文件。
- 仅想试打包时，在 Actions 的 **Windows Release** 页面选择 **Run workflow**。手动运行只生成保留 7 天的 `LazyTyperSubtitles-Windows-x64` 构建产物。普通分支推送和仅在本地创建标签都不会发布。
- 临时网络故障可在 Actions 中重试失败任务。若已有同名公开版本，流程会保留原有附件。若存在未发布的草稿，请先检查草稿。已发布版本的修复请使用新标签。

## 测试

```powershell
.\scripts\test.ps1 -SettingsOnly
.\scripts\test.ps1 -Dialog
.\scripts\test.ps1 -Streaming
.\scripts\test.ps1 -PortableDirectory 'D:\字幕便携版'
.\scripts\test.ps1
```

`-SettingsOnly` 离线检查模型发现、模拟下载与续传、偏好迁移、语言、口语清理和换字节奏。`-Dialog` 还会检查托盘、外观、窗口几何、透明度和首次配置窗口。`-PortableDirectory` 对已放好推荐模型的可写发布目录运行合成英文、人声检测、R2T2 听写和 Qwen 翻译，使用该目录的引擎与模型，无需 LazyTyper。流式测试使用合成英语和已安装的中文语音，分别检查指定语言和自动识别的预览、稳定前缀和定稿。完整测试需要本机英语语音、正在运行的 LazyTyper 本地听写，以及默认目录内的 Qwen3.5-4B。也可用 `-ModelPath` 指定测试模型。测试使用合成语音和固定短句，不采集浏览器或麦克风声音。

## 在播放时测量延迟

统计按汉字计算，复测须选择简体中文或繁体中文作为目标语言。先退出其他浮窗实例。测试使用当前 Chrome 的播放声音。仅指定测量参数时才会创建 CSV，文件必须尚不存在。示例在 135 秒后停止记录，字幕继续运行。

```powershell
$trace = Join-Path $PWD 'bin\timings.csv'
& '.\bin\Release\LazyTyper中文字幕.exe' --measure 135 $trace
# 记录结束后再统计
.\scripts\summarize-latency.ps1 -Path $trace
```

CSV 只记录事件、相对时间、片段编号和长度。ready 为模型加载和预热结束，step 为音频更新，words 为识别输出，paint 为字幕画面提交时间。change 记录实际更新，confirmed 表示定稿已经显示，无需重绘。filtered 和 cleaned 分别记录被跳过与被修改的结果。onset 是人声检测触发帧的起点，向前计入最多 96 毫秒的检测反应时间。voiceEnd 是最后一个有人声的帧末端。测量不含显示器扫描延迟。old_audio 仅在测试中并行观察旧分段算法的音频长度，不代表整段旧端到端耗时。

按已结束的语段统计，首个含汉字的预览和首个含至少两个汉字的预览单列。未出中文的片段计入缺失数，不按零毫秒处理。natural 和 continuation 区分停顿后的新起句及连续说话时的强制换段。分位数按实际有输出的样本计算，p90 使用最近秩法。相同文字的定稿以确认时间计算。报告不会将每一次文字刷新单独算作一个起句。

pace 的换字间隔统计覆盖预热结束后的整个窗口，含说话间的停顿。为降低长静音对不同片段对比的影响，all.partialHanPaintsPerSpeechMinute 按已结束语段的累计时长折算每分钟含汉字的非定稿预览次数。时长取各段的 voiceEnd 减 onset，包含语段内部的短暂停顿。旧版 CSV 缺少 change 时不推断换字间隔。

## 源码结构

| 文件 | 职责 |
| --- | --- |
| Subtitles、CaptionButton、ModelMenuRenderer | 浮窗、矢量图标、模型菜单 |
| CaptionSettings、AppearanceSettings、SettingFields、Tray | 字幕与外观设置、托盘菜单 |
| OverlaySurface、OverlayBounds | 分层绘制、拖动缩放、恢复窗口 |
| ModelSetup、ModelDownloads、ModelSources、ModelMenu | 首次准备、下载校验、模型发现和选择 |
| installer、scripts/package.ps1 | 当前用户安装程序与便携包 |
| CaptionLanguages | 听写和翻译模型的常用语种列表 |
| TranslationModel | 识别模型文件、读取和保存偏好 |
| CaptionService | 采集、听写、翻译及切换模型 |
| ChromeAudio、Utterances | 进程回环采集和断句 |
| LazySpeech | LazyTyper MCP 本地听写 |
| StreamSegments、SpeechGate、Streaming | 实时检测语音、断句、调度预览和定稿 |
| R2Encoder、R2Decoder | 音频编码和稳定前缀解码 |
| SpeechCleanup、PhrasePacer | 口语清理、短语筛选和阅读时间控制 |
| LatencyProbe | 可选的时延计时 |
| LocalQwen | llama.cpp 绑定与本地翻译 |

原生引擎的许可文本位于 `vendor/engine`。代码中的本机接口结构对应 b13494，升级引擎时需同步核对接口布局。模型权重由使用者单独下载或导入。
