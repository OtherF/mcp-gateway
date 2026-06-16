// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Parses the JSON-RPC envelope of an inbound MCP request so the gateway can apply per-tool
    /// governance before forwarding. The request body is buffered and rewound so the downstream
    /// proxy can re-read it unchanged.
    /// </summary>
    public static class McpRequestInspector
    {
        /// <summary>
        /// Default cap on the request body size (bytes) that will be parsed for governance. Bodies
        /// larger than this are treated as opaque and pass through uninspected — MCP tool-call
        /// payloads are small, so this only affects unusually large requests.
        /// </summary>
        public const int DefaultMaxInspectBytes = 256 * 1024;

        /// <summary>
        /// Buffers and inspects the request body, returning the JSON-RPC messages it contains.
        /// Always rewinds the body to position 0 before returning so the proxy can forward it.
        /// Returns an empty list for non-POST requests, empty bodies, oversize bodies, or
        /// unparseable payloads.
        /// </summary>
        public static async Task<IReadOnlyList<McpToolCall>> InspectAsync(HttpRequest request, int maxInspectBytes, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!HttpMethods.IsPost(request.Method))
                return [];

            if (request.ContentLength is { } declaredLength && (declaredLength == 0 || declaredLength > maxInspectBytes))
                return [];

            request.EnableBuffering();

            // Size the scratch buffer to the declared length when known and small; otherwise cap at the
            // inspection limit so an unbounded (chunked) body cannot force a large allocation.
            var capacity = request.ContentLength is { } declared && declared > 0 && declared <= maxInspectBytes
                ? (int)declared
                : maxInspectBytes;

            byte[] buffer;
            int total;
            try
            {
                buffer = new byte[capacity];
                total = 0;
                int read;
                while (total < capacity &&
                       (read = await request.Body.ReadAsync(buffer.AsMemory(total, capacity - total), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                }
            }
            finally
            {
                // Rewind so the downstream proxy re-reads the full body from the start, even if
                // parsing below throws.
                if (request.Body.CanSeek)
                    request.Body.Position = 0;
            }

            if (total == 0)
                return [];

            try
            {
                using var document = JsonDocument.Parse(buffer.AsMemory(0, total));
                var root = document.RootElement;

                if (root.ValueKind == JsonValueKind.Array)
                {
                    var calls = new List<McpToolCall>();
                    foreach (var element in root.EnumerateArray())
                    {
                        if (TryParseMessage(element, out var call))
                            calls.Add(call);
                    }

                    return calls;
                }

                if (root.ValueKind == JsonValueKind.Object && TryParseMessage(root, out var single))
                    return [single];
            }
            catch (JsonException)
            {
                // Malformed JSON-RPC will be rejected by the upstream server; treat as opaque here.
            }

            return [];
        }

        private static bool TryParseMessage(JsonElement element, out McpToolCall call)
        {
            call = default;

            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty("method", out var methodElement) ||
                methodElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var method = methodElement.GetString();
            if (string.IsNullOrEmpty(method))
                return false;

            string? toolName = null;
            if (string.Equals(method, McpToolCall.ToolsCallMethod, StringComparison.Ordinal) &&
                element.TryGetProperty("params", out var paramsElement) &&
                paramsElement.ValueKind == JsonValueKind.Object &&
                paramsElement.TryGetProperty("name", out var nameElement) &&
                nameElement.ValueKind == JsonValueKind.String)
            {
                toolName = nameElement.GetString();
            }

            call = new McpToolCall(method, toolName);
            return true;
        }
    }
}
