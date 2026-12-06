namespace RizzServer.Core.Api;

/// <summary>
/// Browse a remote OPC UA server with an OPC UA client channel's connection settings.
/// <see cref="NodeId"/> null or empty browses the Objects folder.
/// </summary>
/// <param name="Channel">An existing channel whose stored settings are used (secrets included). Optional.</param>
/// <param name="Settings">Connection settings to use instead of, or on top of, the stored channel's (EndpointUrl, SecurityMode, …).</param>
public sealed record OpcUaBrowseRequest(string? Channel, Dictionary<string, string>? Settings, string? NodeId);

/// <summary>One node under the browsed node.</summary>
/// <param name="NodeClass">Object, Variable or Method.</param>
/// <param name="DataType">For variables: the closest tag data type, or null when RizzServer has none for it (arrays, structures).</param>
/// <param name="ServerDataType">For variables: the server's data type name, e.g. Double or LocalizedText.</param>
public sealed record OpcUaNode(
    string NodeId, string DisplayName, string BrowseName, string NodeClass, bool HasChildren,
    TagDataType? DataType, string? ServerDataType, bool Writable, string? Description);

/// <summary>The result of a browse. When the server's certificate is not trusted, <see cref="UntrustedCertificate"/> describes it.</summary>
public sealed record OpcUaBrowseResult(
    bool Connected, string Message, string NodeId, IReadOnlyList<OpcUaNode> Nodes,
    OpcUaCertificate? UntrustedCertificate = null);

/// <summary>A server certificate known to RizzServer's OPC UA client (trusted, or rejected and waiting for a decision).</summary>
/// <param name="Store">Trusted or Rejected.</param>
public sealed record OpcUaCertificate(
    string Thumbprint, string Subject, string Issuer, DateTime NotBefore, DateTime NotAfter, string Store, string? ApplicationUri);
