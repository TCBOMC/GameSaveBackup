using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GameSaveBackup.Services;

/// <summary>给 WinUI 窗口显式写 AppUserModelID 与任务栏图标，绕开按 exe 路径缓存的旧图标。</summary>
internal static class TaskbarIdentity
{
    public const string AppId = "TCBOMC.GameSaveBackup.V2";

    private static readonly Guid PropertyStoreIid = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid AppUserModelFormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private static readonly PropertyKey RelaunchIconKey = new PropertyKey(AppUserModelFormatId, 3);
    private static readonly PropertyKey AppUserModelIdKey = new PropertyKey(AppUserModelFormatId, 5);

    public static void Apply(IntPtr hwnd, string appId, string iconPath)
    {
        try
        {
            const uint WmSetIcon = 0x0080;
            IntPtr bigIcon = NativeMethods.LoadImage(IntPtr.Zero, iconPath, 1, 32, 32, 0x0010);
            IntPtr smallIcon = NativeMethods.LoadImage(IntPtr.Zero, iconPath, 1, 16, 16, 0x0010);
            NativeMethods.SendMessage(hwnd, WmSetIcon, new IntPtr(1), bigIcon);
            NativeMethods.SendMessage(hwnd, WmSetIcon, IntPtr.Zero, smallIcon);
            AppLogger.Write("窗口大小图标已设置: " + bigIcon + " / " + smallIcon);

            Guid iid = PropertyStoreIid;
            PropertyKey iconKey = RelaunchIconKey;
            PropertyKey idKey = AppUserModelIdKey;
            Marshal.ThrowExceptionForHR(NativeMethods.SHGetPropertyStoreForWindow(hwnd, ref iid, out IntPtr storePtr));
            IPropertyStore store = (IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
            try
            {
                PropVariant icon = PropVariant.FromString(iconPath + ",0");
                store.SetValue(ref iconKey, ref icon);
                icon.Clear();

                PropVariant id = PropVariant.FromString(appId);
                store.SetValue(ref idKey, ref id);
                id.Clear();

                Marshal.ThrowExceptionForHR(store.Commit());
                AppLogger.Write("任务栏标识已设置: " + appId);
            }
            finally
            {
                Marshal.ReleaseComObject(store);
                Marshal.Release(storePtr);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("设置任务栏标识失败: " + ex.Message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint Id;

        public PropertyKey(Guid formatId, uint id)
        {
            FormatId = formatId;
            Id = id;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] private ushort ValueType;
        [FieldOffset(8)] private IntPtr StringPointer;

        public static PropVariant FromString(string value) => new PropVariant
        {
            ValueType = 31, // VT_LPWSTR
            StringPointer = Marshal.StringToCoTaskMemUni(value)
        };

        public void Clear()
        {
            if (StringPointer != IntPtr.Zero) Marshal.FreeCoTaskMem(StringPointer);
            StringPointer = IntPtr.Zero;
            ValueType = 0;
        }
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint count);
        int GetAt(uint index, out PropertyKey key);
        int GetValue(ref PropertyKey key, out PropVariant value);
        int SetValue(ref PropertyKey key, ref PropVariant value);
        int Commit();
    }
}
