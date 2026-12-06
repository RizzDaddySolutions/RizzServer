using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RizzServer.Core;
using RizzServer.Core.Api;
using RizzServer.Drivers;

namespace RizzServer.App.ViewModels;

/// <summary>One node of the remote server's address space; children load when it is expanded.</summary>
public sealed partial class OpcUaBrowseItem : ObservableObject
{
    private readonly OpcUaBrowserViewModel _owner;
    private bool _loaded;

    /// <summary>The "Loading…" row shown under a node until its children arrive.</summary>
    private OpcUaBrowseItem(OpcUaBrowserViewModel owner, OpcUaBrowseItem? parent, string text)
    {
        _owner = owner;
        Parent = parent;
        Node = new OpcUaNode("", text, text, "Placeholder", false, null, null, false, null);
        _loaded = true;
    }

    public OpcUaBrowseItem(OpcUaBrowserViewModel owner, OpcUaBrowseItem? parent, OpcUaNode node)
    {
        _owner = owner;
        Parent = parent;
        Node = node;
        if (node.HasChildren) Children.Add(new OpcUaBrowseItem(owner, this, "Loading…"));
        else _loaded = true;
    }

    public OpcUaNode Node { get; }
    public OpcUaBrowseItem? Parent { get; }
    public ObservableCollection<OpcUaBrowseItem> Children { get; } = new();

    public string DisplayName => Node.DisplayName;
    public bool IsVariable => Node.NodeClass == "Variable";
    public bool IsPlaceholder => Node.NodeClass == "Placeholder";
    public bool IsMethod => Node.NodeClass == "Method";

    /// <summary>Objects and folders: ticking one adds every variable below it.</summary>
    public bool IsFolder => !IsVariable && !IsPlaceholder && !IsMethod;
    public bool IsCheckable => IsVariable || (IsFolder && Node.HasChildren);

    public Geometry? Icon => Node.NodeClass switch
    {
        "Variable" => Resource("TagIcon"),
        "Method" => Resource("MethodIcon"),
        "Placeholder" => null,
        _ => Resource("FolderIcon"),
    };

    private static Geometry? Resource(string key) =>
        Avalonia.Application.Current?.TryGetResource(key, null, out var g) == true ? g as Geometry : null;

    /// <summary>Data type and access, e.g. "Double, read/write".</summary>
    public string Detail => IsVariable
        ? $"{Node.ServerDataType ?? "?"}{(Node.Writable ? ", read/write" : "")}"
        : "";

    public string AccessText => !IsVariable ? "" : Node.Writable ? "Read/Write" : "Read only";

    /// <summary>The NodeIds of the items above this one in the tree.</summary>
    public IEnumerable<string> AncestorIds
    {
        get { for (var p = Parent; p is not null; p = p.Parent) yield return p.Node.NodeId; }
    }

    [ObservableProperty] private bool _isExpanded;

    /// <summary>
    /// Ticked when the variable (or every variable below the folder) is in the list of tags to add; indeterminate when
    /// only some below it are. Setting it adds or removes them.
    /// </summary>
    public bool? IsChecked
    {
        get => _owner.StateOf(this);
        set
        {
            if (value != _owner.StateOf(this)) _owner.Toggle(this, value ?? false);
            NotifyChecked();
        }
    }

    internal void NotifyChecked() => OnPropertyChanged(nameof(IsChecked));

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded) _ = LoadAsync();
    }

    /// <summary>Loads the children once (no-op afterwards).</summary>
    public async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        var result = await _owner.BrowseAsync(Node.NodeId);
        Children.Clear();
        if (result is null) { _loaded = false; Children.Add(new OpcUaBrowseItem(_owner, this, "Loading…")); return; }
        foreach (var n in result.Nodes) Children.Add(new OpcUaBrowseItem(_owner, this, n));
        if (result.Nodes.Count == 0) Children.Add(new OpcUaBrowseItem(_owner, this, result.Connected ? "(empty)" : "(could not browse)"));
    }
}

