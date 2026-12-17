using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

static class NotesMarkdown
{
    internal const double BodyFontSize = 17;
    static readonly Regex Heading = new Regex(@"^ {0,3}(#{1,6})[\t ]+(.+?)(?:[\t ]+#+)?[\t ]*$");
    static readonly Regex ListMarker = new Regex(@"^([\t ]*)([-+*]|[0-9]{1,9}[.)])[\t ]+(.+)$");
    static readonly Regex Fence = new Regex(@"^ {0,3}(`{3,}|~{3,})(.*)$");
    static readonly Regex InlineStyle = new Regex(
        @"(?<escape>\\[\\`*_])|(?<code>`+)(?<literal>[^`]+)\k<code>|(?<!\*)\*{3}(?<both>\S(?:.*?\S)?)\*{3}(?!\*)|(?<strong>\*{2}|(?<!\w)_{2})(?<bold>\S(?:.*?\S)?)\k<strong>|(?<em>\*(?!\*)|(?<!\w)_(?!_))(?<italic>\S(?:.*?\S)?)\k<em>");
    static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");

    internal static FlowDocument Render(string markdown, Brush foreground, Brush muted)
    {
        var document = new FlowDocument {
            FontFamily = Presenter.FloatingFont, FontSize = BodyFontSize, Foreground = foreground,
            PagePadding = new Thickness(0), ColumnWidth = Double.PositiveInfinity, LineHeight = 25
        };
        if (String.IsNullOrWhiteSpace(markdown))
        {
            document.Blocks.Add(new Paragraph(new Run("本页还没有讲稿。点「编辑」开始。")) { Foreground = muted });
            return document;
        }

        var lines = markdown.Split('\n');
        Paragraph paragraph = null;
        for (int index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (String.IsNullOrWhiteSpace(line)) { paragraph = null; continue; }
            var fence = Fence.Match(line);
            if (fence.Success)
            {
                paragraph = null;
                document.Blocks.Add(ReadCode(lines, ref index, fence.Groups[1].Value));
                continue;
            }
            var heading = Heading.Match(line);
            if (heading.Success)
            {
                paragraph = null;
                double size = Math.Max(17, 28 - 2 * heading.Groups[1].Length);
                var title = new Paragraph {
                    FontSize = size, LineHeight = size + 9, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, document.Blocks.Count > 0 ? 7 : 0, 0, 7)
                };
                WriteInlines(title.Inlines, heading.Groups[2].Value);
                document.Blocks.Add(title);
                continue;
            }
            var marker = ListMarker.Match(line);
            if (marker.Success)
            {
                paragraph = null;
                document.Blocks.Add(ReadList(lines, ref index, marker));
                continue;
            }
            if (paragraph == null)
            {
                paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 9) };
                document.Blocks.Add(paragraph);
            }
            else paragraph.Inlines.Add(new LineBreak());
            WriteInlines(paragraph.Inlines, line);
        }
        return document;
    }

    static List ReadList(string[] lines, ref int index, Match marker)
    {
        int indent = Indentation(marker.Groups[1].Value);
        string symbol = marker.Groups[2].Value;
        bool ordered = symbol.Length > 1;
        var list = new List {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 9), Padding = new Thickness(24, 0, 0, 0),
            MarkerOffset = 4
        };
        if (ordered) list.StartIndex = Math.Max(1, Int32.Parse(symbol.Substring(0, symbol.Length - 1), CultureInfo.InvariantCulture));
        while (true)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            WriteInlines(paragraph.Inlines, marker.Groups[3].Value);
            var item = new ListItem(paragraph);
            list.ListItems.Add(item);
            while (index + 1 < lines.Length)
            {
                var nested = ListMarker.Match(lines[index + 1]);
                if (!nested.Success || Indentation(nested.Groups[1].Value) <= indent) break;
                index++;
                item.Blocks.Add(ReadList(lines, ref index, nested));
            }
            if (index + 1 == lines.Length) break;
            marker = ListMarker.Match(lines[index + 1]);
            if (!marker.Success || Indentation(marker.Groups[1].Value) != indent || (marker.Groups[2].Length > 1) != ordered) break;
            index++;
        }
        return list;
    }

    static int Indentation(string spaces) { return spaces.Replace("\t", "    ").Length; }

    static Paragraph ReadCode(string[] lines, ref int index, string marker)
    {
        var code = new Paragraph {
            FontFamily = Mono, FontSize = 14, LineHeight = 22,
            Background = Presenter.Paint("#15FFFFFF"), Padding = new Thickness(8), Margin = new Thickness(0, 2, 0, 9)
        };
        while (index + 1 < lines.Length)
        {
            var line = lines[++index];
            var end = Fence.Match(line);
            if (end.Success && end.Groups[1].Value[0] == marker[0] && end.Groups[1].Length >= marker.Length &&
                String.IsNullOrWhiteSpace(end.Groups[2].Value)) break;
            if (code.Inlines.Count != 0) code.Inlines.Add(new LineBreak());
            code.Inlines.Add(new Run(line));
        }
        return code;
    }

    static void WriteInlines(InlineCollection inlines, string text)
    {
        int offset = 0;
        foreach (Match match in InlineStyle.Matches(text))
        {
            if (match.Index > offset) inlines.Add(new Run(text.Substring(offset, match.Index - offset)));
            if (match.Groups["escape"].Success) inlines.Add(new Run(match.Value.Substring(1)));
            else if (match.Groups["literal"].Success)
            {
                inlines.Add(new Run(match.Groups["literal"].Value) { FontFamily = Mono, Background = Presenter.Paint("#1CFFFFFF") });
            }
            else
            {
                Span style;
                var content = match.Groups["both"];
                if (content.Success) style = new Span { FontWeight = FontWeights.Bold, FontStyle = FontStyles.Italic };
                else if ((content = match.Groups["bold"]).Success) style = new Bold();
                else { content = match.Groups["italic"]; style = new Italic(); }
                WriteInlines(style.Inlines, content.Value);
                inlines.Add(style);
            }
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) inlines.Add(new Run(text.Substring(offset)));
    }
}
