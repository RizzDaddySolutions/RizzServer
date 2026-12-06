namespace RizzServer.Core.Api;

/// <summary>One setting of a driver as a service describes it (<c>GET /api/v1/drivers</c>).</summary>
public sealed record DriverSettingBody(string Key, string? DefaultValue, string[]? Options = null);

/// <summary>A driver as a service describes it: which channel and device settings that service accepts.</summary>
public sealed record DriverCatalogBody(string Type, string? PluginId, List<DriverSettingBody> ChannelSettings, List<DriverSettingBody> DeviceSettings);

/// <summary>
/// Lets a newer desktop app save to an older service. Newer apps know settings an older service has never heard of
/// (for example an OPC UA channel's <c>SecurityPolicy</c>), and the service refuses a project with an unknown setting.
/// A setting the service does not know and that still has this app's default value changes nothing, so it is left out
/// of what is sent. One with another value would be lost on that service, so it is reported instead of dropped silently.
/// </summary>
public static class ServiceCompatibility
{
    /// <summary>A setting that the service does not support and that the user changed from its default.</summary>
    public sealed record Unsupported(string Where, string Key, string Value)
    {
        public override string ToString() => $"{Where}: {Key} = {Value}";
    }

    /// <summary>
    /// Also reports a known setting whose value is not one of the choices the service offers.
    /// Removes, in place, the settings of <paramref name="project"/> that <paramref name="service"/> does not accept and
    /// that hold this app's default (or an empty value). Returns the ones left in because they hold another value.
    /// Drivers the service does not have at all are left alone: the service's own validation explains those.
    /// </summary>
    public static List<Unsupported> Adapt(ProjectBody project, IReadOnlyList<DriverCatalogBody> service, out int removed)
    {
        removed = 0;
        var unsupported = new List<Unsupported>();
        foreach (var channel in project.Channels)
        {
            if (Lookup(service, channel.DriverType, channel.PluginId) is not { } remote) continue;
            var local = DriverCatalog.Find(channel.DriverType, channel.PluginId);
            removed += Strip(channel.Settings, remote.ChannelSettings, local?.ChannelSettings, $"Channel '{channel.Name}'", unsupported);
            foreach (var device in channel.Devices)
                removed += Strip(device.Settings, remote.DeviceSettings, local?.DeviceSettings, $"Device '{channel.Name}.{device.Name}'", unsupported);
        }
        foreach (var template in project.Templates ?? [])
        {
            if (Lookup(service, template.DriverType, template.PluginId) is not { } remote) continue;
            var local = DriverCatalog.Find(template.DriverType, template.PluginId);
            removed += Strip(template.Settings, [.. remote.ChannelSettings, .. remote.DeviceSettings], local?.Settings,
                $"Template '{template.Name}'", unsupported);
        }
        return unsupported;
    }

    private static DriverCatalogBody? Lookup(IReadOnlyList<DriverCatalogBody> service, DriverType type, string? pluginId) =>
        service.FirstOrDefault(d => string.Equals(d.Type, type.ToString(), StringComparison.OrdinalIgnoreCase)
            && (type != DriverType.Plugin || string.Equals(d.PluginId, pluginId, StringComparison.OrdinalIgnoreCase)));

    private static int Strip(Dictionary<string, string> settings, IEnumerable<DriverSettingBody> accepted,
        IEnumerable<SettingDescriptor>? localDefs, string where, List<Unsupported> unsupported)
    {
        var known = new Dictionary<string, DriverSettingBody>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in accepted) known[a.Key] = a;
        var defaults = (localDefs ?? []).ToDictionary(d => d.Key, d => d.Default, StringComparer.OrdinalIgnoreCase);
        var removed = 0;
        foreach (var (key, value) in settings.ToList())
        {
            if (known.TryGetValue(key, out var remote))
            {
                // Known setting, but a choice the older service doesn't offer yet (e.g. a new security mode).
                if (remote.Options is { Length: > 0 } options && value.Length > 0 && !options.Contains(value, StringComparer.OrdinalIgnoreCase))
                    unsupported.Add(new Unsupported(where, key, value));
                continue;
            }
            var isDefault = string.IsNullOrEmpty(value)
                || (defaults.TryGetValue(key, out var d) && string.Equals(d, value, StringComparison.OrdinalIgnoreCase));
            if (isDefault)
            {
                settings.Remove(key);
                removed++;
            }
            else if (defaults.ContainsKey(key))
            {
                unsupported.Add(new Unsupported(where, key, value));
            }
            // A key this app does not know either is not ours to judge: the service's validation reports it.
        }
        return removed;
    }
}
