# LazyTyper 字幕项目协作指南

适用于整个仓库。面向用户的界面和说明用简体中文。PowerShell 命令从仓库根目录执行。先运行 `git status --short --branch`，保留已有改动。

## 每次功能改动提交前

1. 对照 OpenAI 官方 [GPT-6.3 提示指南](https://developers.openai.com/api/docs/guides/latest-model?model=gpt-6.3-astra#prompting-best-practices) 和 [Codex 的 AGENTS.md 指南](https://developers.openai.com/codex/guides/agents-md/)，根据本次代码差异和验证结果更新下方“项目经验”。
2. 就近补充或修订可复用的经验，写清触发条件、应保留的行为和验证方法。合并重复项，移除过时结论，避免逐次追加开发日志或把单机测量值当作通用标准。
3. 将 `AGENTS.md` 的经验更新与功能改动一起提交。提交前用 `git diff --cached -- AGENTS.md` 核实内容，再用 `git diff --cached --name-only` 和 `git diff --cached --check` 核对提交范围和格式。

## 开发与数据边界

- Windows 11 x64、.NET Framework 4.8、WinForms。用 **C# 5**，兼容系统 x64 `csc.exe`。新增应用源码直接放 `src\`，测试放 `tests\`。用 UTF-8，换行遵循 `.gitattributes`。含中文的 PowerShell 脚本保留 BOM，兼容 Windows PowerShell 5.1。
- `.\scripts\build.ps1` 生成 `bin\Release\LazyTyper中文字幕.exe` 和同级 `engine\`。缺少原生库时会联网下载并校验。[离线恢复](README.md#构建) · [源码入口](README.md#源码结构)
- 仅通过 WASAPI 采集 Chrome 进程树播放的声音，不使用麦克风。听写和翻译在本机完成。原生模型由后台线程管理，保留 CPU 回退。
- 测试用合成语音、临时配置和隔离目录，勿改动真实配置或模型。个人路径、凭据、音频、字幕内容、GGUF 和下载缓存不得进入 Git 或发布包。构建产物不入 Git。

## 项目经验

### 字幕跟不上或漏句

先看浮窗模型菜单中的**实际听写方式**，再核对模式、语言、双语和停留设置。

- 优先节省显存时验证共用听写。复现快速英语解说时，分别检查独立和共用路径下的“流式＋英语”，避免把显示模式当作听写方式。
- 新装默认关闭共用和自启动，使用平衡模式、自动识别原声、输出简体中文。升级保留用户选择。

| 现象 | 排查入口 | 需要验证的行为 |
| --- | --- | --- |
| 选了流式却只出定稿 | `CaptionService.cs`、`Streaming.cs`、`LazySpeech.cs` | 共用要求 LazyTyper 运行、本地接口可用且型号匹配（区分 Q4/Q8）。共用流式会反复提交当前语段的累积音频，允许整行回改。短句可能直接定稿。共用的平衡、整句和旧版分段接口仍只返回分段定稿。共用失效时回退到可用的独立 R2T2。 |
| 英语设置下日语原文夹中文 | `CaptionLanguages.cs`、`R2Decoder.cs`、`Streaming.cs` | R2T2 的英语提示可能让模型直接翻译日语。逐段判断开头，复听不能改写已确认的前缀。用同一段合成日语对照英语、日语和自动识别，保留日语汉字、英文专名及仅原文模式。 |
| 自动识别时声波仍在动，字幕不换 | `StreamSegments.cs`、`Streaming.cs`、`R2Decoder.cs` | 对照 `step`、`supplemental`、`asr_empty`、`asr_retry`、`asr_recovered`、`words` 和 `paint`，区分未切出语段、空稿和未上屏。自动流式只回看未提交的音频。独立听写遇到持续伴奏时核对 `asr_kana`，明确英语、无声和普通对话的首次停顿不应触发日语改写或额外等候。用 `SongGateSmoke` 检查间奏后起唱、普通停顿、静音及未提交的尾音回看，用 `CheckMixedSpeech`、`CheckAutoRetry` 和 `LanguageSmoke.CheckTranscripts` 检查换语种、语言标签和空稿重试。新段先自动判断，复听不得覆盖稳定前缀或把上段原话带进下段。 |
| 播放中反复提示准备 R2T2 | `CaptionService.cs`、`PhrasePacer.cs` | 区分听写回退与翻译模型加载。对照 `shared_fallback`、`r2_load`、`handoff_final`、`shared_resumed`。退避期满还要检查 Chrome 是否持续安静，不能把人声分数低当作停播。用 `SessionSmoke` 检查自动切换保留末句、待显示旧帧失效、无采样时恢复和主动重扫。接手空稿只允许同一浏览器、相邻会话内的新鲜语段补听一次。 |
| 独立听写积压 | `StreamSegments.cs`、`Streaming.cs` | 新采样覆盖的旧预览可合并，遇到定稿即停止合并。保留完整解码上下文，慢设备也应有机会显示预览。 |
| 开头漏掉几句 | `CaptionService.cs`、`LocalQwen.cs` | 两条路径都在采集前预热翻译模型。分别检查首次推理耗时、音频队列溢出和字幕队列丢帧。 |
| 循环解说粘连 | `CaptionPhrases.cs`、`SpeechCleanup.cs`、`R2Decoder.cs` | 独立听写用稳定前缀或定稿确认短语边界，草稿只翻译当前短语。检查英文单词、否定、姓名和时间差是否被切开。避免跨段去重误删下一轮。只在明确赛车线索下短时启用词表，共用听写的近音校正还需全名匹配。 |

共用流式和独立流式都经 `StreamSegments` 断句。共用接口没有稳定前缀，首次请求约在 640 毫秒，后续间隔约 512 毫秒。`PacingSmoke.CheckSharedSpeech` 检查累积预览和完整定稿。`CheckBoundaries` 检查跨帧低音量切点、硬上限的 64 毫秒上下文，以及 Chrome 停播时不足 512 个采样的尾音。`Utterances` 的 2.2 秒切段仅用于旧版流式回退。

### 字幕停留与多行滚动

- `PhrasePacer.cs` 中按 `Epoch`、`Segment`、`Part` 区分会话、语段和短语。同句原位修订，相同定稿不重置计时。待显示队列优先保留定稿，仅在内存中保留最近完成的短语。
- 流式的 **0.2 秒是同句自动修订间隔**。换句时留约 0.8 至 1.4 秒阅读，包含上一句滚到上方后仍可见的时间。空间不足时等阅读期满再换句。手动停留在大窗也生效。平衡按短语更新，整句只显示定稿。
- `Subtitles.cs` 和 `OverlaySurface.cs` 共用换行高度。先保留当前句，再依次纳入能完整放下的历史组，连同组间距在工具栏下方整体垂直居中。改变高度、字号或双语状态时重算。双语长句受限时按实际可绘制行高居中，滚动从旧布局过渡到新布局。
- `tests/OverlaySmoke.cs` 的 `CheckCaptionMargins` 逐像素拉高再缩回，检查屏幕上文字的上下留白。重点验证刚好多放一组、少 1 像素、只剩当前句和历史不足以填满窗口的情况。
- 暂停、休眠、切换模式、语言、模型或重扫时清空队列与历史，丢弃旧回调。只改外观保持听写连续。关闭“静音时保留末句”后，停留期满清空整个字幕区。

### 设置、浮窗与托盘

- 新增设置同步检查 `TranslationModel.cs` 中 `Preferences` 的默认值、校验、逐项读取和保存。编辑副本，取消不写入，保存后应用。验证旧配置迁移和异常字段隔离。切换原声保留指定的字幕语言。设置页少用说明和子标题，开关用复选框。
- 顶部工具栏用图标切换置顶和双语。原文和译文的字号、颜色独立，透明度只影响背景。鼠标移出默认隐藏背景，可单独关闭。工具栏显隐不移动字幕、不触发休眠。透明空白收不到鼠标移动事件，保留指针轮询，覆盖空字幕、跨按钮、拖动和菜单展开。
- 空帧全透明仍可能有系统外框。每次 `OnHandleCreated` 禁用浮窗 DWM 圆角和边框，保留文字描边。可用纯色底窗复查合成后的四边。窗口恢复覆盖负坐标和显示器断开。
- 模型、托盘和子菜单用深色，文字按 `ClientSize` 居中，左侧勾选、浅色箭头、薄荷绿悬停，命令末尾无省略号。浮窗右键保留点击位置。托盘右键按下时记位置，`Opened` 时按最终尺寸和所在工作区定位，检查混合缩放、跨屏和隐藏图标区。
- 登录启动项绑定账户和程序路径。`--startup` 在托盘待机，点“开始听写”才加载模型和采集。显示浮窗不解除手动暂停。× 按设置隐藏或退出。启用自动休眠时，连续隐藏或暂停满 60 秒只卸载本程序的模型。

## 按改动验证

只改文档时核对路径、参数和差异即可。其余按需选用下列命令。前四项共用 `bin\Tests\`，均含六组离线检查，多项分开串行运行。

| PowerShell 命令 | 覆盖范围与前提 |
| --- | --- |
| `.\scripts\test.ps1 -SettingsOnly` | 无需模型。偏好迁移、口语清理、节奏、语言、模型发现、模拟下载。`PacingSmoke.cs` 测人名、小数、否定、重复、共用切段和滚动队列。 |
| `.\scripts\test.ps1 -Dialog` | 需桌面会话。测设置、托盘、模型向导和浮窗，`tests/OverlaySmoke.cs` 中的 `Subtitles.CheckScrolling` 检查实际绘制。 |
| `.\scripts\test.ps1 -Streaming` | 需可发现的 R2T2 模型对。测人声检测、预览、稳定前缀和定稿。`StreamingSmoke.CheckFastLoop` 检查流式、平衡三轮快语速短语能否拼回定稿。缺中文语音时跳过中文用例。 |
| `.\scripts\test.ps1` | 需运行 LazyTyper 并启用本地听写。测 MCP 听写和 Qwen 翻译，`-ModelPath` 仅指定翻译模型。不含桌面或独立流式测试。 |
| `.\scripts\test.ps1 -PortableDirectory $dir` | 单独使用。可写解压目录须含 `portable.flag`、完整引擎和两类模型。仅测独立听写和翻译，不自动下载依赖。 |

语音测试需 `System.Speech` 英文合成语音。短语能拼回听写定稿，只能说明分句未丢字或重复，听写本身仍可能误识别。合成测试不覆盖真实 Chrome 采集。验证 F1 循环解说时，逐轮对照音频核对原文与译文的车手、领先关系、圈数和时间差。

### 时延对比

用相同音频和窗口尺寸，切分变化时按原始语句对齐。记录听写方式、显示模式、冷启动或预热、样本数和缺失数。分开报告首个汉字、可修订预览和语音结束至定稿的延迟。

- 独立 R2T2 和共用流式按 [实测步骤](README.md#在播放时测量延迟) 使用 `--measure` 和 `.\scripts\summarize-latency.ps1`。`onsetToFirstHan` 包含直接定稿。`final=0` 也可能是已完成的 `PhraseEnd`，缺乏区分依据时注明无法统计可修订预览。
- 共用平衡、整句及旧版分段回退缺少 `ready` 和 `step` 事件。另记分段、MCP 返回、翻译和上屏时刻，只记录时序和长度。
- 验证 Chrome 时，用隔离的 Chrome 进程播放同一份合成音频，按测试进程树捕获。先确认有非静音采样，再逐句对照上屏。把连续回放、否定、数字和普通对话混排，检查改字和话题切换。对比时区分音频标注起点和带回看的 VAD 起点，另记首句冷启动。
- 复测歌曲时固定播放起点和倍速，单独运行待测实例，覆盖回退周期和停播后的恢复。先核对间奏和起唱位置，用同一份内存采样对照原文，再改变起始帧复查。用公开歌词比对时注明范围和归一化方法，勿将歌词写入程序或测试。区分补听窗口、非空定稿、队列变化和实际绘制。重叠片段不能当成独立歌词句数，非空率不能代替歌词准确率。

## 模型与交付

- 安装版和便携版用 `portable.flag`、同级 `settings.json` 和目录内相对路径，须能脱离 LazyTyper 运行。`models\asr` 需 R2T2 和 mmproj，`models\translation` 放单文件 Qwen GGUF。无标记版读取 `%LOCALAPPDATA%\LazyTyperSubtitles\settings.json`，可复用本地模型。
- 保留下载、导入、仅原文及按模型列出语言的能力。手选听写目录失效时提示重选。下载由用户发起，支持续传，SHA-256 校验通过后再替换。更新推荐模型时核对固定版本、字节数、哈希、许可链接和文案。
- **本机更新**　浮窗为单实例，重复启动会唤回旧进程。用户要求覆盖重启时，按路径核对实例，备份旧程序，正常退出后构建并启动。主窗口句柄为零时按进程核对分层窗口。复核新进程路径、启动时间、浮窗状态及原设置。
- **打包发布**　`.\scripts\package.ps1` 重建并输出到 `bin\Packages\`。保留安装包和 ZIP 固定名称，按白名单分发程序、引擎、Silero VAD、许可、说明及独立标记。变更引擎时核对 `scripts\restore-engine.ps1`、`LazyTyperSubtitles.csproj`、原生绑定及 `vendor\engine\` 许可。
- 发布前验证空目录首次启动、模型导入、中文和空格路径迁移、升级保留模型和偏好。[发布工作流](.github/workflows/release.yml) 手动运行只生成测试包。推送 `v1.2.3` 类标签发布正式版，`v1.2.3-rc.1` 类标签发布预发布版。
- 用户可见行为变化时同步 [README](README.md) 和 [随包说明](installer/QuickStart.txt)。交付时区分源码提交、打包、本机更新和发布，说明实际验证及跳过原因。
