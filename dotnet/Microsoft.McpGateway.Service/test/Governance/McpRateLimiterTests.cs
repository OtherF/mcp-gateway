// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.McpGateway.Service.Governance;

namespace Microsoft.McpGateway.Service.Tests.Governance
{
    [TestClass]
    public class McpRateLimiterTests
    {
        [TestMethod]
        public async Task TryAcquireAsync_Disabled_AlwaysAllows()
        {
            using var limiter = new McpRateLimiter(Options.Create(new RateLimitingSettings { Enabled = false }));

            for (var i = 0; i < 50; i++)
                (await limiter.TryAcquireAsync("user", destructive: true, CancellationToken.None)).Should().BeTrue();
        }

        [TestMethod]
        public async Task TryAcquireAsync_GeneralBudget_IsEnforcedPerUser()
        {
            using var limiter = new McpRateLimiter(Options.Create(new RateLimitingSettings
            {
                Enabled = true,
                WindowSeconds = 60,
                PermitsPerWindowPerUser = 2,
                DestructivePermitsPerWindowPerUser = 5
            }));

            (await limiter.TryAcquireAsync("u", false, CancellationToken.None)).Should().BeTrue();
            (await limiter.TryAcquireAsync("u", false, CancellationToken.None)).Should().BeTrue();
            (await limiter.TryAcquireAsync("u", false, CancellationToken.None)).Should().BeFalse();

            // A different user has an independent budget.
            (await limiter.TryAcquireAsync("v", false, CancellationToken.None)).Should().BeTrue();
        }

        [TestMethod]
        public async Task TryAcquireAsync_DestructiveBudget_IsStricterAndIndependent()
        {
            using var limiter = new McpRateLimiter(Options.Create(new RateLimitingSettings
            {
                Enabled = true,
                WindowSeconds = 60,
                PermitsPerWindowPerUser = 100,
                DestructivePermitsPerWindowPerUser = 1
            }));

            (await limiter.TryAcquireAsync("u", destructive: true, CancellationToken.None)).Should().BeTrue();
            (await limiter.TryAcquireAsync("u", destructive: true, CancellationToken.None)).Should().BeFalse();

            // The general budget is untouched by destructive consumption.
            (await limiter.TryAcquireAsync("u", destructive: false, CancellationToken.None)).Should().BeTrue();
        }

        [TestMethod]
        public void RetryAfterSeconds_ReflectsWindow()
        {
            using var limiter = new McpRateLimiter(Options.Create(new RateLimitingSettings { Enabled = true, WindowSeconds = 30 }));

            limiter.RetryAfterSeconds.Should().Be(30);
        }
    }
}
