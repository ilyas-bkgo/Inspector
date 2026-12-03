namespace Inspector;

internal static class Program
{
    // WinForms and the Windows clipboard expect the UI thread to use STA.
    [STAThread]
    private static void Main()
    {
        // Apply the app settings, then run the window until the user closes it.
        ApplicationConfiguration.Initialize();
        Application.Run(new InspectorWindow());
    }
}
