// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.McpGateway.Management.Authorization
{
    /// <summary>
    /// Well-known application role names recognized by the gateway authorization layer.
    /// </summary>
    public static class Roles
    {
        /// <summary>
        /// Administrator role. Grants cross-resource read/write and the ability to invoke
        /// tools that an adapter's governance policy classifies as destructive.
        /// </summary>
        public const string Admin = "mcp.admin";
    }
}
