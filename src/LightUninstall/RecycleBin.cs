using System.IO;
using System.Runtime.InteropServices;

namespace LightUninstall;

internal static class RecycleBin
{
    private static readonly Guid RecycleBinFolder = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid TransferHandler = new("D5E346A1-F753-4932-B403-4574800E2498");

    // Unlike a general delete request, RecycleItem has a specific destination and
    // returns the recycled item. Never retry errors through RemoveItem or Delete.
    internal static void Move(string path, bool folder) => Recycle(path, folder, false);

    // A legacy quarantine backup is selected as a whole, separately from the residual tree.
    internal static void MoveQuarantine(string path) => Recycle(path, true, true);

    private static void Recycle(string path, bool folder, bool wholeBackup)
    {
        IShellItem? source = null, parent = null, bin = null, recycled = null;
        ITransferSource? transfer = null;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out source);
            source.GetParent(out parent);
            parent.BindToHandler(IntPtr.Zero, TransferHandler, typeof(ITransferSource).GUID, out transfer);
            SHGetKnownFolderItem(RecycleBinFolder, 0, IntPtr.Zero, typeof(IShellItem).GUID, out bin);

            // Shell can move a whole tree. Check even hidden, failed and newly added children.
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0 || ((attrs & FileAttributes.Directory) != 0) != folder)
                throw new IOException("路径或类型已变化，请重新扫描。");
            if (folder && !wholeBackup && Directory.EnumerateFileSystemEntries(path).Any())
                throw new IOException("文件夹非空，已保留。");
            int hr = transfer.RecycleItem(source, bin, 0, out recycled);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            if (recycled == null)
                throw new IOException($"未能确认项目已移至回收站 (0x{hr:X8})。");
        }
        finally
        {
            if (recycled != null) Marshal.ReleaseComObject(recycled);
            if (bin != null) Marshal.ReleaseComObject(bin);
            if (transfer != null) Marshal.ReleaseComObject(transfer);
            if (parent != null) Marshal.ReleaseComObject(parent);
            if (source != null) Marshal.ReleaseComObject(source);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, out IShellItem item);

    [DllImport("shell32.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void SHGetKnownFolderItem(in Guid folder, uint flags, IntPtr token, in Guid iid, out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr context, in Guid handler, in Guid iid, out ITransferSource result);
        void GetParent(out IShellItem parent);
    }

    [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITransferSource
    {
        // Unused vtable slots before RecycleItem, in shobjidl_core.h order.
        void Advise();
        void Unadvise();
        void SetProperties();
        void OpenItem();
        void MoveItem();
        [PreserveSig]
        int RecycleItem(IShellItem source, IShellItem destination, uint flags, out IShellItem recycled);
    }
}
