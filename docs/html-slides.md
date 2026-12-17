# 为 FloatPresenter 制作 HTML 课件

内置新手引导使用 XML 和 WPF。自己制作的课件可以直接用 HTML。打开 [两页示例](../examples/05-html-slides.html)，再把同一个文件拖到 FloatPresenter 的 EXE 图标上，或用 `Ctrl+O` 打开。

## 选中正文与分页

HTML 中的普通文字可以选中和复制，无需特定标签。用 `h1`、`p`、`li`、`code` 等语义元素写正文即可。来自截图、Canvas 绘制或只在运行 JavaScript 后出现的内容，属于需要另行提供文字的部分。

每一页用一个 `<section data-slide>`。应用也识别 `class="slide"`，例如一些既有课件会用 `<div class="slide">`。没有分页标记的 HTML 以连续文档打开。FloatPresenter 提取正文、标题、常用列表、代码、表格和网页链接，使用自己的阅读排版。浏览器打开同一个文件时，会应用文件里的 CSS。

```html
<!doctype html>
<html lang="zh-CN">
<meta charset="utf-8">
<title>两页演示</title>
<main>
  <section data-slide>
    <h1>先介绍目标</h1>
    <p>把要演示的文字直接写在 HTML 里。</p>
  </section>
  <section data-slide>
    <h2>再展示步骤</h2>
    <p>打开<a href="https://example.org/">示例链接</a>。</p>
  </section>
</main>
</html>
```

## 直接复制给 AI

```text
把下面的讲稿改成一份可以在 FloatPresenter 打开的 HTML 课件。返回一个完整的 UTF-8 HTML 文件。

每页用一个独立的 <section data-slide>，按播讲顺序放进 <main>。
每页保留一个主要信息。尽量保留原稿措辞，把需要现场操作的步骤放进对应页的正文。
标题用 h1 或 h2，段落用 p，步骤用 ol 和 li，代码用 pre 和 code。
正文在 HTML 中以真实文字出现，让用户可以拖选复制。
网页链接用 a href，保留我给的目的地址。不要用 onclick 模拟链接。
截图可以作为配图，带简短 alt，重要文字另外写进正文。
样式写在文件内，浏览器打开时也应易读。分页由 data-slide 表示，不依赖 CSS 或 JavaScript。
最后检查每页都可单独阅读、链接可点击、所有原文内容确实写进了 HTML。

以下是讲稿：
[在此粘贴讲稿]
```

## 从 Markdown 转出 HTML

使用开源 [Pandoc](https://pandoc.org/MANUAL.html) 的 HTML5 内置模板和 [GitHub Flavored Markdown](https://github.github.com/gfm/)。标题、围栏代码块、列表、表格和链接交给 Pandoc 统一转换。

```powershell
# 普通文档
./scripts/Convert-Markdown.ps1 ./notes.md ./notes.html

# 用一级标题划分页，每个一级标题开始新的一页
./scripts/Convert-Markdown.ps1 ./examples/06-markdown-slides.md ./slides.html -Slides
```

生成的 HTML 可用浏览器打开，也可以用 `Ctrl+O` 在 FloatPresenter 中导入。课件里引用的图片按输入文件中的路径查找。