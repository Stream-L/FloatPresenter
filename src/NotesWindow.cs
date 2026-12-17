using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using Screen = System.Windows.Forms.Screen;
using Path = System.IO.Path;

sealed partial class NotesWindow : Window
{
    static readonly Brush PanelFill = Presenter.Paint("#E8101217");
    static readonly Brush ForegroundText = Presenter.Paint("#F1F3F8");
    static readonly Brush MutedText = Presenter.Paint("#BBC3D0");
    static readonly Brush AccentText = Presenter.Paint("#B3D6FF");
    static readonly Brush Outline = Presenter.Paint("#27E5EDFF");
    static readonly Brush HoverFill = Presenter.Paint("#27ACCFFF");
    static readonly Brush SelectedFill = Presenter.Paint("#31ACCFFF");
    static readonly string PlacementFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FloatPresenter", "notes-window.xml");
    readonly TextBox editor;
    readonly RichTextBox preview;
    readonly TextBlock status, fileLabel, pageLabel;
    readonly Button editButton, previewButton, previousPage, nextPage;
    readonly ContextMenu menu;
    readonly Window presenter;
    readonly Action save;
    SpeakerNotes notes;
    string currentFileLabel;
    int page;
    bool updating, editing, closing;
    string monitor;
    Rect? placement;

