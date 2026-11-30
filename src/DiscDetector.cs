namespace DiscPlayer;

internal enum DiscKind { None, BluRay, Dvd, Other }

internal sealed record OpticalDrive(string Root, string Label, DiscKind Kind, bool Ready)
{
    public string Display => Kind switch
    {
        DiscKind.BluRay => $"{Root.TrimEnd('\\')}  Blu-ray  – {Label}",
        DiscKind.Dvd => $"{Root.TrimEnd('\\')}  DVD  – {Label}",
        DiscKind.Other => $"{Root.TrimEnd('\\')}  Data disc  – {Label}",
        _ => $"{Root.TrimEnd('\\')}  (no disc)"
    };
    public override string ToString() => Display;
}

/// <summary>
/// Finds every optical drive Windows exposes (internal SATA and external USB drives
/// both report DriveType.CDRom) and classifies the inserted disc.
/// </summary>
internal static class DiscDetector
{
    public static List<OpticalDrive> Scan()
    {
        var result = new List<OpticalDrive>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.CDRom) continue;
            bool ready = false; string label = "";
            try { ready = d.IsReady; if (ready) label = d.VolumeLabel; } catch { ready = false; }
            result.Add(new OpticalDrive(d.Name, string.IsNullOrWhiteSpace(label) ? "Untitled" : label,
                ready ? Classify(d.Name) : DiscKind.None, ready));
        }
        return result;
    }

    public static DiscKind Classify(string root)
    {
        try
        {
            if (Directory.Exists(Path.Combine(root, "BDMV")) ||
                Directory.Exists(Path.Combine(root, "BDAV"))) return DiscKind.BluRay;
            if (Directory.Exists(Path.Combine(root, "VIDEO_TS"))) return DiscKind.Dvd;
            return DiscKind.Other;
        }
        catch { return DiscKind.Other; }
    }

    /// <summary>Look for the BDMV / VIDEO_TS directory names in the image's file-system area.</summary>
    private static DiscKind ClassifyIso(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[8 * 1024 * 1024];
            int n = fs.Read(buf, 0, buf.Length);
            var span = buf.AsSpan(0, n);
            if (span.IndexOf("BDMV"u8) >= 0) return DiscKind.BluRay;
            if (span.IndexOf("VIDEO_TS"u8) >= 0) return DiscKind.Dvd;
            return fs.Length > 9_000_000_000L ? DiscKind.BluRay : DiscKind.Dvd;
        }
        catch { return DiscKind.Dvd; }
    }

    /// <summary>Classify a folder or .iso the user opened manually.</summary>
    public static DiscKind ClassifyPath(string path)
    {
        if (File.Exists(path))
        {
            if (!path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return DiscKind.Other;
            return ClassifyIso(path);
        }
        if (Directory.Exists(path))
        {
            string dir = path;
            string name = Path.GetFileName(path.TrimEnd('\\', '/'));
            if (name.Equals("BDMV", StringComparison.OrdinalIgnoreCase)) return DiscKind.BluRay;
            if (name.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase)) return DiscKind.Dvd;
            return Classify(dir);
        }
        return DiscKind.None;
    }
}
