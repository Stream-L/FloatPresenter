using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shapes;
using System.Diagnostics;

sealed class Marks : Canvas
{
    sealed class Mark
    {
        internal readonly List<Point> Points = new List<Point>();
        internal Path Shape;
    }

    readonly List<Mark> marks = new List<Mark>();
    Mark current;

    internal Marks()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Opacity = .52;
        SizeChanged += delegate { foreach (var mark in marks) Redraw(mark); };
    }

    internal void Start(Point p)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var shape = new Path { Fill = Presenter.Paint("#F5C738") };
        current = new Mark { Shape = shape };
        marks.Add(current);
        Children.Add(shape);
        Add(p);
    }

    internal void Add(Point p)
    {
        if (current == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        var points = current.Points;
        if (points.Count != 0)
        {
            var old = points[points.Count - 1];
            var previous = new Point(old.X * ActualWidth, old.Y * ActualHeight);
            if ((p - previous).Length < 1.4) return;
        }
        points.Add(new Point(p.X / ActualWidth, p.Y / ActualHeight));
        Redraw(current);
    }

    void Redraw(Mark mark)
    {
        mark.Shape.Data = BrushStroke.Shape(mark.Points.Select(p =>
            new Point(p.X * ActualWidth, p.Y * ActualHeight)).ToArray(), 7.5);
    }

    internal void Clear()
    {
        marks.Clear();
        Children.Clear();
        current = null;
    }

    internal bool HasMarks { get { return marks.Count != 0; } }
}

sealed class AnnotationBoard : Window
{
    readonly Canvas layer = new Canvas { Background = Presenter.Paint("#01000000") };
    readonly Marks desktop = new Marks();
    readonly LaserTrail trail = new LaserTrail();
    readonly Func<Point, Marks> hitTest;
    internal event Action ExitRequested;
    Marks activeStroke;
    bool active, laser;

    internal AnnotationBoard(Rect bounds, Func<Point, Marks> hitTest)
    {
        this.hitTest = hitTest;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        FitTo(bounds);
        SourceInitialized += delegate { DesktopInput.SetNonFullscreen(this, true); };
        Closed += delegate { trail.Clear(); };
        layer.Children.Add(desktop);
        layer.Children.Add(trail);
        layer.SizeChanged += delegate {
            trail.Width = layer.ActualWidth;
            trail.Height = layer.ActualHeight;
        };
        PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (ExitRequested != null) ExitRequested();
        };
        Content = layer;
        layer.MouseLeftButtonDown += OnStart;
        layer.MouseMove += OnMove;
        layer.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args) {
            if (laser) trail.EndStroke(args.GetPosition(layer));
            else if (activeStroke != null)
                activeStroke.Add(activeStroke.PointFromScreen(layer.PointToScreen(args.GetPosition(layer))));
            activeStroke = null;
            layer.ReleaseMouseCapture();
        };
        layer.LostMouseCapture += delegate { trail.EndStroke(); activeStroke = null; };
        layer.MouseRightButtonDown += delegate { ClearAt(layer.PointToScreen(Mouse.GetPosition(layer))); };
    }

    internal void FitTo(Rect bounds)
    {
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        desktop.Width = Width;
        desktop.Height = Height;
    }

    internal bool Laser { get { return laser; } }
    internal bool Active { get { return active; } }
    internal Marks DesktopMarks { get { return desktop; } }
    internal LaserTrail PointerTrail { get { return trail; } }

    internal void Switch(bool useLaser)
    {
        var enable = !active || laser != useLaser;
        if (laser != useLaser) trail.Clear();
        laser = useLaser;
        SetActive(enable);
    }

    internal void SetActive(bool enabled)
    {
        active = enabled;
        if (!enabled)
        {
            activeStroke = null;
            layer.ReleaseMouseCapture();
            trail.Clear();
            layer.Background = Brushes.Transparent;
        }
        else layer.Background = Presenter.Paint("#01000000");

        if (enabled || desktop.HasMarks)
        {
            if (!IsVisible) Show();
            DesktopInput.PassThrough(this, !enabled);
            if (enabled)
            {
                Topmost = false;
                Topmost = true;
                Cursor = Cursors.Cross;
            }
        }
        else if (IsVisible) Hide();
    }

    internal void ClearDesktop()
    {
        desktop.Clear();
        if (!active && IsVisible) Hide();
    }

    internal void ClearAt(Point screen)
    {
        var target = hitTest(screen);
        if (target == null) ClearDesktop();
        else target.Clear();
    }

    void OnStart(object sender, MouseButtonEventArgs args)
    {
        if (!active) return;
        if (laser)
        {
            trail.BeginStroke(args.GetPosition(layer));
            layer.CaptureMouse();
            return;
        }
        var screen = layer.PointToScreen(args.GetPosition(layer));
        activeStroke = hitTest(screen) ?? desktop;
        activeStroke.Start(activeStroke.PointFromScreen(screen));
        layer.CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs args)
    {
        if (!active) return;
        var p = args.GetPosition(layer);
        if (laser) trail.Track(p);
        else if (activeStroke != null && args.LeftButton == MouseButtonState.Pressed)
            activeStroke.Add(activeStroke.PointFromScreen(layer.PointToScreen(p)));
    }
}

