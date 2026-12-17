using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml.Linq;

sealed class PageTextSelection
{
    sealed class Word
    {
        internal string Text, Line;
        internal Rect Bounds;
    }

    readonly Canvas overlay = new Canvas { IsHitTestVisible = false };
    readonly FrameworkElement surface;
    readonly Word[] words;
    Point down;
    int start = -1, end = -1;
    bool dragging;

    internal PageTextSelection(Canvas page, FrameworkElement surface, IEnumerable<XElement> source)
    {
        this.surface = surface;
        words = source.Select(word => new Word {
            Text = word.Value,
            Line = (string)word.Attribute("line"),
            Bounds = new Rect(page.Width * (double)word.Attribute("x"), page.Height * (double)word.Attribute("y"),
                page.Width * (double)word.Attribute("width"), page.Height * (double)word.Attribute("height"))
        }).ToArray();
        page.Children.Add(overlay);
        if (words.Length == 0) return;

        surface.MouseLeftButtonDown += Begin;
        surface.MouseMove += Move;
        surface.MouseLeftButtonUp += End;
        surface.LostMouseCapture += delegate { dragging = false; };
    }

    void Begin(object sender, MouseButtonEventArgs args)
    {
        down = args.GetPosition(surface);
        start = Hit(down);
        end = -1;
        dragging = false;
        overlay.Children.Clear();
        if (start >= 0) surface.CaptureMouse();
    }

    void Move(object sender, MouseEventArgs args)
    {
        var point = args.GetPosition(surface);
        if (!surface.IsMouseCaptured)
        {
            surface.Cursor = Hit(point) < 0 ? null : Cursors.IBeam;
            return;
        }
        if (args.LeftButton != MouseButtonState.Pressed || start < 0) return;
        var movement = surface.PointToScreen(point) - surface.PointToScreen(down);
        if (!dragging && movement.Length < 5) return;
        dragging = true;
        SetSelection(start, Nearest(point));
    }

    void End(object sender, MouseButtonEventArgs args)
    {
        if (!surface.IsMouseCaptured) return;
        if (dragging)
        {
            SetSelection(start, Nearest(args.GetPosition(surface)));
            args.Handled = true;
        }
        surface.ReleaseMouseCapture();
    }

    int Hit(Point point)
    {
        for (int index = 0; index < words.Length; index++)
            if (words[index].Bounds.Contains(point)) return index;
        return -1;
    }

    int Nearest(Point point)
    {
        int closest = 0;
        double best = Double.PositiveInfinity;
        for (int index = 0; index < words.Length; index++)
        {
            var region = words[index].Bounds;
            double x = Math.Max(region.Left - point.X, Math.Max(0, point.X - region.Right));
            double y = Math.Max(region.Top - point.Y, Math.Max(0, point.Y - region.Bottom));
            double distance = x * x + y * y * 4;
            if (distance >= best) continue;
            best = distance;
            closest = index;
        }
        return closest;
    }

    internal void SetSelection(int first, int last)
    {
        start = first;
        end = last;
        overlay.Children.Clear();
        for (int index = Math.Min(start, end); index <= Math.Max(start, end); index++)
        {
            var bounds = words[index].Bounds;
            var region = new Rectangle {
                Width = bounds.Width, Height = bounds.Height,
                Fill = Presenter.Paint("#673B9DD2")
            };
            Canvas.SetLeft(region, bounds.Left);
            Canvas.SetTop(region, bounds.Top);
            overlay.Children.Add(region);
        }
    }

    internal string SelectedText()
    {
        if (start < 0 || end < 0) return "";
        var output = new StringBuilder();
        string line = null;
        for (int index = Math.Min(start, end); index <= Math.Max(start, end); index++)
        {
            var word = words[index];
            if (line != null)
            {
                if (line != word.Line) output.AppendLine();
                else if (!Cjk(output[output.Length - 1]) || !Cjk(word.Text[0])) output.Append(' ');
            }
            output.Append(word.Text);
            line = word.Line;
        }
        return output.ToString();
    }

    static bool Cjk(char value) { return value >= '\u3000' && value <= '\u9fff'; }

    internal bool Copy()
    {
        var text = SelectedText();
        if (text.Length == 0) return false;
        Clipboard.SetText(text);
        return true;
    }
}