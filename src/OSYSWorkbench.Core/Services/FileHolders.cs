using System.Runtime.InteropServices;

namespace OSYSWorkbench.Core.Services;

public static class FileHolders
{
    public static string Describe(string path)
    {
        try
        {
            IReadOnlyList<string> holders = List(path);
            return holders.Count == 0
                ? $"{Path.GetFileName(path)} is in use."
                : $"{Path.GetFileName(path)} is in use by {string.Join(", ", holders)}.";
        }
        catch (Exception)
        {
            return $"{Path.GetFileName(path)} is in use.";
        }
    }

    private static IReadOnlyList<string> List(string path)
    {
        int result = NativeMethods.RmStartSession(out uint session, 0, Guid.NewGuid().ToString());
        if (result != 0)
        {
            return [];
        }

        try
        {
            string[] resources = [path];
            result = NativeMethods.RmRegisterResources(session, (uint)resources.Length, resources, 0, null, 0, null);
            if (result != 0)
            {
                return [];
            }

            uint needed = 0;
            uint count = 0;
            uint reasons = 0;
            result = NativeMethods.RmGetList(session, out needed, ref count, null, ref reasons);
            if (needed == 0)
            {
                return [];
            }

            var info = new NativeMethods.RM_PROCESS_INFO[needed];
            count = needed;
            result = NativeMethods.RmGetList(session, out needed, ref count, info, ref reasons);
            if (result != 0)
            {
                return [];
            }

            return info
                .Take((int)count)
                .Select(item => string.IsNullOrWhiteSpace(item.strAppName) ? $"pid {item.Process.dwProcessId}" : item.strAppName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        finally
        {
            NativeMethods.RmEndSession(session);
        }
    }

    private static class NativeMethods
    {
        private const int RmRebootReasonNone = 0;
        private const int CCH_RM_MAX_APP_NAME = 255;
        private const int CCH_RM_MAX_SVC_NAME = 63;

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

        [DllImport("rstrtmgr.dll")]
        public static extern int RmEndSession(uint pSessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmRegisterResources(
            uint pSessionHandle,
            uint nFiles,
            string[] rgsFilenames,
            uint nApplications,
            [In] RM_UNIQUE_PROCESS[]? rgApplications,
            uint nServices,
            string[]? rgsServiceNames);

        [DllImport("rstrtmgr.dll")]
        public static extern int RmGetList(
            uint dwSessionHandle,
            out uint pnProcInfoNeeded,
            ref uint pnProcInfo,
            [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
            ref uint lpdwRebootReasons);

        [StructLayout(LayoutKind.Sequential)]
        public struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
            public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
            public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }
    }
}
