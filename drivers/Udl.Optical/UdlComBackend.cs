using System.Runtime.InteropServices;
using System.Text;
using UDL2_ServerLib;

namespace Udl.Optical.Driver;

public sealed class UdlComBackend : IUdlBackend
{
    private readonly UDL2_Engine _engine;
    private bool _disposed;

    public UdlComBackend(string configFullPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("UDL2 COM requires Windows.");
        }

        if (!File.Exists(configFullPath))
        {
            throw new FileNotFoundException(
                $"UDL config not found: '{configFullPath}'. Place set\\UDLConfig.xml under the process working directory.",
                configFullPath);
        }

        _engine = new UDL2_Engine();
        try
        {
            try
            {
                _engine.SetDebugLogFile(Path.Combine(Environment.CurrentDirectory, "UDLlog.txt"));
            }
            catch
            {
            }

            _engine.LoadConfiguration(configFullPath);
            EnsureOk(_engine, $"LoadConfiguration('{configFullPath}')");
            _engine.OpenEngine();
            EnsureOk(_engine, "OpenEngine");
            Opm = new UDL2_OPM();
            Tls = new UDL2_TLS();
            Osw = new UDL2_OSW();
        }
        catch
        {
            ReleaseCom(_engine);
            throw;
        }
    }

    public UDL2_OPM Opm { get; }
    public UDL2_TLS Tls { get; }
    public UDL2_OSW Osw { get; }
    public bool IsOpen => !_disposed;

    public bool TryGetLastError(out string message) => TryReadLastError(_engine, out message);

    public void OpmGetPower(int channel, out double power)
    {
        Opm.GetPower(channel, out power);
        EnsureOk(_engine, $"Opm.GetPower({channel})");
    }

    public void OpmGetWavelength(int channel, out double wavelengthNm)
    {
        Opm.GetWavelength(channel, out wavelengthNm);
        _ = TryGetLastError(out _);
    }

    public void OpmSetWavelength(int channel, double wavelengthNm)
    {
        Opm.SetWavelength(channel, wavelengthNm);
        EnsureOk(_engine, $"Opm.SetWavelength({channel}, {wavelengthNm})");
    }

    public void TlsSetWavelength(int channel, double wavelengthNm)
    {
        Tls.SetTLSWavelength(channel, wavelengthNm);
        EnsureOk(_engine, $"Tls.SetTLSWavelength({channel}, {wavelengthNm})");
    }

    public void TlsSetOutputEnable(int channel, int enabled)
    {
        Tls.SetTLSOutputEnable(channel, enabled);
        EnsureOk(_engine, $"Tls.SetTLSOutputEnable({channel}, {enabled})");
    }

    public void OswSetSwitchPosition(int deviceIndex, int inputPort, int outputPort)
    {
        Osw.SetSwitchPosition(deviceIndex, inputPort, outputPort);
        EnsureOk(_engine, $"Osw.SetSwitchPosition({deviceIndex}, {inputPort}, {outputPort})");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseCom(Osw);
        ReleaseCom(Tls);
        ReleaseCom(Opm);
        ReleaseCom(_engine);
    }

    private static void EnsureOk(UDL2_Engine engine, string operation)
    {
        if (TryReadLastError(engine, out var message))
        {
            return;
        }

        throw new InvalidOperationException($"UDL {operation} failed: {message}");
    }

    private static bool TryReadLastError(UDL2_Engine engine, out string message)
    {
        try
        {
            var sbMsg = new sbyte[1024];
            engine.GetLastErrorMessage(out sbMsg[0], 1024);
            var bytes = new byte[1024];
            for (var index = 0; index < 1024; index++)
            {
                bytes[index] = (byte)sbMsg[index];
            }

            var result = UdlErrorMessageDecoder.Decode(bytes);
            if (result.Length >= 8 && result.StartsWith("NO ERROR", StringComparison.Ordinal))
            {
                message = string.Empty;
                return true;
            }

            message = result;
            return false;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    private static void ReleaseCom(object? com)
    {
        if (com is not null && OperatingSystem.IsWindows() && Marshal.IsComObject(com))
        {
            Marshal.FinalReleaseComObject(com);
        }
    }
}
