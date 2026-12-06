using RizzServer.Core;
using RizzServer.Core.Api;
using RizzServer.Drivers;
using RizzServer.Server;
using static RizzServer.Service.Api.ConfigEditor;

namespace RizzServer.Service.Api;

/// <summary>OPC UA client channels: browse a remote server's address space and manage which server certificates are trusted.</summary>
public static class OpcUaClientApi
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").WithTags("OPC UA client");

        // Under /commissioning so that Operator keys may browse, like the other commissioning reads.
        g.MapPost("/commissioning/opcua-browse", async (OpcUaBrowseRequest body, GatewayRuntime rt, CancellationToken ct) =>
        {
            var settings = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(body.Channel))
            {
                if (FindChannel(rt.Config, body.Channel) is not { } channel) return NotFound($"Channel '{body.Channel}'");
                if (channel.DriverType != DriverType.OpcUa) return Json(400, new ErrorBody("This channel is not an OPC UA client channel."));
                foreach (var (k, v) in channel.Settings) settings[k] = v;
            }
            var secrets = DriverCatalog.Get(DriverType.OpcUa).Settings.Where(d => d.Secret).Select(d => d.Key).ToHashSet();
            foreach (var (k, v) in body.Settings ?? [])
            {
                // The UI's copy of the project has masked secrets: keep the stored ones.
                if (secrets.Contains(k) && (v == SecretMask || (v.Length == 0 && settings.ContainsKey(k)))) continue;
                settings[k] = v;
            }
            if (!settings.ContainsKey("EndpointUrl")) return Json(400, new ErrorBody("Give a channel or an EndpointUrl setting."));

            var resolved = OpcUaClientSettings.From(SecretStore.ExpandReferences(settings));
            return Results.Ok(body.Recursive
                ? await OpcUaClientSupport.BrowseTreeAsync(resolved, body.NodeId, body.MaxVariables, TimeSpan.FromSeconds(120), ct)
                : await OpcUaClientSupport.BrowseAsync(resolved, body.NodeId, TimeSpan.FromSeconds(20), ct));
        })
         .WithSummary("List the children of a node on a remote OPC UA server (the Objects folder when NodeId is empty), with each variable's NodeId, data type and access. Uses a channel's stored settings, Settings overrides, or both. With Recursive, walks the whole subtree below the node instead (up to MaxVariables leaf variables) and gives each node's ParentNodeId.");

        g.MapGet("/opcua-client/certificates", () => Results.Ok(OpcUaClientSupport.ListCertificates()))
         .WithSummary("Server certificates seen by OPC UA client channels: Trusted ones, and Rejected ones waiting for a decision.");

        g.MapPost("/opcua-client/certificates/{thumbprint}/trust", (string thumbprint) =>
            OpcUaClientSupport.Trust(thumbprint) ? Results.Ok(OpcUaClientSupport.ListCertificates()) : NotFound($"Rejected certificate '{thumbprint}'"))
         .WithSummary("Trust a rejected server certificate. Channels connect to that server on their next attempt. Admin keys only.");

        g.MapDelete("/opcua-client/certificates/{thumbprint}", (string thumbprint) =>
            OpcUaClientSupport.Remove(thumbprint) ? Results.NoContent() : NotFound($"Certificate '{thumbprint}'"))
         .WithSummary("Forget a server certificate (trusted or rejected). Admin keys only.");
    }
}
