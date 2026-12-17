using System;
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
            if (extension != ".pdf")
            {
                pdf = Path.Combine(temp, "slides.pdf");
                ExportPowerPoint(file, pdf);
            }
            RunRenderer(pdf, temp);
            return new ImportedDeck(temp, Path.GetFileNameWithoutExtension(file));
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

    static void ExportPowerPoint(string file, string pdf)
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

    static void CleanDirectory(string path)
    {
        try { Directory.Delete(path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose() { CleanDirectory(directory); }
}