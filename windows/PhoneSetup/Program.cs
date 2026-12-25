using KeepTomorrow.App;

namespace KeepTomorrow.PhoneSetup;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Strings.ApplySavedLanguage();
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Body);
        Application.Run(new SetupForm());
    }
}