    internal NotesWindow(Window presenter, Action<int> navigate, Action create, Action open, Action save, Action saveAs)
    {
        this.presenter = presenter;
        this.save = save;
        Title = "讲稿";
        Width = 488;
        Height = 350;
        MinWidth = 340;
        MinHeight = 196;
        Icon = presenter.Icon;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        FontFamily = Presenter.FloatingFont;
        UseLayoutRounding = true;

        var surface = CardSurface();
        surface.Margin = new Thickness(14, 10, 14, 16);
        var layout = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(11, 8, 8, 8) };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        var title = Label("讲稿", 13, ForegroundText, true);
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);
        Presenter.DragFrom(title, this);

        var pager = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(pager, Dock.Left);
        previousPage = PageButton("‹", "演示文档上一页", () => navigate(-1));
        nextPage = PageButton("›", "演示文档下一页", () => navigate(1));
        pageLabel = Label("", 10, AccentText);
        var counter = Presenter.Surface(Presenter.Paint("#1E9FC8FF"), false, 6);
        counter.Padding = new Thickness(5, 3, 5, 3);
        counter.VerticalAlignment = VerticalAlignment.Center;
        counter.Child = pageLabel;
        pager.Children.Add(previousPage);
        pager.Children.Add(counter);
        pager.Children.Add(nextPage);
        header.Children.Add(pager);
        var dragArea = new Border { Background = Brushes.Transparent };
        header.Children.Add(dragArea);
        Presenter.DragFrom(dragArea, this);

        previewButton = WindowButton("预览", "预览 Markdown", () => ShowPreview());
        editButton = WindowButton("编辑", "编辑当前页讲稿", StartEditing);
        controls.Children.Add(previewButton);
        controls.Children.Add(editButton);
        var menuButton = WindowButton("⋯", "讲稿菜单", OpenMenu);
        menuButton.FontSize = 17;
        menuButton.Margin = new Thickness(4, 0, 0, 0);
        controls.Children.Add(menuButton);
        var hideButton = WindowButton("×", "隐藏讲稿（F2）", HideNotes);
        hideButton.FontSize = 17;
        controls.Children.Add(hideButton);
        menu = CreateMenu(menuButton, create, open, saveAs);
        layout.Children.Add(Edge(header, true));

        var footer = new DockPanel { Margin = new Thickness(12, 7, 20, 7) };
        status = Label("", 10, MutedText);
        status.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(status, Dock.Right);
        footer.Children.Add(status);
        fileLabel = Label("", 10, MutedText);
        fileLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        footer.Children.Add(fileLabel);
        layout.Children.Add(Edge(footer, false));

        preview = new RichTextBox {
            IsReadOnly = true, IsUndoEnabled = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 10, 10, 4), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            SelectionBrush = SelectedFill
        };
        AutomationProperties.SetName(preview, "当前页讲稿预览");

        editor = new TextBox {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = NotesMarkdown.BodyFontSize,
            Padding = preview.Padding, Foreground = ForegroundText, CaretBrush = ForegroundText,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), SelectionBrush = SelectedFill,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed,
            SpellCheck = { IsEnabled = false }
        };
        AutomationProperties.SetName(editor, "当前页讲稿（Markdown）");
        editor.TextChanged += delegate {
            if (updating || notes == null) return;
            notes.EditPage(page, editor.Text);
            UpdateStatus(currentFileLabel);
        };
        var body = new Grid();
        body.Children.Add(preview);
        body.Children.Add(editor);
        layout.Children.Add(body);
        surface.Child = layout;
        var shell = new Grid();
        shell.Children.Add(surface);
        shell.Children.Add(ResizeGrip());
        Content = shell;
        UpdateMode();

        var owner = new WindowInteropHelper(presenter).Handle;
        if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner;
        SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(OnWindowMessage); };
        PreviewKeyDown += OnKey;
        Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (closing) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(delegate { if (!closing) HideNotes(); }));
        };
        Closed += delegate { SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged; };
        LoadPlacement();
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    static TextBlock Label(string text, double size, Brush foreground, bool bold = false)
    {
        var label = Presenter.Text(text, size, foreground, bold);
        label.FontFamily = Presenter.FloatingFont;
        label.TextWrapping = TextWrapping.NoWrap;
        return label;
    }

    static Border CardSurface()
    {
        var surface = Presenter.Surface(PanelFill, true, 16);
        surface.BorderBrush = Outline;
        surface.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = .34, BlurRadius = 18, ShadowDepth = 4, Direction = 270 };
        return surface;
    }

    static Button PageButton(string glyph, string hint, Action action)
    {
        var button = WindowButton(glyph, hint, action);
        button.FontFamily = Presenter.Sans;
        button.FontSize = 19;
        button.Foreground = AccentText;
        button.Margin = new Thickness(0);
        button.MinWidth = 22;
        return button;
    }

    static Border Edge(FrameworkElement content, bool top)
    {
        var border = new Border {
            BorderBrush = Outline, BorderThickness = top ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0),
            Child = content
        };
        DockPanel.SetDock(border, top ? Dock.Top : Dock.Bottom);
        return border;
    }

    static Button WindowButton(string text, string hint, Action action)
    {
        var button = new Button {
            Content = text, FontSize = 12, Foreground = ForegroundText, Background = Brushes.Transparent,
            MinWidth = 26, Height = 28, Cursor = Cursors.Hand, Margin = new Thickness(2, 0, 0, 0)
        };
        var frame = new FrameworkElementFactory(typeof(Border), "Frame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        frame.SetValue(Border.PaddingProperty, new Thickness(6, 1, 6, 1));
        frame.SetValue(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
        template.Triggers.Add(FillOn(IsMouseOverProperty, "Frame"));
        template.Triggers.Add(FillOn(IsKeyboardFocusedProperty, "Frame"));
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, .32, "Frame"));
        template.Triggers.Add(disabled);
        button.Template = template;
        button.Click += delegate { action(); };
        AutomationProperties.SetName(button, hint);
        Presenter.HoverHint(button, hint);
        return button;
    }

    static Trigger FillOn(DependencyProperty property, string element)
    {
        var trigger = new Trigger { Property = property, Value = true };
        trigger.Setters.Add(new Setter(Border.BackgroundProperty, HoverFill, element));
        return trigger;
    }

    ContextMenu CreateMenu(Button anchor, Action create, Action open, Action saveAs)
    {
        var result = new ContextMenu {
            PlacementTarget = anchor, Placement = PlacementMode.Custom, HasDropShadow = false,
            CustomPopupPlacementCallback = delegate(Size popup, Size target, Point offset) {
                return new[] {
                    new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 5), PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(new Point(target.Width - popup.Width, -popup.Height - 5), PopupPrimaryAxis.Horizontal)
                };
            }
        };
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Presenter.Paint("#FB191D26"));
        frame.SetValue(Border.BorderBrushProperty, Outline);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        frame.SetValue(Border.PaddingProperty, new Thickness(6));
        frame.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        result.Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame };

        result.Items.Add(Command("＋", "新建讲稿", "", create, true));
        result.Items.Add(Command("↗", "打开讲稿…", "", open));
        result.Items.Add(Command("↓", "保存讲稿", "Ctrl+S", save));
        result.Items.Add(Command("…", "另存为…", "", saveAs));
        var divider = new Separator();
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(Border.BackgroundProperty, Outline);
        line.SetValue(HeightProperty, 1.0);
        line.SetValue(MarginProperty, new Thickness(7, 5, 7, 5));
        divider.Template = new ControlTemplate(typeof(Separator)) { VisualTree = line };
        result.Items.Add(divider);
        var move = Command("⇄", "移到另一屏", "", MoveToOtherScreen);
        result.Items.Add(move);
        result.Items.Add(Command("×", "隐藏讲稿", "F2", HideNotes));
        result.Opened += delegate { move.IsEnabled = Screen.AllScreens.Length > 1; };
        result.PreviewKeyDown += OnKey;
        return result;
    }

    MenuItem Command(string icon, string name, string shortcut, Action action, bool primary = false)
    {
        var row = new DockPanel { MinWidth = 176 };
        var glyph = Label(icon, 13, AccentText, primary);
        glyph.Width = 26;
        row.Children.Add(glyph);
        if (shortcut.Length != 0)
        {
            var key = Label(shortcut, 10, MutedText);
            key.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(key, Dock.Right);
            row.Children.Add(key);
        }
        row.Children.Add(Label(name, 12, primary ? AccentText : ForegroundText, primary));
        var item = new MenuItem { Header = row, InputGestureText = shortcut, Background = primary ? SelectedFill : Brushes.Transparent };
        AutomationProperties.SetName(item, name);
        var frame = new FrameworkElementFactory(typeof(Border), "Row");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        frame.SetValue(Border.PaddingProperty, new Thickness(8, 6, 8, 6));
        frame.SetValue(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        frame.AppendChild(content);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = frame };
        template.Triggers.Add(FillOn(MenuItem.IsHighlightedProperty, "Row"));
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, .45, "Row"));
        template.Triggers.Add(disabled);
        item.Template = template;
        item.Click += delegate { menu.IsOpen = false; action(); };
        return item;
    }

    void OpenMenu() { menu.IsOpen = true; }

    Thumb ResizeGrip()
    {
        var thumb = new Thumb {
            Width = 18, Height = 18, Margin = new Thickness(0, 0, 15, 17),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.SizeNWSE, Background = Brushes.Transparent, Focusable = false
        };
        var grip = new FrameworkElementFactory(typeof(Grid));
        grip.SetValue(Grid.BackgroundProperty, Brushes.Transparent);
        var marks = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        marks.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 3,13 L 13,3 M 7,13 L 13,7"));
        marks.SetValue(Shape.StrokeProperty, MutedText);
        marks.SetValue(OpacityProperty, .52);
        grip.AppendChild(marks);
        thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = grip };
        Point start = new Point();
        Size original = new Size();
        thumb.DragStarted += delegate {
            start = PointToScreen(Mouse.GetPosition(this));
            original = new Size(Width, Height);
        };
        thumb.DragDelta += delegate {
            var transform = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).CompositionTarget.TransformFromDevice;
            var delta = transform.Transform(PointToScreen(Mouse.GetPosition(this)) - start);
            var work = Presenter.WorkArea(this);
            Width = Math.Max(MinWidth, Math.Min(work.Right - Left, original.Width + delta.X));
            Height = Math.Max(MinHeight, Math.Min(work.Bottom - Top, original.Height + delta.Y));
        };
        thumb.DragCompleted += delegate { RememberPlacement(true); };
        Presenter.HoverHint(thumb, "拖动调整讲稿窗大小");
        return thumb;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat) HideNotes();
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) save();
        else return;
        e.Handled = true;
    }

    internal void SetPage(SpeakerNotes source, int index, int count, string filename)
    {
        notes = source;
        page = index;
        pageLabel.Text = (index + 1) + " / " + count;
        previousPage.IsEnabled = index > 0;
        nextPage.IsEnabled = index + 1 < count;
        updating = true;
        editor.IsUndoEnabled = false;
        editor.Text = notes.GetPage(page);
        editor.IsUndoEnabled = true;
        editor.CaretIndex = 0;
        editor.ScrollToHome();
        updating = false;
        if (!editing) RenderPreview();
        UpdateStatus(filename);
    }

    internal void UpdateStatus(string filename)
    {
        currentFileLabel = fileLabel.Text = filename;
        fileLabel.ToolTip = filename;
        status.Text = notes.Dirty ? "未保存  ·  Ctrl+S" : "Ctrl+S 保存";
        status.Foreground = notes.Dirty ? AccentText : MutedText;
    }

    internal void StartEditing()
    {
        editing = true;
        UpdateMode();
        editor.Focus();
    }

    internal void ShowPreview(bool focus = true)
    {
        editing = false;
        UpdateMode();
        RenderPreview();
        if (focus) preview.Focus();
    }

    void UpdateMode()
    {
        preview.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        editor.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        previewButton.Background = editing ? Brushes.Transparent : SelectedFill;
        editButton.Background = editing ? SelectedFill : Brushes.Transparent;
    }

    void RenderPreview()
    {
        preview.Document = NotesMarkdown.Render(notes.GetPage(page), ForegroundText, MutedText);
        preview.ScrollToHome();
    }

    internal void ShowNotes()
    {
        if (!IsVisible)
        {
            var source = Screen.FromHandle(new WindowInteropHelper(presenter).Handle);
            var screens = Screen.AllScreens;
            var remembered = screens.FirstOrDefault(s => s.DeviceName == monitor);
            var target = remembered ?? screens.FirstOrDefault(s => s.DeviceName != source.DeviceName) ?? source;
            new WindowInteropHelper(this).EnsureHandle();
            Place(target, remembered != null ? placement : null);
            Show();
        }
    }

    internal void HideNotes()
    {
        bool wasActive = IsActive;
        menu.IsOpen = false;
        RememberPlacement();
        Hide();
        if (wasActive && presenter.IsVisible) presenter.Activate();
    }

    internal void CloseNotes()
    {
        RememberPlacement();
        closing = true;
        Close();
    }

    void MoveToOtherScreen()
    {
        var screens = Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToArray();
        if (screens.Length < 2) return;
        var current = Screen.FromHandle(new WindowInteropHelper(this).Handle);
        int index = Array.FindIndex(screens, screen => screen.DeviceName == current.DeviceName);
        Place(screens[(index + 1) % screens.Length], null);
        RememberPlacement();
    }

    Rect WorkArea(Screen screen)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        var area = screen.WorkingArea;
        var transform = source.CompositionTarget.TransformFromDevice;
        return new Rect(transform.Transform(new Point(area.Left, area.Top)), transform.Transform(new Point(area.Right, area.Bottom)));
    }

    void Place(Screen screen, Rect? saved)
    {
        var work = WorkArea(screen);
        Width = Math.Min(work.Width, saved.HasValue ? Math.Max(MinWidth, saved.Value.Width) : Width);
        Height = Math.Min(work.Height, saved.HasValue ? Math.Max(MinHeight, saved.Value.Height) : Height);
        double x = saved.HasValue ? work.Left + saved.Value.X : work.Right - Width - 18;
        double y = saved.HasValue ? work.Top + saved.Value.Y : work.Bottom - Height - 18;
        Left = Math.Max(work.Left, Math.Min(x, work.Right - Width));
        Top = Math.Max(work.Top, Math.Min(y, work.Bottom - Height));
        monitor = screen.DeviceName;
        placement = new Rect(Left - work.Left, Top - work.Top, Width, Height);
    }

    void OnDisplaysChanged(object sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
            if (closing || !IsVisible) return;
            if (!Screen.AllScreens.Any(s => s.DeviceName == monitor)) Hide();
        }));
    }

    IntPtr OnWindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int exitSizeMove = 0x0232;
        if (message == exitSizeMove)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                if (!closing) RememberPlacement(true);
            }));
        return IntPtr.Zero;
    }

    void RememberPlacement(bool userMoved = false)
    {
        if (!IsVisible || WindowState != WindowState.Normal) return;
        if (!userMoved && !Screen.AllScreens.Any(s => s.DeviceName == monitor)) return;
        var screen = Screen.FromHandle(new WindowInteropHelper(this).Handle);
        var work = WorkArea(screen);
        monitor = screen.DeviceName;
        placement = new Rect(Left - work.Left, Top - work.Top, Width, Height);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PlacementFile));
            new XElement("placement", new XAttribute("screen", monitor),
                new XAttribute("x", placement.Value.X), new XAttribute("y", placement.Value.Y),
                new XAttribute("width", Width), new XAttribute("height", Height)).Save(PlacementFile);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void LoadPlacement()
    {
        try
        {
            var settings = XElement.Load(PlacementFile);
            double? x = (double?)settings.Attribute("x"), y = (double?)settings.Attribute("y"),
                width = (double?)settings.Attribute("width"), height = (double?)settings.Attribute("height");
            if (new[] { x, y, width, height }.Any(value => !value.HasValue || Double.IsNaN(value.Value) || Double.IsInfinity(value.Value)) ||
                width <= 0 || height <= 0) return;
            placement = new Rect(x.Value, y.Value, width.Value, height.Value);
            monitor = (string)settings.Attribute("screen");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Xml.XmlException) { }
        catch (FormatException) { }
    }
}
