using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Station.Observability.Tests;

public sealed class StationFileLoggerProviderTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "station-observability-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Writes_line_with_timestamp_level_and_category()
    {
        using var factory = BuildFactory(settings =>
        {
            settings["Logging:LogLevel:Default"] = "Information";
        });

        factory.CreateLogger("Test.Category").LogInformation("hello {Place}", "world");

        var file = Assert.Single(Directory.GetFiles(_directory, "*.log"));
        Assert.Equal("station-" + DateTime.Now.ToString("yyyyMMdd") + ".log", Path.GetFileName(file));
        var line = ReadAllTextShared(file);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} INF Test\.Category hello world\r?\n$", line);
    }

    [Fact]
    public void Respects_minimum_level_from_logging_config()
    {
        using var factory = BuildFactory(settings =>
        {
            settings["Logging:LogLevel:Default"] = "Warning";
        });

        factory.CreateLogger("Test.Category").LogInformation("dropped");
        factory.CreateLogger("Test.Category").LogWarning("kept");

        var line = ReadAllTextShared(Assert.Single(Directory.GetFiles(_directory, "*.log")));
        Assert.Contains("WRN", line);
        Assert.Contains("kept", line);
        Assert.DoesNotContain("dropped", line);
    }

    [Fact]
    public void Formats_exception_after_message()
    {
        using var factory = BuildFactory(settings =>
        {
            settings["Logging:LogLevel:Default"] = "Information";
        });

        factory.CreateLogger("Test.Category")
            .LogError(new InvalidOperationException("kaboom"), "step {Step} failed", 5);

        var line = ReadAllTextShared(Assert.Single(Directory.GetFiles(_directory, "*.log")));
        Assert.Contains("ERR", line);
        Assert.Contains("step 5 failed", line);
        Assert.Contains("System.InvalidOperationException", line);
        Assert.Contains("kaboom", line);
    }

    [Fact]
    public void Disabled_writes_no_files()
    {
        using var factory = BuildFactory(settings =>
        {
            settings["StationLog:Enabled"] = "false";
            settings["Logging:LogLevel:Default"] = "Information";
        });

        factory.CreateLogger("Test.Category").LogInformation("nowhere");

        Assert.False(Directory.Exists(_directory) && Directory.GetFiles(_directory, "*.log").Length > 0);
    }

    [Fact]
    public void Rolls_over_to_next_day_and_keeps_previous_file()
    {
        var time = new FixedTimeProvider(NoonUtcOn(2026, 1, 9));
        using var provider = new StationFileLoggerProvider(
            Options.Create(new StationLogOptions { LogDirectory = _directory }),
            time);

        var logger = provider.CreateLogger("Cat");
        logger.LogInformation("day one");
        time.UtcNowValue = time.UtcNowValue.AddDays(1);
        logger.LogInformation("day two");

        var dayOne = Path.Combine(_directory, "station-20260109.log");
        var dayTwo = Path.Combine(_directory, "station-20260110.log");
        Assert.True(File.Exists(dayOne));
        Assert.Contains("day one", ReadAllTextShared(dayOne));
        Assert.True(File.Exists(dayTwo));
        Assert.Contains("day two", ReadAllTextShared(dayTwo));
    }

    [Fact]
    public void Retention_sweep_on_rollover_deletes_only_stale_files()
    {
        Directory.CreateDirectory(_directory);
        var stale = Path.Combine(_directory, "station-20200101.log");
        File.WriteAllText(stale, "ancient");
        var recent = Path.Combine(_directory, "station-20260108.log");
        File.WriteAllText(recent, "yesterday");

        var time = new FixedTimeProvider(NoonUtcOn(2026, 1, 9));
        using var provider = new StationFileLoggerProvider(
            Options.Create(new StationLogOptions { LogDirectory = _directory, RetentionDays = 14 }),
            time);
        provider.CreateLogger("Cat").LogInformation("today");

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(Path.Combine(_directory, "station-20260109.log")));
    }

    [Fact]
    public void Concurrent_writes_from_multiple_loggers_are_serialized()
    {
        using var factory = BuildFactory(settings =>
        {
            settings["Logging:LogLevel:Default"] = "Information";
        });

        var loggers = Enumerable.Range(0, 4)
            .Select(i => factory.CreateLogger("Test.Category" + i))
            .ToArray();
        Parallel.For(0, 200, i => loggers[i % loggers.Length].LogInformation("line {Number}", i));

        var file = Assert.Single(Directory.GetFiles(_directory, "*.log"));
        var lines = ReadAllTextShared(file).Split(Environment.NewLine);
        Assert.Equal(200, lines.Count(l => l.Contains("line ")));
    }

    private ILoggerFactory BuildFactory(Action<Dictionary<string, string?>> configure)
    {
        var settings = new Dictionary<string, string?>
        {
            ["StationLog:LogDirectory"] = _directory
        };
        configure(settings);

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddStationFileLogging(configuration));
        return services.BuildServiceProvider().GetRequiredService<ILoggerFactory>();
    }

    /// <summary>Reads a log file while the provider still holds it open (share read + write).</summary>
    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>12:00 in the machine's local zone expressed as UTC — GetLocalNow converts it back to the same wall clock.</summary>
    private static DateTimeOffset NoonUtcOn(int year, int month, int day) =>
        new DateTimeOffset(year, month, day, 12, 0, 0, DateTimeOffset.Now.Offset).ToUniversalTime();

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNowValue { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNowValue;
    }
}
