// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Per-user rate limiter for MCP data-plane traffic. Destructive tool calls are charged against a
    /// separate, stricter budget so that read traffic and write/delete traffic can be limited independently.
    /// </summary>
    public interface IMcpRateLimiter
    {
        /// <summary>
        /// Attempts to acquire a permit for the given user. Returns true when the request may proceed,
        /// false when the relevant per-user budget is exhausted. Always returns true when rate limiting
        /// is disabled.
        /// </summary>
        /// <param name="userKey">Stable per-caller key (user id, falling back to remote IP).</param>
        /// <param name="destructive">Whether the request invokes a destructive tool.</param>
        ValueTask<bool> TryAcquireAsync(string userKey, bool destructive, CancellationToken cancellationToken);

        /// <summary>Suggested Retry-After value, in seconds, to return on a 429.</summary>
        int RetryAfterSeconds { get; }
    }
}
