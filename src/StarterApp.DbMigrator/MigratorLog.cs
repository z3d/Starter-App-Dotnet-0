namespace StarterApp.DbMigrator;

// The logger a migration run writes to: the process's, unless the caller gave this flow one of its own.
// Serilog's static logger belongs to the whole process, and any web host stopping in it closes that logger for everybody.
public static class MigratorLog
{
    private static readonly AsyncLocal<ILogger?> Own = new();

    public static ILogger Current => Own.Value ?? Log.Logger;

    public static void WriteTo(ILogger? logger) => Own.Value = logger;
}
