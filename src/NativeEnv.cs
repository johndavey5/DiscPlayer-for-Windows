using System.Runtime.InteropServices;

namespace DiscPlayer;

/// <summary>Process-environment helpers shared by the Keys folder and the QTGMC install.</summary>
internal static class NativeEnv
{
    // Native libraries may read variables with the C runtime's getenv(), which keeps its own
    // copy of the environment, so set them in Windows and in both C runtimes.
    public static void Set(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);
        try { _wputenv_s_ucrt(name, value); } catch { }
        try { _wputenv_s_msvcrt(name, value); } catch { }
    }

    public static void PrependToPath(string dir)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Split(';').Contains(dir, StringComparer.OrdinalIgnoreCase))
            Set("PATH", dir + ";" + path);
    }

    [DllImport("ucrtbase.dll", EntryPoint = "_wputenv_s", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    private static extern int _wputenv_s_ucrt(string name, string value);

    [DllImport("msvcrt.dll", EntryPoint = "_wputenv_s", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    private static extern int _wputenv_s_msvcrt(string name, string value);
}
