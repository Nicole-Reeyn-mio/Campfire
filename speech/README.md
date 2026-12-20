# 可选的本地中文听写

基础版自带 Windows 听写入口。要安装增强版，退出桌宠，在项目根目录运行 `.\speech\Setup.ps1`。需 Windows x64、PowerShell、系统自带的 tar.exe 和 .NET Framework 4.8。脚本先核对归档的 SHA-256，再提取所需文件并编译辅助程序。已有完整缓存时可加 `-Offline`。如果校验失败，先核对下载来源和文件完整性。

| 本机目录 | 内容 |
| --- | --- |
| `artifacts/asr-cache/` | 公开下载的依赖归档，共约 172 MB。 |
| `runtime/speech/` | 可执行程序、模型、词表、依赖库和模型许可说明。 |

两个目录均不进入源码包。右键取消勾选「SenseVoice 本地中文听写」可切回 Windows 引擎。没有安装这些组件时桌宠自动采用系统引擎。

## 工作方式

- 用户点听写或按已启用的快捷键后才启动本地子进程。麦克风输入为 16 kHz 单声道 PCM，保存在内存中。结束录音后在 CPU 上识别整句，通过标准输出返回文本。不会把录音传给模型。
- 默认模式以音量判断停顿。环境噪声或外放对白会影响判断，推荐戴耳机。勾选「等我点完成再断句」可手动结束。20 秒超时会丢弃本句。
- 「纠正游戏专名」是可选的文字替换。可能误改普通词，默认关闭。建议先校对，再发送。
- 运行 `.\tests\Run.ps1 -CompareSpeech` 比较两种引擎的原始结果。测试从内存传入合成音频，不使用麦克风。

## 外部组件与来源

- [SenseVoice Small INT8 预训练模型](https://k2-fsa.github.io/sherpa/onnx/sense-voice/pretrained.html)，2024-07-17 版。模型归档中的 LICENSE 指向 [FunASR 许可说明](https://github.com/modelscope/FunASR#license)。
- [sherpa-onnx 1.12.31](https://www.nuget.org/packages/org.k2fsa.sherpa.onnx/1.12.31) 和 [Windows x64 运行组件](https://www.nuget.org/packages/org.k2fsa.sherpa.onnx.runtime.win-x64/1.12.31)，包含 ONNX Runtime。
- [NAudio 1.10.0](https://www.nuget.org/packages/NAudio/1.10.0)，用于录音和测试音频转换。

依赖由用户选择下载，项目的发布候选包只包含自写代码和安装脚本。若以后直接分发第三方二进制文件或模型，需另行核查对应条款。
