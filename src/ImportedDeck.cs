using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

sealed class ImportedDeck : IDisposable
{
    readonly string directory;
    internal readonly XElement[] Pages;
    internal readonly string Title;
    internal string[] PowerPointNotes { get; private set; }
    internal string NotesWarning { get; private set; }

    ImportedDeck(string directory, string title)
    {
        this.directory = directory;
        Title = title;
        Pages = XDocument.Load(Path.Combine(directory, "pages.xml")).Root.Elements("page").ToArray();
        if (Pages.Length == 0) throw new InvalidDataException("这个文件没有可播放的页面。");
    }

    internal string ImagePath(int index) { return Path.Combine(directory, (string)Pages[index].Attribute("file")); }

    internal static ImportedDeck Load(string file)
    {
        string extension = Path.GetExtension(file).ToLowerInvariant();
        if (extension != ".pdf" && extension != ".ppt" && extension != ".pptx")
            throw new NotSupportedException("请选择 .ppt、.pptx 或 .pdf 文件。");

        var temp = Path.Combine(Path.GetTempPath(), "floatpresenter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var pdf = file;
            var notes = new List<string>();
            var visibleNotes = new List<string>();
            string notesWarning = null;
            if (extension != ".pdf")
            {
                pdf = Path.Combine(temp, "slides.pdf");
                notesWarning = ExportPowerPoint(file, pdf, notes, visibleNotes);
            }
            RunRenderer(pdf, temp);
            var result = new ImportedDeck(temp, Path.GetFileNameWithoutExtension(file));
            if (notesWarning == null && notes.Any(note => !String.IsNullOrWhiteSpace(note)))
            {
                // PDF export can omit hidden slides. Match the exported page sequence before exposing notes.
                if (result.Pages.Length == notes.Count) result.PowerPointNotes = notes.ToArray();
                else if (result.Pages.Length == visibleNotes.Count) result.PowerPointNotes = visibleNotes.ToArray();
                else notesWarning = "PowerPoint 页备注与导出的页数不一致。";
            }
            result.NotesWarning = notesWarning;
            return result;
        }
        catch
        {
            CleanDirectory(temp);
            throw;
        }
    }

    static void RunRenderer(string pdf, string directory)
    {
        var renderer = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "ImportSlides.py");
        foreach (var python in new[] { "python.exe", "py.exe" })
        {
            var settings = new ProcessStartInfo(python, Quote(renderer) + " " + Quote(pdf) + " " + Quote(directory)) {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8
            };
            settings.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            Process process;
            try { process = Process.Start(settings); }
            catch (System.ComponentModel.Win32Exception error)
            {
                if (error.NativeErrorCode == 2) continue;
                throw;
            }
            using (process)
            {
                string details = process.StandardError.ReadToEnd().Trim();
                process.WaitForExit();
                if (process.ExitCode == 0) return;
                if (!details.Contains("No module named 'fitz'")) throw new InvalidDataException(details);
            }
        }
        throw new InvalidOperationException("PDF 导入需要 Python 和 PyMuPDF。");
    }

    static string Quote(string path) { return "\"" + path + "\""; }

    static string ExportPowerPoint(string file, string pdf, List<string> notes, List<string> visibleNotes)
    {
        var type = Type.GetTypeFromProgID("PowerPoint.Application");
        if (type == null) throw new InvalidOperationException("打开 PPT 需要安装 Microsoft PowerPoint。");
        dynamic app = Activator.CreateInstance(type);
        dynamic presentations = null;
        dynamic deck = null;
        try
        {
            presentations = app.Presentations;
            int security = app.AutomationSecurity;
            try
            {
                app.AutomationSecurity = 3;
                deck = presentations.Open(file, -1, 0, 0);
            }
            finally { app.AutomationSecurity = security; }
            deck.SaveCopyAs(pdf, 32);
            try { ReadPowerPointNotes(deck, notes, visibleNotes); }
            catch (COMException error) { return "无法读取 PowerPoint 页备注。" + error.Message; }
            return null;
        }
        finally
        {
            if (deck != null)
            {
                try { deck.Close(); }
                finally { Marshal.FinalReleaseComObject(deck); }
            }
            if (presentations != null) Marshal.FinalReleaseComObject(presentations);
            Marshal.FinalReleaseComObject(app);
        }
    }

    static void ReadPowerPointNotes(dynamic deck, List<string> notes, List<string> visibleNotes)
    {
        dynamic slides = deck.Slides;
        try
        {
            for (int i = 1; i <= (int)slides.Count; i++)
            {
                dynamic slide = slides.Item(i);
                dynamic transition = null;
                try
                {
                    string text = ReadNotesBody(slide);
                    notes.Add(text);
                    transition = slide.SlideShowTransition;
                    if ((int)transition.Hidden == 0) visibleNotes.Add(text);
                }
                finally
                {
                    Release(transition);
                    Release(slide);
                }
            }
        }
        finally { Release(slides); }
    }

    static string ReadNotesBody(dynamic slide)
    {
        dynamic page = null, shapes = null, placeholders = null;
        try
        {
            page = slide.NotesPage;
            shapes = page.Shapes;
            placeholders = shapes.Placeholders;
            for (int i = 1; i <= (int)placeholders.Count; i++)
            {
                dynamic shape = null, format = null, frame = null, range = null;
                try
                {
                    shape = placeholders.Item(i);
                    format = shape.PlaceholderFormat;
                    const int notesBody = 2;
                    if ((int)format.Type != notesBody) continue;
                    frame = shape.TextFrame;
                    if ((int)frame.HasText == 0) return "";
                    range = frame.TextRange;
                    return ((string)range.Text).Replace('\v', '\n');
                }
                finally
                {
                    Release(range);
                    Release(frame);
                    Release(format);
                    Release(shape);
                }
            }
            return "";
        }
        finally
        {
            Release(placeholders);
            Release(shapes);
            Release(page);
        }
    }

    static void Release(object value)
    {
        if (value != null) Marshal.ReleaseComObject(value);
    }

    static void CleanDirectory(string path)
    {
        try { Directory.Delete(path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose() { CleanDirectory(directory); }
}
