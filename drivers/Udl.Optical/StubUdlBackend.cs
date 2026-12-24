namespace Udl.Optical.Driver;

public sealed class StubUdlBackend : IUdlBackend
{
    private readonly string? _error = Environment.GetEnvironmentVariable("UDL_STUB_ERROR");
    private double _power = -10;
    private double _wavelengthNm = 1550;
    private bool _outputEnabled;
    private int _inputPort = 1;
    private int _outputPort = 1;

    public bool IsOpen => true;

    public bool TryGetLastError(out string message)
    {
        message = _error ?? string.Empty;
        return _error is null;
    }

    public void OpmGetPower(int channel, out double power) => power = _power;

    public void OpmGetWavelength(int channel, out double wavelengthNm) => wavelengthNm = _wavelengthNm;

    public void OpmSetWavelength(int channel, double wavelengthNm) => _wavelengthNm = wavelengthNm;

    public void TlsSetWavelength(int channel, double wavelengthNm) => _wavelengthNm = wavelengthNm;

    public void TlsSetOutputEnable(int channel, int enabled) => _outputEnabled = enabled != 0;

    public void OswSetSwitchPosition(int deviceIndex, int inputPort, int outputPort)
    {
        _inputPort = inputPort;
        _outputPort = outputPort;
    }

    public void Dispose()
    {
    }
}
