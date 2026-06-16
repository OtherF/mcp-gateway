// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.McpGateway.Service.Governance;

namespace Microsoft.McpGateway.Service.Tests.Governance
{
    [TestClass]
    public class McpRequestInspectorTests
    {
        [TestMethod]
        public async Task InspectAsync_ToolsCall_ParsesMethodAndToolName()
        {
            const string json = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"delete_record","arguments":{"id":"42"}}}""";
            var context = CreatePost(json);

            var calls = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            calls.Should().ContainSingle();
            calls[0].Method.Should().Be("tools/call");
            calls[0].ToolName.Should().Be("delete_record");
            calls[0].IsToolCall.Should().BeTrue();
        }

        [TestMethod]
        public async Task InspectAsync_RewindsBody_ForDownstreamProxy()
        {
            const string json = """{"method":"tools/call","params":{"name":"x"}}""";
            var context = CreatePost(json);

            _ = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            context.Request.Body.Position.Should().Be(0);
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var roundTripped = await reader.ReadToEndAsync();
            roundTripped.Should().Be(json);
        }

        [TestMethod]
        public async Task InspectAsync_ToolsList_HasNoToolName()
        {
            const string json = """{"method":"tools/list"}""";
            var context = CreatePost(json);

            var calls = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            calls.Should().ContainSingle();
            calls[0].Method.Should().Be("tools/list");
            calls[0].ToolName.Should().BeNull();
            calls[0].IsToolCall.Should().BeFalse();
        }

        [TestMethod]
        public async Task InspectAsync_NonPost_ReturnsEmpty()
        {
            var context = CreatePost("""{"method":"tools/call","params":{"name":"x"}}""");
            context.Request.Method = HttpMethods.Get;

            var calls = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            calls.Should().BeEmpty();
        }

        [TestMethod]
        public async Task InspectAsync_MalformedJson_ReturnsEmpty_AndRewinds()
        {
            const string json = "{ not valid json";
            var context = CreatePost(json);

            var calls = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            calls.Should().BeEmpty();
            context.Request.Body.Position.Should().Be(0);
        }

        [TestMethod]
        public async Task InspectAsync_BatchArray_ParsesEachMessage()
        {
            const string json = """[{"method":"tools/call","params":{"name":"a"}},{"method":"tools/call","params":{"name":"b"}}]""";
            var context = CreatePost(json);

            var calls = await McpRequestInspector.InspectAsync(context.Request, McpRequestInspector.DefaultMaxInspectBytes, CancellationToken.None);

            calls.Should().HaveCount(2);
            calls.Select(c => c.ToolName).Should().Equal("a", "b");
        }

        private static DefaultHttpContext CreatePost(string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            var context = new DefaultHttpContext();
            context.Request.Method = HttpMethods.Post;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
            return context;
        }
    }
}
