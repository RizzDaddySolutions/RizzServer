using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RizzServer.Core;
using RizzServer.Core.Api;

namespace RizzServer.App.ViewModels;

/// <summary>One node of the remote server's address space; children load when it is expanded.</summary>
public sealed partial class OpcUaBrowseItem : ObservableObject
{
    private readonly OpcUaBrowserViewModel _owner;
    private bool _loaded;

    /// <summary>The "Loading…" row shown under a node until its children arrive.</summary>
    private OpcUaBrowseItem(OpcUaBrowserViewModel owner, string text)
    {
        _owner = owner;
        Node = new OpcUaNode("", text, text, "Placeholder", false, null, null, false, null);
        _loaded = true;
    }

    public OpcUaBrowseItem(OpcUaBrowserViewModel owner, OpcUaNode node)
    {
        _owner = owner;
        Node = node;
        if (node.HasChildren) Children.Add(new OpcUaBrowseItem(owner, "Loading…"));
        else _loaded = true;
    }

    public OpcUaNode Node { get; }
    public ObservableCollection<OpcUaBrowseItem> Children { get; } = new();

    public string DisplayName => Node.DisplayName;
    public bool IsVariable => Node.NodeClass == "Variable";
    public bool IsPlaceholder => Node.NodeClass == "Placeholder";
    public string Icon => Node.NodeClass switch { "Variable" => "◆", "Method" => "ƒ", "Placeholder" => "", _ => "▣" };

    /// <summary>Data type and access, e.g. "Double, read/write".</summary>
    public string Detail => IsVariable
        ? $"{Node.ServerDataType ?? "?"}{(Node.Writable ? ", read/write" : "")}"
        : "";

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isChecked;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded) _ = LoadAsync();
    }

    partial void OnIsCheckedChanged(bool value) => _owner.OnCheckedChanged();

    /// <summary>Loads the children once (no-op afterwards).</summary>
    public async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        var result = await _owner.BrowseAsync(Node.NodeId);
        Children.Clear();
        if (result is null) { _loaded = false; Children.Add(new OpcUaBrowseItem(_owner, "Loading…")); return; }
        foreach (var n in result.Nodes) Children.Add(new OpcUaBrowseItem(_owner, n));
        if (result.Nodes.Count == 0) Children.Add(new OpcUaBrowseItem(_owner, result.Connected ? "(empty)" : "(could not browse)"));
    }
}

/// <summary>Browse Server: pick variables on the remote OPC UA server and add them as tags of a device.</summary>
public sealed partial class OpcUaBrowserViewModel : ObservableObject
{
    private readonly ChannelConfig _channel;
    private readonly DeviceConfig _device;

    public OpcUaBrowserViewModel(ChannelConfig channel, DeviceConfig device)
    {
        _channel = channel;
        _device = device;
    }

