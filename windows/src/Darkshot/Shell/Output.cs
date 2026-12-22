using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

/// <summary>Files and the clipboard.</summary>
public static class Output
{
    /// <summary>Any window of ours. Windows wants to know who owns what's on the clipboard.</summary>
    public static IntPtr ClipboardOwner { get; set; }

    public static byte[] ToPng(PixelBuffer picture)
    {
        // 24-bit, because a screenshot has no transparency and some apps misread an empty alpha channel.
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(new FormatConvertedBitmap(picture.ToBitmap(), PixelFormats.Bgr24, null, 0)) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Saves with the date and time as the name and returns the full path. Never overwrites.</summary>
    public static string SaveToFolder(byte[] picture, string folder, DateTime when, string extension = ".png")
    {
        Directory.CreateDirectory(folder);
        string name = when.ToString("yyyy-MM-dd_HH-mm-ss"); // no spaces, so the path pastes cleanly into a terminal
        for (int i = 1; ; i++)
        {
            string path = Path.Combine(folder, i == 1 ? name + extension : $"{name}_{i}{extension}");
            try
            {
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                file.Write(picture);
                return path;
            }
            catch (IOException) when (File.Exists(path) && i < 1000) { }
        }
    }

    /// <summary>Puts the picture on the clipboard as PNG for modern apps and as a plain bitmap for everything else.</summary>
    public static void CopyImage(PixelBuffer picture, byte[] png) =>
        SetClipboard((Native.RegisterClipboardFormat("PNG"), png), (Native.CF_DIB, ToDib(picture)));

    /// <summary>Puts a file on the clipboard, like copying it in Explorer. It's the only way to paste a GIF that still moves.</summary>
    public static void CopyFile(string path) => SetClipboard((Native.CF_HDROP, ToFileList(path)));

    /// <summary>The clipboard's own layout for files: a header, then the paths, with an empty one at the end.</summary>
    internal static byte[] ToFileList(string path)
    {
        const int headerSize = 20;
        byte[] list = new byte[headerSize + (path.Length + 2) * 2];
        list[0] = headerSize; // where the paths start
        list[16] = 1; // they're in Unicode
        MemoryMarshal.AsBytes(path.AsSpan()).CopyTo(list.AsSpan(headerSize));
        return list;
    }

    public static void CopyText(string text) =>
        SetClipboard((Native.CF_UNICODETEXT, [.. MemoryMarshal.AsBytes(text.AsSpan()), 0, 0]));

    /// <summary>The path as you'd paste it: quoted only when it has spaces.</summary>
    public static void CopyPath(string path) => CopyText(path.Contains(' ') ? $"\"{path}\"" : path);

    /// <summary>The clipboard's own bitmap layout: a header, then rows from the bottom up.</summary>
    internal static unsafe byte[] ToDib(PixelBuffer picture)
    {
        int headerSize = sizeof(Native.BITMAPINFOHEADER), stride = picture.Width * 4;
        byte[] dib = GC.AllocateUninitializedArray<byte>(headerSize + stride * picture.Height);
        var header = new Native.BITMAPINFOHEADER
        {
            biSize = headerSize, biWidth = picture.Width, biHeight = picture.Height, biPlanes = 1, biBitCount = 32, biSizeImage = stride * picture.Height,
        };
        MemoryMarshal.Write(dib, header);
        for (int y = 0; y < picture.Height; y++)
        {
            var target = MemoryMarshal.Cast<byte, uint>(dib.AsSpan(headerSize + (picture.Height - 1 - y) * stride, stride));
            var row = picture.Row(y);
            for (int x = 0; x < row.Length; x++) target[x] = row[x] | 0xFF000000;
        }
        return dib;
    }

    private static void SetClipboard(params (uint Format, byte[] Data)[] items)
    {
        for (int attempt = 0; !Native.OpenClipboard(ClipboardOwner); attempt++) // another app may be reading it right now
        {
            if (attempt == 20) throw new InvalidOperationException("Another app is holding the clipboard. Try again.");
            Thread.Sleep(25);
        }
        try
        {
            Native.EmptyClipboard();
            foreach (var (format, data) in items)
            {
                IntPtr memory = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (nuint)data.Length);
                if (memory == 0) throw new OutOfMemoryException("Not enough memory to copy the picture.");
                Marshal.Copy(data, 0, Native.GlobalLock(memory), data.Length);
                Native.GlobalUnlock(memory);
                if (Native.SetClipboardData(format, memory) != 0) continue; // the clipboard owns the memory now
                int error = Marshal.GetLastWin32Error();
                Native.GlobalFree(memory);
                throw new System.ComponentModel.Win32Exception(error);
            }
        }
        finally { Native.CloseClipboard(); }
    }
}
