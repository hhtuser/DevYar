using System;
using System.Runtime.InteropServices;

namespace DevYar
{
    /// <summary>The Explorer-style "select folder" window of Windows (the WinForms one is the old tree).</summary>
    public static class FolderPicker
    {
        private const uint PickFolders = 0x20;
        private const uint FileSystemOnly = 0x40;
        private const uint FileSystemPath = 0x80058000;

        /// <summary>Null when the user cancels.</summary>
        public static string Pick(IntPtr owner, string title, string start)
        {
            var dialog = (IFileDialog)new FileOpenDialog();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | PickFolders | FileSystemOnly);
                dialog.SetTitle(title);
                if (System.IO.Directory.Exists(start))
                {
                    var id = typeof(IShellItem).GUID;
                    IShellItem folder;
                    SHCreateItemFromParsingName(start, IntPtr.Zero, ref id, out folder);
                    dialog.SetFolder(folder);
                }
                if (dialog.Show(owner) != 0) return null;

                IShellItem result;
                dialog.GetResult(out result);
                string path;
                result.GetDisplayName(FileSystemPath, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid riid, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialog { }

        // Only the order of the methods matters; the ones after GetResult are not declared.
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig]
            int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid riid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
