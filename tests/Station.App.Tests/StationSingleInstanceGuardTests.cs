namespace Station.App.Tests;

/// <summary>Single-instance guard: duplicate launch rejected until the first instance releases.</summary>
public sealed class StationSingleInstanceGuardTests
{
    [Fact]
    public void Second_acquire_is_rejected_until_released()
    {
        using var first = StationSingleInstanceGuard.TryAcquire();
        Assert.NotNull(first);

        // Same exe + install location: a duplicate launch gets null.
        Assert.Null(StationSingleInstanceGuard.TryAcquire());

        first!.Dispose();

        // Released: the next launch may acquire again.
        using var second = StationSingleInstanceGuard.TryAcquire();
        Assert.NotNull(second);
    }
}
