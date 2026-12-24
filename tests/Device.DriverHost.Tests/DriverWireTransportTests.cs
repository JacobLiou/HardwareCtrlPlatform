using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;

namespace Device.DriverHost.Tests;

public sealed class DriverWireTransportTests
{
    [Fact]
    public async Task Frame_RoundTrip_PreservesUnicodeAndPayload()
    {
        var message = new DriverWireMessage(
            "REQ-中文",
            DriverProtocol.Invoke,
            JsonSerializer.SerializeToElement(new { Text = "功率", Value = -10 }, PluginJson.Options));
        using var stream = new MemoryStream();

        await DriverWireTransport.WriteAsync(stream, message, CancellationToken.None);
        stream.Position = 0;
        var result = await DriverWireTransport.ReadAsync(stream, CancellationToken.None);

        Assert.Equal(message.MessageId, result.MessageId);
        Assert.Equal(message.Kind, result.Kind);
        Assert.Equal("功率", result.Payload!.Value.GetProperty("text").GetString());
        Assert.Equal(-10, result.Payload.Value.GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task Frame_RejectsOversizedLengthPrefix()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(DriverWireTransport.MaxFrameBytes + 1));

        var exception = await Assert.ThrowsAsync<DriverTransportException>(() =>
            DriverWireTransport.ReadAsync(stream, CancellationToken.None));

        Assert.Contains("Invalid frame length", exception.Message);
    }
}
