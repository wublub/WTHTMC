namespace WTHTMC;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var configStore = new ConfigStore();
        var config = configStore.Load();
        if (config.SanitizeDeviceRules())
        {
            configStore.Save(config);
        }

        if (!config.HasPassword)
        {
            using var setup = PasswordSetupForm.CreateFirstRun();
            if (setup.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(setup.Password))
            {
                return;
            }

            config.SetPassword(setup.Password);
            configStore.Save(config);
        }

        if (config.StartWithWindows)
        {
            StartupManager.SetEnabled(enabled: true, out _);
        }

        var launchedFromStartup = args.Contains("--startup", StringComparer.OrdinalIgnoreCase);
        Application.Run(new MainForm(configStore, config, launchedFromStartup));
    }
}
