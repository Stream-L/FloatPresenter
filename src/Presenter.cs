using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using System.Threading;
using Microsoft.Win32;
using Screen = System.Windows.Forms.Screen;

sealed partial class Presenter : Window
{
    const string AppName = "浮窗演示";
    static readonly string UserGuidePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "docs", "guide.html");
    internal static readonly Brush Ink = Paint("#202C2A");
    internal static readonly Brush Muted = Paint("#517069");
    internal static readonly Brush Accent = Paint("#9A352B");
    internal static readonly Brush Paper = Paint("#FAF8F2");
    internal static readonly Brush White = Paint("#FFFFFF");
    internal static readonly Brush Line = Paint("#D9E2DB");
    internal static readonly FontFamily Sans = new FontFamily("Segoe UI, Microsoft YaHei UI");
    internal static readonly FontFamily FloatingFont = new FontFamily(
        new Uri(AppDomain.CurrentDomain.BaseDirectory), "./fonts/#Noto Sans SC, Microsoft YaHei UI");
    readonly XElement[] pages;
    readonly List<FloatingCard> cards = new List<FloatingCard>();
    readonly Dictionary<string, BitmapSource> assets = new Dictionary<string, BitmapSource>();
    Grid root, corner;
    Window menu;
    Button menuButton;
    const double MinimumGuideScale = .6;
    double guideScale = 1;
    ImportedDeck imported;
    ReadingDocument reading;
    PageTextSelection pageTextSelection;
    const int WheelStep = 120;
    const int MouseWheelMessage = 0x020A;
    const int ControlMouseFlag = 0x0008;
    const int WheelPause = 240;
    readonly Stopwatch wheelClock = Stopwatch.StartNew();
    long nextWheelPage;
    int wheelDelta;
    ScaleTransform floatingTransform;
    double floatContentHeight, zoomFrom, zoomTarget;
    readonly Stopwatch zoomClock = new Stopwatch();
    readonly DispatcherTimer zoomTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };

    BitmapSource importedBitmap;
    int importedBitmapPage = -1;
    bool importing;
    bool IsPaged { get { return reading == null || reading.IsPaged; } }
    int SlideCount { get { return reading != null ? reading.PageCount : imported == null ? pages.Length : imported.Pages.Length; } }
    bool wholePage = true;
    const double FullPageFloatWidth = 548;
    double FloatingPageAspect
    {
        get
        {
            if (imported == null) return 9.0 / 16;
            var bitmap = CurrentPageBitmap();
            return (double)bitmap.PixelHeight / bitmap.PixelWidth;
        }
    }

    double FloatingContentWidth
    {
        get
        {
            if (imported != null) return FullPageFloatWidth / Math.Max(1, FloatingPageAspect);
            return wholePage ? FullPageFloatWidth : BaseGuideWidth;
        }
    }

    FrameworkElement pageSurface;
    Point? pagePress;
    const double FloatingPageStrip = 24;
    const double BaseGuideWidth = 388;
    readonly Marks guideMarks = new Marks();
    Border notice;
    bool floating, moving, shuttingDown, cardsVisible = true;
    int page, step, imageNumber;
    Point? floatPosition;
    DesktopInput desktopInput;
    AnnotationBoard board;
    readonly string pasteShortcut = DesktopInput.PasteShortcut;
    bool globalPaste, hotkeySetup;
    readonly List<FloatingCard> cardOrder = new List<FloatingCard>();
    XElement Current { get { return pages[page]; } }

    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        try
        {
            var window = new Presenter();
            if (args.Length == 2 && args[0] == "--preview") window.ExportPreviews(args[1]);
            else if (args.Length == 2 && args[0] == "--verify") window.Verify(args[1]);
            else if (args.Length == 2 && args[0] == "--clipboard-formats")
            {
                var data = Clipboard.GetDataObject();
                File.WriteAllLines(args[1], data == null ? new string[0] : data.GetFormats(false));
            }
            else if (args.Length == 3 && args[0] == "--verify-reading") window.VerifyReading(args[1], args[2]);
            else if (args.Length == 4 && args[0] == "--verify-import")
                window.VerifyImport(args[1], args[2], Int32.Parse(args[3]));
            else
            {
                if (args.Length == 1) window.Loaded += delegate { window.LoadDeck(args[0]); };
                return app.Run(window);
            }
            return 0;
        }
        catch (Exception error)
        {
                if (args.Length == 3 && args[0] == "--verify-reading") File.WriteAllText(args[2] + ".error", error.ToString());
            else if (args.Length == 4 && args[0] == "--verify-import")
                File.WriteAllText(Path.Combine(args[2], "import-error.txt"), error.ToString());
            else if (args.Length == 2)
                File.WriteAllText(args[0] == "--clipboard-formats" ? args[1] : Path.Combine(args[1], "error.txt"), error.ToString());
            else MessageBox.Show(error.Message, AppName);
            return 1;
        }
    }

    Presenter()
    {
        using (var source = GetType().Assembly.GetManifestResourceStream("course.xml"))
            pages = XDocument.Load(source).Root.Elements("slide").ToArray();
        LoadDeckNotes(null);

        Title = AppName;
        using (var icon = GetType().Assembly.GetManifestResourceStream("app.ico"))
            Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        ShowInTaskbar = true;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 1000;
        Height = 630;
        Topmost = false;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SourceInitialized += delegate {
            ApplyBounds(WindowBounds());
            ((HwndSource)PresentationSource.FromVisual(this)).AddHook(OnNativeWheel);
            desktopInput = new DesktopInput(this, OnGlobalKey);
            globalPaste = desktopInput.Add(1, pasteShortcut);
            desktopInput.Add(2, "Ctrl+Shift+H");
            desktopInput.Add(3, "Ctrl+Shift+L");
            desktopInput.Add(4, "Ctrl+Shift+Delete");
            hotkeySetup = true;
            Refresh();
        };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += OnWheel;
        PreviewMouseLeftButtonDown += RecordPagePress;
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnPageRelease), true);
        zoomTimer.Tick += delegate { UpdateZoom(); };
        Application.Current.Deactivated += OnAppDeactivated;
        Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (!ConfirmNotesChange()) { e.Cancel = true; return; }
            shuttingDown = true;
            DesktopInput.SetNonFullscreen(this, true);
            Topmost = false;
            zoomTimer.Stop();
            Application.Current.Deactivated -= OnAppDeactivated;
            CloseMenu();
            if (notesWindow != null) notesWindow.CloseNotes();
            if (desktopInput != null) desktopInput.Dispose();
            if (board != null) board.Close();
            if (imported != null) imported.Dispose();
            foreach (var card in cards.ToArray()) card.Close();
        };
        Refresh();
    }

    internal static Brush Paint(string value)
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(value);
        brush.Freeze();
        return brush;
    }

    internal static TextBlock Text(string value, double size, Brush color, bool bold = false)
    {
        return new TextBlock {
            Text = value, FontFamily = Sans, FontSize = size, Foreground = color,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
    }

    static void Place(Canvas parent, FrameworkElement child, double x, double y, double width, double height)
    {
        child.Width = width;
        child.Height = height;
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        parent.Children.Add(child);
    }

    internal static Border Surface(Brush fill, bool shadow = false, double radius = 12)
    {
        var result = new Border { Background = fill, CornerRadius = new CornerRadius(radius) };
        if (shadow)
        {
            result.BorderThickness = new Thickness(1);
            result.BorderBrush = Paint("#180B251F");
            result.Effect = new DropShadowEffect {
                Color = Color.FromRgb(16, 37, 32), Opacity = .25, BlurRadius = 23,
                Direction = 270, ShadowDepth = 5, RenderingBias = RenderingBias.Performance
            };
        }
        return result;
    }

    const string ZoomTip = "Ctrl + 滚轮   缩放悬浮窗";

    internal static void HoverHint(FrameworkElement target, string message)
    {
        var bubble = Surface(Paint("#F9FBF7"), true, 9);
        bubble.Margin = new Thickness(10);
        bubble.Padding = new Thickness(12, 7, 12, 7);
        var label = Text(message, 12, Ink);
        label.FontFamily = FloatingFont;
        bubble.Child = label;
        var tip = new ToolTip {
            Content = bubble, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), Placement = PlacementMode.Bottom, VerticalOffset = -4,
            HasDropShadow = false
        };
        var templateBorder = new FrameworkElementFactory(typeof(Border));
        templateBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        templateBorder.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        tip.Template = new ControlTemplate(typeof(ToolTip)) { VisualTree = templateBorder };
        ToolTipService.SetInitialShowDelay(target, 850);
        ToolTipService.SetShowDuration(target, 3500);
        target.ToolTip = tip;
    }

    Border ZoomHintArea()
    {
        var area = new Border {
            Name = "ZoomHintArea", Background = Brushes.Transparent,
            Width = 105, Height = 21, Margin = new Thickness(0, 0, 22, 22),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
        };
        HoverHint(area, ZoomTip);
        return area;
    }

    internal static Button Flat(string label, Action action, string tip = null, Brush foreground = null)
    {
        var button = new Button {
            Content = label, Padding = new Thickness(8, 4, 8, 4), MinHeight = 28,
            FontFamily = Sans, FontSize = 13, Foreground = foreground ?? Ink,
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip
        };
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        frame.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
        });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetBinding(MarginProperty, new System.Windows.Data.Binding("Padding") {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
        });
        frame.AppendChild(content);
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
        button.MouseEnter += delegate { button.Background = Paint("#160C6650"); };
        button.MouseLeave += delegate { button.Background = Brushes.Transparent; };
        button.Click += delegate { action(); };
        if (tip != null) AutomationProperties.SetName(button, tip);
        return button;
    }

    internal static void DragFrom(FrameworkElement handle, Window window)
    {
        handle.Cursor = Cursors.SizeAll;
        handle.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args) {
            if (args.LeftButton != MouseButtonState.Pressed) return;
            args.Handled = true;
            try { window.DragMove(); }
            catch (InvalidOperationException) { }
        };
    }

    static string Value(XElement node, string name)
    {
        return (string)node.Attribute(name) ?? "";
    }

    BitmapSource Asset(XElement node)
    {
        var name = Value(node, "asset");
        if (name.Length == 0) return null;
        var key = name + "|" + Value(node, "crop");
        BitmapSource image;
        if (assets.TryGetValue(key, out image)) return image;
        using (var file = GetType().Assembly.GetManifestResourceStream(name))
            image = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var coordinates = Value(node, "crop");
        if (coordinates.Length != 0)
        {
            var crop = coordinates.Split(',').Select(Int32.Parse).ToArray();
            image = new CroppedBitmap(image, new Int32Rect(crop[0], crop[1], crop[2], crop[3]));
        }
        image.Freeze();
        assets.Add(key, image);
        return image;
    }

    Image InlineImage(BitmapSource image)
    {
        var element = new Image { Source = image, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        return element;
    }

    TextBlock Paragraph(XElement source, double size, Brush color, Brush linkColor)
    {
        var text = Text("", size, color);
        text.LineHeight = size * 1.52;
        foreach (var part in source.Nodes())
        {
            var literal = part as XText;
            if (literal != null) text.Inlines.Add(new Run(literal.Value));
            var item = part as XElement;
            if (item == null) continue;
            if (item.Name == "link")
            {
                var anchor = new Hyperlink(new Run(item.Value)) { Foreground = linkColor, ToolTip = Value(item, "url") };
                anchor.Click += delegate { OpenLink(item); };
                text.Inlines.Add(anchor);
            }
            else text.Inlines.Add(new Run(item.Value) { FontFamily = new FontFamily("Consolas") });
        }
        return text;
    }

    FrameworkElement SlideViewport(bool trackSelection = true)
    {
        var slide = imported == null ? Slide() : ImportedSlide(trackSelection);
        if (trackSelection) pageSurface = slide;
        return new Viewbox { Child = slide, Stretch = Stretch.Uniform };
    }

    static int PageDirection(Point point, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0 || point.X < 0 || point.X >= size.Width ||
            point.Y < size.Height * 2 / 3 || point.Y >= size.Height) return 0;
        if (point.X < size.Width / 3) return -1;
        if (point.X >= size.Width * 2 / 3) return 1;
        return 0;
    }

    void RecordPagePress(object sender, MouseButtonEventArgs args)
    {
        pagePress = IsPaged && pageSurface != null && !moving && !MenuOpen &&
            Keyboard.Modifiers == ModifierKeys.None && !IsLinkOrButton(args.OriginalSource as DependencyObject)
            ? (Point?)args.GetPosition(this) : null;
    }

    void OnPageRelease(object sender, MouseButtonEventArgs args)
    {
        var pressed = pagePress;
        pagePress = null;
        if (!pressed.HasValue || pageSurface == null || moving || MenuOpen ||
            IsLinkOrButton(args.OriginalSource as DependencyObject) ||
            (args.GetPosition(this) - pressed.Value).Length > 5) return;
        int direction = PageDirection(args.GetPosition(pageSurface), pageSurface.RenderSize);
        if (direction == 0) return;
        ShowPage(page + direction);
        args.Handled = true;
    }

    static bool IsLinkOrButton(DependencyObject original)
    {
        for (var element = original; element != null;)
        {
            if (element is Hyperlink || element is ButtonBase || element is ScrollBar || element is Thumb) return true;
            var content = element as FrameworkContentElement;
            if (content != null) element = content.Parent ?? ContentOperations.GetParent(content);
            else element = element is Visual ? VisualTreeHelper.GetParent(element) : null;
        }
        return false;
    }

    static FrameworkElement CornerGuide(string text)
    {
        var label = Text(text, 22, White, true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Bottom;
        label.Margin = new Thickness(0, 0, 0, 26);
        return new Border { Background = Paint("#80384558"), Child = label, IsHitTestVisible = false };
    }

    static Paragraph NavigationPrompt(Brush color, bool compact)
    {
        var row = new Paragraph(new Run("← / →  翻页     ")) {
            FontSize = compact ? 12 : 19, Foreground = color,
            Margin = new Thickness(0, compact ? 8 : 34, 0, 0)
        };
        var path = new System.Windows.Shapes.Path {
            Data = Geometry.Parse("M12,3 C7,3 4,7 4,12 V20 C4,24 7,27 12,27 C17,27 20,24 20,20 V12 C20,7 17,3 12,3 Z M12,8 V13"),
            Stroke = color, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        var mouse = new Canvas { Width = 25, Height = 30, IsHitTestVisible = false };
        mouse.Children.Add(path);
        var icon = new Viewbox { Width = compact ? 12 : 20, Height = compact ? 14 : 24, Child = mouse };
        row.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
        row.Inlines.Add(new Run(" 滚轮翻页"));
        return row;
    }

    BitmapSource CurrentPageBitmap()
    {
        if (importedBitmap == null || importedBitmapPage != page)
        {
            using (var stream = File.OpenRead(imported.ImagePath(page)))
                importedBitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            importedBitmapPage = page;
        }
        return importedBitmap;
    }

    Canvas ImportedSlide(bool trackSelection = true)
    {
        var bitmap = CurrentPageBitmap();
        double width = bitmap.PixelWidth;
        double height = bitmap.PixelHeight;
        var canvas = new Canvas { Width = width, Height = height, Background = White };
        var surface = InlineImage(bitmap);
        Place(canvas, surface, 0, 0, width, height);
        if (trackSelection) pageTextSelection = new PageTextSelection(canvas, surface, imported.Pages[page].Elements("word"));
        foreach (var link in imported.Pages[page].Elements("link"))
        {
            var label = (string)link.Attribute("url");
            var number = (int?)link.Attribute("page");
            var hit = Flat("", delegate {
                if (number.HasValue) ShowPage(number.Value);
                else OpenLink(link);
            }, label ?? ("转到第 " + (number.GetValueOrDefault() + 1) + " 页"));
            Place(canvas, hit, width * (double)link.Attribute("x"), height * (double)link.Attribute("y"),
                width * (double)link.Attribute("width"), height * (double)link.Attribute("height"));
            hit.MinHeight = 0;
        }
        return canvas;
    }

    void OpenUserGuide()
    {
        LoadDeck(UserGuidePath);
    }

    void OpenDeckDialog()
    {
        if (importing || moving) return;
        var dialog = new OpenFileDialog {
            Title = "打开演示文档", Filter = "支持的课件与文档|*.pptx;*.ppt;*.pdf;*.txt;*.md;*.markdown;*.docx;*.epub;*.html;*.htm",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) LoadDeck(dialog.FileName);
    }

    void LoadDeck(string path)
    {
        if (importing) return;
        importing = true;
        ShowNotice("正在导入课件…");
        var worker = new Thread(delegate() {
            ImportedDeck result = null;
            ReadingDocument text = null;
            string file = null;
            string failure = null;
            bool isUserGuide = false;
            try
            {
                file = Path.GetFullPath(path);
                isUserGuide = String.Equals(file, UserGuidePath, StringComparison.OrdinalIgnoreCase);
                if (isUserGuide) text = ReadingDocument.LoadUserGuide(file);
                else if (new[] { ".txt", ".md", ".markdown", ".docx", ".epub", ".html", ".htm" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    text = ReadingDocument.Load(file);
                else result = ImportedDeck.Load(file);
            }
            catch (Exception error) { failure = error.Message; }
            if (Dispatcher.HasShutdownStarted) { if (result != null) result.Dispose(); return; }
            try
            {
                Dispatcher.Invoke(new Action(delegate {
                    if (shuttingDown) { if (result != null) result.Dispose(); return; }
                    try
                    {
                        if (result == null && text == null)
                            MessageBox.Show(this, failure, "打开课件失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                        else if (ConfirmNotesChange())
                        {
                            UseDeck(result, text, file);
                            if (isUserGuide) ShowNotesWindow(true);
                        }
                        else if (result != null) result.Dispose();
                    }
                    finally { importing = false; }
                }));
            }
            catch (OperationCanceledException) { if (result != null) result.Dispose(); }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    void UseDeck(ImportedDeck deck, ReadingDocument text = null, string path = null)
    {
        var previous = imported;
        imported = deck;
        reading = text;
        if (previous != null) previous.Dispose();
        importedBitmap = null;
        importedBitmapPage = -1;
        page = step = 0;
        wholePage = true;
        guideMarks.Clear();
        string documentTitle = deck != null ? deck.Title : text != null ? text.Title : null;
        Title = documentTitle == null ? AppName : documentTitle + " · " + AppName;
        deckPath = path;
        var warning = LoadDeckNotes(deck);
        UpdateNotesPage();
        Refresh();
        if (warning != null) ShowNotice(warning);
    }

    static readonly Brush Blue = Paint("#245DCD");
    static readonly Brush Cloud = Paint("#F0F6FF");
    static readonly Brush Tint = Paint("#DBEAFE");
    static readonly Brush DeepInk = Paint("#142443");


    RichTextBox OnboardingText(bool small, bool cover)
    {
        var main = DeepInk;
        var headline = Blue;
        var divider = Paint("#B5C9ED");
        var doc = new FlowDocument {
            FontFamily = FloatingFont, FontSize = small ? 18 : 31, Foreground = main,
            PagePadding = new Thickness(0), ColumnWidth = Double.PositiveInfinity
        };
        var section = new Paragraph(new Run(Value(Current, "section"))) {
            FontSize = small ? 11 : 18, Foreground = headline,
            Padding = new Thickness(0, 0, 0, small ? 8 : 15),
            BorderBrush = divider, BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 0, small ? 10 : 30)
        };
        doc.Blocks.Add(section);
        var title = new Paragraph(new Run(Value(Current, "title"))) {
            FontFamily = FloatingFont, FontSize = small ? 29 : cover ? 71 : 64,
            FontWeight = FontWeights.Bold, Foreground = headline,
            Margin = new Thickness(0, 0, 0, small ? 12 : 25)
        };
        doc.Blocks.Add(title);
        foreach (var node in Current.Elements())
        {
            if (node.Name == "p" || node.Name == "action")
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, small ? 9 : 16) };
                foreach (var inline in node.Nodes())
                {
                    var literal = inline as XText;
                    if (literal != null) paragraph.Inlines.Add(new Run(literal.Value));
                    var link = inline as XElement;
                    if (link == null) continue;
                    var anchor = new Hyperlink(new Run(link.Value)) { Foreground = headline, ToolTip = Value(link, "url") };
                    anchor.Click += delegate { OpenLink(link); };
                    paragraph.Inlines.Add(anchor);
                }
                doc.Blocks.Add(paragraph);
            }
            else if (node.Name == "hint")
            {
                var hint = new Paragraph {
                    FontSize = small ? 17 : 29,
                    Background = Tint,
                    Padding = small ? new Thickness(10, 6, 10, 6) : new Thickness(17, 10, 18, 11),
                    Margin = new Thickness(0, small ? 4 : 11, 0, small ? 8 : 16)
                };
                hint.Inlines.Add(new Run(Value(node, "emoji") + "  ") { FontFamily = new FontFamily("Segoe UI Emoji") });
                hint.Inlines.Add(new Run(Value(node, "key")) {
                    Foreground = headline, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = small ? 19 : 36, FontWeight = FontWeights.SemiBold
                });
                var alternateText = floating ? Value(node, "floating") : "";
                var detail = alternateText.Length > 0 ? alternateText : Value(node, "detail");
                hint.Inlines.Add(new Run("  " + detail));
                doc.Blocks.Add(hint);
            }
            else if (node.Name == "sample")
            {
                var sample = new Paragraph(new Run(node.Value)) {
                    BorderBrush = divider, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(small ? 10 : 20, small ? 4 : 8, 0, small ? 4 : 8),
                    Margin = new Thickness(0, 0, 0, small ? 11 : 19)
                };
                doc.Blocks.Add(sample);
            }
        }
        if (page == 0) doc.Blocks.Add(NavigationPrompt(headline, small));
        return new RichTextBox(doc) {
            IsReadOnly = true, IsDocumentEnabled = true, IsUndoEnabled = false,
            Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            SpellCheck = { IsEnabled = false },
            VerticalScrollBarVisibility = small ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
        };
    }

    static FrameworkElement GuideArt(string name)
    {
        var shapes = new Dictionary<string, string> {
            { "window", "M16,28 H112 V93 H16 Z M16,40 H112 M26,34 H31 M41,34 H46 M67,66 H127 V107 H67 Z M67,75 H127 M94,86 H115" },
            { "read", "M23,21 H94 L112,39 V106 H23 Z M94,21 V39 H112 M39,54 H93 M39,67 H88 M39,81 H69 M92,78 V106 M85,78 H99 M85,106 H99" },
            { "board", "M24,17 H112 V104 H24 Z M35,43 H70 V73 H35 Z M78,51 H113 V89 H78 Z M38,65 L49,56 L61,67 M84,63 H105 M84,69 H100 M71,25 L78,34 M54,33 L48,24" },
            { "open", "M16,40 H50 L63,52 H113 V99 H16 Z M16,56 H122 L113,99 M64,66 V87 M55,78 L64,87 L73,78" }
        };
        string path;
        if (!shapes.TryGetValue(name, out path)) return new Border();
        var drawing = new System.Windows.Shapes.Path {
            Data = Geometry.Parse(path), Stroke = Blue, StrokeThickness = 1.85,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        var canvas = new Canvas { Width = 140, Height = 124 };
        canvas.Children.Add(drawing);
        var frame = Surface(Tint, false, 24);
        frame.BorderBrush = Paint("#A8C3F4");
        frame.BorderThickness = new Thickness(1);
        frame.Padding = new Thickness(17);
        frame.Child = new Viewbox { Child = canvas };
        return frame;
    }

    Canvas Slide()
    {
        bool cover = page == 0 || page == 3;
        var canvas = new Canvas { Width = 1280, Height = 720, Background = Cloud };
        canvas.UseLayoutRounding = false;
        TextOptions.SetTextFormattingMode(canvas, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(canvas, TextRenderingMode.Grayscale);
        bool leftArt = page == 2;
        Place(canvas, OnboardingText(false, cover), leftArt ? 410 : 88, 62, 780, 562);
        var artwork = GuideArt(Value(Current, "art"));
        artwork.IsHitTestVisible = false;
        Place(canvas, artwork, leftArt ? 90 : 924, page == 1 ? 250 : 179, 242, 242);
        if (page == 0)
        {
            Place(canvas, CornerGuide("‹  上一页"), 0, 480, 1280.0 / 3, 240);
            Place(canvas, CornerGuide("下一页  ›"), 1280.0 * 2 / 3, 480, 1280.0 / 3, 240);
        }
        return canvas;
    }

    FrameworkElement Guide()
    {
        bool cover = page == 0 || page == 3;
        var guide = OnboardingText(true, cover);
        guide.Margin = new Thickness(17, 19, 17, 48);
        guide.Height = 492;
        return guide;
    }

    FrameworkElement FloatingDocument(double contentWidth, bool trackSelection = true)
    {
        if (reading != null)
        {
            var reader = reading.View(true, OpenWebLink, page);
            reader.Height = 304;
            if (trackSelection && IsPaged) pageSurface = reader;
            var panel = new DockPanel { Width = contentWidth };
            var dragArea = new Border { Height = IsPaged ? 44 : 20, Margin = new Thickness(62, 0, 82, 0), Background = Brushes.Transparent };
            HoverHint(dragArea, "按住底边拖动悬浮窗");
            DockPanel.SetDock(dragArea, Dock.Bottom);
            DragFrom(dragArea, this);
            panel.Children.Add(dragArea);
            panel.Children.Add(reader);
            return panel;
        }
        if (!wholePage && imported == null)
        {
            var guide = Guide();
            if (trackSelection) pageSurface = guide;
            return guide;
        }
        var viewport = SlideViewport(trackSelection);
        viewport.Margin = new Thickness(0, 0, 0, FloatingPageStrip);
        viewport.Height = contentWidth * FloatingPageAspect;
        viewport.ClipToBounds = true;
        var visual = new Grid { Width = contentWidth };
        visual.Children.Add(viewport);
        var grip = new Border { Background = Brushes.Transparent, Width = Math.Max(46, contentWidth - 120), Height = FloatingPageStrip };
        grip.HorizontalAlignment = HorizontalAlignment.Center;
        grip.VerticalAlignment = VerticalAlignment.Bottom;

        HoverHint(grip, "按住底边拖动悬浮窗");
        DragFrom(grip, this);
        visual.Children.Add(grip);
        return visual;
    }

    void Refresh()
    {
        CloseMenu();
        pageTextSelection = null;
        pageSurface = null;
        pagePress = null;
        root = new Grid { Background = floating ? Brushes.Transparent : Cloud };
        if (floating)
        {
            var card = Surface(Cloud, true);
            card.Margin = new Thickness(20);
            var guide = new Grid();
            // Border rounds its own background, but the document needs a matching clip.
            var radius = card.CornerRadius.TopLeft - card.BorderThickness.Left;
            var clip = new RectangleGeometry { RadiusX = radius, RadiusY = radius };
            guide.Clip = clip;
            guide.SizeChanged += delegate(object sender, SizeChangedEventArgs args) {
                clip.Rect = new Rect(args.NewSize);
            };
            floatingTransform = new ScaleTransform(guideScale, guideScale);
            var content = new Grid { Width = FloatingContentWidth, LayoutTransform = floatingTransform };
            var document = FloatingDocument(FloatingContentWidth);
            document.MaxWidth = FloatingContentWidth;
            document.Measure(new Size(FloatingContentWidth, Double.PositiveInfinity));
            floatContentHeight = document.DesiredSize.Height;
            content.Children.Add(document);
            guide.Children.Add(new ScrollViewer {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            var old = guideMarks.Parent as Panel;
            if (old != null) old.Children.Remove(guideMarks);
            content.Children.Add(guideMarks);
            card.Child = guide;
            root.Children.Add(card);
            root.Children.Add(ZoomHintArea());
            root.Children.Add(ResizeGuideHandle());
        }
        else
        {
            floatingTransform = null;
            floatContentHeight = 0;
            if (reading == null) root.Children.Add(SlideViewport());
            else
            {
                var view = reading.View(false, OpenWebLink, page);
                if (IsPaged) pageSurface = view;
                root.Children.Add(view);
            }
        }

        corner = new Grid {
            Width = 56, Height = 45, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent,
            Margin = floating ? new Thickness(0, 24, 22, 0) : new Thickness(0, 12, 16, 0)
        };
        var trigger = Flat("⋯", ToggleMenu, "打开控制菜单（F1）", Ink);
        HoverHint(trigger, "打开控制菜单（F1）");
        trigger.FontSize = 22;
        trigger.HorizontalAlignment = HorizontalAlignment.Right;
        trigger.VerticalAlignment = VerticalAlignment.Top;
        trigger.Opacity = floating ? .72 : 0;
        corner.MouseEnter += delegate { trigger.Opacity = 1; };
        corner.MouseLeave += delegate { trigger.Opacity = MenuOpen ? 1 : floating ? .72 : 0; };
        trigger.GotKeyboardFocus += delegate { trigger.Opacity = 1; };
        trigger.LostKeyboardFocus += delegate { if (!corner.IsMouseOver && !MenuOpen) trigger.Opacity = floating ? .72 : 0; };
        corner.Children.Add(trigger);
        root.Children.Add(corner);

        menuButton = trigger;
        notice = Surface(Ink, false, 7);
        notice.HorizontalAlignment = HorizontalAlignment.Center;
        notice.VerticalAlignment = VerticalAlignment.Bottom;
        notice.Margin = new Thickness(0, 0, 0, floating ? 25 : 50);
        notice.Padding = new Thickness(10, 5, 10, 5);
        notice.Visibility = Visibility.Collapsed;
        root.Children.Add(notice);
        Content = root;
        if (floating && !moving && PresentationSource.FromVisual(this) != null) ApplyBounds(WindowBounds());
    }

    void AddCommand(Panel panel, string name, string shortcut, Action action)
    {
        var row = new DockPanel { Width = 192 };
        var label = Text(name, 12, Ink);
        var gesture = Text(shortcut, 10, Muted);
        label.FontFamily = gesture.FontFamily = FloatingFont;
        DockPanel.SetDock(gesture, Dock.Right);
        row.Children.Add(gesture);
        row.Children.Add(label);
        var item = Flat("", delegate { CloseMenu(); action(); }, name + " " + shortcut);
        item.Content = row;
        panel.Children.Add(item);
    }

    bool MenuOpen { get { return menu != null && menu.IsVisible; } }

    void CloseMenu()
    {
        if (menu == null) return;
        var tool = menu;
        menu = null;
        tool.Close();
    }

    void OnAppDeactivated(object sender, EventArgs args) { CloseMenu(); }

    void ToggleMenu()
    {
        if (moving || PresentationSource.FromVisual(this) == null) return;
        if (MenuOpen) { CloseMenu(); return; }
        var actions = new StackPanel { Margin = new Thickness(7) };
        AddCommand(actions, floating ? "回到全屏" : "切为悬浮", "F11", ToggleMode);
        AddCommand(actions, "打开演示文档", "Ctrl+O", OpenDeckDialog);
        AddCommand(actions, notesWindow != null && notesWindow.IsVisible ? "隐藏讲稿" : "显示讲稿", "F2", ToggleNotes);
        AddCommand(actions, "使用说明", "", OpenUserGuide);
        if (imported != null || reading != null) AddCommand(actions, "回到功能演示", "", delegate {
            if (!importing && ConfirmNotesChange()) UseDeck(null);
        });
        if (IsPaged)
        {
            AddCommand(actions, "上一页", "←", () => Navigate(-1));
            AddCommand(actions, "下一页", "→", () => Navigate(1));
        }

        var clips = ToolGroup(actions, "截图和便签");
        AddCommand(clips, "粘贴到鼠标位置", globalPaste || !hotkeySetup ? pasteShortcut : "Ctrl+V", PasteAtCursor);
        AddCommand(clips, cardsVisible ? "隐藏已固定卡片" : "显示已固定卡片", "C", ToggleCards);
        var marks = ToolGroup(actions, "批注工具");
        AddCommand(marks, "荧光笔", "Ctrl+Shift+H", () => SwitchBoard(false));
        AddCommand(marks, "激光笔", "Ctrl+Shift+L", () => SwitchBoard(true));
        AddCommand(marks, "清除桌面笔迹", "Ctrl+Shift+Del", () => { if (board != null) board.ClearDesktop(); });
        var eraseHint = Text("批注开启时右键清除所在区域", 11, Muted);
        eraseHint.Margin = new Thickness(9, 3, 9, 5);
        marks.Children.Add(eraseHint);
        if (floating)
        {
            var zoom = ToolGroup(actions, "悬浮窗显示");
            if (imported == null && reading == null) AddCommand(zoom, wholePage ? "显示步骤提示" : "显示整页缩略", "", delegate {
                wholePage = !wholePage;
                guideScale = LimitGuideScale(guideScale);
                Refresh();
            });
            foreach (double option in new double[] { MinimumGuideScale, .8, 1, 1.2 })
            {
                var choice = option;
                var check = Math.Abs(guideScale - choice) < .005 ? "✓" : "";
                AddCommand(zoom, Math.Round(choice * 100) + "%", check, () => AnimateGuideScale(choice));
            }
        }
        AddCommand(actions, "退出演示", "Alt+F4", Close);

        var frame = Surface(White, true, 10);
        frame.Margin = new Thickness(13);
        var work = WorkArea(this);
        frame.Child = new ScrollViewer {
            Content = actions, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Max(80, work.Height * .83)
        };
        var tool = new Window {
            Title = "演示控制", Owner = this, ShowInTaskbar = false, Topmost = true,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual, Content = frame
        };
        var source = PresentationSource.FromVisual(this);
        var anchor = source.CompositionTarget.TransformFromDevice.Transform(menuButton.PointToScreen(new Point()));
        frame.Measure(new Size(Double.PositiveInfinity, work.Height));
        var windowWidth = frame.DesiredSize.Width;
        var right = floating ? Left - windowWidth + 12 : anchor.X - windowWidth + 42;
        if (floating && right < work.Left && Left + Width + windowWidth - 12 <= work.Right)
            right = Left + Width - 12;
        tool.Left = Math.Max(work.Left, Math.Min(right, work.Right - windowWidth));
        tool.Top = Math.Max(work.Top, Math.Min(anchor.Y - 9, work.Bottom - frame.DesiredSize.Height));
        tool.Deactivated += delegate { if (menu == tool) CloseMenu(); };
        tool.PreviewKeyDown += delegate(object sender, KeyEventArgs args) {
            if (args.Key == Key.Escape || args.Key == Key.F1) { args.Handled = true; CloseMenu(); }
        };
        tool.Closed += delegate {
            if (menu == tool) menu = null;
            if (menuButton != null) menuButton.Opacity = corner.IsMouseOver ? 1 : floating ? .72 : 0;
        };
        menu = tool;
        menuButton.Opacity = 1;
        tool.Show();
    }

    static Panel ToolGroup(Panel parent, string name)
    {
        var inner = new StackPanel();
        var section = new Expander {
            Header = name, Content = inner, FontFamily = FloatingFont, FontSize = 12,
            Padding = new Thickness(6, 4, 6, 4), MinHeight = 28, Foreground = Ink
        };
        parent.Children.Add(section);
        return inner;
    }

    double LimitGuideScale(double value, Point? origin = null)
    {
        var work = WorkArea(this);
        double availableWidth = origin.HasValue ? work.Right - origin.Value.X : work.Width;
        double availableHeight = origin.HasValue ? work.Bottom - origin.Value.Y : work.Height;
        double contentHeight = floatContentHeight;
        if (contentHeight <= 0 && wholePage && reading == null)
            contentHeight = FloatingContentWidth * FloatingPageAspect + FloatingPageStrip;
        double widthScale = (availableWidth - 42) / FloatingContentWidth;
        double heightScale = contentHeight > 0 ? (availableHeight - 44) / contentHeight : Double.PositiveInfinity;
        double maximum = Math.Min(1.35, Math.Min(widthScale, heightScale));
        return Math.Min(Math.Max(MinimumGuideScale, value), Math.Max(.1, maximum));
    }

    void SetGuideScale(double value)
    {
        guideScale = LimitGuideScale(value);
        Refresh();
    }

    void AnimateGuideScale(double value, bool? animate = null)
    {
        if (!floating || moving) return;
        zoomFrom = guideScale;
        zoomTarget = LimitGuideScale(value, new Point(Left, Top));
        if (!(animate ?? SystemParameters.ClientAreaAnimation))
        {
            zoomTimer.Stop();
            ApplyZoom(zoomTarget);
        }
        else
        {
            zoomClock.Restart();
            zoomTimer.Start();
        }
    }

    void UpdateZoom()
    {
        if (!floating || moving || floatingTransform == null) { zoomTimer.Stop(); return; }
        double elapsed = Math.Min(1, zoomClock.Elapsed.TotalMilliseconds / 175);
        double progress = 1 - Math.Pow(1 - elapsed, 3);
        ApplyZoom(zoomFrom + (zoomTarget - zoomFrom) * progress);
        if (elapsed >= 1) zoomTimer.Stop();
    }

    void ApplyZoom(double value)
    {
        if (floatingTransform == null) return;
        var origin = new Point(Left, Top);
        guideScale = LimitGuideScale(value, origin);
        floatingTransform.ScaleX = floatingTransform.ScaleY = guideScale;
        ApplyBounds(WindowBounds(true, resizeOrigin: origin));
    }

    Thumb ResizeGuideHandle()
    {
        var thumb = new Thumb {
            Width = 21, Height = 20, Cursor = Cursors.SizeNWSE,
            Margin = new Thickness(0, 0, 23, 23), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        HoverHint(thumb, "拖动右下角或按住 Ctrl 滚动鼠标滚轮可缩放");
        AutomationProperties.SetName(thumb, "调整悬浮窗大小");
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = frame };

        Point start = new Point();
        double original = 1;
        Vector screenSize = new Vector(1, 1);
        thumb.DragStarted += delegate {
            zoomTimer.Stop();
            start = CursorPoint();
            original = guideScale;
            screenSize = root.PointToScreen(new Point(FloatingContentWidth, floatContentHeight)) -
                root.PointToScreen(new Point());
        };
        thumb.DragDelta += delegate {
            var delta = CursorPoint() - start;
            double change = Math.Abs(delta.X) >= Math.Abs(delta.Y)
                ? delta.X / screenSize.X : delta.Y / screenSize.Y;
            ApplyZoom(original + change);
        };
        return thumb;
    }

    static Point CursorPoint()
    {
        var pointer = System.Windows.Forms.Cursor.Position;
        return new Point(pointer.X, pointer.Y);
    }

    void PasteAtCursor() { PasteClipboard(CursorPoint()); }

    void ShowNotice(string message)
    {
        var toast = notice;
        toast.Child = Text(message, 13, White);
        toast.Visibility = Visibility.Visible;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += delegate { toast.Visibility = Visibility.Collapsed; timer.Stop(); };
        timer.Start();
    }

    void SelectStep(int index)
    {
        if (moving) return;
        step = index;
        Refresh();
    }

    IntPtr OnNativeWheel(IntPtr window, int message, IntPtr keys, IntPtr location, ref bool handled)
    {
        if (message != MouseWheelMessage || (keys.ToInt64() & ControlMouseFlag) == 0) return IntPtr.Zero;
        // The wheel packet carries Ctrl even when another application has keyboard focus.
        int delta = unchecked((short)(keys.ToInt64() >> 16));
        handled = TryZoomWithWheel(delta);
        return IntPtr.Zero;
    }

    bool TryZoomWithWheel(int delta)
    {
        if (!floating || moving || MenuOpen || delta == 0) return false;
        double target = zoomTimer.IsEnabled ? zoomTarget : guideScale;
        AnimateGuideScale(target * Math.Pow(1.1, delta / (double)WheelStep));
        return true;
    }

    void OnWheel(object sender, MouseWheelEventArgs args)
    {
        if (moving || MenuOpen || args.Delta == 0) return;
        if (Keyboard.Modifiers == ModifierKeys.Control)
            args.Handled = TryZoomWithWheel(args.Delta);
        else if (Keyboard.Modifiers == ModifierKeys.None && IsPaged && !ReadingContentCanScroll(args.Delta))
        {
            TurnWithWheel(args.Delta);
            args.Handled = true;
        }
    }

    bool ReadingContentCanScroll(int delta)
    {
        if (reading == null) return false;
        var target = Keyboard.FocusedElement as RichTextBox;
        if (target == null || !target.IsMouseOver)
            target = FindHoveredReader(root);
        if (target == null) return false;
        return delta < 0 ? target.VerticalOffset < target.ExtentHeight - target.ViewportHeight - 1 : target.VerticalOffset > 1;
    }

    static RichTextBox FindHoveredReader(DependencyObject visual)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(visual); index++)
        {
            var child = VisualTreeHelper.GetChild(visual, index);
            var reader = child as RichTextBox;
            if (reader != null && reader.IsMouseOver) return reader;
            reader = FindHoveredReader(child);
            if (reader != null) return reader;
        }
        return null;
    }

    void TurnWithWheel(int delta)
    {
        var now = wheelClock.ElapsedMilliseconds;
        if (now < nextWheelPage) return;
        if (Math.Sign(wheelDelta) != Math.Sign(delta)) wheelDelta = 0;
        wheelDelta += delta;
        if (Math.Abs(wheelDelta) < WheelStep) return;
        Navigate(wheelDelta < 0 ? 1 : -1);
        wheelDelta = 0;
        nextWheelPage = now + WheelPause;
    }

    void Navigate(int direction) { ShowPage(page + direction); }

    void ShowPage(int next)
    {
        if (!IsPaged || moving || next < 0 || next >= SlideCount || next == page) return;
        page = next;
        step = 0;
        UpdateNotesPage();
        Refresh();
    }



    void ToggleCards()
    {
        cardsVisible = !cardsVisible;
        SyncCards();
        Refresh();
    }

    void SyncCards()
    {
        foreach (var card in cards)
        {
            if (floating && cardsVisible && !card.IsVisible) card.Show();
            else if ((!floating || !cardsVisible) && card.IsVisible) card.Hide();
        }
    }

    void OpenLink(XElement link) { OpenWebLink(Value(link, "url")); }

    void OpenWebLink(string address)
    {
        if (moving) return;
        Uri uri;
        if (!Uri.TryCreate(address, UriKind.Absolute, out uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return;
        EnterFloating(delegate {
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception error) { ShowNotice(error.Message); }
        });
    }

    void OnGlobalKey(int id)
    {
        if (id == 1) PasteAtCursor();
        if (id == 2) SwitchBoard(false);
        if (id == 3) SwitchBoard(true);
        if (id == 4 && board != null) board.ClearDesktop();
        if (id == 5) StopBoard();
    }

    void SwitchBoard(bool laser)
    {
        if (moving) return;
        if (board == null)
        {
            board = new AnnotationBoard(floating ? WorkArea(this) : MonitorBounds, FindMarks);
            board.ExitRequested += StopBoard;
        }
        board.Switch(laser);
        if (board.Active && desktopInput != null)
        {
            if (!desktopInput.Add(5, Key.Escape, ModifierKeys.None)) board.Activate();
        }
        else if (desktopInput != null) desktopInput.Remove(5);
    }

    void StopBoard()
    {
        if (board != null && board.Active) board.SetActive(false);
        if (desktopInput != null) desktopInput.Remove(5);
    }

    Marks FindMarks(Point screen)
    {
        foreach (var card in cardOrder.ToArray().Reverse())
            if (ContainsScreenPoint(card.Ink, screen)) return card.Ink;
        if (floating && ContainsScreenPoint(guideMarks, screen)) return guideMarks;
        return null;
    }

    static bool ContainsScreenPoint(FrameworkElement element, Point screen)
    {
        if (!element.IsVisible || PresentationSource.FromVisual(element) == null) return false;
        var local = element.PointFromScreen(screen);
        return new Rect(0, 0, element.ActualWidth, element.ActualHeight).Contains(local);
    }

    void PasteClipboard(Point position)
    {
        if (moving) return;
        try { PinData(Clipboard.GetDataObject(), true, position, true); }
        catch (System.Runtime.InteropServices.ExternalException) { ShowNotice("剪贴板暂时不可用，请再试一次。"); }
        catch (NotSupportedException) { ShowNotice("无法读取这个图片格式。"); }
        catch (FileFormatException) { ShowNotice("无法读取剪贴板里的图片。"); }
    }

    FloatingCard PinData(IDataObject data, bool animate, Point? position = null, bool live = false)
    {
        var image = PasteImage.Read(data, live);
        var note = image != null || data == null ? null : data.GetData(DataFormats.UnicodeText) as string;
        if (image == null && String.IsNullOrWhiteSpace(note))
        {
            ShowNotice("剪贴板中没有可读的截图或文字。");
            return null;
        }

        var card = new FloatingCard(image, note, image == null ? "便签" : "截图 " + ++imageNumber);
        var work = WorkArea(this);
        var offset = cards.Count % 8 * 24;
        card.Left = work.Left + 40 + offset;
        card.Top = work.Top + 48 + offset;
        if (position.HasValue)
        {
            var density = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            var target = density.Transform(position.Value);
            var monitor = Screen.FromPoint(new System.Drawing.Point((int)position.Value.X, (int)position.Value.Y)).WorkingArea;
            var start = density.Transform(new Point(monitor.Left, monitor.Top));
            var end = density.Transform(new Point(monitor.Right, monitor.Bottom));
            card.Left = Math.Max(start.X, Math.Min(target.X - 20, end.X - Math.Min(card.Width, end.X - start.X)));
            card.Top = Math.Max(start.Y, Math.Min(target.Y - 20, end.Y - Math.Min(card.Height, end.Y - start.Y)));
        }
        cardOrder.Add(card);
        card.Activated += delegate { cardOrder.Remove(card); cardOrder.Add(card); };
        card.Closed += delegate {
            cards.Remove(card);
            cardOrder.Remove(card);
            if (!shuttingDown && floating && (board == null || !board.Active)) Activate();
        };
        card.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                Activate();
                ToggleMode();
            }
            else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !(e.OriginalSource is TextBox))
            {
                e.Handled = true;
                PasteAtCursor();
            }
        };
        cards.Add(card);
        cardsVisible = true;
        if (animate) EnterFloating(SyncCards);
        else
        {
            if (!floating) CompleteModeChange(true);
            SyncCards();
        }
        return card;
    }

    void EnterFloating(Action callback)
    {
        if (floating) callback();
        else ChangeMode(true, callback);
    }

    void ToggleMode()
    {
        if (moving) return;
        if (!floating) guideScale = LimitGuideScale(MinimumGuideScale);
        ChangeMode(!floating, null);
    }

    void ChangeMode(bool targetFloating, Action callback)
    {
        if (moving) return;
        var start = new Rect(Left, Top, Width, Height);
        if (floating) floatPosition = start.TopLeft;
        zoomTimer.Stop();
        CloseMenu();

        // Move the real window first. Only animate its contents after releasing full-screen bounds.
        CompleteModeChange(targetFloating);
        if (SystemParameters.ClientAreaAnimation && IsVisible)
        {
            moving = true;
            var view = (FrameworkElement)root.Children[0];
            var scale = new ScaleTransform(targetFloating ? .94 : start.Width / Width,
                targetFloating ? .94 : start.Height / Height);
            var translation = targetFloating ? new TranslateTransform() : new TranslateTransform(start.Left - Left, start.Top - Top);
            var transform = new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(translation);
            view.RenderTransform = transform;
            view.RenderTransformOrigin = targetFloating ? new Point(.5, .5) : new Point();
            corner.Visibility = Visibility.Collapsed;

            var duration = TimeSpan.FromMilliseconds(targetFloating ? 145 : 210);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
            translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
            translation.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
            var fade = new DoubleAnimation(.68, 1, duration);
            fade.Completed += delegate {
                moving = false;
                if (shuttingDown) return;
                view.RenderTransform = Transform.Identity;
                view.BeginAnimation(UIElement.OpacityProperty, null);
                corner.Visibility = Visibility.Visible;
            };
            view.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        if (callback != null) callback();
    }

    void CompleteModeChange(bool targetFloating)
    {
        if (shuttingDown) return;
        if (!targetFloating)
        {
            StopBoard();
            Topmost = false;
            DesktopInput.SetNonFullscreen(this, false);
        }
        else DesktopInput.SetNonFullscreen(this, true);

        floating = targetFloating;
        moving = false;
        ApplyBounds(WindowBounds(targetFloating, false));
        if (targetFloating) Topmost = true;
        if (board != null) board.FitTo(floating ? WorkArea(this) : MonitorBounds);
        Refresh();
        SyncCards();
    }

    static Rect ScreenArea(Window window, bool working)
    {
        var helper = new WindowInteropHelper(window);
        var screen = Screen.FromHandle(helper.Handle);
        var bounds = working ? screen.WorkingArea : screen.Bounds;
        var source = PresentationSource.FromVisual(window);
        var matrix = source == null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
        return new Rect(matrix.Transform(new Point(bounds.Left, bounds.Top)),
            matrix.Transform(new Point(bounds.Right, bounds.Bottom)));
    }

    internal static Rect WorkArea(Window window) { return ScreenArea(window, true); }

    internal Rect MonitorBounds { get { return ScreenArea(this, false); } }

    Rect WindowBounds() { return WindowBounds(floating); }

    Rect WindowBounds(bool forFloat, bool useCurrentPosition = true, Point? resizeOrigin = null)
    {
        var work = ScreenArea(this, forFloat);
        if (!forFloat) return work;
        double width = Math.Min(42 + FloatingContentWidth * guideScale, work.Width);
        double naturalHeight = floatContentHeight;
        if (naturalHeight <= 0)
        {
            var content = FloatingDocument(FloatingContentWidth, false);
            content.Measure(new Size(Math.Max(1, (width - 42) / guideScale), Double.PositiveInfinity));
            naturalHeight = content.DesiredSize.Height;
        }
        double height = Math.Min(Math.Ceiling(naturalHeight * guideScale + 44), work.Height);
        if (resizeOrigin.HasValue)
        {
            var anchor = resizeOrigin.Value;
            return new Rect(anchor.X, anchor.Y, Math.Min(width, Math.Max(1, work.Right - anchor.X)),
                Math.Min(height, Math.Max(1, work.Bottom - anchor.Y)));
        }

        var point = floatPosition ?? new Point(work.Left + 4, work.Top + 3);
        if (useCurrentPosition && floating && IsVisible && !moving) point = new Point(Left, Top);
        return new Rect(Math.Max(work.Left, Math.Min(point.X, work.Right - width)),
            Math.Max(work.Top, Math.Min(point.Y, work.Bottom - height)), width, height);
    }

    void ApplyBounds(Rect bounds)
    {
        var source = PresentationSource.FromVisual(this) as HwndSource;
        if (source != null && source.CompositionTarget != null)
        {
            var matrix = source.CompositionTarget.TransformToDevice;
            var origin = matrix.Transform(bounds.TopLeft);
            var extent = matrix.Transform(bounds.BottomRight);
            var x = (int)Math.Round(origin.X);
            var y = (int)Math.Round(origin.Y);
            // WM_SIZE synchronizes both WPF dimension properties after the native resize.
            const uint keepZOrderAndFocus = 0x0004 | 0x0010;
            if (SetWindowPos(source.Handle, IntPtr.Zero, x, y, (int)Math.Round(extent.X) - x,
                (int)Math.Round(extent.Y) - y, keepZOrderAndFocus)) return;
        }
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr keys, IntPtr location);

    void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.O && mods == ModifierKeys.Control) OpenDeckDialog();
        else if (key == Key.F2 && mods == ModifierKeys.None && !e.IsRepeat) ToggleNotes();
        else if (key == Key.S && mods == ModifierKeys.Control && notesWindow != null && notesWindow.IsVisible) SaveNotes(false);
        else if (key == Key.F11 && mods == ModifierKeys.None) ToggleMode();
        else if (key == Key.F1 && mods == ModifierKeys.None) ToggleMenu();
        else if (key == Key.Escape && board != null && board.Active) StopBoard();
        else if (key == Key.Escape && MenuOpen) CloseMenu();
        else if (key == Key.Escape && !floating) ToggleMode();
        else if (key == Key.C && mods == ModifierKeys.Control && pageTextSelection != null)
        {
            try { if (!pageTextSelection.Copy()) return; }
            catch (ExternalException) { ShowNotice("剪贴板暂时不可用"); }
        }
        else if (key == Key.V && mods == ModifierKeys.Control) PasteAtCursor();
        else if (mods != ModifierKeys.None) return;
        else if (!IsPaged && (key == Key.Left || key == Key.Right || key == Key.PageUp || key == Key.PageDown)) return;
        else if (IsPaged && e.OriginalSource is RichTextBox && (key == Key.Left || key == Key.Right) &&
            !((RichTextBox)e.OriginalSource).Selection.IsEmpty) return;
        else if (key == Key.Right || key == Key.PageDown) Navigate(1);
        else if (key == Key.Left || key == Key.PageUp) Navigate(-1);
        else if (key == Key.C) ToggleCards();
        else return;
        e.Handled = true;
    }

    internal static void SaveImage(FrameworkElement view, int width, int height, string file)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) png.Save(stream);
    }

    void ExportPreviews(string directory)
    {
        for (page = 0; page < pages.Length; page++)
            SaveImage(Slide(), 1280, 720, Path.Combine(directory, "guide-" + (page + 1) + ".png"));
        page = 0;
        floating = true;
        guideScale = MinimumGuideScale;
        Refresh();
        var bounds = WindowBounds(true);
        SaveImage(root, (int)bounds.Width, (int)bounds.Height, Path.Combine(directory, "guide-floating.png"));
    }

    void Verify(string directory)
    {
        Show();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (Topmost || DesktopInput.IsNonFullscreen(this))
                throw new InvalidOperationException("The full-screen window should use normal z-order.");
            ToggleMode();
            var work = WorkArea(this);
            if (!floating || !DesktopInput.IsNonFullscreen(this) || !Topmost ||
                Left < work.Left - 2 || Top < work.Top - 2 ||
                Left + Width > work.Right + 2 || Top + Height > work.Bottom + 2)
                throw new InvalidOperationException("The taskbar area was not released before the floating animation.");
            WaitForMotion();
            if (Math.Abs(Left - work.Left - 4) > 2 || Math.Abs(Top - work.Top - 3) > 2)
                throw new InvalidOperationException("The default floating position is not near the work area's top-left corner.");
            if (attempt < 2) { ToggleMode(); WaitForMotion(); }
        }
        var initialPosition = new Point(Left, Top);
        double beforeWheel = guideScale;
        var handle = new WindowInteropHelper(this).Handle;
        var packet = new IntPtr((WheelStep << 16) | ControlMouseFlag);
        SendMessage(handle, MouseWheelMessage, packet, IntPtr.Zero);
        if (guideScale <= beforeWheel && (!zoomTimer.IsEnabled || zoomTarget <= beforeWheel))
            throw new InvalidOperationException("The window did not respond to Ctrl plus a native wheel event.");
        zoomTimer.Stop();
        SetGuideScale(beforeWheel);
        var compactWidth = Width;
        var compactHeight = Height;
        AnimateGuideScale(.8, false);
        if (Width <= compactWidth || Height <= compactHeight ||
            Math.Abs(Width - WindowBounds().Width) > 1.5 || Math.Abs(Height - WindowBounds().Height) > 1.5)
            throw new InvalidOperationException("Width and height did not update together.");
        AnimateGuideScale(.85, true);
        UpdateZoom();
        AnimateGuideScale(1.1, true);
        var area = root.Children.OfType<Border>().Single(child => child.Name == "ZoomHintArea");
        var tooltip = area.ToolTip as ToolTip;
        if (tooltip == null || ((TextBlock)((Border)tooltip.Content).Child).Text != ZoomTip ||
            area.VerticalAlignment != VerticalAlignment.Bottom || area.HorizontalAlignment != HorizontalAlignment.Right)
            throw new InvalidOperationException("Floating content did not expose a delayed zoom tooltip.");
        UpdateLayout();
        var hoverPoint = area.TranslatePoint(new Point(area.ActualWidth / 2, area.ActualHeight / 2), root);
        if (!ReferenceEquals(root.InputHitTest(hoverPoint), area))
            throw new InvalidOperationException("The zoom tooltip area is covered by another control.");
        if (Math.Abs(zoomFrom - guideScale) > .001)
            throw new InvalidOperationException("Zoom interruptions did not start from the current scale.");
        var frame = new DispatcherFrame();
        var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        settle.Tick += delegate { settle.Stop(); frame.Continue = false; };
        settle.Start();
        Dispatcher.PushFrame(frame);
        if (Math.Abs(guideScale - 1.1) > .01)
            throw new InvalidOperationException("The zoom did not settle at its latest target.");
        if ((new Point(Left, Top) - initialPosition).Length > 2)
            throw new InvalidOperationException("Animated scaling moved the floating window.");
        AnimateGuideScale(.6, false);
        var edgeWorkArea = WorkArea(this);
        var moved = new Rect(edgeWorkArea.Right - Width - 24, edgeWorkArea.Bottom - Height - 24, Width, Height);
        ApplyBounds(moved);
        var movedAnchor = new Point(Left, Top);
        AnimateGuideScale(1.35, false);
        if ((new Point(Left, Top) - movedAnchor).Length > 2 ||
            Left + Width > edgeWorkArea.Right + 2 || Top + Height > edgeWorkArea.Bottom + 2)
            throw new InvalidOperationException("Scaling a manually moved window must keep the anchor and fit the work area.");
        ApplyBounds(new Rect(initialPosition, new Size(Width, Height)));
        var stageSize = new Size(900, 600);
        if (PageDirection(new Point(299, 400), stageSize) != -1 ||
            PageDirection(new Point(600, 599), stageSize) != 1 ||
            PageDirection(new Point(300, 500), stageSize) != 0 ||
            PageDirection(new Point(800, 399), stageSize) != 0 ||
            PageDirection(new Point(900, 590), stageSize) != 0 ||
            Slide().Children.OfType<Border>().Count() != 3)
            throw new InvalidOperationException("The two page corners do not match the 3 by 3 grid.");
        for (int index = 0; index < pages.Length; index++)
        {
            page = index;
            var content = Slide().Children.OfType<RichTextBox>().Single();
            content.SelectAll();
            if (!content.IsReadOnly || !content.Selection.Text.Contains(Value(Current, "title")) ||
                !content.Selection.Text.Contains(Current.Element("p").Value) ||
                !content.Selection.Text.Contains(Value(Current.Element("hint"), "key")) ||
                (page == 1 && !content.Selection.Text.Contains("示例链接")))
                throw new InvalidOperationException("Onboarding text could not be selected on page " + (index + 1));
        }
        page = 0;
        Refresh();
        TurnWithWheel(-60);
        TurnWithWheel(-60);
        if (page != 1) throw new InvalidOperationException("Floating wheel navigation did not advance.");
        var body = root.Children[0];
        body.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
            RoutedEvent = MouseLeftButtonUpEvent
        });
        if (page != 1) throw new InvalidOperationException("Clicking the body unexpectedly turned the page.");
        if (Slide().Children.OfType<Border>().Count() != 1)
            throw new InvalidOperationException("Page hints should appear only on the first onboarding page.");
        ShowPage(page + PageDirection(new Point(800, 450), stageSize));
        if (page != 2) throw new InvalidOperationException("The right page corner did not advance.");
        ShowPage(page + PageDirection(new Point(120, 450), stageSize));
        if (page != 1) throw new InvalidOperationException("The left page corner did not go back.");
        var crossing = new[] { new Point(8, 8), new Point(92, 92), new Point(8, 92), new Point(92, 8) };
        if (!BrushStroke.Shape(crossing, 7.5).FillContains(new Point(50, 50)) ||
            !BrushStroke.Shape(crossing.Reverse().ToArray(), 2.8).FillContains(new Point(50, 50)))
            throw new InvalidOperationException("Overlapping pen strokes must not cut a hole.");
        double time = 0;
        var trail = new LaserTrail(() => time);
        for (int stroke = 0; stroke < 5; stroke++)
        {
            time = stroke * 750;
            trail.BeginStroke(new Point(4, stroke * 10));
            trail.Track(new Point(40, stroke * 10 + 5));
            time += 100;
            trail.EndStroke();
        }
        var lastRelease = time;
        time += 999;
        if (trail.ReleasedStrokeCount != 5 || trail.WritingStrength != 1)
            throw new InvalidOperationException("Earlier strokes did not wait for the last stroke.");
        time = lastRelease + 1200;
        var early = trail.WritingStrength;
        time = lastRelease + 1400;
        var middle = trail.WritingStrength;
        time = lastRelease + 1600;
        var late = trail.WritingStrength;
        if (!(early > middle && middle > late && early - middle > middle - late))
            throw new InvalidOperationException("The laser fade did not ease out.");
        time = lastRelease + 1950;
        if (trail.WritingStrength != 0) throw new InvalidOperationException("The laser group did not fade.");
        trail.Clear();
        File.WriteAllText(Path.Combine(directory, "verified.txt"), "Verified three native full-screen/floating cycles, immediate work-area bounds, shell flags and z-order, navigation, text selection and annotation timing.");
        Close();
    }

    void VerifyReading(string source, string output)
    {
        var doc = ReadingDocument.Load(source);
        Show();
        UseDeck(null, doc);
        ToggleMode();
        WaitForMotion();
        if (doc.IsPaged)
        {
            if (SlideCount < 2) throw new InvalidOperationException("HTML pages were not imported.");
            Navigate(1);
            if (page != 1) throw new InvalidOperationException("HTML page navigation failed.");
        }
        var reader = ((DockPanel)FloatingDocument(FloatingContentWidth)).Children.OfType<RichTextBox>().Single();
        if (!floating) throw new InvalidOperationException("The document could not enter floating mode.");
        reader.SelectAll();
        var selected = reader.Selection.Text.Trim();
        if (!reader.IsReadOnly || !reader.IsDocumentEnabled || selected.Length < 15)
            throw new InvalidOperationException("The document is not selectable and read-only.");
        File.WriteAllText(output + ".txt", selected);
        reader.Selection.Select(reader.Document.ContentStart, reader.Document.ContentStart);
        SaveImage(reader, 570, 540, output);
        Close();
    }

    void VerifyImport(string file, string directory, int expected)
    {
        Show();
        UseDeck(ImportedDeck.Load(file));
        if (SlideCount != expected || page != 0)
            throw new InvalidOperationException("Unexpected imported page count.");
        var slide = ImportedSlide();
        SaveImage(slide, (int)slide.Width, (int)slide.Height,
            Path.Combine(directory, Path.GetFileNameWithoutExtension(file) + ".png"));
        var link = slide.Children.OfType<Button>().FirstOrDefault();
        if (link == null) throw new InvalidOperationException("The sample hyperlink was lost.");
        if (!imported.Pages[page].Elements("word").Any())
            throw new InvalidOperationException("The sample page text was lost.");
        var firstWord = imported.Pages[page].Elements("word").First().Value;
        pageTextSelection.SetSelection(0, 0);
        if (pageTextSelection.SelectedText() != firstWord)
            throw new InvalidOperationException("The selected PDF text was not recovered from the page layer.");
        Navigate(1);
        if (page != 1) throw new InvalidOperationException("Could not advance the imported deck.");
        if (importedBitmapPage != 1) throw new InvalidOperationException("The image did not update on navigation.");
        ToggleMode();
        WaitForMotion();
        if (!floating || Math.Abs(guideScale - MinimumGuideScale) > .01)
            throw new InvalidOperationException("Imported slide did not enter minimum-size floating mode.");
        var firstRatio = FloatingPageAspect;
        var contentHeight = floatContentHeight - FloatingPageStrip;
        if (Math.Abs(contentHeight / FloatingContentWidth - firstRatio) > .01)
            throw new InvalidOperationException("The floating viewport does not follow the original page.");
        Navigate(-1);
        if (Math.Abs((floatContentHeight - FloatingPageStrip) / FloatingContentWidth - FloatingPageAspect) > .01)
            throw new InvalidOperationException("The floating viewport did not resize after a page turn.");
        File.WriteAllText(Path.Combine(directory, "import-ratios.txt"),
            firstRatio.ToString("0.000") + " / " + FloatingPageAspect.ToString("0.000"));
        Close();
    }

    void WaitForMotion()
    {
        if (!moving) return;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        var timeout = Stopwatch.StartNew();
        timer.Tick += delegate {
            if (!moving || timeout.ElapsedMilliseconds > 3500) { timer.Stop(); frame.Continue = false; }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        if (moving) throw new InvalidOperationException("The transition did not finish.");
    }
}
