# LazyTyper 中文字幕

在 Windows 上把 Chrome 播放的英文语音转成悬浮的简体中文字幕。程序通过 WASAPI 读取 Chrome 进程树的声音。LazyTyper 选中本地 R2T2 时，浮窗直接复用它已下载的模型，在本机持续识别并翻译。其他本地听写模型沿用 LazyTyper 的分段转写接口。

## 使用

1. 打开 LazyTyper，在本地听写里选 R2T2 Q8。在“思考模型 → 本地”下载 Qwen3.5-4B。可以保留日常使用的思考模型设置。
2. 用 Chrome 播放英文视频，启动 `bin\Release\LazyTyper中文字幕.exe`。旁边的 `engine` 目录需一起保留。
3. 点击左侧的型号切换翻译模型。每次展开都会扫描已下载的兼容模型。也可选择其他可信的本地 GGUF 文件。首次使用优先选择 Qwen3.5-4B，以后恢复上次成功加载的型号。
4. 点击“双语”切换精简后的英文字幕，拖动字幕移动浮窗。暂停会停止读取播放声音，退出会释放翻译模型的显存。

浮窗在同一条水平中线上绘制左右控件。字幕区使用左右相等的边距，双语和单语切换时保持底边固定。翻译模型热切换时先释放当前模型，加载失败时尝试恢复上一次可用的模型。切换时可能中断几秒。

## 模型和数据

- 自动发现目录为 `%APPDATA%\com.lazytyper.desktop\local-models\polish-qwen*`。只识别型号开头的完整单文件文本模型。已实测 Qwen3.5-4B 和 Qwen3-4B 的 Q4_K_M 版本。代码也识别 Qwen2.5 Instruct、Qwen3、Qwen3.5 的其他常规稠密型号，具体兼容性取决于 GGUF 架构和显存。
- 每隔约 1.8 秒核对本地听写配置。R2T2 模型与音频投影文件从 LazyTyper 的 local-models 下读取。分段模式在每次调用 lazytyper-mcp.exe 前核对本地配置，云端听写不会收到转写请求。翻译不读取云端 API 密钥。
- 浮窗只在 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json` 保存双语开关和翻译模型路径。音频、字幕和云端凭据不写入该文件。
- Chrome 的多个有声标签页会混音。应用不使用麦克风。流式预览会随说话内容修正。音乐、多人同时说话、口音和俚语会影响准确度。

## 流式路径

- **断句**　使用 LazyTyper 附带的 ONNX Runtime，按 32 毫秒一帧计算人声概率。保留最多 192 毫秒的前置声音。短句等待约 256 毫秒静音，长句遇到较短的停顿也会定稿。连续说话时单个窗口上限为 5.6 秒。人声检测不可用时回退到音量判断。
- **识别**　首个预览请求在检测到语音约 256 毫秒后发出，开始阶段每 128 毫秒更新，随后放宽到 256 或 320 毫秒。使用 [R2T2 官方流式方案](https://github.com/netease-youdao/Confucius4-R2T2) 的稳定前缀策略。双向音频编码器重新编码当前话段，解码器接续前一次已确认的词元，预留最后一个词元供修订。窗口结束才清空状态。没有向 MCP 反复发送短录音来模拟流式识别。
- **精简**　两条听写路径都在翻译前清理英文副本，保留 R2T2 的完整解码上下文。过滤孤立的填充词、口头称呼、插话和重复起句，保留有语义的短答、否定和引语。英文行与译文使用相同的精简文本。本机 Qwen 翻译后会再清理一遍中文。规则可能误判含义，尤其是缺少标点的口语。
- **阅读节奏**　首条流式预览通常等到两三个词。短答可以提前显示，悬空的冠词、连词会暂缓显示。后续预览通常等到增加至少三个词，且距上一次翻译约 980 毫秒，使用稳定前缀。定稿可以随时进入显示队列，覆盖尚未显示的同段预览。每次换字后给读者留出约 0.8 至 1.4 秒，长句停得更久。相同定稿不会触发重绘。若输入远快于阅读速度，队列最多保留两个语段，超出时优先跟上最新对白。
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
.\scripts\test.ps1 -Streaming
.\scripts\test.ps1
```

流式测试使用合成语音，检查人声检测、实时预览、稳定前缀和定稿。第一条离线检查模型发现、优先级、重复项、缺失文件和热词提示过滤，也运行口语清理和换字节奏测试。完整测试需要本机英语语音、正在运行的 LazyTyper 本地听写，以及默认目录内的 Qwen3.5-4B。也可用 `-ModelPath` 指定测试模型。测试使用合成语音和固定短句，不采集浏览器或麦克风声音。

## 在播放时测量延迟

先退出其他浮窗实例。测试使用当前 Chrome 的播放声音。仅指定测量参数时才会创建 CSV，文件必须尚不存在。示例在 135 秒后停止记录，字幕继续运行。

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
