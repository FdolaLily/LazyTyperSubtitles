# LazyTyper 中文字幕

在 Windows 11 x64 上为 Chrome 播放的声音生成原文或双语悬浮字幕。通过 WASAPI 采集 Chrome 进程树音频，在本机进行人声检测、听写和翻译。支持独立运行，也可在源码构建版中沿用已有的 LazyTyper 本地模型。

**[下载安装版 EXE（推荐）](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest/download/LazyTyperSubtitles-Setup.exe)** · [下载便携版 ZIP](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest/download/LazyTyperSubtitles-Win64.zip) · [查看版本说明和校验值](https://github.com/FdolaLily/LazyTyperSubtitles/releases/latest)

安装版与便携版任选其一。首次启动可在程序内下载推荐模型（约 4.92 GB），也可以导入本地模型。

## 在新电脑上开始使用

1. **安装版**　运行 `LazyTyperSubtitles-Setup.exe`，点“安装并打开”。默认创建桌面快捷方式，安装到 `%LOCALAPPDATA%\Programs\LazyTyperSubtitles`。升级前从托盘退出字幕，重新运行安装程序即可保留模型和设置。
2. **便携版**　也可选用 `LazyTyperSubtitles-Win64.zip`，完整解压到可写的本地目录，双击 `LazyTyper中文字幕.exe`。保留同目录的 `engine`、`models` 和 `portable.flag`。
3. **准备模型**　首次打开可点“下载并启用”。默认组合下载约 4.92 GB，建议预留至少 6 GB 磁盘空间。只看原文可取消勾选“下载翻译”。如已有模型，点“选择听写目录”和“选择翻译文件”，再点“使用现有模型”。浮窗左侧型号和托盘菜单都有“下载或导入模型”入口。
4. **播放**　在 Chrome 中播放带人声的视频。第一次加载和预热需要一些时间。多标签页有声时会混音。程序不使用麦克风。识别效果受音乐、同时讲话、口音和俚语影响。

两个发布包都带有模型引擎和人声检测组件，运行无需安装 LazyTyper、Python 或配置云端密钥。需要 .NET Framework 4.8 及以上。缺少 Visual C++ x64 运行库时，按提示从[微软官方页面](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist/)安装最新 v14 x64，再重新打开程序。支持 Vulkan 显卡加速，也可用 CPU，实际速度取决于硬件和内存。

## 外观和操作

- 鼠标移出浮窗后，工具栏自动隐藏。移入字幕区域（包括文字间的空白）即可恢复工具栏，字幕保持原位。
- 在“字幕设置 → 外观”中，默认勾选“鼠标移出时隐藏背景”，移出后只保留带描边的文字，浮窗没有外框。取消勾选后，字幕背景始终使用滑杆设置的透明度（0% 不透明，100% 全透明），工具栏仍会自动隐藏。
- 左上角可切换模型或打开设置。点滑杆图标打开“外观”，可分别设置译文和原文的字号（10 至 64）和颜色。移入预览区或调整透明度可查看底色。保存后应用，取消保留原设置。仅原文时使用原文字体。
- 右上角从左到右是图钉（置顶）、文/A（双语显示）、暂停或继续、关闭。图钉和双语图标亮起时表示已开启，点击后立即保存，不中断听写。仅原文时双语图标变灰，恢复翻译后沿用之前的选择。
- 按住文字或空白区域移动浮窗，拖动边缘或右下角调整大小。松开时自动保存位置和大小。过大或已移出屏幕的浮窗会移回可用区域。右键绿色声波托盘图标可以“重置浮窗位置和大小”。
- 右键浮窗或绿色声波托盘图标可选择“开始听写”和“暂停听写”，也可置顶、隐藏或退出。托盘菜单在图标所在屏幕弹出，带箭头的“原声语言”和“显示模式”可展开子菜单。暂停会停止采集，开始会同时显示浮窗。左键点托盘图标或再次启动可找回浮窗，手动暂停时仍保持暂停。任务栏不单独显示应用按钮。
- 在“字幕设置 → 后台”勾选“开机自启动到托盘”并保存，下次登录 Windows 后只显示托盘图标。右键选择“开始听写”才会加载模型、采集 Chrome 音频并显示字幕。待命时左键显示浮窗仍保持暂停。手动启动未运行的程序仍会直接开始听写。
- 开机自启动默认关闭，只对当前 Windows 账户和这份程序生效。选项直接读取当前账户的启动项，不随 `settings.json` 迁移。取消勾选并保存即可关闭。移动程序后，在新位置重新勾选并保存。
- 在“字幕设置 → 后台”勾选“关闭时隐藏到托盘”，点 × 就会隐藏浮窗。取消勾选后点 × 直接退出。托盘菜单可随时“退出字幕”。
- “后台自动休眠（60 秒）”默认开启。隐藏浮窗或暂停听写满 60 秒后，程序停止采集并卸载自己加载的听写和翻译模型，释放模型占用的显存。隐藏后在这 60 秒内仍会听写，想立即停止采集可直接暂停。再次显示浮窗会唤醒，手动暂停后需点“开始听写”。重新加载和预热需要一些时间，休眠期间的声音不会补录。关闭此选项后，隐藏时持续听写，暂停时保留已加载的模型。
- 在“字幕”页调整显示模式、过滤强度、原声语言和字幕语言。改动这些选项后会重新开始当前语段。只改外观会保留当前字幕。

## 字幕设置

| 显示模式 | 何时更新 | 自动最短停留 |
| --- | --- | --- |
| 流式 | 跟随新词，允许修订 | 约 0.2 秒 |
| 平衡（默认） | 按稳定短语更新，连续长句分段显示 | 约 0.8 至 1.4 秒 |
| 整句 | 仅显示停顿或分段结束后的定稿 | 约 0.8 至 1.4 秒 |

- 取消“自动”可用 0.1 秒为步长设置最短停留，范围 0.1 至 8 秒。较长的停留会推迟下一条字幕，快语速时会合并或跳过部分内容。默认静音时保留末句。取消勾选后，定稿在停留期满后清空。不会出现等待播放的提示。
- 看英语赛车解说等快语速视频时，建议把听写语言设为“英语”，选择“平衡”并保持自动停留。为听清人名和术语，平衡模式会多听几个音节再确认，首条预览可能稍晚出现。连续讲话时字幕仍按短语更新。无缝循环没有可靠的播放器时间标记，背景噪声大或中途截断时仍可能误分句。
- 过滤可选关闭、轻度、标准和强力。关闭时保留识别原话，轻度主要去掉犹豫声，标准额外处理重复起句和称呼，强力会进一步压缩口头禅。规则主要针对中英文，其他语言依靠翻译指令精简。强力有时会损失语气或细节。
- 新用户默认“自动识别 → 简体中文”。在“字幕 → 原声语言”或托盘的“原声语言”菜单选择“自动识别”，再在“字幕语言”中指定输出语言。换视频后会按语段重新判断原声，目标保持不变。升级保留已有语言选择。
- 独立听写会结合模型的语言标签与文字特征选择翻译语言。确认原声已是目标语言时沿用原文，中文可直接转换简繁。标签不确定时由翻译模型判断。极短的语音、没有停顿的混合语言和背景人声均可能导致误判。
- 原声语言根据当前听写模型列出。[R2T2](https://huggingface.co/netease-youdao/Confucius4-R2T2#supported-languages) 可自动识别或指定 11 种语言。[Qwen3-ASR](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) 等分段模型通过 MCP 传语言提示，是否采纳由对应后端决定。模型未知时只显示自动识别。分段听写只提供定稿，保留所选模式以便切回 R2T2 使用。
- 字幕语言按 Qwen 系列列出常用选项，覆盖简繁中文、英语、日语、韩语等。清单是按 [Qwen2.5](https://qwenlm.github.io/blog/qwen2.5/)、[Qwen3](https://qwenlm.github.io/blog/qwen3/) 和 [Qwen3.5](https://huggingface.co/Qwen/Qwen3.5-4B) 整理的子集，实际表现取决于权重。选择“仅原文”或指定相同的输入和输出语言，会停用翻译模型和双语按钮。模型切换后新模型不支持的输入语言会暂用自动识别，不支持的译文语言会暂用简体中文。

## 可选的显存共用

在“字幕设置 → 后台”勾选“优先共用 LazyTyper 听写模型”。新安装默认关闭。字幕先查找自己的听写模型。只有当前桌面已运行 LazyTyper、它使用本地听写、提供分段接口，而且型号与字幕一致时，才会将音频交给本机 LazyTyper 听写。程序按本地配置的型号匹配，区分 R2T2 Q4 和 Q8。模型是否已常驻显存由 LazyTyper 管理。

- 共用时无需再加载一份听写模型。LazyTyper 分段接口只返回定稿，字幕会等一段话说完再出现。翻译模型仍由字幕程序加载。点浮窗左侧型号可查看实际听写方式。
- 使用独立 R2T2 模型时，没装 LazyTyper、未启动或型号不匹配，都会使用独立流式听写。运行中会重新检测，共用接口出错时切回本地模型，约 30 秒后再尝试共用。切换时可能漏掉正在说的半句。
- 在其他电脑上可直接使用安装版或便携版，按首次启动提示下载或导入模型。如果希望离线迁移，请连同 `models`、`engine`、`portable.flag` 一起复制。只复制程序不会带上外部模型。

## 下载、迁移和数据

| 推荐模型 | 放置位置（相对程序目录） | 大小 |
| --- | --- | --- |
| [R2T2 Q8](https://huggingface.co/netease-youdao/Confucius4-R2T2-GGUF) | `models\asr\Confucius4-R2T2-Q8_0.gguf` 和同目录 `mmproj-Confucius4-R2T2-Q8_0.gguf` | 共约 2.18 GB |
| [Qwen3.5-4B Q4_K_M](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF) | `models\translation\Qwen3.5-4B-Q4_K_M.gguf` | 约 2.74 GB |

- 仅在点击下载后向 Hugging Face 请求模型。版本、文件大小和 SHA-256 固定在 `src/ModelDownloads.cs`。支持选择存放位置、断点续传和校验。取消后保留 `.partial`，在同一位置重试即可。请遵守模型作者的使用许可。
- 无法访问模型站点时，可在联网电脑准备好 `models` 再拷贝到目标机器。也可直接选择已有模型，程序会使用原文件。仅导入来源可信的完整 GGUF。翻译模型支持常见的 Qwen2.5 Instruct、Qwen3、Qwen3.5 单文件稠密文本模型，具体支持取决于架构和可用内存。切换失败时会尝试恢复上次可用的模型。
- 安装版和便携版都在程序目录保存 `settings.json`，程序目录内的模型使用相对路径。退出后可整体复制到新电脑。存放在外部的文件需单独复制并重新指定。分享给他人时建议发送原安装包或 ZIP，避免带上自己的设置和外部路径。
- 源码构建版（无 `portable.flag`）保留旧版习惯，使用 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json` 和可选的 `%APPDATA%\com.lazytyper.desktop\local-models`。听写优先读取手动指定的目录，其次读取程序旁的 `models\asr`，自动发现模式再尝试 LazyTyper 本地配置。若手动指定目录失效，请从模型菜单重新选择。
- 设置文件保存窗口、字幕偏好和模型路径。音频、字幕内容和云端密钥不会写入设置。卸载前如已启用开机自启动，请先取消勾选并保存。退出字幕，备份需要的模型与设置，再删除程序目录及快捷方式。

## 流式路径

- **断句**　使用发布包内的 ONNX Runtime 和 Silero VAD，按 32 毫秒一帧计算人声概率。保留最多 192 毫秒的前置声音。短句等待约 256 毫秒静音。平衡模式下，持续讲话约 1.8 秒后可在 128 毫秒停顿处定稿，约 3.6 秒后可缩至 96 毫秒。连续讲话时还会寻找音量明显降低的换段位置。必要时仅给定稿音频副本补短静音，帮助听清句尾。
- **连续讲话**　平衡模式选择“英语”或“自动识别”且 Silero VAD 可用时，听写窗口达到 5.12 秒后，程序会优先在人声概率连续多帧偏低的地方换段。一直找不到合适的停顿时，单个窗口最长可达 8.8 秒。其他模式和语言仍以 5.6 秒为上限。平衡模式达到上限后会保留最后 64 毫秒的声音，帮助识别下一段开头的音节。Silero VAD 不可用时按音量判断，上限也为 5.6 秒。
- **识别**　检测到语音约 256 毫秒后发出首个预览请求，开始阶段每 128 毫秒更新，随后放宽到 256 或 320 毫秒。使用 [R2T2 官方流式方案](https://github.com/netease-youdao/Confucius4-R2T2) 的稳定前缀策略。双向音频编码器重新编码当前话段，解码器接续前一次已确认的词元。平衡模式听写英语时，末尾多个词元可随下文修订，以减少过早确定姓名和术语造成的误听。其他模式预留最后一个词元供修订。
- **赛车术语**　使用“平衡”模式听写英语（含自动识别）时，若听到明确的赛车线索，程序会重新核对未确认的部分，定稿确认线索后为后续语段短时启用固定词表，帮助 R2T2 识别车手姓名、车队和赛车术语。程序只在本次听写会话中保留相关时间标记，不把上一段原话或译文传给下一段。距离上次线索超过 20 秒或连续超过 4.5 秒没有人声时，下一段停用词表。
- **精简**　两条听写路径都在翻译前清理原文副本，保留 R2T2 的完整解码上下文。原文行和翻译使用同一份精简文本。翻译后再按目标语言做相应处理。
- **阅读节奏**　平衡模式的首条预览通常等到两三个词，未说完的否定、圈数和时间差会暂缓显示。同一短语的后续预览通常等到增加至少三个词，且距上一次翻译约 980 毫秒。程序在稳定原文的副本上按标点、英文分句或长度换行，保留听写上下文。已完成的短语不会拼回下一条译文。定稿只覆盖同一短语的预览。自动停留约 0.8 至 1.4 秒，连续短语积压时可缩短到 0.8 秒。队列通常保留两条，优先显示已完成的短语。平衡模式使用自动停留时，同一语段集中到达的定稿最多可排三条。
- **翻译**　本机 Qwen 只根据当前短语翻译，不累积之前的译文。后续信息可能导致预览修订。英译中遇到明确赛车语境时会提示进站、杆位、车手名次和时间差等词义。点浮窗左侧型号即可查看当前听写方式。仅当来源为 LazyTyper 本地配置且其进程在运行时，R2T2 加载失败可回退到 LazyTyper 分段接口。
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
| SpeechCleanup、CaptionPhrases、PhrasePacer | 口语清理、稳定短语分段和阅读时间控制 |
| LatencyProbe | 可选的时延计时 |
| LocalQwen | llama.cpp 绑定与本地翻译 |

原生引擎的许可文本位于 `vendor/engine`。代码中的本机接口结构对应 b13494，升级引擎时需同步核对接口布局。模型权重由使用者单独下载或导入。
