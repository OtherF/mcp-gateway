// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Security.Claims;
using Microsoft.McpGateway.Management.Contracts;

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Evaluates an adapter's <see cref="ToolAccessControl"/> policy against the MCP messages in an
    /// inbound request to decide whether the caller may proceed, and whether the request is destructive.
    /// </summary>
    public interface IToolGovernancePolicy
    {
        GovernanceDecision Evaluate(AdapterResource? adapter, ClaimsPrincipal principal, IReadOnlyList<McpToolCall> calls);
    }
}
