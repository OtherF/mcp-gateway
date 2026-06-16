// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.McpGateway.Management.Authorization;
using Microsoft.McpGateway.Management.Contracts;
using Microsoft.McpGateway.Management.Extensions;
using Microsoft.McpGateway.Management.Store;
using Microsoft.McpGateway.Service.Governance;
using Microsoft.McpGateway.Service.Session;

namespace Microsoft.McpGateway.Service.Controllers
{
    [ApiController]
    [Authorize]
    public class AdapterReverseProxyController(
        IHttpClientFactory httpClientFactory,
        IAdapterSessionStore sessionStore,
        ISessionRoutingHandler sessionRoutingHandler,
        IAdapterResourceStore adapterResourceStore,
        IPermissionProvider permissionProvider,
        IToolGovernancePolicy toolGovernancePolicy,
        IMcpRateLimiter rateLimiter,
        ILogger<AdapterReverseProxyController> logger) : ControllerBase
    {
        private const string ToolGateway = "toolgateway";
        private readonly IHttpClientFactory httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        private readonly IAdapterSessionStore sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        private readonly ISessionRoutingHandler sessionRoutingHandler = sessionRoutingHandler ?? throw new ArgumentNullException(nameof(sessionRoutingHandler));
        private readonly IAdapterResourceStore adapterResourceStore = adapterResourceStore ?? throw new ArgumentNullException(nameof(adapterResourceStore));
        private readonly IPermissionProvider permissionProvider = permissionProvider ?? throw new ArgumentNullException(nameof(permissionProvider));
        private readonly IToolGovernancePolicy toolGovernancePolicy = toolGovernancePolicy ?? throw new ArgumentNullException(nameof(toolGovernancePolicy));
        private readonly IMcpRateLimiter rateLimiter = rateLimiter ?? throw new ArgumentNullException(nameof(rateLimiter));
        private readonly ILogger<AdapterReverseProxyController> logger = logger ?? throw new ArgumentNullException(nameof(logger));

        /// <summary>
        /// Support for MCP streamable HTTP connection.
        /// </summary>
        [HttpPost("mcp")]
        [HttpPost("adapters/{name}/mcp")]
        public async Task ForwardStreamableHttpRequest(string? name, CancellationToken cancellationToken)
        {
            var (authorized, adapter) = await ResolveAndAuthorizeAsync(name, cancellationToken).ConfigureAwait(false);
            if (!authorized)
                return;

            // Only inspect (and therefore buffer) the body when the adapter has an enabled governance
            // policy. Without one, governance always allows and destructive classification is moot, so
            // the common path stays a zero-copy passthrough.
            var calls = adapter?.ToolAccess?.Enabled == true
                ? await McpRequestInspector.InspectAsync(HttpContext.Request, McpRequestInspector.DefaultMaxInspectBytes, cancellationToken).ConfigureAwait(false)
                : Array.Empty<McpToolCall>();

            var decision = toolGovernancePolicy.Evaluate(adapter, HttpContext.User, calls);
            if (!decision.Allowed)
            {
                logger.LogWarning("Tool governance denied request for adapter {adapterName}: {reason}", (name ?? ToolGateway).Sanitize(), decision.Reason);
                HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                await HttpContext.Response.WriteAsync(decision.Reason ?? "Request denied by governance policy.", cancellationToken).ConfigureAwait(false);
                return;
            }

            var userKey = GetRateLimitKey();
            if (!await rateLimiter.TryAcquireAsync(userKey, decision.IsDestructive, cancellationToken).ConfigureAwait(false))
            {
                logger.LogWarning("Rate limit exceeded for caller on adapter {adapterName} (destructive={destructive}).", (name ?? ToolGateway).Sanitize(), decision.IsDestructive);
                HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                HttpContext.Response.Headers.RetryAfter = rateLimiter.RetryAfterSeconds.ToString();
                return;
            }

            var sessionId = AdapterSessionRoutingHandler.GetSessionId(HttpContext);
            var isExternal = adapter?.IsExternal == true;
            string? targetAddress;
            if (string.IsNullOrEmpty(sessionId))
                targetAddress = isExternal
                    ? adapter!.ExternalUrl
                    : await sessionRoutingHandler.GetNewSessionTargetAsync(name ?? ToolGateway, HttpContext, cancellationToken).ConfigureAwait(false);
            else
                targetAddress = await sessionRoutingHandler.GetExistingSessionTargetAsync(HttpContext, cancellationToken).ConfigureAwait(false);

            if (targetAddress == null)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            var proxiedRequest = isExternal
                ? HttpProxy.CreateProxiedHttpRequest(
                    HttpContext,
                    uri => ComposeExternalUpstreamUri(uri, targetAddress),
                    forwardGatewayIdentity: false,
                    additionalHeaders: adapter!.ExternalHeaders)
                : HttpProxy.CreateProxiedHttpRequest(HttpContext, uri => ReplaceUriAddress(uri, targetAddress));

            using var client = httpClientFactory.CreateClient(Constants.HttpClientNames.AdapterProxyClient);
            var response = await client.SendAsync(proxiedRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrEmpty(sessionId))
            {
                sessionId = AdapterSessionRoutingHandler.GetSessionId(response);
                if (!string.IsNullOrEmpty(sessionId))
                {
                    // The session id is supplied by the downstream adapter, which is not fully
                    // trusted. Validate its shape before persisting; a malicious adapter could
                    // otherwise return a crafted value that pollutes another user's scoped key
                    // or breaks routing semantics.
                    if (!AdapterSessionRoutingHandler.IsValidSessionId(sessionId))
                    {
                        logger.LogWarning("Downstream adapter returned an invalid session id for adapter {adapterName}.", (name ?? ToolGateway).Sanitize());

                        // Drop the invalid value from the proxied response so clients cannot
                        // cache or replay it — there is no scoped-key entry it could ever
                        // resolve to, and forwarding it would create a confusing handle.
                        response.Headers.Remove("mcp-session-id");
                    }
                    else
                    {
                        // Bind the session to the authenticated user so subsequent lookups
                        // require both the session id and the same user identity.
                        var scopedKey = AdapterSessionRoutingHandler.BuildScopedSessionKey(HttpContext, sessionId);
                        await sessionStore.SetAsync(scopedKey, targetAddress, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            await HttpProxy.CopyProxiedHttpResponseAsync(HttpContext, response, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Resolves the adapter (for named routes) and enforces read access. Returns the adapter so the
        /// caller can route external adapters to their configured endpoint and apply governance. For the
        /// unified tool-gateway route (no name) the adapter is null and only authentication is required.
        /// </summary>
        private async Task<(bool Authorized, AdapterResource? Adapter)> ResolveAndAuthorizeAsync(string? name, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(name))
                return (true, null);

            var adapter = await adapterResourceStore.TryGetAsync(name, cancellationToken).ConfigureAwait(false);
            if (adapter == null)
            {
                logger.LogWarning("Adapter {adapterName} not found while attempting proxy access.", name.Sanitize());
                HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                return (false, null);
            }

            if (!await permissionProvider.CheckAccessAsync(HttpContext.User, adapter, Operation.Read).ConfigureAwait(false))
            {
                logger.LogWarning("User {userId} denied read access for adapter {adapterName} via proxy.", HttpContext.User?.Identity?.Name?.Sanitize(), name.Sanitize());
                HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                return (false, null);
            }

            return (true, adapter);
        }

        private string GetRateLimitKey()
        {
            var userId = HttpContext.User?.GetUserId();
            if (!string.IsNullOrWhiteSpace(userId))
                return userId;

            return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
        }

        private static Uri ReplaceUriAddress(Uri originalUri, string newAddress)
        {
            ArgumentNullException.ThrowIfNull(originalUri);
            ArgumentException.ThrowIfNullOrEmpty(newAddress);

            var segments = originalUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            var newBaseUri = new Uri(newAddress, UriKind.Absolute);
            var path = '/' + string.Join('/', segments.Skip(2));
            if (path.EndsWith("/messages"))
                path += "/";

            var newUriBuilder = new UriBuilder(newBaseUri.Scheme, newBaseUri.Host, newBaseUri.Port)
            {
                Path = path,
                Query = originalUri.Query.TrimStart('?'),
                Fragment = originalUri.Fragment.TrimStart('#')
            };

            return newUriBuilder.Uri;
        }

        /// <summary>
        /// Composes the upstream URI for an <b>external</b> adapter. The configured external URL already
        /// includes the MCP endpoint path (e.g. <c>https://host/mcp</c>); the gateway's own
        /// <c>/adapters/{name}/mcp</c> mount segment is dropped and any additional sub-path (such as an
        /// SSE <c>/messages</c> leg) is appended to the external base path. Query strings are merged.
        /// </summary>
        private static Uri ComposeExternalUpstreamUri(Uri originalUri, string externalBaseAddress)
        {
            ArgumentNullException.ThrowIfNull(originalUri);
            ArgumentException.ThrowIfNullOrEmpty(externalBaseAddress);

            var baseUri = new Uri(externalBaseAddress, UriKind.Absolute);

            // Incoming path is /adapters/{name}/mcp[/extra...]; drop adapters/{name}/mcp (the gateway
            // mount) and keep anything beyond it to append to the external base path.
            var segments = originalUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var extra = segments.Skip(3).ToArray();

            var basePath = baseUri.AbsolutePath.TrimEnd('/');
            var path = extra.Length > 0
                ? $"{basePath}/{string.Join('/', extra)}"
                : (string.IsNullOrEmpty(basePath) ? "/" : basePath);

            var baseQuery = baseUri.Query.TrimStart('?');
            var incomingQuery = originalUri.Query.TrimStart('?');
            var query = (baseQuery, incomingQuery) switch
            {
                ("", var inc) => inc,
                (var b, "") => b,
                (var b, var inc) => $"{b}&{inc}"
            };

            var builder = new UriBuilder(baseUri.Scheme, baseUri.Host, baseUri.Port)
            {
                Path = path,
                Query = query,
                Fragment = originalUri.Fragment.TrimStart('#')
            };

            return builder.Uri;
        }
    }
}