/// <summary>A variable picked in Browse Server, waiting to be added as a tag.</summary>
public sealed partial class OpcUaPickedTag : ObservableObject
{
    public OpcUaPickedTag(OpcUaNode node, string name, IReadOnlySet<string> ancestors, bool exists)
    {
        Node = node;
        _name = name;
        Ancestors = ancestors;
        Exists = exists;
    }

    public OpcUaNode Node { get; }

    /// <summary>The NodeIds of the folders it was picked under (to untick them together).</summary>
    public IReadOnlySet<string> Ancestors { get; }

    /// <summary>The tag name; editable before adding.</summary>
    [ObservableProperty] private string _name;

    public string NodeId => Node.NodeId;
    public string DataTypeText => Node.ServerDataType ?? "?";
    public string AccessText => Node.Writable ? "Read/Write" : "Read only";

    /// <summary>The device already has a tag with this NodeId: it will be skipped.</summary>
    public bool Exists { get; }
    public string Note => Exists ? "Already a tag" : "";
}

/// <summary>
/// Browse Server: pick variables on the remote OPC UA server and add them as tags of a device. The tree loads as it is
/// expanded; ticking a folder adds every variable below it (walked on the server in one call), and the picked variables are
/// listed on the right, where their tag names can be edited before they are added.
/// </summary>
public sealed partial class OpcUaBrowserViewModel : ObservableObject
{
    private readonly ChannelConfig _channel;
    private readonly DeviceConfig _device;
    private readonly HashSet<string> _deviceAddresses;

    private readonly Dictionary<string, OpcUaPickedTag> _picked = new(StringComparer.Ordinal);
    /// <summary>Folders whose every variable is picked.</summary>
    private readonly HashSet<string> _fullFolders = new(StringComparer.Ordinal);
    /// <summary>For each full folder, the folders above it.</summary>
    private readonly Dictionary<string, IReadOnlySet<string>> _folderAncestors = new(StringComparer.Ordinal);
    /// <summary>Number of picked variables below each folder.</summary>
    private readonly Dictionary<string, int> _pickedBelow = new(StringComparer.Ordinal);
    private CancellationTokenSource? _walk;
    /// <summary>The folder being walked: shown ticked while its variables are found.</summary>
    private string? _walkingFolder;

    /// <summary>Largest number of variables one "add all below" picks.</summary>
    public const int MaxVariables = OpcUaClientSupport.DefaultMaxVariables;

    /// <summary>A walk on an older service (which can't walk a subtree itself) stops after this many folders.</summary>
    private const int MaxClientSideFolders = 2000;

