// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Linq;

namespace Microsoft.McpGateway.Management.Contracts
{
    /// <summary>
    /// Per-adapter governance policy applied to MCP tool calls at the data-plane proxy.
    /// When <see cref="Enabled"/> is false (the default) the gateway preserves its original
    /// behaviour and performs no per-tool inspection. When enabled, the proxy parses the
    /// inbound JSON-RPC envelope and enforces this policy before forwarding the request to
    /// the (possibly external) MCP server.
    /// </summary>
    public class ToolAccessControl
    {
        /// <summary>
        /// Master switch. When false the policy is ignored and all callers with adapter read
        /// access may invoke any tool (legacy behaviour).
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// Tools considered destructive (create/update/delete style operations). Invoking one
        /// requires the caller to be the adapter creator, hold the admin role, or hold one of
        /// <see cref="AllowedRolesForDestructiveTools"/>. Matching is case-insensitive.
        /// </summary>
        public IList<string> DestructiveTools { get; set; } = [];

        /// <summary>
        /// Tools that no caller may invoke through the gateway, regardless of role. Matching is
        /// case-insensitive. Takes precedence over <see cref="DestructiveTools"/>.
        /// </summary>
        public IList<string> BlockedTools { get; set; } = [];

        /// <summary>
        /// Roles permitted to invoke <see cref="DestructiveTools"/> in addition to the adapter
        /// creator and administrators.
        /// </summary>
        public IList<string> AllowedRolesForDestructiveTools { get; set; } = [];

        /// <summary>
        /// Returns true when the supplied tool name is hard-blocked by this policy.
        /// </summary>
        public bool IsBlocked(string toolName) =>
            !string.IsNullOrEmpty(toolName) &&
            BlockedTools is { Count: > 0 } &&
            BlockedTools.Any(t => string.Equals(t, toolName, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Returns true when the supplied tool name is classified as destructive by this policy.
        /// </summary>
        public bool IsDestructive(string toolName) =>
            !string.IsNullOrEmpty(toolName) &&
            DestructiveTools is { Count: > 0 } &&
            DestructiveTools.Any(t => string.Equals(t, toolName, StringComparison.OrdinalIgnoreCase));
    }
}
