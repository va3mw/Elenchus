namespace Elenchus.App;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Used by the Start menu's uninstall shortcut and by Windows' list of installed apps.
        if (args.Contains("--uninstall"))
        {
            Installation.Remove(null);
            return;
        }
        Updater.CleanUp(Environment.ProcessPath!);
        Installation.Refresh();
        try { KnownCodes.CreateUserFile(AppContext.BaseDirectory); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // read-only folder
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}
