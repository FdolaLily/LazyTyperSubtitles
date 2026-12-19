# LazyTyper 中文字幕

在 Windows 上把 Chrome 播放的语音转成悬浮的原文或双语字幕。程序通过 WASAPI 读取 Chrome 进程树的声音。LazyTyper 选中本地 R2T2 时，浮窗直接复用它已下载的模型，在本机持续识别并翻译。其他本地听写模型沿用 LazyTyper 的分段转写接口。

## 使用

1. 打开 LazyTyper，在本地听写里选 R2T2 Q8。在“思考模型 → 本地”下载 Qwen3.5-4B。可以保留日常使用的思考模型设置。
2. 用 Chrome 播放视频，启动 `bin\Release\LazyTyper中文字幕.exe`。旁边的 `engine` 目录需一起保留。
3. 点击左侧的型号切换翻译模型。每次展开都会扫描已下载的兼容模型。也可选择其他可信的本地 GGUF 文件。首次使用优先选择 Qwen3.5-4B，以后恢复上次成功加载的型号。
4. 点击浮窗右侧的滑杆图标打开“字幕设置”，选择显示模式、过滤强度、听写语言和字幕语言。点击保存即生效。切换听写语言、翻译方向、模式或过滤强度会重新开始当前语段。取消会保留之前的设置。
5. 拖动文字移动浮窗，点击“双语”显示或隐藏原文。右键浮窗或系统托盘里的绿色声波图标可切换模式、置顶、隐藏、暂停或退出。左键点击托盘图标或再次启动程序可找回浮窗。任务栏不单独显示应用按钮。隐藏浮窗仍会听写，暂停会停止采集，点 × 会退出。

## 字幕设置

| 显示模式 | 何时更新 | 自动最短停留 |
| --- | --- | --- |
| 流式 | 跟随新词，允许修订 | 约 0.2 秒 |
| 平衡（默认） | 按有意义的短语合并预览 | 约 0.8 至 1.4 秒 |
| 整句 | 仅显示停顿或分段结束后的定稿 | 约 0.8 至 1.4 秒 |

