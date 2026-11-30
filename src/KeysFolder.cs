using System.Runtime.InteropServices;

namespace DiscPlayer;

/// <summary>
/// Manages the user's "Keys" folder for Blu-ray decryption files.
///
/// DiscPlayer ships with NO decryption keys or decryption libraries. The user places their
/// own files here:
///   libaacs.dll   - AACS library (64-bit)              required for AACS-encrypted Blu-rays
///   KEYDB.cfg     - AACS key database                  required for AACS-encrypted Blu-rays
///   libbdplus.dll - BD+ library (64-bit)                optional, only for BD+ discs
///   bdplus\       - BD+ vm/conversion-table folder      optional, only for BD+ discs
///
/// libbluray (inside libmpv) loads libaacs/libbdplus at run time, and libaacs reads
/// KEYDB.cfg from %APPDATA%\aacs\. This class points libbluray at the folder and copies
/// the key files to where libaacs/libbdplus look for them.
/// </summary>
internal static class KeysFolder
{
    public const string AacsLib = "libaacs.dll";
    public const string KeyDb = "KEYDB.cfg";
    public const string BdplusLib = "libbdplus.dll";
    public const string BdplusDir = "bdplus";

    public static string Path { get; private set; } = "";

    public sealed record Status(bool HasAacsLib, bool HasKeyDb, long KeyDbEntries, DateTime? KeyDbDate,
                                bool HasBdplusLib, bool HasBdplusData)
    {
        public bool AacsReady => HasAacsLib && HasKeyDb;
        public bool IsEmpty => !HasAacsLib && !HasKeyDb && !HasBdplusLib && !HasBdplusData;
    }

    /// <summary>Create the folder (next to DiscPlayer.exe if writable, otherwise in AppData)
    /// and wire it up. Must run before libmpv is created.</summary>
    public static void Initialize()
    {
        Path = ChooseFolder();
        try
        {
            Directory.CreateDirectory(Path);
            string readme = System.IO.Path.Combine(Path, "README - put your key files here.txt");
            if (!File.Exists(readme)) File.WriteAllText(readme, ReadmeText);
        }
        catch { }

        // Let Windows find libaacs.dll / libbdplus.dll in the Keys folder.
        SetDllDirectory(Path);
        PrependToPath(Path);
        SetEnv("LIBAACS_PATH", System.IO.Path.Combine(Path, AacsLib));
        SetEnv("LIBBDPLUS_PATH", System.IO.Path.Combine(Path, BdplusLib));
        SyncKeyFiles();
    }

    private static string ChooseFolder()
    {
        string exeDir = AppContext.BaseDirectory;
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe != "") exeDir = System.IO.Path.GetDirectoryName(exe) ?? exeDir;
        }
        catch { }

        string beside = System.IO.Path.Combine(exeDir, "Keys");
        if (IsWritable(beside)) return beside;
        return System.IO.Path.Combine(Settings.Folder, "Keys");
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = System.IO.Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    public static Status Check()
    {
        string keydb = System.IO.Path.Combine(Path, KeyDb);
        bool hasDb = File.Exists(keydb) && new FileInfo(keydb).Length > 0;
        long entries = 0; DateTime? date = null;
        if (hasDb)
        {
            try
            {
                date = File.GetLastWriteTime(keydb);
                // Each disc entry in KEYDB.cfg starts with its disc ID: "0x<40 hex digits>"
                foreach (var line in File.ReadLines(keydb))
                    if (line.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) entries++;
            }
            catch { }
        }
        string bdDir = System.IO.Path.Combine(Path, BdplusDir);
        return new Status(
            File.Exists(System.IO.Path.Combine(Path, AacsLib)),
            hasDb, entries, date,
            File.Exists(System.IO.Path.Combine(Path, BdplusLib)),
            Directory.Exists(bdDir) && Directory.EnumerateFileSystemEntries(bdDir).Any());
    }

    /// <summary>Copy KEYDB.cfg and bdplus data to %APPDATA%\aacs and %APPDATA%\bdplus,
    /// where libaacs/libbdplus read them. Only copies when the Keys folder copy is newer.</summary>
    public static void SyncKeyFiles()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        try
        {
            string src = System.IO.Path.Combine(Path, KeyDb);
            if (File.Exists(src))
            {
                string dstDir = System.IO.Path.Combine(appData, "aacs");
                Directory.CreateDirectory(dstDir);
                CopyIfNewer(src, System.IO.Path.Combine(dstDir, KeyDb));
            }
        }
        catch { }
        try
        {
            string srcDir = System.IO.Path.Combine(Path, BdplusDir);
            if (Directory.Exists(srcDir))
            {
                string dstDir = System.IO.Path.Combine(appData, "bdplus");
                foreach (var f in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
                {
                    string rel = System.IO.Path.GetRelativePath(srcDir, f);
                    string dst = System.IO.Path.Combine(dstDir, rel);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dst)!);
                    CopyIfNewer(f, dst);
                }
            }
        }
        catch { }
    }

    private static void CopyIfNewer(string src, string dst)
    {
        var s = new FileInfo(src);
        var d = new FileInfo(dst);
        if (!d.Exists || s.LastWriteTimeUtc > d.LastWriteTimeUtc || s.Length != d.Length)
            File.Copy(src, dst, true);
    }

    // ---- environment plumbing ----
    // libbluray reads LIBAACS_PATH with the C runtime's getenv(), which keeps its own copy of
    // the environment, so set it in Windows and in both C runtimes a MinGW build may use.
    private static void SetEnv(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);
        try { _wputenv_s_ucrt(name, value); } catch { }
        try { _wputenv_s_msvcrt(name, value); } catch { }
    }

    private static void PrependToPath(string dir)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Split(';').Contains(dir, StringComparer.OrdinalIgnoreCase))
            SetEnv("PATH", dir + ";" + path);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport("ucrtbase.dll", EntryPoint = "_wputenv_s", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    private static extern int _wputenv_s_ucrt(string name, string value);

    [DllImport("msvcrt.dll", EntryPoint = "_wputenv_s", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    private static extern int _wputenv_s_msvcrt(string name, string value);

    private const string ReadmeText =
@"DiscPlayer - Keys folder
========================

DiscPlayer does not include any decryption keys or decryption libraries.
Put your own files in THIS folder and DiscPlayer will find them automatically:

  libaacs.dll     64-bit AACS library          (needed for AACS-encrypted Blu-rays)
  KEYDB.cfg       AACS key database            (needed for AACS-encrypted Blu-rays)
  libbdplus.dll   64-bit BD+ library           (optional, only for BD+ protected discs)
  bdplus\         BD+ vm / conversion tables   (optional, only for BD+ protected discs)

DVDs, unencrypted Blu-rays, ISO images and BDMV folders play without anything here.

After adding or updating files, press the Keys button in DiscPlayer and choose
'Check again' (or just restart DiscPlayer). Only use keys you are legally allowed
to use where you live.
";
}
