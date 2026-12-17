using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

static class PasteImage
{
    internal static BitmapSource Read(IDataObject data, bool systemClipboard)
    {
        if (data == null) return null;
        foreach (var format in data.GetFormats(false).Where(IsImageFormat))
        {
            try
            {
                var value = data.GetData(format, false);
                var bitmap = value as BitmapSource;
                if (bitmap != null) return bitmap;
                var drawing = value as System.Drawing.Bitmap;
                if (drawing != null)
                {
                    using (var output = new MemoryStream())
                    {
                        drawing.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                        return Decode(output);
                    }
                }
                var image = ReadBytes(value, format);
                if (image != null) return image;
            }
            catch (NotSupportedException) { }
            catch (FileFormatException) { }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (ExternalException) { }
        }
        if (systemClipboard)
        {
            var native = ReadNativeDib();
            if (native != null) return native;
        }
        try
        {
            var bitmap = data.GetData(DataFormats.Bitmap) as BitmapSource;
            if (bitmap != null) return bitmap;
        }
        catch (NotSupportedException) { }
        catch (ExternalException) { }

        var files = data.GetData(DataFormats.FileDrop) as string[];
        if (files != null)
            foreach (var file in files)
            {
                if (!File.Exists(file) || !new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" }
                    .Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
                try { using (var stream = File.OpenRead(file)) return Decode(stream); }
                catch (IOException) { }
                catch (NotSupportedException) { }
            }
        return null;
    }

    static bool IsImageFormat(string format)
    {
        var name = format.ToLowerInvariant();
        return name == "bitmap" || name == "dib" || name == "dibv5" || name == "format17" ||
            name == "deviceindependentbitmap" || name == "png" || name == "jfif" ||
            name == "jpeg" || name == "jpg" || name.StartsWith("image/") ||
            name.Contains("dibv5") || name.Contains("image/png");
    }

    static BitmapSource ReadBytes(object value, string format)
    {
        var bytes = value as byte[];
        if (bytes == null)
        {
            var stream = value as Stream;
            if (stream == null) return null;
            if (stream.CanSeek) stream.Position = 0;
            using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); bytes = buffer.ToArray(); }
        }
        if (bytes.Length < 4) return null;
        if (format.IndexOf("dib", StringComparison.OrdinalIgnoreCase) >= 0 ||
            format == DataFormats.Dib || format == "Format17") return DecodeDib(bytes);
        using (var stream = new MemoryStream(bytes, false)) return Decode(stream);
    }

    internal static BitmapSource DecodeDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        int header = BitConverter.ToInt32(dib, 0);
        if (header < 40 || header > dib.Length) return null;
        var bits = BitConverter.ToUInt16(dib, 14);
        var compression = BitConverter.ToUInt32(dib, 16);
        var palette = BitConverter.ToUInt32(dib, 32);
        if (palette == 0 && bits <= 8) palette = 1u << bits;
        long pixelOffset = header + palette * 4L;
        if (header == 40 && (compression == 3 || compression == 6))
            pixelOffset += compression == 3 ? 12 : 16;
        if (header >= 124 && (BitConverter.ToUInt32(dib, 56) == 0x4c494e4b || BitConverter.ToUInt32(dib, 56) == 0x4d424544))
        {
            long profile = BitConverter.ToUInt32(dib, 112);
            long length = BitConverter.ToUInt32(dib, 116);
            if (profile == pixelOffset && length <= dib.Length - profile) pixelOffset += length;
        }
        if (pixelOffset >= dib.Length) return null;
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            {
                writer.Write((ushort)0x4D42);
                writer.Write(checked(dib.Length + 14));
                writer.Write(0);
                writer.Write(checked((int)pixelOffset + 14));
                writer.Write(dib);
            }
            return Decode(stream);
        }
    }

    static BitmapSource Decode(Stream stream)
    {
        stream.Position = 0;
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        return bitmap;
    }

    static BitmapSource ReadNativeDib()
    {
        if (!OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            foreach (uint format in new uint[] { 17, 8 })
            {
                var handle = GetClipboardData(format);
                if (handle == IntPtr.Zero) continue;
                var length = GlobalSize(handle).ToUInt64();
                if (length < 40 || length > Int32.MaxValue) continue;
                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) continue;
                byte[] data;
                try
                {
                    data = new byte[(int)length];
                    Marshal.Copy(pointer, data, 0, data.Length);
                }
                finally { GlobalUnlock(handle); }

                try
                {
                    var result = DecodeDib(data);
                    if (result != null) return result;
                }
                catch (NotSupportedException) { }
                catch (FileFormatException) { }
                catch (ArgumentException) { }
            }
            return null;
        }
        finally { CloseClipboard(); }
    }

    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
}