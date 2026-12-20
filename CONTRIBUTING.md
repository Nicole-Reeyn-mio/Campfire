# 参与开发 · Contributing

从 [开发指南](docs/开发指南.md) 开始。基础构建不依赖游戏、Codex 登录或额外模型。涉及订阅或麦克风的测试要与默认离线检查分开。

1. **复现问题。** 写清 Windows 版本、触发方式、使用的听写引擎、预期结果和实际结果。用虚构短句替代个人对话。
2. **验证修改。** 运行 `.\tests\Run.ps1`。改动图形时比较 `artifacts/tests/preview/` 的输出。改动语音时使用同一份合成音频对比，并报告专有名词错误。修改联网逻辑时补充模拟协议测试，不把真实账户作为默认前提。
3. **检查发布范围。** 用 `git status --short` 查看待提交文件。运行 `.\package.ps1` 生成仅含公开候选文件的预览包，逐项检查。不要直接上传项目目录或历史备份。
4. **保护隐私。** 不附带项目交接记录、私人便笺、账户配置、音频、模型权重、存档或游戏资源。日志要去掉本机路径、身份信息和凭据。请勿在 issue 里粘贴完整的 Codex 协议报文。

## Before a public release

Run the offline suite and verify a clean build from the source archive. Use synthetic prompts in tests. Document any external dependencies and separate account queries from real model calls. Never include personal notes, credentials, raw transcripts, voice recordings, game files or model weights.

This is a local development preview. Choose a project license and review third-party notices and artwork provenance before accepting contributions or publishing releases. No license has been selected yet.
