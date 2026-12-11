首个公开测试版。请下载与系统对应的压缩包并完整解压。

| 下载包 | 系统 | 功能 |
| --- | --- | --- |
| `windows-x64.zip` 结尾 | Windows 10 2004+ / 11 x64 | 实时屏幕翻译、字幕、本地模型与云端引擎 |
| `macos-arm64.zip` 结尾 | macOS 15+，Apple 芯片 | 手动框选、Apple Vision 英文 OCR、本地英译简中 |
| `linux-x64.tar.gz` 结尾 | Ubuntu 24.04 x86-64 | 手动框选、Tesseract 英文 OCR、本地英译简中 |

本地翻译需要先安装 Python 3.12 并下载模型。Windows 可在解压目录运行 `powershell -ExecutionPolicy Bypass -File .\setup-local.ps1 -Model opus`，macOS 和 Linux 运行 `sh setup-local.sh opus`。系统依赖、授权步骤、模型切换和校验方法见 [README](https://github.com/MadridWen/ScreenLingo/blob/v0.1.0-alpha.1/README.md)。
