using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace JdkManager;

/// <summary>
/// 跨位数获取进程映像路径。
/// 说明：Process.MainModule.FileName 在 64 位进程访问 32 位进程时会抛 Win32Exception
/// （典型场景：nginx 官方 Windows 版是 32 位，而本工具是 win-x64），导致进程检测永远失败。
/// QueryFullProcessImageName（Vista+）配合 PROCESS_QUERY_LIMITED_INFORMATION 可跨位数读取，规避该问题。
/// </summary>
public static class ProcessPathHelper
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int QueryFullProcessImageName(
        IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static string? GetPath(Process process)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            var ok = QueryFullProcessImageName(handle, 0, sb, ref size);
            return ok != 0 ? sb.ToString() : null;
        }
        catch { return null; }
        finally { CloseHandle(handle); }
    }

    public static string? GetPathById(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return GetPath(p); }
        catch { return null; }
    }
}