    public OpcUaBrowserViewModel(ChannelConfig channel, DeviceConfig device)
    {
        _channel = channel;
        _device = device;
        _deviceAddresses = device.Tags.Select(t => t.Address.Trim()).ToHashSet(StringComparer.Ordinal);
        Tags.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(TagCount));
            OnPropertyChanged(nameof(TagsHeader));
            OnPropertyChanged(nameof(AddText));
            AddCommand.NotifyCanExecuteChanged();
            ClearCommand.NotifyCanExecuteChanged();
        };
    }

    public AppState App => AppState.Instance;
    public string Title => $"Browse Server — {_channel.Name}.{_device.Name}";
    public string Endpoint => _channel.Settings.TryGetValue("EndpointUrl", out var url) ? url : "";
    public ObservableCollection<OpcUaBrowseItem> Roots { get; } = new();

    /// <summary>The variables to add, in the order they were picked.</summary>
    public ObservableCollection<OpcUaPickedTag> Tags { get; } = new();

    public int TagCount => Tags.Count;
    public string TagsHeader => Tags.Count == 0 ? "Tags to Add" : $"Tags to Add ({Tags.Count})";
    public string AddText => Tags.Count == 1 ? "Add 1 Tag" : $"Add {Tags.Count} Tags";

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private OpcUaCertificate? _untrusted;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(AddAllBelowCommand))]
    private bool _isWalking;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAllBelowCommand), nameof(RemoveAllBelowCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    private OpcUaBrowseItem? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    private OpcUaPickedTag? _selectedTag;

    public bool HasSelected => Selected is { IsPlaceholder: false };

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
        foreach (var n in result.Nodes) Roots.Add(new OpcUaBrowseItem(this, null, n));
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
        finally { IsBusy = IsWalking; }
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

    // ---- picking ----

    /// <summary>Ticked, unticked or indeterminate (some picked below), for a tree item's checkbox.</summary>
    internal bool? StateOf(OpcUaBrowseItem item)
    {
        var id = item.Node.NodeId;
        if (id == _walkingFolder) return true;
        if (item.IsVariable ? _picked.ContainsKey(id) : _fullFolders.Contains(id)) return true;
        return _pickedBelow.GetValueOrDefault(id) > 0 ? null : false;
    }

    /// <summary>A checkbox in the tree was clicked.</summary>
    internal void Toggle(OpcUaBrowseItem item, bool check)
    {
        if (!item.IsCheckable) return;
        if (item.IsVariable)
        {
            if (check) Pick(item.Node, item.DisplayName, item.AncestorIds.ToHashSet(StringComparer.Ordinal));
            else if (_picked.TryGetValue(item.Node.NodeId, out var tag)) Unpick(tag);
            else RemoveBelow(item.Node.NodeId, item.AncestorIds);   // indeterminate structure: clear its members
            RefreshChecks();
        }
        else if (check) _ = AddAllBelowAsync(item);
        else
        {
            RemoveBelow(item.Node.NodeId, item.AncestorIds);
            RefreshChecks();
        }
    }

    private void Pick(OpcUaNode node, string name, IReadOnlySet<string> ancestors)
    {
        if (_picked.ContainsKey(node.NodeId)) return;
        var tag = new OpcUaPickedTag(node, name, ancestors, _deviceAddresses.Contains(node.NodeId));
        _picked[node.NodeId] = tag;
        foreach (var a in ancestors) _pickedBelow[a] = _pickedBelow.GetValueOrDefault(a) + 1;
        Tags.Add(tag);
    }

    private void Unpick(OpcUaPickedTag tag)
    {
        if (!_picked.Remove(tag.NodeId)) return;
        foreach (var a in tag.Ancestors)
        {
            if (_pickedBelow.GetValueOrDefault(a) <= 1) _pickedBelow.Remove(a);
            else _pickedBelow[a]--;
            _fullFolders.Remove(a);   // no longer everything below it
        }
        Tags.Remove(tag);
    }

    /// <summary>Unpicks every variable below a folder.</summary>
    private void RemoveBelow(string folderId, IEnumerable<string> folderAncestors)
    {
        foreach (var tag in Tags.Where(t => t.Ancestors.Contains(folderId)).ToList()) Unpick(tag);
        _fullFolders.Remove(folderId);
        foreach (var f in _folderAncestors.Where(f => f.Value.Contains(folderId)).Select(f => f.Key).ToList()) _fullFolders.Remove(f);
        foreach (var a in folderAncestors) _fullFolders.Remove(a);
    }

    private void RefreshChecks()
    {
        static void Walk(IEnumerable<OpcUaBrowseItem> items)
        {
            foreach (var i in items)
            {
                i.NotifyChecked();
                Walk(i.Children);
            }
        }
        Walk(Roots);
    }

    private bool CanAddAllBelow() => Selected is { IsFolder: true } && !IsWalking;

    /// <summary>Picks every variable below the selected folder.</summary>
    [RelayCommand(CanExecute = nameof(CanAddAllBelow))]
    private Task AddAllBelow() => Selected is { } folder ? AddAllBelowAsync(folder) : Task.CompletedTask;

    private bool CanRemoveAllBelow() => Selected is { IsPlaceholder: false };

    [RelayCommand(CanExecute = nameof(CanRemoveAllBelow))]
    private void RemoveAllBelow()
    {
        if (Selected is not { } item) return;
        if (item.IsVariable && _picked.TryGetValue(item.Node.NodeId, out var tag)) Unpick(tag);
        RemoveBelow(item.Node.NodeId, item.AncestorIds);
        RefreshChecks();
    }

    /// <summary>Walks the folder's subtree (on the server, or here for an older service) and picks every variable in it.</summary>
    public async Task AddAllBelowAsync(OpcUaBrowseItem folder)
    {
        if (IsWalking || !folder.IsFolder) { RefreshChecks(); return; }
        using var cts = new CancellationTokenSource();
        _walk = cts;
        IsWalking = IsBusy = true;
        _walkingFolder = folder.Node.NodeId;
        RefreshChecks();
        Status = $"Finding the variables below {folder.DisplayName}…";
        var folderId = folder.Node.NodeId;
        try
        {
            var result = await App.Backend.BrowseOpcUaTreeAsync(_channel, folderId, MaxVariables, cts.Token);
            Untrusted = result.UntrustedCertificate;
            if (!result.Connected) { Status = "✘ " + result.Message; return; }

            var (nodes, truncated) = result.Recursive
                ? (result.Nodes, result.Truncated)
                : await WalkHereAsync(folderId, cts.Token);
            var stopped = cts.IsCancellationRequested;

            var parents = new Dictionary<string, OpcUaNode>(StringComparer.Ordinal);
            foreach (var n in nodes) parents.TryAdd(n.NodeId, n);
            var above = folder.AncestorIds.Append(folderId).ToList();

            // The folders and structures between the ticked folder and a node, nearest last.
            List<OpcUaNode> Chain(OpcUaNode node)
            {
                var chain = new List<OpcUaNode>();
                for (var p = node.ParentNodeId; p is not null && p != folderId && parents.TryGetValue(p, out var parent) && chain.Count < 64; p = parent.ParentNodeId)
                    chain.Insert(0, parent);
                return chain;
            }

            var before = Tags.Count;
            foreach (var leaf in nodes.Where(n => n.NodeClass == "Variable" && !n.HasChildren))
            {
                var chain = Chain(leaf);
                var name = string.Join("_", chain.Select(c => c.DisplayName).Append(leaf.DisplayName));
                Pick(leaf, name, above.Concat(chain.Select(c => c.NodeId)).ToHashSet(StringComparer.Ordinal));
            }
            var added = Tags.Count - before;

            if (!truncated && !stopped)
            {
                MarkFull(folderId, folder.AncestorIds);
                foreach (var f in nodes.Where(n => n.NodeClass != "Variable"))
                    MarkFull(f.NodeId, above.Concat(Chain(f).Select(c => c.NodeId)));
            }

            var count = nodes.Count(n => n.NodeClass == "Variable" && !n.HasChildren);
            Status = stopped ? $"Stopped. Picked {added} variable(s) below {folder.DisplayName} so far."
                : truncated ? $"Picked {added} variable(s) below {folder.DisplayName}. Stopped at the limit of {MaxVariables}: pick sub-folders for the rest."
                : count == 0 ? $"No variables below {folder.DisplayName}."
                : added == count ? $"Picked {added} variable(s) below {folder.DisplayName}."
                : $"Picked {added} more variable(s) below {folder.DisplayName} ({count - added} were already picked).";
        }
        catch (OperationCanceledException) { Status = "Stopped."; }
        catch (Exception ex) { Status = "✘ " + (ex is ServiceApiException api ? api.FullMessage : ex.Message); }
        finally
        {
            _walk = null;
            _walkingFolder = null;
            IsWalking = IsBusy = false;
            RefreshChecks();
        }
    }

    private void MarkFull(string folderId, IEnumerable<string> ancestors)
    {
        _fullFolders.Add(folderId);
        _folderAncestors[folderId] = ancestors.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// For a service that can't walk a subtree: browses folder by folder from here. Slower (one connection per folder), and
    /// structure members are not walked into.
    /// </summary>
    private async Task<(IReadOnlyList<OpcUaNode> Nodes, bool Truncated)> WalkHereAsync(string folderId, CancellationToken ct)
    {
        var nodes = new List<OpcUaNode>();
        var queue = new Queue<string>([folderId]);
        var seen = new HashSet<string>(StringComparer.Ordinal) { folderId };
        int folders = 0, variables = 0;
        while (queue.Count > 0 && !ct.IsCancellationRequested)
        {
            if (++folders > MaxClientSideFolders || variables >= MaxVariables) return (nodes, true);
            var id = queue.Dequeue();
            Status = $"Finding variables… {variables} found in {folders} folder(s). (Update the service to make this faster.)";
            var result = await App.Backend.BrowseOpcUaAsync(_channel, id);
            if (!result.Connected) throw new InvalidOperationException(result.Message);
            foreach (var n in result.Nodes)
            {
                if (!seen.Add(n.NodeId) || n.NodeId == "i=2253") continue;   // the standard Server object
                if (n.NodeClass == "Variable") { nodes.Add(n with { HasChildren = false, ParentNodeId = id }); variables++; }
                else if (n.NodeClass == "Object")
                {
                    nodes.Add(n with { ParentNodeId = id });
                    if (n.HasChildren) queue.Enqueue(n.NodeId);
                }
            }
        }
        return (nodes, false);
    }

    private bool CanStop() => IsWalking;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _walk?.Cancel();

    private bool CanRemove() => SelectedTag is not null;

    /// <summary>Takes the selected entry off the list of tags to add.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        if (SelectedTag is not { } tag) return;
        var index = Tags.IndexOf(tag);
        Unpick(tag);
        SelectedTag = Tags.Count == 0 ? null : Tags[Math.Min(index, Tags.Count - 1)];
        RefreshChecks();
    }

    private bool CanClear() => Tags.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        Tags.Clear();
        _picked.Clear();
        _pickedBelow.Clear();
        _fullFolders.Clear();
        _folderAncestors.Clear();
        RefreshChecks();
    }

    private bool CanAdd() => Tags.Count > 0 && App.IsEditable && !IsWalking;

    /// <summary>Adds the picked variables as tags. Nodes the device already has (same NodeId) are skipped.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var (added, skipped) = AddTags(_device, Tags.Select(t => (t.Node, (string?)t.Name)));
        Added = added;
        App.LogInfo($"[{_channel.Name}.{_device.Name}] Added {added} tag(s) from {Endpoint}" + (skipped > 0 ? $", {skipped} already present" : ""));
        Close?.Invoke();
    }

    partial void OnIsWalkingChanged(bool value) => AddCommand.NotifyCanExecuteChanged();

    /// <summary>Turns browsed variables into tags, named from their display names.</summary>
    public static (int Added, int Skipped) AddTags(DeviceConfig device, IEnumerable<OpcUaNode> nodes) =>
        AddTags(device, nodes.Select(n => (n, (string?)null)));

    /// <summary>
    /// Turns browsed variables into tags: the given name (or the display name), made unique and without periods; address = NodeId.
    /// Nodes the device already has (same NodeId) are skipped.
    /// </summary>
    public static (int Added, int Skipped) AddTags(DeviceConfig device, IEnumerable<(OpcUaNode Node, string? Name)> nodes)
    {
        var addresses = device.Tags.Select(t => t.Address.Trim()).ToHashSet(StringComparer.Ordinal);
        var names = device.Tags.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0, skipped = 0;
        foreach (var (node, wanted) in nodes.Where(n => n.Node.NodeClass == "Variable"))
        {
            if (!addresses.Add(node.NodeId)) { skipped++; continue; }
            var baseName = TagName(string.IsNullOrWhiteSpace(wanted) ? node.DisplayName : wanted);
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
    private void Cancel()
    {
        _walk?.Cancel();
        Close?.Invoke();
    }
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
