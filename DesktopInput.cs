using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

sealed class DesktopInput : IDisposable
{
    readonly HwndSource source;
    readonly Action<int> callback;
    readonly System.Collections.Generic.List<int> registered = new System.Collections.Generic.List<int>();

    internal DesktopInput(Window window, Action<int> callback)
    {
        this.callback = callback;
        source = (HwndSource)PresentationSource.FromVisual(window);
        source.AddHook(Hook);
    }

    internal static string PasteShortcut
    {
        get
        {
            var file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hotkey.txt");
            try
            {
                var value = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
                if (value.Length > 0 && new KeyGestureConverter().ConvertFromInvariantString(value) is KeyGesture)
                    return value;
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (IOException) { }
            return "Ctrl+Shift+V";
        }
    }

    internal bool Add(int id, string keys)
    {
        var gesture = (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(keys);
        return Add(id, gesture.Key, gesture.Modifiers);
    }

    internal bool Add(int id, Key key, ModifierKeys modifiers)
    {
        if (registered.Contains(id)) return true;
        bool ok = RegisterHotKey(source.Handle, id, (uint)modifiers | 0x4000,
            (uint)KeyInterop.VirtualKeyFromKey(key));
        if (ok) registered.Add(id);
        return ok;
    }

    internal void Remove(int id)
    {
        if (registered.Remove(id) && !source.IsDisposed) UnregisterHotKey(source.Handle, id);
    }

    IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && registered.Contains(wParam.ToInt32()))
        {
            handled = true;
            callback(wParam.ToInt32());
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (source.IsDisposed) return;
        foreach (int id in registered) UnregisterHotKey(source.Handle, id);
        source.RemoveHook(Hook);
    }

    // Windows Shell honors this per-window marker even when the bounds cover a monitor.
    const string NonFullscreenProperty = "NonRudeHWND";

    internal static void SetNonFullscreen(Window window, bool enabled)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        if (enabled) SetProp(handle, NonFullscreenProperty, new IntPtr(1));
        else RemoveProp(handle, NonFullscreenProperty);
    }

    internal static bool IsNonFullscreen(Window window)
    {
        return GetProp(new WindowInteropHelper(window).Handle, NonFullscreenProperty) != IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetProp(IntPtr window, string name, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr RemoveProp(IntPtr window, string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr window, string name);

    internal static void PassThrough(Window window, bool enabled)
    {
        var handle = new WindowInteropHelper(window).Handle;
        int style = GetWindowLong(handle, -20);
        SetWindowLong(handle, -20, enabled ? style | 0x20 : style & ~0x20);
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);
}