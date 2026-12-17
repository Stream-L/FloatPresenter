using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

sealed partial class NotesWindow
{
    internal static MessageBoxResult ShowPrompt(Window owner, string title, string detail, string accept,
        string cancel = null, string discard = null)
    {
        var dialog = new Window {
            Owner = owner, Title = title, Width = 416, SizeToContent = SizeToContent.Height,
            FontFamily = Presenter.FloatingFont, Background = Brushes.Transparent, UseLayoutRounding = true,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Topmost = owner.Topmost
        };
        var result = MessageBoxResult.Cancel;
        Action<MessageBoxResult> finish = value => { result = value; dialog.Close(); };
        dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            finish(MessageBoxResult.Cancel);
        };

        var surface = CardSurface();
        surface.Margin = new Thickness(14, 10, 14, 16);
        var layout = new StackPanel { Margin = new Thickness(19, 17, 19, 15) };
        var heading = Label(title, 17, ForegroundText, true);
        heading.TextWrapping = TextWrapping.Wrap;
        layout.Children.Add(heading);
        var body = Label(detail, 13, MutedText);
        body.TextWrapping = TextWrapping.Wrap;
        body.LineHeight = 22;
        layout.Children.Add(new ScrollViewer {
            Content = body, Margin = new Thickness(0, 8, 0, 17), MaxHeight = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });

        var actions = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Orientation = Orientation.Horizontal };
        Button cancelButton = null;
        if (cancel != null)
        {
            cancelButton = PromptButton(cancel, () => finish(MessageBoxResult.Cancel));
            actions.Children.Add(cancelButton);
        }
        if (discard != null)
        {
            var discardButton = PromptButton(discard, () => finish(MessageBoxResult.No));
            discardButton.Foreground = Presenter.Paint("#FFC4B8");
            actions.Children.Add(discardButton);
        }
        var acceptButton = PromptButton(accept, () => finish(MessageBoxResult.Yes));
        acceptButton.Background = SelectedFill;
        acceptButton.Foreground = AccentText;
        actions.Children.Add(acceptButton);
        var defaultButton = cancelButton != null && discard == null ? cancelButton : acceptButton;
        defaultButton.IsDefault = true;
        dialog.Loaded += delegate { defaultButton.Focus(); };
        layout.Children.Add(actions);
        surface.Child = layout;
        dialog.Content = surface;
        dialog.ShowDialog();
        return result;
    }

    static Button PromptButton(string text, Action action)
    {
        var button = WindowButton(text, text, action);
        button.ToolTip = null;
        button.MinWidth = 68;
        button.Height = 33;
        button.Margin = new Thickness(6, 0, 0, 0);
        return button;
    }
}
