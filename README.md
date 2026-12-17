# 浮窗演示 · FloatPresenter

浮窗演示（FloatPresenter）是 Windows 上的课件与文档演示工具。可以先全屏讲解，再把当前内容缩到桌面角落，同时保留链接、截图卡片和画笔。

完整操作流程、按键和截图位置见[使用手册](docs/guide.html)。应用菜单里也可打开使用说明。

## 安装与运行

在 [GitHub Releases](https://github.com/Stream-L/FloatPresenter/releases/latest) 下载 Windows x64 安装包。安装完成后，从开始菜单打开「浮窗演示」。初次启动会显示内置引导。用 `Ctrl+O` 打开 [通用示例](examples) 或自己的文档。

| 操作 | 按键 |
| --- | --- |
| 在全屏和悬浮之间切换 | `F11` |
| 翻页 | 页面九宫格的左下格 / 右下格，或使用方向键与滚轮 |
| 缩放悬浮窗 | `Ctrl` + 滚轮 |
| 打开控制菜单 | `F1` |
| 复制文档中的选区 | `Ctrl+C` |
| 把剪贴板里的截图或文字固定在鼠标位置 | `Ctrl+Shift+V` |
| 荧光笔 / 激光笔 | `Ctrl+Shift+H` / `Ctrl+Shift+L` |
| 擦除荧光笔 | 批注开启时右键目标区域，或按 `Ctrl+Shift+Delete` 清除桌面笔迹 |
| 退出画笔 | `Esc` |

悬浮窗默认出现在当前屏幕左上角。按住底边中部可移动窗口，拖动右下角或按住 `Ctrl` 滚动滚轮可调整尺寸，缩放以窗口左上角为基准。可在程序旁建立 `hotkey.txt`，写入一个按键组合来修改全局粘贴快捷键。

右键悬浮窗、截图卡片或便签可清除该元素的荧光笔迹。右键桌面空白处或按 `Ctrl+Shift+Delete` 可清除桌面笔迹。截图卡片在退出画笔后也可通过右键菜单清除标记。激光笔迹会自动淡出，按 `Esc` 可立即退出激光笔。

## 制作课件

[HTML 分页示例](examples/05-html-slides.html) 和 [制作说明与 AI 提示词](docs/html-slides.md) 可直接参考。用 `scripts/Convert-Markdown.ps1` 可通过 Pandoc 的 HTML5 模板转换 Markdown。

## 打开的格式

- **TXT** 直接以可选择的文本显示。
- **HTML、Markdown、DOCX 和 EPUB** 使用 [Pandoc](https://pandoc.org/installing.html) 转为阅读视图，保留标题、段落、列表、简单表格及常用外链。Word 的页眉、分页和复杂版式以原文件为准。EPUB 支持无 DRM 的文本内容。
- **PDF** 使用 Python 和 [PyMuPDF](https://pymupdf.readthedocs.io/en/latest/installation.html) 显示原页面并提供文字层选择。仅有图像的扫描页需先做 OCR。可用 `python -m pip install pymupdf` 安装渲染依赖。
- **PPT、PPTX** 需要本机 Microsoft PowerPoint，并共用 PDF 的渲染依赖。通用演示工具以静态页方式播放导入后的幻灯片，转换后保留的文字可以拖选复制。

## 从源码构建

在 Windows x64 的 PowerShell 中运行 `./scripts/build.ps1`，然后打开 `dist/FloatPresenter/FloatPresenter.exe`。运行 `./scripts/package.ps1 -Version 0.1.0 -InnoCompiler 'C:/path/to/ISCC.exe'` 可使用 Inno Setup 6 构建安装器与 SHA-256 校验文件。如有简体中文 Inno Setup 语言文件，可通过 `-ChineseMessages` 指定。

`src` 存放 C# 与 WPF 应用代码，`assets` 存放内置引导、图标和字体，`tools` 存放文档转换脚本，`scripts` 和 `packaging` 存放构建与打包文件。使用说明与示例见 `docs` 和 `examples`。

## 致谢

项目内的 Noto Sans SC 采用 [SIL Open Font License](assets/fonts/OFL.txt)。

内置引导和 HTML 示例的版式参考 Zara Zhang 的 [Editorial Forest](https://github.com/zarazhangrui/beautiful-html-templates/tree/main/templates/editorial-forest) ，并使用轻量的蓝色无衬线样式。原模板使用 [MIT 许可证](docs/editorial-forest-license.txt)。