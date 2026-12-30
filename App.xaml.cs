using System.Windows;

namespace Rush;

public partial class App : Application
{
    private static Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // After an update the old launcher needs a moment to close.
        var wait = e.Args.Contains(Updater.StartedByUpdate) ? TimeSpan.FromSeconds(20) : TimeSpan.Zero;
        if (!IsOnlyOne(wait))
        {
            MessageBox.Show("Rush is already open.", "Rush");
            Environment.Exit(0);
        }

        Updater.CleanUp();
        base.OnStartup(e);
        new MainWindow().Show();
    }

    private static bool IsOnlyOne(TimeSpan wait)
    {
        _instance = new Mutex(false, "RushLauncher");
        try
        {
            return _instance.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // the other one is gone
        }
    }
}
