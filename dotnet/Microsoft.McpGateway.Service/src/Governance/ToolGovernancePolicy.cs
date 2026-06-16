// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Security.Claims;
using Microsoft.McpGateway.Management.Authorization;
using Microsoft.McpGateway.Management.Contracts;
using Microsoft.McpGateway.Management.Extensions;

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Default tool-governance evaluator. Enforces an adapter's <see cref="ToolAccessControl"/>:
    /// hard-blocks denied tools and restricts destructive tools to the adapter creator, administrators,
    /// and explicitly allowed roles. Read/metadata methods (initialize, tools/list, ping, notifications)
    /// are always permitted. When no policy is configured or it is disabled, all calls are allowed.
    /// </summary>
    public sealed class ToolGovernancePolicy : IToolGovernancePolicy
    {
        public GovernanceDecision Evaluate(AdapterResource? adapter, ClaimsPrincipal principal, IReadOnlyList<McpToolCall> calls)
        {
            ArgumentNullException.ThrowIfNull(principal);
            ArgumentNullException.ThrowIfNull(calls);

            var policy = adapter?.ToolAccess;
            if (policy is null || !policy.Enabled)
                return GovernanceDecision.Allow();

            var destructive = false;

            foreach (var call in calls)
            {
                if (!call.IsToolCall)
                    continue;

                var toolName = call.ToolName!;

                if (policy.IsBlocked(toolName))
                    return GovernanceDecision.Deny($"Tool '{toolName}' is blocked by the adapter governance policy.");

                if (policy.IsDestructive(toolName))
                {
                    destructive = true;
                    if (!IsAllowedForDestructive(principal, adapter!, policy))
                        return GovernanceDecision.Deny($"Tool '{toolName}' is restricted; caller lacks a role permitted to invoke destructive tools.", isDestructive: true);
                }
            }

            return GovernanceDecision.Allow(destructive);
        }

        private static bool IsAllowedForDestructive(ClaimsPrincipal principal, AdapterResource adapter, ToolAccessControl policy)
        {
            // The adapter creator and administrators may always invoke destructive tools.
            if (string.Equals(principal.GetUserId(), adapter.CreatedBy, StringComparison.OrdinalIgnoreCase))
                return true;

            var roles = principal.GetUserRoles();
            if (roles.Any(role => string.Equals(role, Roles.Admin, StringComparison.OrdinalIgnoreCase)))
                return true;

            if (policy.AllowedRolesForDestructiveTools is not { Count: > 0 })
                return false;

            return policy.AllowedRolesForDestructiveTools.Any(
                allowed => roles.Any(userRole => string.Equals(userRole, allowed, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
