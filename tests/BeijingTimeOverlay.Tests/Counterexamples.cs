using BeijingTimeOverlay;

// Known violations of intended invariants, kept runnable until they are fixed:
//   dotnet run --project tests/BeijingTimeOverlay.Tests -c Release -- --counterexamples
// Exits with 1 while any of them reproduces.
internal static class Counterexamples
{
    public static int Run()
    {
        var found = 0;
        void Report(string name, Func<string?> attempt)
        {
            var result = attempt();
            if (result is not null) found++;
            Console.WriteLine($"{(result is null ? "holds     " : "VIOLATED  ")}{name}{(result is null ? "" : $"\n          {result}")}");
        }

        Report("Startup stays off after the user turns it off, even if the first registration failed", () =>
        {
            var world = new StartupWorld(upgraded: false) { RegistryWritable = false };
            world.Launch();
            world.RegistryWritable = true;
            world.Toggle();
            world.Toggle();
            world.Launch();
            return world.UserTurnedOff && world.Command is not null ? world.Log : null;
        });

        foreach (var (kind, damage) in new (string, Action<string>)[]
                 {
                     ("damaged", path => File.WriteAllText(path, "{")),
                     ("briefly locked", _ => { }),
                 })
        {
            Report($"Startup stays off after the user turns it off, even if settings.json is {kind}", () => WithSettingsFile(path =>
            {
                var world = new StartupWorld(upgraded: false);
                world.Launch();
                world.Toggle();
                SettingsStore.Save(world.Settings, path);
                damage(path);
                using (kind == "damaged" ? null : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    world.Settings = SettingsStore.Load(path);
                }
                world.Launch();
                return world.UserTurnedOff && world.Command is not null ? world.Log : null;
            }));
        }

        Report("Any settings.json that loads can be saved again", () => WithSettingsFile(path =>
        {
            File.WriteAllText(path, "{\"RightOffsetDip\":1e999}");
            var settings = SettingsStore.Load(path);
            try
            {
                SettingsStore.Save(settings, path);
                return null;
            }
            catch (Exception exception)
            {
                return $"RightOffsetDip=1e999 loads as {settings.RightOffsetDip}, saving throws {exception.GetType().Name}";
            }
        }));

        Console.WriteLine($"{found} counterexample(s) reproduced");
        return found == 0 ? 0 : 1;
    }

    private static string? WithSettingsFile(Func<string, string?> attempt)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "counterexample-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            return attempt(path);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }
}
