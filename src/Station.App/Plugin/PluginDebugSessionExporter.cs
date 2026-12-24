using System.IO;
using System.Text.Json;
using Device.Integration.Plugin;
using Device.Plugin.Contracts;
using Station.App.ViewModels;

namespace Station.App.Plugin;

public static class PluginDebugSessionExporter
{
    public static async Task<string> ExportAsync(
        PluginRuntimeHost host,
        IEnumerable<PluginExecutionItem> history,
        IEnumerable<string> eventLog,
        IEnumerable<PluginPropertyItem> properties,
        IEnumerable<string> alarmLog,
        string? outputDirectory = null)
    {
        var instance = host.Instance ?? throw new InvalidOperationException("Plugin runtime host must be started before export.");
        var manifest = instance.Package.Contract.Manifest;
        var payload = new
        {
            exportedAtUtc = DateTimeOffset.UtcNow,
            driver = new
            {
                manifest.DriverId,
                manifest.DriverVersion,
                manifest.DisplayName,
                instance.Definition.InstanceId,
                instance.Definition.ResourceKey,
                manifest.ContractVersion
            },
            host = new
            {
                host.ProcessId,
                host.LastHeartbeatUtc,
                LastHeartbeatError = Sanitize(host, host.LastHeartbeatError)
            },
            connection = new
            {
                Parameters = instance.Package.Contract.Capabilities.Connection.Parameters
                    .Select(parameter => parameter.Name)
                    .ToArray(),
                ValuesIncluded = false
            },
            history = history.Select(item => new
            {
                item.Timestamp,
                item.Operation,
                item.Status,
                item.Completion,
                item.DurationMs,
                Output = Sanitize(host, item.Output),
                Error = Sanitize(host, item.Error)
            }).ToArray(),
            properties = properties.Select(property => new
            {
                property.Descriptor.Id,
                Value = Sanitize(host, property.ValueText),
                property.UnitText,
                Quality = property.QualityText,
                Samples = property.Samples.ToArray()
            }).ToArray(),
            events = eventLog.Select(message => Sanitize(host, message)).ToArray(),
            alarms = alarmLog.Select(message => Sanitize(host, message)).ToArray(),
            audit = host.Auditor.GetRecent().Select(entry => new
            {
                entry.TimestampUtc,
                entry.RequestId,
                entry.DeviceInstanceId,
                entry.ActionId,
                entry.DriverId,
                entry.DriverVersion,
                entry.Status,
                entry.Completion,
                entry.ErrorCode,
                Message = Sanitize(host, entry.Message),
                entry.DurationMs
            }).ToArray(),
            secretsIncluded = false
        };
        var directory = outputDirectory ?? Path.Combine(Environment.CurrentDirectory, "diagnostics");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"plugin-debug-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(payload, PluginJson.Options));
        return path;
    }

    private static string Sanitize(PluginRuntimeHost host, string? value) =>
        GenericTagBridge.SanitizeMessage(host.Instance!, value);
}
