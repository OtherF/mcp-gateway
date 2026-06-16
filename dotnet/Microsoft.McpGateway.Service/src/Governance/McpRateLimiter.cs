// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Microsoft.McpGateway.Service.Governance
{
    /// <summary>
    /// Fixed-window, per-user rate limiter built on <see cref="PartitionedRateLimiter"/>. Maintains two
    /// independent partitions per user: a general budget for all requests and a stricter budget for
    /// destructive tool calls. A destructive call consumes only the destructive budget so that a
    /// rejection never wastes a permit from the general budget.
    /// </summary>
    public sealed class McpRateLimiter : IMcpRateLimiter, IDisposable
    {
        private readonly RateLimitingSettings _settings;
        private readonly PartitionedRateLimiter<string>? _general;
        private readonly PartitionedRateLimiter<string>? _destructive;

        public McpRateLimiter(IOptions<RateLimitingSettings> options)
        {
            _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));

            if (!_settings.Enabled)
                return;

            var window = TimeSpan.FromSeconds(Math.Max(1, _settings.WindowSeconds));

            _general = PartitionedRateLimiter.Create<string, string>(key =>
                RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, _settings.PermitsPerWindowPerUser),
                    Window = window,
                    QueueLimit = Math.Max(0, _settings.QueueLimit),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    AutoReplenishment = true
                }));

            _destructive = PartitionedRateLimiter.Create<string, string>(key =>
                RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, _settings.DestructivePermitsPerWindowPerUser),
                    Window = window,
                    QueueLimit = Math.Max(0, _settings.QueueLimit),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    AutoReplenishment = true
                }));
        }

        public int RetryAfterSeconds => Math.Max(1, _settings.WindowSeconds);

        public async ValueTask<bool> TryAcquireAsync(string userKey, bool destructive, CancellationToken cancellationToken)
        {
            if (!_settings.Enabled)
                return true;

            ArgumentException.ThrowIfNullOrEmpty(userKey);

            var limiter = destructive ? _destructive! : _general!;
            using var lease = await limiter.AcquireAsync(userKey, 1, cancellationToken).ConfigureAwait(false);
            return lease.IsAcquired;
        }

        public void Dispose()
        {
            _general?.Dispose();
            _destructive?.Dispose();
        }
    }
}
