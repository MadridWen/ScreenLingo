# ScreenLingo 屏译

ScreenLingo 把屏幕上的英文识别并翻译为简体中文。Windows 版可持续识别并在原文旁显示字幕。macOS 和 Linux 测试版由用户手动框选一次，在窗口中显示可复制的原文和译文。

## 下载测试版

从 **Assets** 中下载对应的程序包，完整解压到当前用户可写的目录。首个测试版为 [v0.1.0-alpha.1](https://github.com/MadridWen/ScreenLingo/releases/tag/v0.1.0-alpha.1)。

| 系统 | 下载文件 | 启动方式 |
| --- | --- | --- |
| Windows 10（2004 或更新）或 11，x64 | `ScreenLingo-v0.1.0-alpha.1-windows-x64.zip` | 双击 `ScreenLingo.exe` |
| macOS 15 或更新，Apple 芯片 | `ScreenLingo-v0.1.0-alpha.1-macos-arm64.zip` | 打开 `ScreenLingo.app` |
| Ubuntu 24.04，x86-64 | `ScreenLingo-v0.1.0-alpha.1-linux-x64.tar.gz` | 用 `tar -xzf` 解包，在解压目录运行 `./ScreenLingo/ScreenLingo` |

Release 附有 `SHA256SUMS.txt`。按需使用 Windows 的 `Get-FileHash 文件名`、macOS 的 `shasum -a 256 文件名` 或 Linux 的 `sha256sum 文件名` 核对下载包。

## 下载和部署本地模型

安装与本机架构一致的 **Python 3.12**。首次安装需要连接 PyPI 和 Hugging Face。部署完成后，截图、OCR 和本地翻译均可离线使用。下列命令从**解压后包含安装脚本的目录**执行。[Python 下载](https://www.python.org/downloads/)

| 模型参数 | 模型文件 | 适用场景 |
| --- | --- | --- |
| `opus` | OPUS-MT INT8，约 80 MiB | 首次试用，下载小 |
| `m2m100` | M2M100 418M INT8，约 473 MiB | 使用 M2M100 进行英译简中 |
| `all` | 同时安装两者 | 在界面中切换比较 |

**Windows**　安装 Python 时启用 Python 启动器，在 PowerShell 中执行：

```powershell
py -3.12 --version
powershell -ExecutionPolicy Bypass -File .\setup-local.ps1 -Model opus
.\ScreenLingo.exe
```

脚本在程序旁创建 `.venv\` 和 `models\`。在「设置 → 翻译引擎 → 本地模型」选择已安装的模型并保存。Windows 的 DeepL 和大模型 API 模式可直接配置使用。

**macOS**　在终端中执行：

```sh
python3.12 --version
sh setup-local.sh opus
open ScreenLingo.app
```

首次框选时按系统提示，在「系统设置 → 隐私与安全性 → 屏幕与系统录音」允许屏幕录制，按提示重新打开应用。OCR 使用系统自带的 Apple Vision。模型和专用 Python 环境位于 `~/Library/Application Support/ScreenLingo/`。

**Linux**　在 Ubuntu 24.04 的 X11 桌面上执行：

```sh
sudo apt install python3.12-venv tesseract-ocr tesseract-ocr-eng scrot
sh setup-local.sh opus
./ScreenLingo/ScreenLingo
```

支持 screencopy 协议的 Wayland 桌面（如 Sway）还需安装 `grim` 和 `slurp`。GNOME 桌面可在登录时选择「Ubuntu on Xorg」。模型和专用 Python 环境位于 `${XDG_DATA_HOME:-$HOME/.local/share}/ScreenLingo/`。

在 macOS 或 Linux 窗口中选择已安装的模型，点击「框选并翻译」，拖动选择一段英文。窗口会显示识别原文和简体中文译文。按 Esc 取消框选。

**校验与重试**　安装脚本固定模型版本，对模型、词表和随附许可证逐个校验 SHA-256。看到 `Verified … files` 即表示对应模型已部署。中断后重新执行同一命令即可跳过已校验文件。若需从浏览器下载，按下表取齐文件并放入上述数据目录的对应子目录，再运行安装命令完成依赖安装和校验。

| 目标子目录 | 需要的文件 | 固定版本 |
| --- | --- | --- |
| `models/opus-mt-en-zh-int8/` | `config.json`、`model.bin`、`shared_vocabulary.json`、`source.spm`、`target.spm`、`vocab.json`、`LICENSE` | [OPUS-MT 下载](https://huggingface.co/Zoowr/opus-mt-en-zh-ct2-int8/tree/ab1bacf09e2b2666025328d0dbf109503df2cf95) |
| `models/m2m100-418m-int8/` | `config.json`、`model.bin`、`sentencepiece.bpe.model`、`shared_vocabulary.json`、`LICENSE` | [M2M100 下载](https://huggingface.co/mydubber-org/m2m100-418M-ct2-int8/tree/71ff251591f41fa743595db5577a144460d77296) |

## Windows 实时翻译

1. 选择「全屏」和显示器，或点击「框选区域」拖出矩形。拖动矩形内部可移动，拖动边缘可缩放。按 Enter 确定，Esc 取消。
2. 点击「开始翻译」。控制台最小化，识别和翻译在后台进行。鼠标点击、滚轮和键盘输入继续交给原应用。
3. 从任务栏恢复控制台，或右键通知区域的屏译图标，可移动选区、暂停、打开设置或退出。打开控制台或设置时会暂时隐藏字幕，翻译期间将控制台最小化或收回托盘即可恢复显示。

在「设置 → 常规 → 关闭主窗口时」选择关闭按钮的行为，默认是「退出应用」。选择「最小化到系统托盘（后台运行）」并保存后，关闭主窗口会收起控制台，正在进行的翻译会继续。双击托盘图标或再次打开 ScreenLingo.exe 可以恢复控制台。要完全退出，右键托盘图标，选择「退出屏译」。

默认快捷键为 **Ctrl+Alt+T**（开始 / 暂停）和 **Ctrl+Alt+O**（打开控制台）。在「设置 → 快捷键」中可修改，留空可禁用。

### 翻译引擎

| 方式 | 设置 | 语言 |
| --- | --- | --- |
| 本地模型 | 默认使用 M2M100 418M，可在「设置 → 翻译引擎 → 本地模型」切换到轻量 OPUS-MT | 英语 → 简体中文 |
| DeepL | 填入 API 密钥。Free 使用默认地址，Pro 使用 `https://api.deepl.com/v2/translate` | 选择目标语言，也可填写服务支持的语言代码 |
| 大模型 API | 填入完整的 Chat Completions 接口地址、模型名和服务需要的密钥 | 选择或输入目标语言 |

选择 DeepL 或大模型 API 后，可点击「测试连接」。屏译会用当前填写的参数发送一条固定的测试文本 `Hello`，并在按钮旁显示结果。点击「保存」后，这套配置才会用于屏幕翻译。

OCR 使用 Windows 已安装的识别器。可在「设置 → 字幕与识别」选择原文识别语言。识别其他文字体系时，请先在 Windows 的「语言和区域」安装相应语言的 OCR 组件，再重启屏译。本机的中文识别器已通过英文画面测试。

本地模式优先按离线 CLDR 地区名称表翻译独立的国家或地区标签，例如 `United Kingdom` →「英国」。包含国名的完整句子交给模型翻译。

「设置 → 翻译引擎 → 跳过已是目标语言的文字」默认开启，对三种引擎生效。目标是中文时，简繁中文都跳过，例如「设置 Settings」只送译 `Settings`。语言判断在本机进行，结合文字体系、常见界面用词和 Windows 语言检测。对于多种语言共用的短词或仅含汉字的日语，判断可能存在歧义；明确指定日语 OCR 可帮助保留待译的日文汉字。[Windows 本地语言检测](https://learn.microsoft.com/en-us/windows/win32/intl/microsoft-language-detection)

屏译会保留可识别的网址、邮箱、时间码、文件路径、MAC 地址、快捷键、环境变量、命令行选项、色值、数值单位、格式占位符和 HTML 标签。例如 `Press Ctrl+S to save` 里的操作说明仍会翻译，`<b>Save</b>` 中的 `Save` 也会翻译。过滤发生在发送给翻译引擎之前。异常膨胀或连续循环的译文会被抑制。[Android 本地化指南](https://developer.android.com/guide/topics/resources/localization#mark-message-parts)

默认每 900 毫秒采样一次，相同画面跳过 OCR，相同原文在当前翻译会话复用译文。云端引擎仅发送识别到的文字，截图在本机内存中处理。API 密钥使用当前 Windows 用户的 DPAPI 加密保存在 `settings.json` 中。

### 字幕位置与字形

自动布局优先把译文放在对应原文下方，并避让其他文字及已绘制字幕。即使选框紧贴原文，也可在选框外显示译文。可改为固定下方、上方或右侧，并设置水平和垂直偏移。

字色取自原文字形像素，默认字号按 OCR 行高估算。应用控件若提供字体信息，屏译会尝试沿用字体、粗体和斜体。视频、图片及缺少目标字符的字体使用设置中的默认译文字体。

「设置 → 字幕与识别 → 截图和录屏包含译文」默认关闭。关闭时，屏译请求 Windows 在屏幕捕获中排除字幕层。开启并保存后，整屏或区域截图、录屏可以包含字幕。屏译会在自己的 OCR 图像副本里清除刚画出的字幕笔画，采样时字幕持续显示。只录制其他应用单个窗口的工具，仍可能只得到该窗口本身。[Windows 窗口捕获说明](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

## 从源码构建

在 Windows 源码目录运行以下命令。桌面程序使用系统自带的 .NET Framework 编译器。本地翻译使用 CTranslate2，在 CPU 上推理。

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
powershell -ExecutionPolicy Bypass -File .\setup-local.ps1
.\ScreenLingo.exe
```

在目标平台使用含 Tk 的 Python 3.12 构建程序包：Windows 运行 `py -3.12 packaging/package.py windows-x64`，Apple 芯片的 Mac 运行 `python3.12 packaging/package.py macos-arm64`（需 Xcode 命令行工具），Ubuntu 24.04 x86-64 运行 `python3.12 packaging/package.py linux-x64`（需 `python3-tk`）。产物保存在 `build/release/`。

## Windows 验证

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verification
.\ScreenLingo.Verify.exe
.\ScreenLingo.Verify.exe --desktop
```

第一组测试执行真实 OCR 和本地模型推理，并用回环 HTTP 服务检查两种云端接口。第二组在交互式桌面上短暂打开测试窗，检查捕获、字幕、焦点、穿透、选区编辑及全局快捷键。
