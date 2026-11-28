using System.IO;
using System.Runtime.InteropServices;

namespace JdkManager;

public static class EnvConfig
{
    public static string GetJavaHome()
    {
        return Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.User)
               ?? Environment.GetEnvironmentVariable("JAVA_HOME")
               ?? "(未设置)";
    }

    public static bool IsPathConfigured()
    {
        var path = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        return path.Split(';', StringSplitOptions.RemoveEmptyEntries)
                   .Any(p => p.Trim().Equals("%JAVA_HOME%\\bin", StringComparison.OrdinalIgnoreCase));
    }

    public static void Apply(string jdkPath, IEnumerable<string> knownJdkPaths)
    {
        jdkPath = jdkPath.TrimEnd('\\', '/');
        var jdkBin = Path.Combine(jdkPath, "bin");

        // 1) JAVA_HOME (current user, persistent)
        Environment.SetEnvironmentVariable("JAVA_HOME", jdkPath, EnvironmentVariableTarget.User);
        Environment.SetEnvironmentVariable("JAVA_HOME", jdkPath, EnvironmentVariableTarget.Process);

        // 2) PATH: remove old JDK entries, put %JAVA_HOME%\bin first (persistent)
        var bins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "%JAVA_HOME%\\bin" };
        foreach (var p in knownJdkPaths)
            bins.Add(Path.Combine(p.TrimEnd('\\', '/'), "bin"));

        var userPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        var entries = userPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                              .Where(e => !bins.Contains(e.Trim())).ToList();
        entries.Insert(0, "%JAVA_HOME%\\bin");
        var newUserPath = string.Join(";", entries);
        Environment.SetEnvironmentVariable("Path", newUserPath, EnvironmentVariableTarget.User);

        // 3) current process PATH so newly launched children use it immediately
        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                  .Where(e => !bins.Contains(e.Trim())).ToList();
        procEntries.Insert(0, jdkBin);
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);

        // 4) notify other applications
        BroadcastEnvironmentChange();
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam,
        string lParam, uint flags, uint timeout, out UIntPtr result);

    private static void BroadcastEnvironmentChange()
    {
        try
        {
            UIntPtr result;
            SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero,
                "Environment", 0x0002, 3000, out result);
        }
        catch { /* non-critical */ }
    }
}
