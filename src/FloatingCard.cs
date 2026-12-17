using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed class FloatingCard : Window
{
    const double FrameMargin = 20;
    const double HeaderHeight = 34;
    static readonly Brush NotePaper = Presenter.Paint("#FFF8DC");
    readonly BitmapSource bitmap;
    readonly Image view;
    readonly TextBox textBox;
    readonly TextBlock zoom;
    readonly Grid layer;
    readonly ScrollViewer viewer;
    readonly string caption;
    readonly Grid picture;
    double initialScale;
    Point resizeStart;
    Vector resizeBasis;
    int resizeAxis;
    bool resizeFromPointer;
    internal Marks Ink { get; private set; }

    internal double Scale { get; private set; }
    internal double DisplayedPixelWidth
    {
        get
        {
            var source = PresentationSource.FromVisual(this);
            return view.Width * source.CompositionTarget.TransformToDevice.M11;
        }
    }
    internal string NoteText { get { return textBox == null ? null : textBox.Text; } }

    internal FloatingCard(BitmapSource image, string note, string label)
    {
        Ink = new Marks();
        bitmap = image;
        if (bitmap != null && bitmap.CanFreeze) bitmap.Freeze();
        caption = label;
        Title = label;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;

        layer = new Grid { Background = Brushes.Transparent };
        var surface = Presenter.Surface(bitmap == null ? NotePaper : Presenter.White, true, 10);
        surface.Margin = new Thickness(FrameMargin);
        var layout = new DockPanel();
        var title = Presenter.Text(label, 12, Presenter.Muted, true);
        title.Margin = new Thickness(10, 0, 0, 0);
        var header = new DockPanel { Height = HeaderHeight, Background = Brushes.Transparent };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 3, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        if (bitmap != null)
        {
            zoom = Presenter.Text("100%", 11, Presenter.Muted);
            zoom.Margin = new Thickness(4, 0, 2, 0);
            buttons.Children.Add(Presenter.Flat("−", () => SetScale(Scale / 1.15), "缩小"));
            buttons.Children.Add(Presenter.Flat("+", () => SetScale(Scale * 1.15), "放大"));
            var actual = Presenter.Flat("", () => SetScale(1), "恢复原尺寸  0");
            actual.Content = zoom;
            buttons.Children.Add(actual);
        }
        buttons.Children.Add(Presenter.Flat("×", Close, "关闭 " + label));
        header.Children.Add(title);
        Presenter.DragFrom(header, this);
        if (bitmap == null)
        {
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
        }

        if (bitmap == null)
        {
            textBox = new TextBox {
                Text = note, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(11, 3, 12, 13),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Presenter.Ink,
                FontFamily = Presenter.Sans, FontSize = 18, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            layout.Children.Add(textBox);
            Width = 362;
            Height = 214;
        }
        else
        {
            view = new Image {
                Source = bitmap, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
            viewer = new ScrollViewer {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(6, 0, 6, 6),
                PanningMode = PanningMode.Both
            };
            picture = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            picture.Children.Add(view);
            picture.Children.Add(Ink);
            viewer.Content = picture;
            viewer.Margin = new Thickness(6);
            viewer.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) {
                SetScale(Scale * (e.Delta > 0 ? 1.13 : 1 / 1.13));
                e.Handled = true;
            };
            view.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ClickCount != 2) return;
                SetScale(1);
                e.Handled = true;
            };
            view.MouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                dragStart = e.GetPosition(viewer);
                scrollStart = new Point(viewer.HorizontalOffset, viewer.VerticalOffset);
                view.CaptureMouse();
                e.Handled = true;
            };
            view.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                view.ReleaseMouseCapture();
                if ((e.GetPosition(viewer) - dragStart).Length < 4) view.ContextMenu.IsOpen = true;
                e.Handled = true;
            };
            Presenter.HoverHint(view, "拖动移动截图，滚轮缩放，右键打开截图菜单");
            view.ContextMenu = new ContextMenu();
            var reset = new MenuItem { Header = "恢复 100%" };
            reset.Click += delegate { SetScale(1); };
            var clear = new MenuItem { Header = "清除这张图的标记" };
            clear.Click += delegate { Ink.Clear(); };
            var close = new MenuItem { Header = "关闭截图" };
            close.Click += delegate { Close(); };
            view.ContextMenu.Items.Add(reset);
            view.ContextMenu.Items.Add(clear);
            view.ContextMenu.Items.Add(close);
            view.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (!view.IsMouseCaptured || e.RightButton != MouseButtonState.Pressed) return;
                var offset = e.GetPosition(viewer) - dragStart;
                viewer.ScrollToHorizontalOffset(scrollStart.X - offset.X);
                viewer.ScrollToVerticalOffset(scrollStart.Y - offset.Y);
            };
            Presenter.DragFrom(view, this);
            layout.Children.Add(viewer);
            SetScale(1);
            Loaded += delegate { SetScale(Scale); };
        }

        surface.Child = layout;
        layer.Children.Add(surface);
        if (bitmap == null)
        {
            Ink.Margin = new Thickness(FrameMargin);
            layer.Children.Add(Ink);
        }
        else
        {
            var close = Presenter.Flat("×", Close, "关闭截图");
            close.Margin = new Thickness(0, 20, 20, 0);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Opacity = 0;
            layer.MouseEnter += delegate { close.Opacity = .95; close.Background = Presenter.Paint("#EDF2EE"); };
            layer.MouseLeave += delegate { close.Opacity = 0; };
            layer.Children.Add(close);
        }
        var grip = new Thumb {
            Width = 17, Height = 17, Margin = new Thickness(0, 0, 21, 21),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.SizeNWSE
        };
        Presenter.HoverHint(grip, bitmap == null ? "拖动可调整便签大小" : "拖动或滚动滚轮可缩放截图");
        var mark = new FrameworkElementFactory(typeof(Border));
        mark.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var glyph = new FrameworkElementFactory(typeof(TextBlock));
        glyph.SetValue(TextBlock.TextProperty, "⌟");
        glyph.SetValue(TextBlock.FontSizeProperty, 14.0);
        glyph.SetValue(TextBlock.ForegroundProperty, Presenter.Muted);
        mark.AppendChild(glyph);
        grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = mark };
        grip.DragStarted += delegate {
            initialScale = Scale;
            resizeStart = layer.PointToScreen(Mouse.GetPosition(layer));
            var basis = layer.PointToScreen(new Point(ActualWidth, ActualHeight)) - layer.PointToScreen(new Point());
            resizeBasis = basis;
            resizeAxis = 0;
            resizeFromPointer = true;
        };
        grip.DragCompleted += delegate { resizeFromPointer = false; };
        grip.DragDelta += ResizeCard;
        layer.Children.Add(grip);
        Content = layer;

        PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            if (bitmap == null || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.D0 || e.Key == Key.NumPad0) SetScale(1);
            else if (e.Key == Key.Add || e.Key == Key.OemPlus) SetScale(Scale * 1.15);
            else if (e.Key == Key.Subtract || e.Key == Key.OemMinus) SetScale(Scale / 1.15);
            else if (e.Key == Key.Left) viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - 50);
            else if (e.Key == Key.Right) viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + 50);
            else if (e.Key == Key.Up) viewer.ScrollToVerticalOffset(viewer.VerticalOffset - 50);
            else if (e.Key == Key.Down) viewer.ScrollToVerticalOffset(viewer.VerticalOffset + 50);
            else return;
            e.Handled = true;
        };
    }

    Point dragStart, scrollStart;

    internal FrameworkElement PreviewContent { get { return layer; } }

    internal void SetScale(double value)
    {
        if (bitmap == null) return;
        Scale = Math.Max(.1, Math.Min(4, value));
        var device = PresentationSource.FromVisual(this);
        var density = device == null ? Matrix.Identity : device.CompositionTarget.TransformFromDevice;
        view.Width = bitmap.PixelWidth * density.M11 * Scale;
        view.Height = bitmap.PixelHeight * density.M22 * Scale;
        var work = Presenter.WorkArea(this);
        picture.Width = view.Width;
        picture.Height = view.Height;
        Width = Math.Min(work.Width, Math.Max(63, view.Width + 2 * FrameMargin + 14));
        Height = Math.Min(work.Height, Math.Max(63, view.Height + 2 * FrameMargin + 14));
        if (IsVisible && !resizeFromPointer)
        {
            Left = Math.Max(work.Left, Math.Min(Left, work.Right - Width));
            Top = Math.Max(work.Top, Math.Min(Top, work.Bottom - Height));
        }
        zoom.Text = Math.Round(Scale * 100) + "%";
        Title = caption + "  " + zoom.Text;
    }

    void ResizeCard(object sender, DragDeltaEventArgs e)
    {
        if (bitmap == null)
        {
            var work = Presenter.WorkArea(this);
            Width = Math.Max(248, Math.Min(work.Right - Left, Width + e.HorizontalChange));
            Height = Math.Max(132, Math.Min(work.Bottom - Top, Height + e.VerticalChange));
            return;
        }
        if (resizeBasis.LengthSquared == 0) return;
        var mouse = layer.PointToScreen(Mouse.GetPosition(layer));
        var delta = mouse - resizeStart;
        double horizontal = delta.X / resizeBasis.X;
        double vertical = delta.Y / resizeBasis.Y;
        if (resizeAxis == 0)
        {
            if (delta.Length < 3) return;
            resizeAxis = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? 1 : 2;
        }
        SetScale(initialScale * (1 + (resizeAxis == 1 ? horizontal : vertical)));
    }
}