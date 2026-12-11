using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ArenaMode.Performance;

/// <summary>
/// What Windows can still hand out, for <see cref="ArenaRaidBundleHolds"/>: free physical memory, and the commit that can
/// still be had (<see cref="RaidBundlePageFile"/>: -1 when the page file grows as needed). Read through kernel32's
/// <c>GlobalMemoryStatusEx</c>, which Wine implements too; Unity has no such numbers. The page-file lines come from the
/// registry, once. A failed memory call answers -1 for both and is not tried again.
/// </summary>
internal static class SystemMemory
{
    private const string MemoryManagementKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    private const uint RegistryMultiString = 0x00000020; // RRF_RT_REG_MULTI_SZ
    private static readonly IntPtr LocalMachine = new IntPtr(unchecked((int)0x80000002));

    private static bool _unavailable;
    private static bool _pagingFilesRead;
    private static string[] _pagingFiles;

    internal static void Read(out long freeRamBytes, out long freeCommitBytes)
    {
        freeRamBytes = -1;
        freeCommitBytes = -1;
        if (_unavailable) return;
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
            if (GlobalMemoryStatusEx(ref status))
            {
                freeRamBytes = (long)status.AvailPhys;
                freeCommitBytes = RaidBundlePageFile.FreeCommit((long)status.AvailPageFile,
                    (long)status.TotalPageFile - (long)status.TotalPhys, PagingFiles());
                return;
            }
        }
        catch (Exception)
        {
            // Not Windows, or the export is missing.
        }

        _unavailable = true;
    }

    // The registry's page-file lines; null when they cannot be read (then free commit counts as it stands).
    private static string[] PagingFiles()
    {
        if (_pagingFilesRead) return _pagingFiles;
        _pagingFilesRead = true;
        try
        {
            uint size = 0;
            if (RegGetValueW(LocalMachine, MemoryManagementKey, "PagingFiles", RegistryMultiString, IntPtr.Zero, null, ref size) != 0
                || size == 0 || size > 65536) return null;
            var data = new byte[size];
            if (RegGetValueW(LocalMachine, MemoryManagementKey, "PagingFiles", RegistryMultiString, IntPtr.Zero, data, ref size) != 0)
                return null;
            _pagingFiles = Encoding.Unicode.GetString(data, 0, (int)Math.Min(size, (uint)data.Length))
                .Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception)
        {
            _pagingFiles = null;
        }

        return _pagingFiles;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegGetValueW(IntPtr key, string subKey, string value, uint flags, IntPtr type, byte[] data, ref uint size);
}
