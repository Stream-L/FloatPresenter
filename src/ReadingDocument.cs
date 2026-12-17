using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;

sealed class ReadingDocument
{
    internal readonly string Title;
    readonly string plainText;
    readonly XElement markup;
    readonly XElement[] pages;
    internal bool IsPaged { get { return pages.Length != 0; } }
    internal int PageCount { get { return Math.Max(1, pages.Length); } }
    static readonly Regex WebUrl = new Regex(@"https?://[^\s<>]+", RegexOptions.IgnoreCase);

    ReadingDocument(string title, string plainText, XElement markup)
    {
        Title = title;
        this.plainText = plainText;
        this.markup = markup;
        pages = markup == null ? new XElement[0] : markup.Elements("presentation-page").ToArray();
    }

    internal static ReadingDocument LoadUserGuide(string htmlPath)
    {
        var pagesPath = Path.ChangeExtension(htmlPath, ".pages.docbook");
        return FromDocBook("浮窗演示使用手册", File.ReadAllText(pagesPath, Encoding.UTF8));
    }

    static ReadingDocument FromDocBook(string title, string xml)
    {
        return new ReadingDocument(title, null,
            XElement.Parse("<document xmlns:xlink=\"http://www.w3.org/1999/xlink\">" + xml + "</document>", LoadOptions.PreserveWhitespace));
    }

