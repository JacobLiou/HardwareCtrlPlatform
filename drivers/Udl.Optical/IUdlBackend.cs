namespace Udl.Optical.Driver;

public interface IUdlBackend : IDisposable
{
    bool IsOpen { get; }
    bool TryGetLastError(out string message);
    void OpmGetPower(int channel, out double power);
    void OpmGetWavelength(int channel, out double wavelengthNm);
    void OpmSetWavelength(int channel, double wavelengthNm);
    void TlsSetWavelength(int channel, double wavelengthNm);
    void TlsSetOutputEnable(int channel, int enabled);
    void OswSetSwitchPosition(int deviceIndex, int inputPort, int outputPort);
}
