using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Driver.Sdk;

public static class DriverWireTransport
{
    public const int MaxFrameBytes = 1024 * 1024;

    public static async Task WriteAsync(
        Stream stream,
        DriverWireMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(message);
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, PluginJson.Options);
        if (payload.Length > MaxFrameBytes)
        {
            throw new DriverTransportException(
                $"Frame size {payload.Length} exceeds the {MaxFrameBytes} byte limit.",
                wasDispatched: false);
        }

        await stream.WriteAsync(BitConverter.GetBytes(payload.Length), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<DriverWireMessage> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = await ReadExactAsync(stream, sizeof(int), cancellationToken).ConfigureAwait(false);
        var length = BitConverter.ToInt32(header);
        if (length <= 0 || length > MaxFrameBytes)
        {
            throw new DriverTransportException(
                $"Invalid frame length {length}.",
                wasDispatched: true);
        }

        var payload = await ReadExactAsync(stream, length, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<DriverWireMessage>(payload, PluginJson.Options)
                ?? throw new DriverTransportException("The frame contained no message.", wasDispatched: true);
        }
        catch (JsonException ex)
        {
            throw new DriverTransportException("The frame contained invalid JSON.", wasDispatched: true, innerException: ex);
        }
    }

    private static async Task<byte[]> ReadExactAsync(
        Stream stream,
        int count,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("The transport closed before a complete frame was received.");
            }

            offset += read;
        }

        return buffer;
    }
}
