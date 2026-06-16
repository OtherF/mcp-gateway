// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// In-gateway rate-limiting configuration, bound from the <c>RateLimiting</c> configuration section.
    /// Disabled by default so existing deployments are unaffected until explicitly turned on.
    /// </summary>
    public sealed class RateLimitingSettings
    {
        /// <summary>Master switch for in-gateway rate limiting.</summary>
        public bool Enabled { get; set; }

        /// <summary>Length of the fixed window, in seconds.</summary>
        public int WindowSeconds { get; set; } = 60;

        /// <summary>Maximum requests per user per window across all MCP data-plane calls.</summary>
        public int PermitsPerWindowPerUser { get; set; } = 120;

        /// <summary>
        /// Maximum destructive tool-call requests per user per window. Applied as an independent,
        /// stricter budget on top of <see cref="PermitsPerWindowPerUser"/>.
        /// </summary>
        public int DestructivePermitsPerWindowPerUser { get; set; } = 10;

        /// <summary>Number of requests allowed to queue once a window is exhausted (0 = reject immediately).</summary>
        public int QueueLimit { get; set; }
    }
}