sealed class LaserTrail : FrameworkElement
{
    struct Sample
    {
        internal readonly Point Position;
        internal readonly double Time;
        internal Sample(Point position, double time) { Position = position; Time = time; }
    }

    internal const double HoverLifetime = 270;
    internal const double StrokeHold = 1000;
    internal const double StrokeFade = 950;
    const double HeadLifetime = 600;
    readonly Func<double> nowMilliseconds;
    readonly Queue<Sample> hover = new Queue<Sample>();
    sealed class Stroke
    {
        internal readonly List<Point> Points = new List<Point>();
    }

    sealed class StrokeGroup
    {
        internal readonly List<Stroke> Strokes = new List<Stroke>();
        internal double LastRelease;
    }

    StrokeGroup writing = new StrokeGroup();
    StrokeGroup fading;
    Stroke stroke;
    readonly DispatcherTimer animation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
    Sample head;


    internal LaserTrail(Func<double> now = null)
    {
        var clock = Stopwatch.StartNew();
        nowMilliseconds = now ?? (() => clock.Elapsed.TotalMilliseconds);
        IsHitTestVisible = false;
        Opacity = 0;
        animation.Tick += delegate {
            var time = nowMilliseconds();
            while (hover.Count != 0 && time - hover.Peek().Time >= HoverLifetime)
                hover.Dequeue();
            if (fading != null && StrokeStrength(time - fading.LastRelease) == 0) fading = null;
            if (stroke == null && StrokeStrength(time - writing.LastRelease) == 0) writing.Strokes.Clear();
            if (stroke == null && writing.Strokes.Count == 0 && fading == null && time - head.Time >= HeadLifetime) Clear();
            else InvalidateVisual();
        };
    }

    internal void BeginStroke(Point point)
    {
        if (stroke != null) EndStroke();
        var elapsed = nowMilliseconds() - writing.LastRelease;
        if (writing.Strokes.Count > 0 && elapsed >= StrokeHold)
        {
            fading = StrokeStrength(elapsed) > 0 ? writing : null;
            writing = new StrokeGroup();
        }
        stroke = new Stroke();
        hover.Clear();
        Track(point);
    }

    internal void EndStroke(Point? point = null)
    {
        if (stroke == null) return;
        if (point.HasValue) Track(point.Value);
        writing.LastRelease = nowMilliseconds();
        if (stroke.Points.Count > 0) writing.Strokes.Add(stroke);
        stroke = null;
    }

    internal bool HasHeldStroke { get { return stroke != null && stroke.Points.Count > 1; } }
    internal int ReleasedStrokeCount { get { return writing.Strokes.Count; } }
    internal double WritingStrength { get { return stroke != null ? 1 : StrokeStrength(nowMilliseconds() - writing.LastRelease); } }

    internal static double StrokeStrength(double idleMilliseconds)
    {
        var remaining = Math.Max(0, Math.Min(1, (StrokeHold + StrokeFade - idleMilliseconds) / StrokeFade));
        return remaining * remaining;
    }

    internal void Track(Point point)
    {
        var now = nowMilliseconds();
        if (now - head.Time > HoverLifetime) hover.Clear();
        head = new Sample(point, now);
        if (stroke != null)
        {
            if (stroke.Points.Count == 0 || (point - stroke.Points[stroke.Points.Count - 1]).Length >= 2)
                stroke.Points.Add(point);
        }
        else
        {
            if (hover.Count == 0 || (point - hover.Last().Position).Length >= 1.5) hover.Enqueue(head);
            if (hover.Count > 96) hover.Dequeue();
        }
        Opacity = 1;
        if (!animation.IsEnabled) animation.Start();
        InvalidateVisual();
    }

