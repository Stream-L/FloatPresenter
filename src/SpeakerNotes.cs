using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

sealed class SpeakerNotes
{
    static readonly Regex Separator = new Regex(@"^( {0,3})(\\*)---[\t ]*$");
    static readonly Regex Fence = new Regex(@"^ {0,3}(`{3,}|~{3,})(.*)$");
    readonly List<string> pages;

    internal string FilePath { get; private set; }
    internal bool Dirty { get; private set; }

    internal SpeakerNotes(IEnumerable<string> pages = null, string filePath = null)
    {
        this.pages = pages == null ? new List<string>() : pages.Select(Normalize).ToList();
        FilePath = filePath;
    }

    internal string GetPage(int index) { return index < pages.Count ? pages[index] : ""; }

    internal void EditPage(int index, string content)
    {
        content = Normalize(content);
        if (GetPage(index) == content) return;
        while (pages.Count <= index) pages.Add("");
        pages[index] = content;
        Dirty = true;
    }

    internal static string SidecarPath(string deckPath, string extension)
    {
        return Path.ChangeExtension(deckPath, ".notes" + extension);
    }

    internal static SpeakerNotes LoadSidecar(string deckPath)
    {
        foreach (var extension in new[] { ".md", ".txt" })
        {
            try { return Load(SidecarPath(deckPath, extension)); }
            catch (FileNotFoundException) { }
        }
        return null;
    }

    internal static SpeakerNotes Load(string path)
    {
        string text;
        try { text = File.ReadAllText(path, new UTF8Encoding(false, true)); }
        catch (DecoderFallbackException) { text = File.ReadAllText(path, Encoding.GetEncoding(54936)); }
        return new SpeakerNotes(Parse(text), path);
    }

    internal void Save(string target, bool replace)
    {
        var serialized = String.Join("\n---\n", pages.Select(EscapePage));
        if (pages.Count > 0 && !Parse(serialized).SequenceEqual(pages))
            throw new InvalidDataException("请先闭合讲稿中的代码块，再保存分页讲稿。");

        var temp = Path.Combine(Path.GetDirectoryName(target), Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, serialized, new UTF8Encoding(false));
            if (replace && File.Exists(target)) File.Replace(temp, target, null);
            else File.Move(temp, target);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        FilePath = target;
        Dirty = false;
    }

    static IEnumerable<string> Parse(string text)
    {
        var lines = new List<string>();
        string fence = null;
        foreach (var line in Normalize(text).Split('\n'))
        {
            if (TrackFence(line, ref fence)) { lines.Add(line); continue; }
            var separator = Separator.Match(line);
            if (!separator.Success) { lines.Add(line); continue; }
            if (separator.Groups[2].Length != 0)
            {
                lines.Add(line.Remove(separator.Groups[2].Index, 1));
                continue;
            }
            yield return String.Join("\n", lines);
            lines.Clear();
        }
        yield return String.Join("\n", lines);
    }

    static string EscapePage(string text)
    {
        string fence = null;
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (TrackFence(lines[i], ref fence)) continue;
            var separator = Separator.Match(lines[i]);
            if (separator.Success) lines[i] = lines[i].Insert(separator.Groups[2].Index, "\\");
        }
        return String.Join("\n", lines);
    }

    static bool TrackFence(string line, ref string fence)
    {
        var match = Fence.Match(line);
        if (match.Success)
        {
            var marker = match.Groups[1].Value;
            var suffix = match.Groups[2].Value;
            if (fence == null && (marker[0] == '~' || !suffix.Contains("`")))
            {
                fence = marker;
                return true;
            }
            if (fence != null && marker[0] == fence[0] && marker.Length >= fence.Length && String.IsNullOrWhiteSpace(suffix))
            {
                fence = null;
                return true;
            }
        }
        return fence != null;
    }

    static string Normalize(string text) { return (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'); }
}
