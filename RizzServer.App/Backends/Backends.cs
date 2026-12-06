using RizzServer.Core;
using RizzServer.Core.Api;
using RizzServer.Drivers;
using RizzServer.Server;

namespace RizzServer.App.Backends;

/// <summary>
/// Where the project lives and runs: in this process (<see cref="LocalBackend"/>) or on a headless
/// service reached over REST (<see cref="RemoteBackend"/>). The UI only talks to this interface.
/// </summary>
public interface IGatewayBackend : IDisposable
{
    bool IsRemote { get; }

    /// <summary>"Local project" or the service address, for the status bar and Project page.</summary>
    string Description { get; }

    /// <summary>The project being edited (for a remote service: a local copy, pushed back on Save).</summary>
    GatewayConfig Config { get; }

    bool IsRunning { get; }
    string EndpointUrl { get; }
    IReadOnlyList<ConnectionRuntime> Connections { get; }
    IReadOnlyList<TagRuntime> Tags { get; }

    /// <summary>The connection/tag lists were replaced (start, stop). May fire on any thread.</summary>
    event Action? RuntimeRebuilt;

    /// <summary>The running state changed without the UI asking (a remote service was started elsewhere). May fire on any thread.</summary>
    event Action? StateChanged;

    Task StartAsync();
    Task StopAsync();

    /// <returns>null when saved, otherwise a message to show the user.</returns>
    Task<string?> SaveAsync();

    Task WriteAsync(TagRuntime tag, object value, CancellationToken ct = default);

    // ---- commissioning, outputs, security ----
    Task<IReadOnlyList<DeviceDiagnostics>> GetDiagnosticsAsync();
    Task<IReadOnlyList<DeviceEvent>> GetEventsAsync(string channel, string device);

    /// <summary>Connects to the device on its own and reads its tags. A remote service tests the device as stored there: save first.</summary>
    Task<DeviceTest> TestDeviceAsync(ChannelConfig channel, DeviceConfig device);

    /// <summary>Connects with the settings of a channel that isn't saved yet (New Channel wizard), using a device with the given (or default) settings.</summary>
    Task<DeviceTest> TestChannelAsync(ChannelConfig channel, DeviceConfig? device);

    Task<IReadOnlyList<OutputStatus>> GetOutputStatusAsync();
    Task<IReadOnlyList<Finding>> GetSecurityReportAsync();

    // ---- OPC UA client channels (browsing runs where the channel runs: here, or on the service) ----

    /// <summary>Lists the children of a node on the remote server of an OPC UA client channel, with the channel's current (unsaved) settings.</summary>
    Task<OpcUaBrowseResult> BrowseOpcUaAsync(ChannelConfig channel, string? nodeId);

    /// <summary>
    /// Walks the whole subtree below a node in one call (see <see cref="OpcUaBrowseRequest.Recursive"/>). An older service
    /// answers with the node's children only and <see cref="OpcUaBrowseResult.Recursive"/> false: the caller then walks it itself.
    /// </summary>
    Task<OpcUaBrowseResult> BrowseOpcUaTreeAsync(ChannelConfig channel, string? nodeId, int? maxVariables, CancellationToken ct);

    Task<IReadOnlyList<OpcUaCertificate>> GetOpcUaCertificatesAsync();
    Task TrustOpcUaCertificateAsync(string thumbprint);
    Task RemoveOpcUaCertificateAsync(string thumbprint);
}

/// <summary>The project file on this machine and the in-process runtime.</summary>
public sealed class LocalBackend(GatewayRuntime runtime) : IGatewayBackend
{
    public GatewayRuntime Runtime { get; } = runtime;

    public bool IsRemote => false;
    public string Description => "Local project";
    public GatewayConfig Config => Runtime.Config;
    public bool IsRunning => Runtime.IsRunning;
    public string EndpointUrl => Runtime.EndpointUrl;
    public IReadOnlyList<ConnectionRuntime> Connections => Runtime.Engine.Connections;
    public IReadOnlyList<TagRuntime> Tags => Runtime.Engine.Tags;