    internal void Clear()
    {
        hover.Clear();
        stroke = null;
        writing.Strokes.Clear();
        fading = null;
        animation.Stop();
        Opacity = 0;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (!animation.IsEnabled) return;
        double now = nowMilliseconds();
        Sample? previous = null;
        foreach (var point in hover)
        {
            double strength = Math.Max(0, 1 - (now - point.Time) / HoverLifetime);
            if (previous.HasValue && strength > 0)
            {
                var halo = TrailPen(strength * .27, 3 + strength * 10, 255, 64, 47);
                var core = TrailPen(strength * .82, 1 + strength * 5, 255, 93, 72);
                context.DrawLine(halo, previous.Value.Position, point.Position);
                context.DrawLine(core, previous.Value.Position, point.Position);
            }
            previous = point;
        }

        if (fading != null)
            foreach (var line in fading.Strokes) DrawStroke(context, line, StrokeStrength(now - fading.LastRelease));
        var strengthOfWriting = WritingStrength;
        foreach (var line in writing.Strokes) DrawStroke(context, line, strengthOfWriting);
        if (stroke != null) DrawStroke(context, stroke, 1);

        double headStrength = stroke != null ? 1 : Math.Min(1, Math.Max(0, (HeadLifetime - (now - head.Time)) / 250));
        context.DrawEllipse(Brush(.27 * headStrength, 255, 70, 52), null, head.Position, 11, 11);
        context.DrawEllipse(Brush(.92 * headStrength, 255, 60, 44), null, head.Position, 5.8, 5.8);
        context.DrawEllipse(Brush(.9 * headStrength, 255, 232, 214), null, head.Position, 2.2, 2.2);
    }

    static void DrawStroke(DrawingContext context, Stroke line, double strength)
    {
        if (strength <= 0 || line.Points.Count == 0) return;
        var smoothed = BrushStroke.Shape(line.Points, 2.8);
        context.DrawGeometry(Brush(.23 * strength, 255, 64, 47),
            TrailPen(.16 * strength, 5, 255, 64, 47), smoothed);
        context.DrawGeometry(Brush(.91 * strength, 255, 93, 72), null, smoothed);
    }

    static Pen TrailPen(double strength, double width, byte red, byte green, byte blue)
    {
        var pen = new Pen(Brush(strength, red, green, blue), width) {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }

    static SolidColorBrush Brush(double strength, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * strength), red, green, blue));
        brush.Freeze();
        return brush;
    }
}

static class BrushStroke
{
    internal static Geometry Shape(IList<Point> points, double radius)
    {
        if (points.Count == 0) return Geometry.Empty;
        if (points.Count == 1) return new EllipseGeometry(points[0], radius * .44, radius * .44);
        var centers = new List<Point> { points[0] };
        var pathDistance = new List<double> { 0 };
        for (int index = 1; index < points.Count; index++)
        {
            var start = points[index - 1];
            var end = points[index];
            var before = points[Math.Max(0, index - 2)];
            var after = points[Math.Min(points.Count - 1, index + 1)];
            var first = start + (end - before) * .13;
            var second = end - (after - start) * .13;
            int samples = Math.Max(1, Math.Min(12, (int)Math.Ceiling((end - start).Length / 3)));
            for (int sample = 1; sample <= samples; sample++)
            {
                double t = (double)sample / samples;
                double u = 1 - t;
                var center = new Point(
                    u * u * u * start.X + 3 * u * u * t * first.X + 3 * u * t * t * second.X + t * t * t * end.X,
                    u * u * u * start.Y + 3 * u * u * t * first.Y + 3 * u * t * t * second.Y + t * t * t * end.Y);
                var previous = centers[centers.Count - 1];
                if ((center - previous).LengthSquared < .0001) continue;
                centers.Add(center);
                pathDistance.Add(pathDistance[pathDistance.Count - 1] + (center - previous).Length);
            }
        }
        if (centers.Count == 1) return new EllipseGeometry(centers[0], radius * .44, radius * .44);
        double length = pathDistance[pathDistance.Count - 1];
        double taper = Math.Min(radius * 3.4, length * .46);
        var upper = new List<Point>();
        var lower = new List<Point>();
        for (int index = 0; index < centers.Count; index++)
        {
            var direction = centers[Math.Min(centers.Count - 1, index + 1)] - centers[Math.Max(0, index - 1)];
            if (direction.LengthSquared < .0001) direction = new Vector(1, 0);
            direction.Normalize();
            double distance = Math.Min(pathDistance[index], length - pathDistance[index]);
            double size = radius * (.12 + .88 * Math.Sqrt(Math.Min(1, Math.Max(0, distance / taper))));
            var normal = new Vector(-direction.Y * size, direction.X * size);
            upper.Add(centers[index] + normal);
            lower.Add(centers[index] - normal);
        }
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = shape.Open())
        {
            // Keep every part of the brush ribbon wound the same way so crossings fill.
            for (int index = 1; index < upper.Count; index++)
            {
                AddTriangle(context, upper[index - 1], lower[index - 1], upper[index]);
                AddTriangle(context, upper[index], lower[index - 1], lower[index]);
            }
        }
        shape.Freeze();
        return shape;
    }

    static void AddTriangle(StreamGeometryContext context, Point a, Point b, Point c)
    {
        double winding = Vector.CrossProduct(b - a, c - a);
        if (Math.Abs(winding) < .0001) return;
        context.BeginFigure(a, true, true);
        context.LineTo(winding > 0 ? b : c, true, false);
        context.LineTo(winding > 0 ? c : b, true, false);
    }
}