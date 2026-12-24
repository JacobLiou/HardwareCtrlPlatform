namespace Udl.Optical.Driver;

public static class UdlBackendFactory
{
    public static IUdlBackend Create()
    {
        var backend = Environment.GetEnvironmentVariable("UDL_BACKEND") ?? "com";
        return backend.ToLowerInvariant() switch
        {
            "stub" => new StubUdlBackend(),
            "com" => new UdlComBackend(
                Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "set", "UDLConfig.xml"))),
            _ => throw new NotSupportedException($"Unknown UDL_BACKEND '{backend}'. Expected com or stub.")
        };
    }
}
