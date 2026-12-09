using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace HalconPlugin.Installation
{
    // Query owners only. Never ask Restart Manager to close arbitrary applications.
    public static class FileLocks
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct UniqueProcess
        {
            public int ProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME StartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ProcessInfo
        {
            public UniqueProcess Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
            public int ApplicationType;
            public uint AppStatus;
            public uint SessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
            public int ProcessId { get { return Process.ProcessId; } }
            public long StartFileTime
            {
                get { return ((long)(uint)Process.StartTime.dwHighDateTime << 32) | (uint)Process.StartTime.dwLowDateTime; }
            }
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmStartSession(out uint session, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmRegisterResources(uint session, uint fileCount, string[] files,
            uint appCount, IntPtr apps, uint serviceCount, string[] services);
        [DllImport("rstrtmgr.dll")]
        static extern int RmGetList(uint session, out uint needed, ref uint count,
            [In, Out] ProcessInfo[] apps, ref uint reasons);
        [DllImport("rstrtmgr.dll")]
        static extern int RmEndSession(uint session);

        public static ProcessInfo[] Find(string[] files)
        {
            if (files.Length == 0) return Array.Empty<ProcessInfo>();
            uint session;
            int status = RmStartSession(out session, 0, new StringBuilder(Guid.NewGuid().ToString("N"), 33));
            if (status != 0) throw new Win32Exception(status);
            try
            {
                status = RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, null);
                if (status != 0) throw new Win32Exception(status);
                uint needed, count = 0, reasons = 0;
                status = RmGetList(session, out needed, ref count, null, ref reasons);
                for (int attempt = 0; status == 234 && attempt < 3; attempt++)
                {
                    var result = new ProcessInfo[needed];
                    count = needed;
                    status = RmGetList(session, out needed, ref count, result, ref reasons);
                    if (status == 0) return result.Take((int)count).ToArray();
                }
                if (status != 0) throw new Win32Exception(status);
                return Array.Empty<ProcessInfo>();
            }
            finally { RmEndSession(session); }
        }
    }
}