    internal static ReadingDocument Load(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        string title = Path.GetFileNameWithoutExtension(path);
        if (extension == ".txt")
        {
            string text;
            try { text = File.ReadAllText(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { text = File.ReadAllText(path, Encoding.GetEncoding(54936)); }
            return new ReadingDocument(title, text, null);
        }

        string format = extension == ".docx" ? "docx" : extension == ".epub" ? "epub" : extension == ".html" || extension == ".htm" ? "html" : "gfm";
        var filter = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "html-pages.lua");
        var options = format == "html" ? " --lua-filter \"" + filter + "\"" : "";
        var settings = new ProcessStartInfo("pandoc.exe", "-f " + format + " -t docbook5" + options + " \"" + path + "\"") {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        Process converter;
        try { converter = Process.Start(settings); }
        catch (System.ComponentModel.Win32Exception error)
        {
            if (error.NativeErrorCode != 2) throw;
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Pandoc", "pandoc.exe");
            if (!File.Exists(installed)) throw new InvalidOperationException("打开 HTML、Markdown、DOCX 或 EPUB 需要安装 Pandoc。");
            settings.FileName = installed;
            converter = Process.Start(settings);
        }
        using (converter)
        {
            var errors = converter.StandardError.ReadToEndAsync();
            var xml = converter.StandardOutput.ReadToEnd();
            converter.WaitForExit();
            if (converter.ExitCode != 0) throw new InvalidDataException(errors.GetAwaiter().GetResult().Trim());
            return FromDocBook(title, xml);
        }
    }

    internal RichTextBox View(bool floating, Action<string> open, int page = 0)
    {
        var document = new FlowDocument {
            FontFamily = Presenter.FloatingFont, FontSize = floating ? 20 : 23,
            Foreground = Presenter.Ink, PagePadding = new Thickness(floating ? 26 : 72, 20, floating ? 26 : 72, 24),
            ColumnWidth = Double.PositiveInfinity, LineHeight = floating ? 31 : 36
        };
        if (plainText != null)
            foreach (var line in plainText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var paragraph = new Paragraph { Margin = new Thickness(0) };
                AddPlainText(paragraph.Inlines, line, open);
                document.Blocks.Add(paragraph);
            }
        else WriteBlocks(document.Blocks, IsPaged ? pages[page] : markup, open, 0);

        return new RichTextBox(document) {
            IsReadOnly = true, IsDocumentEnabled = true, IsUndoEnabled = false,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
            Background = Presenter.Paper, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    static void WriteBlocks(BlockCollection output, XElement source, Action<string> open, int depth)
    {
        foreach (var element in source.Elements())
        {
            switch (element.Name.LocalName)
            {
                case "section":
                case "chapter":
                case "article":
                case "book":
                case "info":
                case "blockquote":
                    WriteBlocks(output, element, open, depth + 1);
                    break;
                case "title":
                    var title = MakeParagraph(element, open);
                    title.FontSize = depth <= 1 ? 33 : 26;
                    title.FontWeight = FontWeights.SemiBold;
                    title.LineHeight = 40;
                    title.Margin = new Thickness(0, 13, 0, 11);
                    output.Add(title);
                    break;
                case "para":
                case "simpara":
                    output.Add(MakeParagraph(element, open));
                    break;
                case "term":
                    var term = MakeParagraph(element, open);
                    term.FontWeight = FontWeights.SemiBold;
                    term.Margin = new Thickness(0, 4, 0, 2);
                    output.Add(term);
                    break;
                case "programlisting":
                case "screen":
                    var code = new Paragraph(new Run(element.Value)) { FontFamily = new System.Windows.Media.FontFamily("Consolas") };
                    output.Add(code);
                    break;
                case "itemizedlist":
                case "orderedlist":
                    var items = new List { MarkerStyle = element.Name.LocalName == "orderedlist" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc };
                    foreach (var child in element.Elements().Where(node => node.Name.LocalName == "listitem"))
                    {
                        var item = new ListItem();
                        WriteBlocks(item.Blocks, child, open, depth);
                        items.ListItems.Add(item);
                    }
                    output.Add(items);
                    break;
                case "table":
                case "informaltable":
                    var table = new Table();
                    var rows = new TableRowGroup();
                    table.RowGroups.Add(rows);
                    foreach (var row in element.Descendants().Where(node => node.Name.LocalName == "row"))
                    {
                        var cells = new TableRow();
                        foreach (var entry in row.Elements().Where(node => node.Name.LocalName == "entry"))
                        {
                            var cell = new TableCell {
                                BorderBrush = Presenter.Line, BorderThickness = new Thickness(1),
                                Padding = new Thickness(7, 4, 7, 4)
                            };
                            if (entry.Elements().Any(node => node.Name.LocalName == "para"))
                                WriteBlocks(cell.Blocks, entry, open, depth);
                            else cell.Blocks.Add(MakeParagraph(entry, open));
                            cells.Cells.Add(cell);
                        }
                        rows.Rows.Add(cells);
                    }
                    output.Add(table);
                    break;
                case "figure":
                case "informalfigure":
                case "mediaobject":
                    string caption = element.Value.Trim();
                    if (caption.Length != 0) output.Add(new Paragraph(new Run(caption)));
                    break;
                default:
                    if (element.HasElements) WriteBlocks(output, element, open, depth);
                    break;
            }
        }
    }

    static Paragraph MakeParagraph(XElement element, Action<string> open)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
        WriteInlines(paragraph.Inlines, element, open);
        var start = paragraph.Inlines.FirstInline as Run;
        var end = paragraph.Inlines.LastInline as Run;
        if (start != null) start.Text = start.Text.TrimStart();
        if (end != null) end.Text = end.Text.TrimEnd();
        return paragraph;
    }

    static void WriteInlines(InlineCollection output, XElement element, Action<string> open)
    {
        foreach (var node in element.Nodes())
        {
            var text = node as XText;
            if (text != null)
            {
                output.Add(new Run(Regex.Replace(text.Value, @"\s+", " ")));
                continue;
            }
            var part = node as XElement;
            if (part == null) continue;
            if (part.Name.LocalName == "link")
            {
                string target = (string)part.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
                Uri uri;
                if (Uri.TryCreate(target, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
                {
                    var link = Link(part.Value, target, open);
                    output.Add(link);
                }
                else WriteInlines(output, part, open);
                continue;
            }
            Span span = part.Name.LocalName == "emphasis" ?
                ((string)part.Attribute("role") == "strong" ? (Span)new Bold() : new Italic()) : new Span();
            if (part.Name.LocalName == "literal") span.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            WriteInlines(span.Inlines, part, open);
            output.Add(span);
        }
    }

    static Hyperlink Link(string label, string target, Action<string> open)
    {
        var link = new Hyperlink(new Run(label)) { Foreground = Presenter.Accent, ToolTip = target };
        link.Click += delegate { open(target); };
        return link;
    }

    static void AddPlainText(InlineCollection output, string text, Action<string> open)
    {
        int start = 0;
        foreach (Match match in WebUrl.Matches(text))
        {
            output.Add(new Run(text.Substring(start, match.Index - start)));
            var address = match.Value.TrimEnd('.', ',', ')', '。', '，');
            output.Add(Link(address, address, open));
            output.Add(new Run(match.Value.Substring(address.Length)));
            start = match.Index + match.Length;
        }
        output.Add(new Run(text.Substring(start)));
    }
}
