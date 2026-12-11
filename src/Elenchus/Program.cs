namespace Elenchus.App;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Updater.CleanUp(Environment.ProcessPath!);
        try { KnownCodes.CreateUserFile(AppContext.BaseDirectory); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // read-only folder
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}
