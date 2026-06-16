// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Outcome of evaluating an adapter's tool-access policy against the inbound request.
    /// </summary>
    public sealed class GovernanceDecision
    {
        /// <summary>Whether the request is permitted to proceed.</summary>
        public bool Allowed { get; init; }

        /// <summary>True when the request invokes at least one tool classified as destructive.</summary>
        public bool IsDestructive { get; init; }

        /// <summary>Human-readable reason when <see cref="Allowed"/> is false.</summary>
        public string? Reason { get; init; }

        public static GovernanceDecision Allow(bool isDestructive = false) =>
            new() { Allowed = true, IsDestructive = isDestructive };

        public static GovernanceDecision Deny(string reason, bool isDestructive = false) =>
            new() { Allowed = false, IsDestructive = isDestructive, Reason = reason };
    }
}
