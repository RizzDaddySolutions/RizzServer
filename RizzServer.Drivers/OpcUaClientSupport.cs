using System.Security.Cryptography.X509Certificates;
using System.Text;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using RizzServer.Core;
using RizzServer.Core.Api;

namespace RizzServer.Drivers;

/// <summary>The connection settings of an OPC UA client channel.</summary>
public sealed record OpcUaClientSettings(
    string EndpointUrl, string SecurityMode, string SecurityPolicy, string Username, string Password, bool AutoAcceptCertificates)
{
    public static readonly string[] SecurityModes = ["None", "Sign", "SignAndEncrypt", "Secure"];
    public static readonly string[] SecurityPolicies = ["Auto", "Basic256Sha256", "Aes128_Sha256_RsaOaep", "Aes256_Sha256_RsaPss"];

    public static OpcUaClientSettings From(Func<string, string, string> setting) => new(
        setting("EndpointUrl", "opc.tcp://localhost:4840").Trim(),
        setting("Security", "None"),
        setting("SecurityPolicy", "Auto"),
        setting("Username", ""),
        setting("Password", ""),
        bool.TryParse(setting("AutoAcceptCertificates", "False"), out var a) && a);

    public static OpcUaClientSettings From(ConnectionConfig config) => From((k, d) => config.Setting(k, d));

    public static OpcUaClientSettings From(IReadOnlyDictionary<string, string> settings) =>
        From((k, d) => settings.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : d);
}

/// <summary>
/// What the OPC UA client channel and the Browse dialog share: the client application (certificate, trust lists),
/// endpoint selection by security mode and policy, sessions, browsing and server-certificate trust.
/// </summary>
public static class OpcUaClientSupport
{
    private static readonly SemaphoreSlim CertLock = new(1, 1);

    public static string PkiDirectory => Path.Combine(ConfigStore.DataDirectory, "pki-client");
    private static string TrustedDirectory => Path.Combine(PkiDirectory, "trusted", "certs");
    private static string RejectedDirectory => Path.Combine(PkiDirectory, "rejected", "certs");

