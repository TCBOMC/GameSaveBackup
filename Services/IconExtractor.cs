using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GameSaveBackup.Services;

internal static class IconExtractor
{
    private const uint ShgfiSysIconIndex = 0x00004000;
    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiLargeIcon = 0x00000000;
    private const uint IldTransparent = 0x00000001;
    private const int ShilLarge = 0;
    private const int ShilExtraLarge = 2;
    private const int ShilJumbo = 4;

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        void Add(IntPtr image, IntPtr mask);
        void ReplaceIcon(int index, IntPtr icon);
        void SetOverlayImage(int image, int overlay);
        void Replace(int index, IntPtr image, IntPtr mask);
        void AddMasked(IntPtr image, int mask);
        void Draw(IntPtr drawParams);
        void Remove(int index);
        void GetIcon(int index, uint flags, out IntPtr icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public byte bmPlanes;
        public byte bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW", SetLastError = true)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, out SHFILEINFO info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int imageList, ref Guid riid, out IImageList list);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetObject(IntPtr handle, int size, out BITMAP bitmap);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint count, byte[] bits, ref BITMAPINFOHEADER header, uint usage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);

    public static async Task<string> ExtractAsync(string sourcePath, string iconsDirectory)
    {
        IntPtr hIcon = GetLargestIcon(sourcePath);
        if (hIcon == IntPtr.Zero) throw new InvalidOperationException("未能从文件中提取图标。");
        try
        {
            string target = Path.Combine(iconsDirectory, Guid.NewGuid().ToString("N") + ".png");
            await SaveAsPngAsync(hIcon, target);
            AppLogger.Write("已提取图标: " + sourcePath + " -> " + target);
            return target;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static IntPtr GetLargestIcon(string path)
    {
        SHFILEINFO shellInfo;
        uint structSize = (uint)Marshal.SizeOf<SHFILEINFO>();
        if (SHGetFileInfo(path, 0, out shellInfo, structSize, ShgfiSysIconIndex) != IntPtr.Zero && shellInfo.iIcon >= 0)
        {
            Guid iid = typeof(IImageList).GUID;
            foreach (int listType in new[] { ShilJumbo, ShilExtraLarge, ShilLarge })
            {
                IImageList list;
                if (SHGetImageList(listType, ref iid, out list) != 0 || list == null) continue;
                try
                {
                    IntPtr icon;
                    list.GetIcon(shellInfo.iIcon, IldTransparent, out icon);
                    if (icon != IntPtr.Zero) return icon;
                }
                catch (Exception ex)
                {
                    AppLogger.Write("从系统图标列表提取失败: " + ex.Message);
                }
                finally
                {
                    Marshal.ReleaseComObject(list);
                }
            }
        }
        SHFILEINFO fallback;
        if (SHGetFileInfo(path, 0, out fallback, structSize, ShgfiIcon | ShgfiLargeIcon) != IntPtr.Zero) return fallback.hIcon;
        return IntPtr.Zero;
    }

    private static async Task SaveAsPngAsync(IntPtr hIcon, string target)
    {
        ICONINFO info;
        if (!GetIconInfo(hIcon, out info)) throw new InvalidOperationException("读取图标信息失败。");
        try
        {
            if (info.hbmColor == IntPtr.Zero) throw new InvalidOperationException("图标不包含颜色位图。");
            BITMAP bitmap;
            if (GetObject(info.hbmColor, Marshal.SizeOf<BITMAP>(), out bitmap) == 0) throw new InvalidOperationException("读取图标位图失败。");
            int width = bitmap.bmWidth;
            int height = bitmap.bmHeight;
            BITMAPINFOHEADER header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };
            byte[] pixels = new byte[width * height * 4];
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(dc, info.hbmColor, 0, (uint)height, pixels, ref header, 0) == 0) throw new InvalidOperationException("读取图标像素失败。");
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
            using DataWriter writer = new DataWriter();
            writer.WriteBytes(pixels);
            IBuffer buffer = writer.DetachBuffer();
            using SoftwareBitmap softwareBitmap = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
            using InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
            BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetSoftwareBitmap(softwareBitmap);
            await encoder.FlushAsync();
            DataReader reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            byte[] png = new byte[stream.Size];
            reader.ReadBytes(png);
            await File.WriteAllBytesAsync(target, png);
        }
        finally
        {
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
        }
    }
}