    public AppState App => AppState.Instance;
    public string Title => $"Browse Server — {_channel.Name}.{_device.Name}";
    public string Endpoint => _channel.Settings.TryGetValue("EndpointUrl", out var url) ? url : "";
    public ObservableCollection<OpcUaBrowseItem> Roots { get; } = new();

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private OpcUaCertificate? _untrusted;
    [ObservableProperty] private int _checkedCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckAllInFolderCommand))]
    private OpcUaBrowseItem? _selected;

    public bool HasUntrusted => Untrusted is not null;
    public string UntrustedText => Untrusted is { } c
        ? $"The server's certificate is not trusted yet.\n{c.Subject}\nIssued by {c.Issuer}\nValid {c.NotBefore:yyyy-MM-dd} to {c.NotAfter:yyyy-MM-dd} · thumbprint {c.Thumbprint}"
        : "";

    partial void OnUntrustedChanged(OpcUaCertificate? value)
    {
        OnPropertyChanged(nameof(HasUntrusted));
        OnPropertyChanged(nameof(UntrustedText));
    }

    /// <summary>Set by the window: closes it.</summary>
    public Action? Close { get; set; }

    /// <summary>Number of tags added by the last Add, for the caller.</summary>
    public int Added { get; private set; }

    public async Task StartAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Roots.Clear();
        var result = await BrowseAsync(null);
        if (result is null) return;
        foreach (var n in result.Nodes) Roots.Add(new OpcUaBrowseItem(this, n));
    }

    /// <summary>Browses one node; shows the outcome in the status line. Null when the server could not be browsed.</summary>
    public async Task<OpcUaBrowseResult?> BrowseAsync(string? nodeId)
    {
        IsBusy = true;
        Status = nodeId is null ? $"Connecting to {Endpoint}…" : "Browsing…";
        try
        {
            var result = await App.Backend.BrowseOpcUaAsync(_channel, nodeId);
            Untrusted = result.UntrustedCertificate;
            Status = result.Connected ? $"Connected to {Endpoint}." : "✘ " + result.Message;
            return result.Connected ? result : null;
        }
        catch (Exception ex)
        {
            Status = "✘ " + (ex is ServiceApiException api ? api.FullMessage : ex.Message);
            return null;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task TrustAsync()
    {
        if (Untrusted is not { } cert) return;
        try
        {
            await App.Backend.TrustOpcUaCertificateAsync(cert.Thumbprint);
            App.LogInfo($"[{_channel.Name}] Trusted OPC UA server certificate {cert.Subject} ({cert.Thumbprint})");
            Untrusted = null;
            await RefreshAsync();
        }
        catch (Exception ex) { Status = "✘ " + (ex is ServiceApiException api ? api.FullMessage : ex.Message); }
    }

    private bool CanCheckAll() => Selected is { IsVariable: false, IsPlaceholder: false };

    /// <summary>Ticks every variable directly in the selected folder.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckAll))]
    private async Task CheckAllInFolderAsync()
    {
        if (Selected is not { } folder) return;
        await folder.LoadAsync();
        folder.IsExpanded = true;
        foreach (var child in folder.Children.Where(c => c.IsVariable)) child.IsChecked = true;
    }

    internal void OnCheckedChanged() => Dispatcher.UIThread.Post(() =>
    {
        CheckedCount = Checked().Count();
        AddCommand.NotifyCanExecuteChanged();
    });

    private IEnumerable<OpcUaBrowseItem> Checked()
    {
        IEnumerable<OpcUaBrowseItem> Walk(IEnumerable<OpcUaBrowseItem> items) =>
            items.SelectMany(i => (i.IsChecked && i.IsVariable ? [i] : Array.Empty<OpcUaBrowseItem>()).Concat(Walk(i.Children)));
        return Walk(Roots);
    }

    private bool CanAdd() => CheckedCount > 0 && App.IsEditable;

    /// <summary>Adds the ticked variables as tags. Nodes the device already has (same NodeId) are skipped.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var (added, skipped) = AddTags(_device, Checked().Select(i => i.Node));
        Added = added;
        App.LogInfo($"[{_channel.Name}.{_device.Name}] Added {added} tag(s) from {Endpoint}" + (skipped > 0 ? $", {skipped} already present" : ""));
        Close?.Invoke();
    }

    /// <summary>Turns browsed variables into tags: name from the display name (unique, no periods), address = NodeId.</summary>
    public static (int Added, int Skipped) AddTags(DeviceConfig device, IEnumerable<OpcUaNode> nodes)
    {
        var addresses = device.Tags.Select(t => t.Address.Trim()).ToHashSet(StringComparer.Ordinal);
        var names = device.Tags.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0, skipped = 0;
        foreach (var node in nodes.Where(n => n.NodeClass == "Variable"))
        {
            if (!addresses.Add(node.NodeId)) { skipped++; continue; }
            var baseName = TagName(node.DisplayName);
            var name = baseName;
            for (var n = 2; names.Contains(name); n++) name = $"{baseName}_{n}";
            names.Add(name);
            device.Tags.Add(new TagConfig
            {
                Name = name,
                Address = node.NodeId,
                DataType = node.DataType ?? TagDataType.String,
                Access = node.Writable ? TagAccess.ReadWrite : TagAccess.ReadOnly,
                Description = node.Description,
            });
            added++;
        }
        return (added, skipped);
    }

    private static string TagName(string displayName)
    {
        var name = new string(displayName.Trim().Select(c => c == '.' || char.IsControl(c) ? '_' : c).ToArray());
        return name.Length == 0 ? "Tag" : name;
    }

    [RelayCommand]
    private void Cancel() => Close?.Invoke();
}

/// <summary>OPC UA Client Certificates: the server certificates RizzServer's OPC UA client trusts or has rejected.</summary>
public sealed partial class OpcUaCertificatesViewModel : ObservableObject
{
    public AppState App => AppState.Instance;
    public ObservableCollection<OpcUaCertificate> Certificates { get; } = new();

    public string Where => App.IsRemote
        ? $"On the service {App.Backend.Description}. Channels there use these."
        : "On this computer. Channels of the local project use these.";

    [ObservableProperty] private string _status = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TrustCommand), nameof(RemoveCommand))]
    private OpcUaCertificate? _selected;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await App.Backend.GetOpcUaCertificatesAsync();
            Certificates.Clear();
            foreach (var c in list) Certificates.Add(c);
            Status = list.Count == 0
                ? "No server certificates yet. When a channel or Browse Server meets an untrusted server, its certificate appears here as Rejected."
                : $"{list.Count(c => c.Store == "Trusted")} trusted, {list.Count(c => c.Store == "Rejected")} rejected.";
        }
        catch (Exception ex) { Status = "✘ " + (ex is ServiceApiException api ? api.FullMessage : ex.Message); }
    }

    private bool CanTrust() => Selected is { Store: "Rejected" };
    private bool CanRemove() => Selected is not null;

    [RelayCommand(CanExecute = nameof(CanTrust))]
    private async Task TrustAsync()
    {
        if (Selected is not { } c) return;
        await Run(() => App.Backend.TrustOpcUaCertificateAsync(c.Thumbprint), $"Trusted OPC UA server certificate {c.Subject} ({c.Thumbprint})");
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        if (Selected is not { } c) return;
        await Run(() => App.Backend.RemoveOpcUaCertificateAsync(c.Thumbprint), $"Removed OPC UA server certificate {c.Subject} ({c.Thumbprint})");
    }

    private async Task Run(Func<Task> action, string log)
    {
        try
        {
            await action();
            App.LogInfo(log);
            await RefreshAsync();
        }
        catch (Exception ex) { Status = "✘ " + (ex is ServiceApiException api ? api.FullMessage : ex.Message); }
    }
}