    public event Action? RuntimeRebuilt
    {
        add => Runtime.Engine.RuntimeRebuilt += value;
        remove => Runtime.Engine.RuntimeRebuilt -= value;
    }

    public event Action? StateChanged
    {
        add => Runtime.StateChanged += value;
        remove => Runtime.StateChanged -= value;
    }

    public Task StartAsync() => Runtime.StartAsync();
    public Task StopAsync() => Runtime.StopAsync();

    public Task<string?> SaveAsync()
    {
        try
        {
            Runtime.Save();
            return Task.FromResult<string?>(null);
        }
        catch (Exception ex) { return Task.FromResult<string?>(ex.Message); }
    }

    public Task WriteAsync(TagRuntime tag, object value, CancellationToken ct = default) => Runtime.Engine.WriteAsync(tag, value, ct);

    public Task<IReadOnlyList<DeviceDiagnostics>> GetDiagnosticsAsync() => Task.FromResult(Runtime.Engine.GetDiagnostics());
    public Task<IReadOnlyList<DeviceEvent>> GetEventsAsync(string channel, string device) => Task.FromResult(Runtime.Engine.GetEvents(channel, device));

    public async Task<DeviceTest> TestDeviceAsync(ChannelConfig channel, DeviceConfig device) =>
        await Commissioning.TestAsync(Runtime.Engine.Factory, channel, device, TimeSpan.FromSeconds(8));

    public async Task<DeviceTest> TestChannelAsync(ChannelConfig channel, DeviceConfig? device)
    {
        var probe = ConfigStore.Clone(channel);
        probe.Devices.Clear();
        if (string.IsNullOrWhiteSpace(probe.Name)) probe.Name = "Test";
        var d = device is null ? new DeviceConfig() : ConfigStore.Clone(device);
        if (string.IsNullOrWhiteSpace(d.Name)) d.Name = "Test";
        var errors = new List<string>();
        ConfigValidator.ValidateChannel(probe, [], errors);
        if (errors.Count > 0) return new DeviceTest(false, string.Join(Environment.NewLine, errors), 0, []);
        return await Commissioning.TestAsync(Runtime.Engine.Factory, probe, d, TimeSpan.FromSeconds(8));
    }

    public Task<IReadOnlyList<OutputStatus>> GetOutputStatusAsync() => Task.FromResult(Runtime.Outputs.Statuses);
    public Task<IReadOnlyList<Finding>> GetSecurityReportAsync() => Task.FromResult<IReadOnlyList<Finding>>(SecurityReport.Check(Runtime.Config, null));

    public Task<OpcUaBrowseResult> BrowseOpcUaAsync(ChannelConfig channel, string? nodeId) =>
        OpcUaClientSupport.BrowseAsync(OpcUaClientSettings.From(SecretStore.ExpandReferences(channel.Settings)), nodeId, TimeSpan.FromSeconds(20));

    public Task<OpcUaBrowseResult> BrowseOpcUaTreeAsync(ChannelConfig channel, string? nodeId, int? maxVariables, CancellationToken ct) =>
        OpcUaClientSupport.BrowseTreeAsync(OpcUaClientSettings.From(SecretStore.ExpandReferences(channel.Settings)), nodeId, maxVariables,
            TimeSpan.FromSeconds(120), ct);

    public Task<IReadOnlyList<OpcUaCertificate>> GetOpcUaCertificatesAsync() => Task.FromResult(OpcUaClientSupport.ListCertificates());

    public Task TrustOpcUaCertificateAsync(string thumbprint)
    {
        if (!OpcUaClientSupport.Trust(thumbprint)) throw new InvalidOperationException("That certificate is no longer in the rejected list.");
        return Task.CompletedTask;
    }

    public Task RemoveOpcUaCertificateAsync(string thumbprint)
    {
        OpcUaClientSupport.Remove(thumbprint);
        return Task.CompletedTask;
    }

    public void Dispose() { }
}
