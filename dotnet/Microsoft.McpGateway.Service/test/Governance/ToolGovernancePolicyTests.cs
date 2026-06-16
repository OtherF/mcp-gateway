// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Security.Claims;
using FluentAssertions;
using Microsoft.McpGateway.Management.Authorization;
using Microsoft.McpGateway.Management.Contracts;
using Microsoft.McpGateway.Service.Governance;

namespace Microsoft.McpGateway.Service.Tests.Governance
{
    [TestClass]
    public class ToolGovernancePolicyTests
    {
        private const string Creator = "owner-1";
        private readonly ToolGovernancePolicy _policy = new();

        [TestMethod]
        public void Evaluate_NoPolicy_AllowsEverything()
        {
            var adapter = ExternalAdapter(toolAccess: null);
            var decision = _policy.Evaluate(adapter, User("someone", "reader"), [Call("delete_record")]);

            decision.Allowed.Should().BeTrue();
            decision.IsDestructive.Should().BeFalse();
        }

        [TestMethod]
        public void Evaluate_DisabledPolicy_AllowsEverything()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = false, DestructiveTools = { "delete_record" } });
            var decision = _policy.Evaluate(adapter, User("someone", "reader"), [Call("delete_record")]);

            decision.Allowed.Should().BeTrue();
        }

        [TestMethod]
        public void Evaluate_BlockedTool_Denies()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = true, BlockedTools = { "drop_database" } });
            var decision = _policy.Evaluate(adapter, User("admin", Roles.Admin), [Call("drop_database")]);

            decision.Allowed.Should().BeFalse();
            decision.Reason.Should().Contain("blocked");
        }

        [TestMethod]
        public void Evaluate_DestructiveTool_DeniesWithoutRole()
        {
            var adapter = ExternalAdapter(new ToolAccessControl
            {
                Enabled = true,
                DestructiveTools = { "delete_record" },
                AllowedRolesForDestructiveTools = { "crm.writer" }
            });

            var decision = _policy.Evaluate(adapter, User("someone", "crm.reader"), [Call("delete_record")]);

            decision.Allowed.Should().BeFalse();
            decision.IsDestructive.Should().BeTrue();
        }

        [TestMethod]
        public void Evaluate_DestructiveTool_AllowsWithRole()
        {
            var adapter = ExternalAdapter(new ToolAccessControl
            {
                Enabled = true,
                DestructiveTools = { "delete_record" },
                AllowedRolesForDestructiveTools = { "crm.writer" }
            });

            var decision = _policy.Evaluate(adapter, User("someone", "crm.writer"), [Call("delete_record")]);

            decision.Allowed.Should().BeTrue();
            decision.IsDestructive.Should().BeTrue();
        }

        [TestMethod]
        public void Evaluate_DestructiveTool_AllowsCreator()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = true, DestructiveTools = { "delete_record" } });
            var decision = _policy.Evaluate(adapter, User(Creator), [Call("delete_record")]);

            decision.Allowed.Should().BeTrue();
            decision.IsDestructive.Should().BeTrue();
        }

        [TestMethod]
        public void Evaluate_DestructiveTool_AllowsAdmin()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = true, DestructiveTools = { "delete_record" } });
            var decision = _policy.Evaluate(adapter, User("someone", Roles.Admin), [Call("delete_record")]);

            decision.Allowed.Should().BeTrue();
        }

        [TestMethod]
        public void Evaluate_NonDestructiveTool_AllowedAndNotFlagged()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = true, DestructiveTools = { "delete_record" } });
            var decision = _policy.Evaluate(adapter, User("someone", "reader"), [Call("read_record")]);

            decision.Allowed.Should().BeTrue();
            decision.IsDestructive.Should().BeFalse();
        }

        [TestMethod]
        public void Evaluate_ToolsList_AlwaysAllowed_EvenWhenEnabled()
        {
            var adapter = ExternalAdapter(new ToolAccessControl { Enabled = true, BlockedTools = { "delete_record" } });
            var decision = _policy.Evaluate(adapter, User("someone", "reader"), [new McpToolCall("tools/list", null)]);

            decision.Allowed.Should().BeTrue();
        }

        private static McpToolCall Call(string toolName) => new(McpToolCall.ToolsCallMethod, toolName);

        private static AdapterResource ExternalAdapter(ToolAccessControl? toolAccess) =>
            AdapterResource.Create(
                new AdapterData { Name = "d365", ExternalUrl = "https://contoso.crm.dynamics.com/mcp", ToolAccess = toolAccess },
                Creator,
                DateTimeOffset.UtcNow);

        private static ClaimsPrincipal User(string userId, params string[] roles)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test"));
        }
    }
}
