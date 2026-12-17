using System;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;

sealed partial class Presenter
{
    const string NotesFilter = "Markdown 文件|*.md|文本文件|*.txt";
    SpeakerNotes notes;
    NotesWindow notesWindow;
    string deckPath;
    string notesSavePath;

    string SuggestedNotesPath { get { return deckPath == null ? null : SpeakerNotes.SidecarPath(deckPath, ".md"); } }

    void ToggleNotes()
    {
        CloseMenu();
        if (notesWindow != null && notesWindow.IsVisible)
        {
            notesWindow.HideNotes();
            return;
        }
        ShowNotesWindow(false);
    }

    void ShowNotesWindow(bool preview)
    {
        if (notesWindow == null)
        {
            notesWindow = new NotesWindow(this, Navigate, NewNotes, OpenNotes, () => SaveNotes(false), () => SaveNotes(true));
            UpdateNotesPage();
        }
        if (preview) notesWindow.ShowPreview(false);
        notesWindow.ShowNotes();
    }

    void UpdateNotesPage()
    {
        if (notesWindow != null)
            notesWindow.SetPage(notes, page, SlideCount, NotesFileLabel());
    }

    string NotesFileLabel() { return Path.GetFileName(notesSavePath ?? SuggestedNotesPath ?? notes.FilePath ?? "功能演示.notes.md"); }

    Window NotesDialogOwner { get { return notesWindow != null && notesWindow.IsActive ? (Window)notesWindow : this; } }

    string LoadDeckNotes(ImportedDeck deck)
    {
        notesSavePath = null;
        if (deck == null && reading == null)
        {
            notes = new SpeakerNotes(pages.Select(slide => ((string)slide.Element("notes") ?? "").Trim()));
            return null;
        }
        notes = new SpeakerNotes(deck == null ? null : deck.PowerPointNotes);
        if (deckPath == null) return deck == null ? null : deck.NotesWarning;
        try
        {
            var sidecar = SpeakerNotes.LoadSidecar(deckPath);
            if (sidecar != null)
            {
                notes = sidecar;
                notesSavePath = sidecar.FilePath;
                return null;
            }
        }
        catch (IOException error) { return "无法读取同名讲稿。" + error.Message; }
        catch (UnauthorizedAccessException error) { return "无法读取同名讲稿。" + error.Message; }
        return deck == null ? null : deck.NotesWarning;
    }

    void NewNotes()
    {
        if (!ConfirmNotesChange()) return;
        notes = new SpeakerNotes();
        notesSavePath = null;
        UpdateNotesPage();
        notesWindow.StartEditing();
    }

    void OpenNotes()
    {
        var dialog = new OpenFileDialog { Title = "打开讲稿", CheckFileExists = true, Filter = NotesFilter };
        if (deckPath != null) dialog.InitialDirectory = Path.GetDirectoryName(deckPath);
        if (dialog.ShowDialog(NotesDialogOwner) != true) return;
        try
        {
            var loaded = SpeakerNotes.Load(dialog.FileName);
            bool reload = notes.Dirty && String.Equals(notes.FilePath, dialog.FileName, StringComparison.OrdinalIgnoreCase);
            if (!ConfirmNotesChange()) return;
            notes = reload && !notes.Dirty ? SpeakerNotes.Load(dialog.FileName) : loaded;
            notesSavePath = deckPath == null || IsCurrentSidecar(notes.FilePath) ? notes.FilePath : null;
            UpdateNotesPage();
            notesWindow.ShowPreview();
        }
        catch (IOException error) { ReportNotesError("打开讲稿失败", error); }
        catch (UnauthorizedAccessException error) { ReportNotesError("打开讲稿失败", error); }
    }

    bool IsCurrentSidecar(string path)
    {
        return deckPath != null && (String.Equals(path, SuggestedNotesPath, StringComparison.OrdinalIgnoreCase) ||
            String.Equals(path, SpeakerNotes.SidecarPath(deckPath, ".txt"), StringComparison.OrdinalIgnoreCase));
    }

    bool SaveNotes(bool saveAs)
    {
        var suggested = SuggestedNotesPath;
        var path = notesSavePath;
        bool replace = path != null;
        if (!saveAs && path == null) path = suggested;
        if (saveAs || path == null)
        {
            var dialog = new SaveFileDialog {
                Title = "保存讲稿", Filter = NotesFilter, DefaultExt = ".md", AddExtension = true, OverwritePrompt = false
            };
            var initial = suggested ?? notesSavePath ?? notes.FilePath;
            if (initial != null)
            {
                dialog.InitialDirectory = Path.GetDirectoryName(initial);
                dialog.FileName = Path.GetFileName(initial);
                if (Path.GetExtension(initial).Equals(".txt", StringComparison.OrdinalIgnoreCase)) dialog.FilterIndex = 2;
            }
            else dialog.FileName = "功能演示.notes.md";
            if (dialog.ShowDialog(NotesDialogOwner) != true) return false;
            path = dialog.FileName;
            replace = false;
        }
        if (String.Equals(path, deckPath, StringComparison.OrdinalIgnoreCase))
        {
            ReportNotesError("保存讲稿失败", new IOException("请为讲稿选择一个和演示文档不同的文件名。"));
            return false;
        }
        if (!replace && File.Exists(path))
        {
            var answer = NotesWindow.ShowPrompt(NotesDialogOwner, "覆盖已有讲稿？",
                "文件「" + Path.GetFileName(path) + "」已经存在。覆盖后将以当前讲稿为准。", "覆盖保存", "取消");
            if (answer != MessageBoxResult.Yes) return false;
            replace = true;
        }
        try
        {
            notes.Save(path, replace);
            notesSavePath = path;
            if (notesWindow != null) notesWindow.UpdateStatus(NotesFileLabel());
            return true;
        }
        catch (InvalidDataException error) { ReportNotesError("保存讲稿失败", error); }
        catch (IOException error) { ReportNotesError("保存讲稿失败", error); }
        catch (UnauthorizedAccessException error) { ReportNotesError("保存讲稿失败", error); }
        return false;
    }

    bool ConfirmNotesChange()
    {
        if (!notes.Dirty) return true;
        var answer = NotesWindow.ShowPrompt(NotesDialogOwner, "保存讲稿修改？",
            "当前讲稿还有未保存的修改。", "保存", "取消", "不保存");
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && SaveNotes(false));
    }

    void ReportNotesError(string title, Exception error)
    {
        NotesWindow.ShowPrompt(NotesDialogOwner, title, error.Message, "确定");
    }
}
