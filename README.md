# ScreenLingo 屏译

ScreenLingo 识别并翻译屏幕文字。Windows 版可选择原文语言和目标语言，持续识别并在原文旁显示字幕。macOS 和 Linux 测试版由用户手动框选英文，在窗口中显示可复制的原文和简体中文译文。

## 下载测试版

从 **Assets** 中下载对应的程序包，完整解压到当前用户可写的目录。当前测试版为 [v0.1.0-alpha.2](https://github.com/MadridWen/ScreenLingo/releases/tag/v0.1.0-alpha.2)。

| 系统 | 下载文件 | 启动方式 |
| --- | --- | --- |
| Windows 10（2004 或更新）或 11，x64 | `ScreenLingo-v0.1.0-alpha.2-windows-x64.zip` | 双击 `ScreenLingo.exe` |
| macOS 15 或更新，Apple 芯片 | `ScreenLingo-v0.1.0-alpha.2-macos-arm64.zip` | 打开 `ScreenLingo.app` |
| Ubuntu 24.04，x86-64 | `ScreenLingo-v0.1.0-alpha.2-linux-x64.tar.gz` | 用 `tar -xzf` 解包，在解压目录运行 `./ScreenLingo/ScreenLingo` |

Release 附有 `SHA256SUMS.txt`。按需使用 Windows 的 `Get-FileHash 文件名`、macOS 的 `shasum -a 256 文件名` 或 Linux 的 `sha256sum 文件名` 核对下载包。

## 下载和部署本地模型

安装与本机架构一致的 **Python 3.12**。首次安装需要连接 PyPI 和 Hugging Face。部署完成后，截图、OCR 和本地翻译均可离线使用。下列命令从**解压后包含安装脚本的目录**执行。[Python 下载](https://www.python.org/downloads/)

| 模型参数 | 模型文件 | 适用场景 |
| --- | --- | --- |
| `opus` | OPUS-MT INT8，约 80 MiB | 首次试用，下载小 |
| `m2m100` | M2M100 418M INT8，约 473 MiB | Windows 版可切换英译中、日译中等翻译方向 |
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

默认快捷键为 **Ctrl+Alt+T**（开始 / 暂停）和 **Ctrl+Alt+O**（打开控制台）。在「设置 → 快捷键」中可修改，留空可禁用。

### 常规设置（Windows）

打开设置默认显示「常规」。向下滚动可查看通知、数据管理和软件更新。修改后点击「保存」，点击「取消」放弃本次修改。

| 分组 | 选项和默认行为 |
| --- | --- |
| 启动与退出 | 登录 Windows 时启动、启动时收起到托盘、启动后自动翻译默认关闭。自动翻译沿用上次保存的捕获范围和引擎，使用云端引擎时可能产生费用。关闭主窗口默认退出，也可选收起到托盘并继续翻译。 |
| 窗口与外观 | 浅色、深色或跟随系统。界面支持简体中文、英语，默认跟随系统。可开启主窗口置顶，默认记住窗口位置。 |
| 翻译行为 | 开始翻译后默认最小化到任务栏，也可收起到托盘。锁屏暂停默认开启，解锁只恢复锁屏前正在运行的翻译。可选电池供电时将采样间隔加倍。 |
| 通知 | 可分别关闭手动开始和暂停时的托盘通知、翻译失败时的弹窗。错误仍显示在控制台。 |
| 数据管理 | 导入或导出 JSON 备份，打开模型文件夹，恢复默认设置。导入和重置后可先查看设置，再决定是否保存。 |
| 软件更新 | 显示当前版本。默认启动时向本项目的 GitHub Releases 查询新版（含测试版），可关闭或手动检查。找到新版后可打开发布页自行下载，程序不会自动安装。 |

双击托盘图标或再次打开 ScreenLingo.exe 可以恢复控制台。要完全退出，右键托盘图标，选择「退出屏译」。登录启动仅对当前 Windows 用户生效，移动程序前请先取消登录启动。

备份包含翻译对照表、捕获范围、模型选择、字幕和快捷键等设置。备份不包含模型文件、API 密钥、接口地址、窗口位置、登录启动和自动开始翻译开关。导入时这些选项保留本机值。恢复默认设置会停用并保留对照表，保留已有的 API 密钥和接口地址。分享备份前请检查对照表内容。

### 翻译引擎

| 方式 | 设置 | 语言 |
| --- | --- | --- |
| 本地模型 | 在「设置 → 翻译引擎」选择模型、原文语言和目标语言 | M2M100 支持日语、英语、中文等语言互译。轻量 OPUS-MT 仅支持英语 → 简体中文 |
| DeepL | 填入 API 密钥。Free 使用默认地址，Pro 使用 `https://api.deepl.com/v2/translate` | 原文可自动识别或手动选择，目标语言可选或填写服务支持的代码 |
| 大模型 API | 填入完整的 Chat Completions 接口地址、模型名和服务需要的密钥 | 原文可自动识别或手动选择，目标语言可选或输入 |

选择 DeepL 或大模型 API 后，可点击「测试连接」。屏译会用当前填写的参数发送一条固定的测试文本 `Hello`，并在按钮旁显示结果。点击「保存」后，这套配置才会用于屏幕翻译。

日译简中时，在「设置 → 翻译引擎」选择 M2M100，把「原文语言」设为「日语」、「目标语言」设为「简体中文」。要切回英译中，把原文改为「英语」即可。

「设置 → 字幕与识别 → OCR 引擎」提供两种选择。Windows OCR 使用系统已安装的识别器，日语需要在 Windows「语言和区域」安装对应的 OCR 组件。「原文 OCR」默认跟随原文语言，也可手动指定系统识别器。

PP-OCRv5 mobile 在 CPU 上离线识别屏幕中的日文、英文和中文，适合横排正向文字。首次在程序目录运行以下命令，再到「OCR 引擎」选择「PP-OCRv5 mobile」并保存。检测和识别权重约 20.5 MiB，位于 `models/pp-ocrv5-mobile/`。推理依赖安装在项目 Python 环境中。该模型也可独立读取图片，例如 `.\.venv\Scripts\python.exe local\ocr.py screenshot.png`。[RapidOCR 模型说明](https://rapidai.github.io/RapidOCRDocs/main/en/model_list/)

```powershell
powershell -ExecutionPolicy Bypass -File .\setup-local.ps1 -Model ocr
```

本地英译简中会识别独立的地区名称、常见网页菜单和隐私按钮，例如 `United Kingdom` →「英国」、`Sign in` →「登录」。BBC 等媒体名称保留原文。英文正文会尝试合并同栏的折行，本地英译中模型按句翻译，再将译文放回对应段落。

「设置 → 翻译引擎 → 跳过已是目标语言的文字」默认开启，对三种引擎生效。目标是中文时，简繁中文都跳过，例如「设置 Settings」只送译 `Settings`。语言判断在本机进行，结合文字体系、常见界面用词和 Windows 语言检测。对于多种语言共用的短词或仅含汉字的日语，判断可能存在歧义；明确指定日语 OCR 可帮助保留待译的日文汉字。[Windows 本地语言检测](https://learn.microsoft.com/en-us/windows/win32/intl/microsoft-language-detection)

屏译会保留可识别的网址、邮箱、时间码、文件路径、MAC 地址、快捷键、环境变量、命令行选项、色值、数值单位、格式占位符和 HTML 标签。例如 `Press Ctrl+S to save` 里的操作说明仍会翻译，`<b>Save</b>` 中的 `Save` 也会翻译。过滤发生在发送给翻译引擎之前。异常膨胀或连续循环的译文会被抑制。[Android 本地化指南](https://developer.android.com/guide/topics/resources/localization#mark-message-parts)

默认采样间隔为 900 毫秒，从一次截图开始计时。若识别超过间隔，完成后直接采集下一帧，避免积压。相同画面通常跳过 OCR。局部变化时，程序保留未变化的文字行，只识别包含变化的水平区域。遇到大范围变化、缩放画面或裁切边缘可能有文字时，会重新识别整个选区。局部更新后最迟在第 10 次采样进行全量校正。

Windows 暂停后重新开始可复用内存中的译文，保存设置或退出时清空。临时网络错误、限流和部分服务端错误最多重试 3 次，每次重新检查当前画面。服务要求等待超过 5 分钟时停止并提示。大模型返回格式错误时，多条文本的批次可拆成两批重试一次。重试可能产生额外 API 费用。

macOS 和 Linux 连续框选时复用翻译进程，切换模型后在下一次翻译时重新加载，空闲 5 分钟后释放。各平台本地翻译对超过 510 个输入 token 的长句进行分段，优先在标点或词边界切分。

云端引擎仅发送识别到的文字，截图在本机内存中处理。API 密钥使用当前 Windows 用户的 DPAPI 加密保存在 `settings.json` 中。

### 翻译对照表（Windows）

在「设置 → 翻译对照表」点击「保存模板」，用 Excel 或文本编辑器填写原文和译文，保存为 UTF-8 CSV。点击「导入文件」查看条目数量和前 50 条预览，确认后点击「保存」。例如，可以把游戏里的 Continue 固定译成「继续游戏」。

~~~csv
原文,译文
New Game,新游戏
Continue,继续游戏
"Hello, world!",你好，世界！
~~~

也支持制表符分列的 TSV 和每行一条的 TXT（例如 `Continue=继续游戏`）。表头可省略，也可以用 `source,target`。每个文件最多 2 MiB、20,000 条，每列最多 1,024 个字符。原文重复、缺列或空白字段会提示错误，原来的表保持不变。

屏译先跳过受保护的内容和按设置过滤的目标语言，再匹配完整的待译片段。匹配时忽略大小写、首尾空白和连续空白的差异，保留标点。命中的行不会与相邻行合并，未命中的英文折行在合并成段后还会再查一次。`Continue` 不会替换 `Continue reading` 中的单词。匹配成功时直接显示表内译文，原文不会发给翻译服务。其他内容照常使用选定的本地模型、DeepL 或大模型 API。

一次启用一张表，切换语言后仍然生效。表内文字随设置以明文保存在本机 `settings.json`，不依赖原文件。修改文件后请重新导入。取消勾选可暂时停用，点击「移除」可清除导入的副本，原文件不受影响。导入、停用和移除均在保存设置后生效。

### 字幕位置与字形

自动布局把独立字幕放在原文附近。默认偏移下，紧挨的菜单、折行段落或下方空间拥挤的文字会在原文字框内显示中文，底色取自原文。阅读密集网页时，可在「设置 → 字幕与识别 → 译文位置」选择「原位显示（适合网页）」。也可选固定下方、上方或右侧并调整偏移。

字色取自原文字形像素，默认字号按 OCR 行高估算。应用控件若提供字体信息，屏译会尝试沿用字体、粗体和斜体。视频、图片及缺少目标字符的字体使用设置中的默认译文字体。

「设置 → 字幕与识别 → 截图和录屏包含译文」默认关闭。关闭时，屏译请求 Windows 在屏幕捕获中排除字幕层。开启并保存后，整屏或区域截图、录屏可以包含字幕。屏译会在自己的 OCR 图像副本里清除字幕笔画。使用原位字幕时，屏译会在采样瞬间排除字幕层，读取底下的最新原文。只录制其他应用单个窗口的工具，仍可能只得到该窗口本身。[Windows 窗口捕获说明](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

## 从源码构建

在 Windows 源码目录运行以下命令。桌面程序使用系统自带的 .NET Framework 编译器。本地翻译使用 CTranslate2，在 CPU 上推理。

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
powershell -ExecutionPolicy Bypass -File .\setup-local.ps1
.\ScreenLingo.exe
```

在目标平台使用含 Tk 的 Python 3.12 构建程序包：Windows 运行 `py -3.12 packaging/package.py windows-x64`，Apple 芯片的 Mac 运行 `python3.12 packaging/package.py macos-arm64`（需 Xcode 命令行工具），Ubuntu 24.04 x86-64 运行 `python3.12 packaging/package.py linux-x64`（需 `python3-tk`）。产物保存在 `build/release/`。

## 快速回归测试

无需下载模型即可在仓库根目录运行 `python -m unittest discover -s tests -p "test_*.py" -v`。Windows 构建验证程序后可运行 `.\ScreenLingo.Verify.exe --offline`，检查增量识别、坐标、截图缓冲区和本机回环 HTTP 请求。PR 还会在 Linux 上打包，使用 Tesseract 和 OPUS-MT 测试真实图片翻译。

## Windows 验证

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verification
.\ScreenLingo.Verify.exe
.\ScreenLingo.Verify.exe --settings
.\ScreenLingo.Verify.exe --desktop
```

第一组测试执行真实 OCR 和本地模型推理，并用回环 HTTP 服务检查两种云端接口。第二组验证中英文设置窗口、主题与常规设置保存。第三组在交互式桌面上短暂打开测试窗，检查捕获、字幕、焦点、穿透、选区编辑及全局快捷键。

安装 PP-OCRv5 mobile 后，可运行 `.\ScreenLingo.Verify.exe --local-ocr` 验证日英混排、字幕坐标和空白画面的处理。
