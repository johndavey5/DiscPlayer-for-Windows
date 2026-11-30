using System.Runtime.InteropServices;
using System.Text;

namespace DiscPlayer;

/// <summary>Minimal P/Invoke wrapper around libmpv-2.dll.</summary>
internal sealed class Mpv : IDisposable
{
    private const string Lib = "libmpv-2.dll";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_create();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_set_option_string(IntPtr ctx, byte[] name, byte[] value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_set_property_string(IntPtr ctx, byte[] name, byte[] value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_get_property_string(IntPtr ctx, byte[] name);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_command(IntPtr ctx, IntPtr[] args);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_free(IntPtr data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_error_string(int error);

    public const int EventNone = 0, EventShutdown = 1, EventStartFile = 6, EventEndFile = 7, EventFileLoaded = 8, EventClientMessage = 16;
    public const int EndReasonError = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct MpvEvent { public int EventId; public int Error; public ulong ReplyUserdata; public IntPtr Data; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MpvEventEndFile { public int Reason; public int Error; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MpvEventClientMessage { public int NumArgs; public IntPtr Args; }

    private IntPtr _ctx;

    public Mpv(IntPtr hostWindow)
    {
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");

        SetOption("wid", hostWindow.ToInt64().ToString());
        SetOption("vo", "gpu-next");
        SetOption("gpu-api", "auto");
        // Copy-back hardware decoding: fast, but frames still pass through the
        // software deinterlace filter chain so field order is handled correctly.
        SetOption("hwdec", "auto-copy");
        SetOption("keep-open", "yes");
        SetOption("idle", "yes");
        SetOption("input-default-bindings", "no");
        SetOption("input-vo-keyboard", "no");
        SetOption("osc", "no");
        SetOption("osd-level", "1");
        SetOption("video-sync", "display-resample"); // smooth 50/60 fps bob output
        SetOption("interpolation", "no");
        SetOption("cache", "yes");
        SetOption("demuxer-max-bytes", "150MiB");
        SetOption("alang", "eng,en");
        SetOption("sub-auto", "fuzzy");          // load "film.en.srt" etc. next to a video file automatically
        SetOption("audio-file-auto", "fuzzy");
        SetOption("hr-seek", "yes");             // exact seeking in MP4/MKV files
        SetOption("slang", "eng,en");
        SetOption("terminal", "no");
        int r = mpv_initialize(_ctx);
        if (r < 0) throw new InvalidOperationException("mpv_initialize failed: " + ErrorString(r));
    }

    private static byte[] U8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    public static string ErrorString(int code) => Marshal.PtrToStringUTF8(mpv_error_string(code)) ?? code.ToString();

    public int SetOption(string name, string value) => mpv_set_option_string(_ctx, U8(name), U8(value));

    public int SetProperty(string name, string value) => _ctx == IntPtr.Zero ? -1 : mpv_set_property_string(_ctx, U8(name), U8(value));

    public string? GetProperty(string name)
    {
        if (_ctx == IntPtr.Zero) return null;
        IntPtr p = mpv_get_property_string(_ctx, U8(name));
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(p); } finally { mpv_free(p); }
    }

    public double? GetDouble(string name) =>
        double.TryParse(GetProperty(name), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    public int Command(params string[] args)
    {
        if (_ctx == IntPtr.Zero) return -1;
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                byte[] b = U8(args[i]);
                ptrs[i] = Marshal.AllocHGlobal(b.Length);
                Marshal.Copy(b, 0, ptrs[i], b.Length);
            }
            return mpv_command(_ctx, ptrs);
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    /// <summary>Drains pending events without blocking. Returns event id, end-file error/reason and client-message text.</summary>
    public List<(int id, int endError, int endReason, string? message)> PollEvents()
    {
        var list = new List<(int, int, int, string?)>();
        if (_ctx == IntPtr.Zero) return list;
        for (int guard = 0; guard < 200; guard++)
        {
            IntPtr ep = mpv_wait_event(_ctx, 0);
            var ev = Marshal.PtrToStructure<MpvEvent>(ep);
            if (ev.EventId == EventNone) break;
            int err = 0, reason = 0; string? msg = null;
            if (ev.EventId == EventEndFile && ev.Data != IntPtr.Zero)
            {
                var ef = Marshal.PtrToStructure<MpvEventEndFile>(ev.Data);
                reason = ef.Reason; err = ef.Error;
            }
            if (ev.EventId == EventClientMessage && ev.Data != IntPtr.Zero)
            {
                var cm = Marshal.PtrToStructure<MpvEventClientMessage>(ev.Data);
                if (cm.NumArgs > 0 && cm.Args != IntPtr.Zero)
                    msg = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(cm.Args));
            }
            list.Add((ev.EventId, err, reason, msg));
        }
        return list;
    }

    public void Dispose()
    {
        if (_ctx != IntPtr.Zero) { mpv_terminate_destroy(_ctx); _ctx = IntPtr.Zero; }
    }
}
