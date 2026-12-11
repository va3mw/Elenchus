namespace Elenchus.App;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Updater.CleanUp(Environment.ProcessPath!);
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}
