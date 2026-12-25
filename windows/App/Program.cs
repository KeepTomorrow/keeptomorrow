using KeepTomorrow.Lock;

namespace KeepTomorrow.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var open = new Mutex(false, "KeepTomorrowApp"); // Tells the installer the app is open (AppMutex).
        Strings.ApplySavedLanguage();
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Body);
        Application.Run(new MainForm(new ServiceClient()));
    }
}
