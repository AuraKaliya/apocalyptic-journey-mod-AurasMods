using System;
using System.ComponentModel;
using System.Runtime.InteropServices;


namespace Aura.Foundation.Storage
{
    /// <summary>Opens a single native file picker on the caller's STA thread. Cancellation returns null.</summary>
    public sealed class WindowsFilePicker : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private sealed class OpenFile
        {
            public int Size = Marshal.SizeOf(typeof(OpenFile));
            public IntPtr Owner, Instance;
            public IntPtr Filter, CustomFilter;
            public int MaxCustomFilter, FilterIndex = 1;
            public IntPtr File;
            public int MaxFile = 32768;
            public IntPtr FileTitle;
            public int MaxFileTitle;
            public string? StartingDirectory, Title;
            public uint Flags = 0x80000 | 0x1000 | 0x800 | 0x8 | 0x20; // Explorer, file/path must exist, keep working directory.
            public ushort FileOffset, ExtensionOffset;
            public IntPtr DefaultExtension, CustomData, Hook, Template, Reserved;
            public int Reserved2, ExtendedFlags;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetOpenFileNameW([In, Out] OpenFile options);
        [DllImport("comdlg32.dll", ExactSpelling = true)]
        private static extern int CommDlgExtendedError();

        private readonly object gate = new object();
        private bool cancelled;
        private IntPtr dialog;
        private uint thread;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr HookProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr child);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private IntPtr OnDialog(IntPtr child, uint message, IntPtr wParam, IntPtr lParam)
        {
            lock (gate)
            {
                if (message == 0x0110) // WM_INITDIALOG, the Explorer hook owns a child of the modal dialog.
                {
                    IntPtr parent = GetParent(child);
                    if (parent != IntPtr.Zero && GetWindowThreadProcessId(parent, IntPtr.Zero) == thread)
                    { dialog = parent; if (cancelled) PostMessageW(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero); }
                }
                else if (message == 0x0082) dialog = IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            lock (gate)
            {
                cancelled = true;
                if (dialog != IntPtr.Zero && GetWindowThreadProcessId(dialog, IntPtr.Zero) == thread)
                    PostMessageW(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero);
            }
        }
        public string? Select(string title, string filter, string directory, IntPtr owner, bool multiple = false)
        {
            lock (gate) { if (cancelled) return null; thread = GetCurrentThreadId(); }
            HookProc hook = OnDialog;
            var options = new OpenFile { Title = title, StartingDirectory = directory, Owner = owner, Hook = Marshal.GetFunctionPointerForDelegate(hook) };
            try
            {
                if(multiple)options.Flags |= 0x200; // OFN_ALLOWMULTISELECT
                options.Filter = Marshal.StringToHGlobalUni(filter);
                options.File = Marshal.AllocHGlobal(options.MaxFile * sizeof(char));
                Marshal.Copy(new char[options.MaxFile],0,options.File,options.MaxFile);
                if (GetOpenFileNameW(options))
                {
                    if(!multiple)return Marshal.PtrToStringUni(options.File);
                    var selection=Marshal.PtrToStringUni(options.File,options.MaxFile)!;
                    int end=selection.IndexOf("\0\0",StringComparison.Ordinal);
                    if(end<1)throw new InvalidOperationException("未能读取完整的文件列表。");
                    var parts=selection.Substring(0,end).Split('\0');
                    if(parts.Length==1)return parts[0];
                    for(int i=1;i<parts.Length;i++)parts[i]=System.IO.Path.Combine(parts[0],parts[i]);
                    return string.Join("\0",parts,1,parts.Length-1);
                }
                int error = CommDlgExtendedError();
                if (error != 0) throw new Win32Exception(error, "系统文件选择器返回 " + error);
                return null;
            }
            finally
            {
                lock (gate) { dialog = IntPtr.Zero; thread = 0; }
                GC.KeepAlive(hook);
                if (options.File != IntPtr.Zero) Marshal.FreeHGlobal(options.File);
                if (options.Filter != IntPtr.Zero) Marshal.FreeHGlobal(options.Filter);
            }
        }
    }
}