    /// <summary>
    /// The client application. When certificates are not auto-accepted, an untrusted server certificate is saved to the
    /// rejected store (so it can be trusted later) and reported through <paramref name="onRejected"/>.
    /// </summary>
    public static async Task<ApplicationConfiguration> CreateConfigurationAsync(bool autoAccept, Action<X509Certificate2>? onRejected = null)
    {
        var pki = PkiDirectory;
        var host = Utils.GetHostName();
        var config = new ApplicationConfiguration
        {
            ApplicationName = "RizzServer Client",
            ApplicationType = ApplicationType.Client,
            ApplicationUri = $"urn:{host}:RizzServer:Client",
            ProductUri = "urn:rizzserver:client",
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = "Directory",
                    StorePath = Path.Combine(pki, "own"),
                    SubjectName = $"CN=RizzServer Client, O=RizzServer, DC={host}",
                },
                TrustedIssuerCertificates = new CertificateTrustList { StoreType = "Directory", StorePath = Path.Combine(pki, "issuer") },
                TrustedPeerCertificates = new CertificateTrustList { StoreType = "Directory", StorePath = Path.Combine(pki, "trusted") },
                RejectedCertificateStore = new CertificateStoreIdentifier { StoreType = "Directory", StorePath = Path.Combine(pki, "rejected") },
                AutoAcceptUntrustedCertificates = autoAccept,
                AddAppCertToTrustedStore = true,
            },
            TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
            TraceConfiguration = new TraceConfiguration(),
        };

        await config.Validate(ApplicationType.Client);
        config.CertificateValidator.CertificateValidation += (_, e) =>
        {
            if (autoAccept) { e.Accept = true; return; }
            if (e.Certificate is null) return;
            try { SaveRejected(e.Certificate); } catch (IOException) { /* best effort */ }
            onRejected?.Invoke(e.Certificate);
        };

        await CertLock.WaitAsync();
        try
        {
            var app = new ApplicationInstance(config) { ApplicationName = "RizzServer Client", ApplicationType = ApplicationType.Client };
            if (!await app.CheckApplicationInstanceCertificates(false, 2048))
                throw new InvalidOperationException("Client application certificate could not be created.");
        }
        finally { CertLock.Release(); }
        return config;
    }

    /// <summary>Picks the server endpoint that matches the channel's security mode and policy.</summary>
    public static async Task<EndpointDescription> SelectEndpointAsync(ApplicationConfiguration config, OpcUaClientSettings s, CancellationToken ct)
    {
        if (!Uri.TryCreate(s.EndpointUrl, UriKind.Absolute, out var url) || url.Scheme != "opc.tcp")
            throw new InvalidOperationException($"'{s.EndpointUrl}' is not an opc.tcp:// endpoint URL.");

        EndpointDescriptionCollection endpoints;
        using (var discovery = await DiscoveryClient.CreateAsync(config, url, DiagnosticsMasks.None, ct))
            endpoints = await discovery.GetEndpointsAsync(null, ct);

        var candidates = endpoints.Where(e => e.EndpointUrl.StartsWith("opc.tcp", StringComparison.OrdinalIgnoreCase)).ToList();
        var wanted = s.SecurityMode.ToLowerInvariant() switch
        {
            "sign" => MessageSecurityMode.Sign,
            "signandencrypt" => MessageSecurityMode.SignAndEncrypt,
            "secure" => (MessageSecurityMode?)null,   // the best secure endpoint the server offers
            _ => MessageSecurityMode.None,
        };
        candidates = wanted is { } mode
            ? candidates.Where(e => e.SecurityMode == mode).ToList()
            : candidates.Where(e => e.SecurityMode != MessageSecurityMode.None).ToList();

        if (wanted != MessageSecurityMode.None && !s.SecurityPolicy.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            candidates = candidates.Where(e => e.SecurityPolicyUri.EndsWith("#" + s.SecurityPolicy, StringComparison.OrdinalIgnoreCase)).ToList();

        var best = candidates.OrderByDescending(e => e.SecurityLevel).FirstOrDefault();
        if (best is null)
        {
            var offered = string.Join(", ", endpoints.Select(e => $"{e.SecurityMode}/{e.SecurityPolicyUri.Split('#').Last()}").Distinct());
            throw new InvalidOperationException($"The server has no endpoint with security {s.SecurityMode}" +
                (s.SecurityPolicy.Equals("Auto", StringComparison.OrdinalIgnoreCase) ? "" : $" and policy {s.SecurityPolicy}") +
                $". It offers: {offered}.");
        }

        // Servers often advertise their own host name; connect to the address the user typed instead.
        if (Uri.TryCreate(best.EndpointUrl, UriKind.Absolute, out var advertised) && advertised.Host != url.Host)
            best.EndpointUrl = new UriBuilder(advertised) { Host = url.Host, Port = url.Port }.Uri.ToString();
        return best;
    }

    public static async Task<Session> OpenSessionAsync(ApplicationConfiguration config, OpcUaClientSettings s, string name, CancellationToken ct)
    {
        var description = await SelectEndpointAsync(config, s, ct);
        var endpoint = new ConfiguredEndpoint(null, description, EndpointConfiguration.Create(config));
        IUserIdentity identity = s.Username.Length == 0
            ? new UserIdentity()
            : new UserIdentity(s.Username, Encoding.UTF8.GetBytes(s.Password));
        return await Session.Create(config, endpoint, false, name, 60000, identity, null, ct);
    }

    // ---- browsing ----

    /// <summary>Connects with the given settings and lists the children of one node (the Objects folder by default).</summary>
    public static async Task<OpcUaBrowseResult> BrowseAsync(OpcUaClientSettings s, string? nodeId, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var start = string.IsNullOrWhiteSpace(nodeId) ? ObjectIds.ObjectsFolder.ToString() : nodeId.Trim();

        X509Certificate2? rejected = null;
        Session? session = null;
        try
        {
            NodeId node;
            try { node = NodeId.Parse(start); }
            catch (Exception ex) when (ex is ServiceResultException or FormatException or ArgumentException)
            {
                return new OpcUaBrowseResult(false, $"'{start}' is not a NodeId.", start, []);
            }

            var config = await CreateConfigurationAsync(s.AutoAcceptCertificates, c => rejected = c);
            session = await OpenSessionAsync(config, s, "RizzServer Browse", cts.Token);
            var nodes = await BrowseChildrenAsync(session, node, cts.Token);
            return new OpcUaBrowseResult(true, $"{nodes.Count} node(s)", start, nodes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (rejected is not null)
            {
                var cert = Describe(rejected, "Rejected");
                return new OpcUaBrowseResult(false,
                    $"The server's certificate is not trusted yet: {cert.Subject}. Trust it to connect.", start, [], cert);
            }
            var message = ex switch
            {
                OperationCanceledException => "The server did not answer in time.",
                ServiceResultException sre => $"{sre.StatusCode}: {sre.Message}",
                _ => ex.Message,
            };
            return new OpcUaBrowseResult(false, message, start, []);
        }
        finally
        {
            if (session is not null)
            {
                try { await session.CloseAsync(CancellationToken.None); } catch { /* the connection may be gone */ }
                session.Dispose();
            }
        }
    }

    private static async Task<List<OpcUaNode>> BrowseChildrenAsync(Session session, NodeId node, CancellationToken ct)
    {
        const uint classes = (uint)(NodeClass.Object | NodeClass.Variable | NodeClass.Method);
        var references = await BrowseAsync(session, [Description(node, classes)], 0, ct);
        var children = references[0]
            .Where(r => r.NodeId.ServerIndex == 0)
            .GroupBy(r => r.NodeId.ToString()).Select(g => g.First())
            .ToList();
        if (children.Count == 0) return [];

        var ids = children.Select(r => ExpandedNodeId.ToNodeId(r.NodeId, session.NamespaceUris)).ToList();

        // Which children have children of their own (one reference is enough to know).
        var grand = await BrowseAsync(session, ids.Select(id => Description(id, classes)).ToList(), 1, ct);

        // Data type, value rank, access level and description of the variables.
        var variables = ids.Select((id, i) => (id, i)).Where(x => children[x.i].NodeClass == NodeClass.Variable).ToList();
        var read = new ReadValueIdCollection();
        foreach (var (id, _) in variables)
        {
            read.Add(new ReadValueId { NodeId = id, AttributeId = Attributes.DataType });
            read.Add(new ReadValueId { NodeId = id, AttributeId = Attributes.ValueRank });
            read.Add(new ReadValueId { NodeId = id, AttributeId = Attributes.UserAccessLevel });
            read.Add(new ReadValueId { NodeId = id, AttributeId = Attributes.Description });
        }
        var values = read.Count == 0 ? new DataValueCollection()
            : (await session.ReadAsync(null, 0, TimestampsToReturn.Neither, read, ct)).Results;
        var info = new Dictionary<int, (NodeId? Type, int Rank, byte Access, string? Description)>();
        for (var v = 0; v < variables.Count; v++)
        {
            object? At(int k) => values.Count > v * 4 + k && StatusCode.IsGood(values[v * 4 + k].StatusCode) ? values[v * 4 + k].Value : null;
            info[variables[v].i] = (At(0) as NodeId, At(1) is int rank ? rank : ValueRanks.Scalar, At(2) is byte access ? access : (byte)0,
                (At(3) as LocalizedText)?.Text);
        }

        var result = new List<OpcUaNode>(children.Count);
        for (var i = 0; i < children.Count; i++)
        {
            var r = children[i];
            TagDataType? type = null;
            string? serverType = null;
            var writable = false;
            string? description = null;
            if (info.TryGetValue(i, out var v))
            {
                serverType = TypeName(v.Type) + (v.Rank >= ValueRanks.OneDimension ? "[]" : "");
                type = v.Rank >= ValueRanks.OneDimension ? TagDataType.String : MapType(v.Type);
                writable = (v.Access & AccessLevels.CurrentWrite) != 0;
                description = string.IsNullOrWhiteSpace(v.Description) ? null : v.Description;
            }
            result.Add(new OpcUaNode(
                ids[i].ToString(), r.DisplayName?.Text ?? r.BrowseName.Name, r.BrowseName.Name, r.NodeClass.ToString(),
                grand[i].Count > 0, type, serverType, writable, description));
        }
        return [.. result.OrderBy(n => n.NodeClass == "Variable").ThenBy(n => n.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static BrowseDescription Description(NodeId node, uint classes) => new()
    {
        NodeId = node,
        BrowseDirection = BrowseDirection.Forward,
        ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
        IncludeSubtypes = true,
        NodeClassMask = classes,
        ResultMask = (uint)BrowseResultMask.All,
    };

    /// <summary>Browses several nodes; <paramref name="max"/> 0 follows continuation points to get every reference.</summary>
    private static async Task<List<ReferenceDescriptionCollection>> BrowseAsync(Session session, List<BrowseDescription> nodes, uint max, CancellationToken ct)
    {
        var all = new List<ReferenceDescriptionCollection>(nodes.Count);
        foreach (var batch in nodes.Chunk(100))
        {
            var response = await session.BrowseAsync(null, null, max, new BrowseDescriptionCollection(batch), ct);
            var results = response.Results;
            for (var i = 0; i < results.Count; i++)
            {
                var refs = new ReferenceDescriptionCollection(results[i].References ?? []);
                var cp = results[i].ContinuationPoint;
                while (max == 0 && cp is { Length: > 0 })
                {
                    var next = await session.BrowseNextAsync(null, false, new ByteStringCollection { cp }, ct);
                    refs.AddRange(next.Results[0].References ?? []);
                    cp = next.Results[0].ContinuationPoint;
                }
                if (max != 0 && cp is { Length: > 0 })
                {
                    try { await session.BrowseNextAsync(null, true, new ByteStringCollection { cp }, ct); }   // release it
                    catch (ServiceResultException) { }
                }
                all.Add(refs);
            }
        }
        return all;
    }

    private static string? TypeName(NodeId? type)
    {
        if (type is null) return null;
        if (type.NamespaceIndex == 0 && type.IdType == IdType.Numeric)
        {
            var name = DataTypes.GetBrowseName((int)(uint)type.Identifier);
            if (!string.IsNullOrEmpty(name)) return name;
        }
        return type.ToString();
    }

    /// <summary>The tag data type closest to a server data type. Unknown and structured types become String.</summary>
    public static TagDataType MapType(NodeId? type)
    {
        if (type is null || type.NamespaceIndex != 0 || type.IdType != IdType.Numeric) return TagDataType.String;
        return (uint)type.Identifier switch
        {
            DataTypes.Boolean => TagDataType.Boolean,
            DataTypes.SByte or DataTypes.Int16 => TagDataType.Int16,
            DataTypes.Byte or DataTypes.UInt16 => TagDataType.UInt16,
            DataTypes.Int32 or DataTypes.Enumeration => TagDataType.Int32,
            DataTypes.UInt32 or DataTypes.IntegerId or DataTypes.Counter => TagDataType.UInt32,
            DataTypes.Int64 or DataTypes.Integer => TagDataType.Int64,
            DataTypes.UInt64 or DataTypes.UInteger => TagDataType.UInt64,
            DataTypes.Float => TagDataType.Float,
            DataTypes.Double or DataTypes.Number or DataTypes.Duration => TagDataType.Double,
            _ => TagDataType.String,
        };
    }

    // ---- server certificate trust ----

    public static IReadOnlyList<OpcUaCertificate> ListCertificates()
    {
        var list = new List<OpcUaCertificate>();
        foreach (var (dir, store) in new[] { (TrustedDirectory, "Trusted"), (RejectedDirectory, "Rejected") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.der"))
            {
                try
                {
                    using var cert = X509CertificateLoader.LoadCertificateFromFile(file);
                    if (IsOwn(cert)) continue;
                    list.Add(Describe(cert, store));
                }
                catch (Exception ex) when (ex is IOException or System.Security.Cryptography.CryptographicException) { /* skip unreadable files */ }
            }
        }
        return [.. list.GroupBy(c => (c.Thumbprint, c.Store)).Select(g => g.First()).OrderBy(c => c.Store).ThenBy(c => c.Subject)];
    }

    /// <summary>Moves a server certificate from the rejected store to the trusted store.</summary>
    /// <returns>False when no rejected certificate has that thumbprint.</returns>
    public static bool Trust(string thumbprint)
    {
        var files = Find(RejectedDirectory, thumbprint);
        if (files.Count == 0) return Find(TrustedDirectory, thumbprint).Count > 0;
        Directory.CreateDirectory(TrustedDirectory);
        foreach (var file in files)
        {
            var target = Path.Combine(TrustedDirectory, Path.GetFileName(file));
            File.Move(file, target, overwrite: true);
        }
        return true;
    }

    /// <summary>Deletes a server certificate from the trusted and rejected stores (the next connection rejects it again).</summary>
    public static bool Remove(string thumbprint)
    {
        var files = Find(TrustedDirectory, thumbprint).Concat(Find(RejectedDirectory, thumbprint)).ToList();
        foreach (var file in files) File.Delete(file);
        return files.Count > 0;
    }

    private static List<string> Find(string dir, string thumbprint)
    {
        if (!Directory.Exists(dir) || string.IsNullOrWhiteSpace(thumbprint)) return [];
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.der"))
        {
            try
            {
                using var cert = X509CertificateLoader.LoadCertificateFromFile(file);
                if (cert.Thumbprint.Equals(thumbprint.Trim(), StringComparison.OrdinalIgnoreCase) && !IsOwn(cert)) found.Add(file);
            }
            catch (Exception ex) when (ex is IOException or System.Security.Cryptography.CryptographicException) { }
        }
        return found;
    }

    private static void SaveRejected(X509Certificate2 cert)
    {
        if (Find(TrustedDirectory, cert.Thumbprint).Count > 0) return;
        Directory.CreateDirectory(RejectedDirectory);
        var cn = cert.GetNameInfo(X509NameType.SimpleName, false);
        var safe = string.Concat((cn.Length == 0 ? "server" : cn).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var path = Path.Combine(RejectedDirectory, $"{safe} [{cert.Thumbprint}].der");
        if (!File.Exists(path)) File.WriteAllBytes(path, cert.RawData);
    }

    /// <summary>The client's own certificate is copied into the trusted store; it is not a server certificate.</summary>
    private static bool IsOwn(X509Certificate2 cert) => cert.Subject.Contains("CN=RizzServer Client", StringComparison.Ordinal);

    private static OpcUaCertificate Describe(X509Certificate2 cert, string store)
    {
        string? uri = null;
        try { uri = X509Utils.GetApplicationUrisFromCertificate(cert).FirstOrDefault(); } catch { /* no SAN */ }
        return new OpcUaCertificate(cert.Thumbprint, cert.Subject, cert.Issuer, cert.NotBefore.ToUniversalTime(), cert.NotAfter.ToUniversalTime(), store, uri);
    }
}
