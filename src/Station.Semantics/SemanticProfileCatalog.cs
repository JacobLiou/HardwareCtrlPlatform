using Device.Plugin.Contracts;

namespace Station.Semantics;

public static class SemanticProfileCatalog
{
    public const string PowerMeterProfileId = "optical.power-meter";
    public const string LaserSourceProfileId = "optical.laser-source";
    public const string ProfileVersion = "0.1";

    public static SemanticProfileRegistry CreateDefault(
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        var power = Required(resolveDriver, "simulator.power-meter", "1.0.0");
        var native = Required(resolveDriver, "native.inline-power-meter", "1.0.0");
        var laser = Required(resolveDriver, "simulator.laser-source", "1.0.0");
        var registry = new SemanticProfileRegistry();
        var powerProfile = CreatePowerProfile(power);
        registry.Register(powerProfile);
        registry.RegisterDriver(IdentityMapping(power, powerProfile));
        registry.RegisterDriver(IdentityMapping(native, powerProfile));
        var laserProfile = CreateLaserProfile(laser);
        registry.Register(laserProfile);
        registry.RegisterDriver(IdentityMapping(laser, laserProfile));
        return registry;
    }

    private static SemanticProfileDefinition CreatePowerProfile(DriverCapabilityDocument contract) => new(
        PowerMeterProfileId,
        ProfileVersion,
        "Optical Power Meter v0.1",
        contract.DriverId,
        contract.DriverVersion,
        contract.Actions.Where(action => action.Id is "power.read" or "wavelength.set")
            .Select(action => new SemanticActionDefinition(
                action.Id,
                action.Input,
                action.Output,
                action.SideEffect,
                action.RetrySafety,
                action.Description))
            .ToArray(),
        contract.Properties.Where(property => property.Id is "power.reading" or "wavelength.setting")
            .Select(property => new SemanticPropertyDefinition(
                property.Id,
                property.Value,
                property.Access,
                property.Description))
            .ToArray(),
        contract.Events.Where(eventDescriptor => eventDescriptor.Id == "health.changed")
            .Select(eventDescriptor => new SemanticEventDefinition(
                eventDescriptor.Id,
                eventDescriptor.Payload,
                eventDescriptor.Description))
            .ToArray(),
        StandardErrors(),
        "Derived from the confirmed simulator and native inline power-meter contracts; not an industry-wide profile.");

    private static SemanticProfileDefinition CreateLaserProfile(DriverCapabilityDocument contract) => new(
        LaserSourceProfileId,
        ProfileVersion,
        "Optical Laser Source v0.1",
        contract.DriverId,
        contract.DriverVersion,
        contract.Actions.Where(action => action.Id is "state.read" or "wavelength.set" or "output.set")
            .Select(action => new SemanticActionDefinition(
                action.Id,
                action.Input,
                action.Output,
                action.SideEffect,
                action.RetrySafety,
                action.Description))
            .ToArray(),
        contract.Properties.Where(property => property.Id is "wavelength.current" or "output.current")
            .Select(property => new SemanticPropertyDefinition(
                property.Id,
                property.Value,
                property.Access,
                property.Description))
            .ToArray(),
        contract.Events.Where(eventDescriptor => eventDescriptor.Id == "health.changed")
            .Select(eventDescriptor => new SemanticEventDefinition(
                eventDescriptor.Id,
                eventDescriptor.Payload,
                eventDescriptor.Description))
            .ToArray(),
        StandardErrors(),
        "Derived from the confirmed simulator laser-source contract. A second independent implementation is not yet verified.");

    private static SemanticDriverMapping IdentityMapping(
        DriverCapabilityDocument contract,
        SemanticProfileDefinition profile) => new(
        contract.DriverId,
        contract.DriverVersion,
        profile.ProfileId,
        profile.Version,
        profile.Actions.ToDictionary(action => action.SemanticId, action => action.SemanticId, StringComparer.OrdinalIgnoreCase),
        profile.Properties.ToDictionary(property => property.SemanticId, property => property.SemanticId, StringComparer.OrdinalIgnoreCase),
        profile.Events.ToDictionary(eventDescriptor => eventDescriptor.SemanticId, eventDescriptor => eventDescriptor.SemanticId, StringComparer.OrdinalIgnoreCase),
        profile.Errors.ToDictionary(error => error.Code, error => Enum.Parse<InvocationErrorCode>(error.Code), StringComparer.OrdinalIgnoreCase),
        PrivateActions: []);

    private static IReadOnlyList<SemanticErrorMapping> StandardErrors() =>
    [
        new("Offline", "Device is offline and cannot accept the invocation.", true, false),
        new("InvalidArgument", "The input does not satisfy the Action or Property schema.", false, false),
        new("InvalidOutput", "The driver returned an output that violates its contract.", false, false),
        new("DriverError", "The driver rejected the operation.", false, false),
        new("CommunicationError", "Transport or host communication failed.", false, true),
        new("Timeout", "The platform stopped waiting; completion may be unknown.", false, true),
        new("Cancelled", "The invocation was cancelled.", false, false)
    ];

    private static DriverCapabilityDocument Required(
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string driverId,
        string version) =>
        resolveDriver(driverId, version) ?? throw new InvalidOperationException(
            $"Required semantic reference driver '{driverId}@{version}' was not found.");
}
