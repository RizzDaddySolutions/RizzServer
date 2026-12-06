namespace RizzServer.Core.Api;

/// <summary>
/// Browse a remote OPC UA server with an OPC UA client channel's connection settings.
/// <see cref="NodeId"/> null or empty browses the Objects folder.
/// </summary>
/// <param name="Channel">An existing channel whose stored settings are used (secrets included). Optional.</param>
/// <param name="Settings">Connection settings to use instead of, or on top of, the stored channel's (EndpointUrl, SecurityMode, …).</param>
/// <param name="Recursive">
/// Walk the whole subtree below the node in one call (folders, objects and structured variables) instead of listing only its
/// children: the result then has <see cref="OpcUaBrowseResult.Recursive"/> set, holds every node found with its
/// <see cref="OpcUaNode.ParentNodeId"/>, and the leaf variables (those with HasChildren false) are the ones to add as tags.
/// Properties (HasProperty, e.g. EURange) and the standard Server object are not walked into. Older services ignore this.
/// </param>
/// <param name="MaxVariables">Recursive only: stop after this many leaf variables (default 5000, at most 20000).</param>
public sealed record OpcUaBrowseRequest(string? Channel, Dictionary<string, string>? Settings, string? NodeId,
    bool Recursive = false, int? MaxVariables = null);

/// <summary>One node under the browsed node.</summary>
/// <param name="NodeClass">Object, Variable or Method.</param>
/// <param name="DataType">For variables: the closest tag data type, or null when RizzServer has none for it (arrays, structures).</param>
/// <param name="ServerDataType">For variables: the server's data type name, e.g. Double or LocalizedText.</param>
/// <param name="ParentNodeId">Recursive browses only: the node this one was found under.</param>
public sealed record OpcUaNode(
    string NodeId, string DisplayName, string BrowseName, string NodeClass, bool HasChildren,
    TagDataType? DataType, string? ServerDataType, bool Writable, string? Description, string? ParentNodeId = null);

/// <summary>The result of a browse. When the server's certificate is not trusted, <see cref="UntrustedCertificate"/> describes it.</summary>
/// <param name="Recursive">True when the subtree was walked (see <see cref="OpcUaBrowseRequest.Recursive"/>). An older service leaves it false.</param>
/// <param name="Truncated">Recursive only: the walk stopped at the variable limit, so some variables are missing.</param>
public sealed record OpcUaBrowseResult(
    bool Connected, string Message, string NodeId, IReadOnlyList<OpcUaNode> Nodes,
    OpcUaCertificate? UntrustedCertificate = null, bool Recursive = false, bool Truncated = false);

/// <summary>A server certificate known to RizzServer's OPC UA client (trusted, or rejected and waiting for a decision).</summary>
/// <param name="Store">Trusted or Rejected.</param>
public sealed record OpcUaCertificate(
    string Thumbprint, string Subject, string Issuer, DateTime NotBefore, DateTime NotAfter, string Store, string? ApplicationUri);