- 取消“自动”可用 0.1 秒为步长设置最短停留，范围 0.1 至 8 秒。较长的停留会推迟下一条字幕，快语速时会合并或跳过部分内容。默认静音时保留末句。取消勾选后，定稿在停留期满后清空。不会出现等待播放的提示。
- 过滤可选关闭、轻度、标准和强力。关闭时保留识别原话，轻度主要去掉犹豫声，标准额外处理重复起句和称呼，强力会进一步压缩口头禅。规则主要针对中英文，其他语言依靠翻译指令精简。强力有时会损失语气或细节。
- 听写语言根据 LazyTyper 当前本地模型列出。[R2T2](https://huggingface.co/netease-youdao/Confucius4-R2T2#supported-languages) 可自动识别或指定 11 种语言。[Qwen3-ASR](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) 等分段模型通过 MCP 传语言提示，是否采纳由对应后端决定。模型未知时只显示自动识别。分段听写只提供定稿，保留所选模式以便切回 R2T2 使用。
- 字幕语言按 Qwen 系列列出常用选项，覆盖简繁中文、英语、日语、韩语等。清单是按 [Qwen2.5](https://qwenlm.github.io/blog/qwen2.5/)、[Qwen3](https://qwenlm.github.io/blog/qwen3/) 和 [Qwen3.5](https://huggingface.co/Qwen/Qwen3.5-4B) 整理的子集，实际表现取决于权重。选择“仅原文”或指定相同的输入和输出语言，会停用翻译模型和双语按钮。模型切换后新模型不支持的输入语言会暂用自动识别，不支持的译文语言会暂用简体中文。

浮窗在同一条水平中线上绘制左右控件。字幕区使用左右相等的边距，双语和单语切换时保持底边固定。翻译模型热切换时先释放当前模型，加载失败时尝试恢复上一次可用的模型。切换时可能中断几秒。

## 模型和数据

- 自动发现目录为 `%APPDATA%\com.lazytyper.desktop\local-models\polish-qwen*`。只识别型号开头的完整单文件文本模型。已实测 Qwen3.5-4B 和 Qwen3-4B 的 Q4_K_M 版本。代码也识别 Qwen2.5 Instruct、Qwen3、Qwen3.5 的其他常规稠密型号，具体兼容性取决于 GGUF 架构和显存。
- 每隔约 1.8 秒核对本地听写配置。R2T2 模型与音频投影文件从 LazyTyper 的 local-models 下读取。分段模式在每次调用 lazytyper-mcp.exe 前核对本地配置，云端听写不会收到转写请求。翻译不读取云端 API 密钥。
- 浮窗只在 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json` 保存模式、最短停留、过滤强度、听写及字幕语言、置顶、双语、静音保留末句和翻译模型路径。音频、字幕和云端凭据不写入该文件。
- Chrome 的多个有声标签页会混音。应用不使用麦克风。流式预览会随说话内容修正。音乐、多人同时说话、口音和俚语会影响准确度。

## 流式路径

- **断句**　使用 LazyTyper 附带的 ONNX Runtime，按 32 毫秒一帧计算人声概率。保留最多 192 毫秒的前置声音。短句等待约 256 毫秒静音，长句遇到较短的停顿也会定稿。连续说话时单个窗口上限为 5.6 秒。人声检测不可用时回退到音量判断。
- **识别**　首个预览请求在检测到语音约 256 毫秒后发出，开始阶段每 128 毫秒更新，随后放宽到 256 或 320 毫秒。使用 [R2T2 官方流式方案](https://github.com/netease-youdao/Confucius4-R2T2) 的稳定前缀策略。双向音频编码器重新编码当前话段，解码器接续前一次已确认的词元，预留最后一个词元供修订。窗口结束才清空状态。没有向 MCP 反复发送短录音来模拟流式识别。
- **精简**　两条听写路径都在翻译前清理原文副本，保留 R2T2 的完整解码上下文。原文行和翻译使用同一份精简文本。翻译后再按目标语言做相应处理。
- **阅读节奏**　平衡模式的首条预览通常等到两三个词。短答可以提前显示，悬空的冠词、连词会暂缓显示。后续预览通常等到增加至少三个词，且距上一次翻译约 980 毫秒，使用稳定前缀。定稿可以随时进入显示队列，覆盖尚未显示的同段预览。平衡模式使用自动停留时，每次换字后给读者留出约 0.8 至 1.4 秒，长句停得更久。相同定稿不会触发重绘。若输入远快于阅读速度，队列最多保留两个语段，超出时优先跟上最新对白。
- **翻译**　本机 Qwen 翻译短语和定稿，后续信息可能导致译文重排。点浮窗左侧型号即可查看当前听写方式。在 R2T2 加载失败后，浮窗会尝试使用 LazyTyper 分段接口。
- **模型来源**　已测试本地 R2T2 Q8，代码也识别 Q4 目录。音频及语言模型由用户在 LazyTyper 中管理，仓库没有打包 R2T2 或 Qwen 权重。[Silero VAD v6.3 的固定版本](https://github.com/snakers4/silero-vad/tree/63d4a2a7bfce8cd9bb39ed8fa0afcb5236d73e01) 中的 silero_vad_16k_op15.onnx 以 silero_vad.onnx 文件名随程序提供，附 MIT 许可。

## 构建

需要 Windows 11 x64、.NET Framework 4.8 及以上。运行时需要 Chrome、LazyTyper 及所选模型。已在 LazyTyper 1.9.4、R2T2 Q8、Qwen3.5-4B 和 RTX 5070 Ti 上验证。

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
.\scripts\test.ps1 -Dialog
.\scripts\test.ps1 -Streaming
.\scripts\test.ps1
```

第一条离线检查模型发现、偏好迁移、语言选项、口语清理和换字节奏。第二条还会检查托盘菜单和任务栏标志，使用临时偏好保存并重新打开独立设置窗口。流式测试使用合成英语和已安装的中文语音，分别检查指定语言和自动识别的预览、稳定前缀和定稿。完整测试需要本机英语语音、正在运行的 LazyTyper 本地听写，以及默认目录内的 Qwen3.5-4B。也可用 `-ModelPath` 指定测试模型。测试使用合成语音和固定短句，不采集浏览器或麦克风声音。

## 在播放时测量延迟

统计按汉字计算，复测须选择简体中文或繁体中文作为目标语言。先退出其他浮窗实例。测试使用当前 Chrome 的播放声音。仅指定测量参数时才会创建 CSV，文件必须尚不存在。示例在 135 秒后停止记录，字幕继续运行。

```powershell
$trace = Join-Path $PWD 'bin\timings.csv'
& '.\bin\Release\LazyTyper中文字幕.exe' --measure 135 $trace
# 记录结束后再统计
.\scripts\summarize-latency.ps1 -Path $trace
```

CSV 只记录事件、相对时间、片段编号和长度。ready 为模型加载和预热结束，step 为音频更新，words 为识别输出，paint 为中文标签绘制回调。change 记录实际更新，confirmed 表示定稿已经显示，无需重绘。filtered 和 cleaned 分别记录被跳过与被修改的结果。onset 是人声检测触发帧的起点，向前计入最多 96 毫秒的检测反应时间。voiceEnd 是最后一个有人声的帧末端。测量不含显示器扫描延迟。old_audio 仅在测试中并行观察旧分段算法的音频长度，不代表整段旧端到端耗时。

按已结束的语段统计，首个含汉字的预览和首个含至少两个汉字的预览单列。未出中文的片段计入缺失数，不按零毫秒处理。natural 和 continuation 区分停顿后的新起句及连续说话时的强制换段。分位数按实际有输出的样本计算，p90 使用最近秩法。相同文字的定稿以确认时间计算。报告不会将每一次文字刷新单独算作一个起句。

pace 的换字间隔统计覆盖预热结束后的整个窗口，含说话间的停顿。为降低长静音对不同片段对比的影响，all.partialHanPaintsPerSpeechMinute 按已结束语段的累计时长折算每分钟含汉字的非定稿预览次数。时长取各段的 voiceEnd 减 onset，包含语段内部的短暂停顿。旧版 CSV 缺少 change 时不推断换字间隔。

## 源码结构

| 文件 | 职责 |
| --- | --- |
| Subtitles、CaptionButton、ModelMenuRenderer | 浮窗、矢量图标、模型菜单 |
| CaptionSettings、Tray | 字幕设置窗口、托盘菜单、恢复浮窗 |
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

原生引擎的许可文本位于 `vendor/engine`。代码中的本机接口结构对应 b13494，升级引擎时需同步核对接口布局。模型文件由使用者在 LazyTyper 中另行管理。
