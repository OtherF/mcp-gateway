// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// A single JSON-RPC message extracted from an inbound MCP request body. <see cref="ToolName"/>
    /// is populated only for <c>tools/call</c> requests.
    /// </summary>
    public readonly record struct McpToolCall(string Method, string? ToolName)
    {
        public const string ToolsCallMethod = "tools/call";

        public bool IsToolCall => string.Equals(Method, ToolsCallMethod, StringComparison.Ordinal) && !string.IsNullOrEmpty(ToolName);
    }
}
