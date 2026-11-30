namespace DiscPlayer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
        }
        catch (DllNotFoundException)
        {
            MessageBox.Show("libmpv-2.dll was not found next to DiscPlayer.exe.\n\n" +
                            "Download the release ZIP again; the playback engine must be included.",
                "DiscPlayer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
