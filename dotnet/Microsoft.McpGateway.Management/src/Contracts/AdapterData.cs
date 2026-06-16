// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json.Serialization;

namespace Microsoft.McpGateway.Management.Contracts
{
    /// <summary>
    /// This class represents the data for an adapter, including its name, image details, environment variables, and description.
    /// </summary>
    /// <remarks>
    /// An adapter is hosted in one of two ways:
    /// <list type="bullet">
    /// <item><description><b>Container-hosted</b> (default): the gateway deploys a container image
    /// (<see cref="ImageName"/>/<see cref="ImageVersion"/>) into Kubernetes.</description></item>
    /// <item><description><b>External</b>: the gateway proxies to an existing, externally-hosted MCP
    /// server addressed by <see cref="ExternalUrl"/> and deploys nothing. Useful for third-party
    /// servers (e.g. D365, Envoy) that the operator does not run themselves.</description></item>
    /// </list>
    /// </remarks>
    public class AdapterData : IValidatableObject
    {
        /// <summary>
        /// The name of the adapter. It must contain only lowercase letters, numbers, and dashes.
        /// </summary>
        [JsonPropertyOrder(1)]
        [RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Name must contain only lowercase letters, numbers and dashes.")]
        public required string Name { get; set; }

        /// <summary>
        /// The name of the container image associated with the adapter. Required for container-hosted
        /// adapters; ignored (and may be null) when <see cref="ExternalUrl"/> is set.
        /// </summary>
        [JsonPropertyOrder(2)]
        [RegularExpression(@"^[a-z0-9]+([._/-][a-z0-9]+)*$", ErrorMessage = "ImageName must be a valid container image path component (lowercase alphanumeric, dots, dashes, slashes; no '..' or leading/trailing special chars).")]
        public string? ImageName { get; set; }

        /// <summary>
        /// The version of the container image associated with the adapter. Required for container-hosted
        /// adapters; ignored (and may be null) when <see cref="ExternalUrl"/> is set.
        /// </summary>
        [JsonPropertyOrder(3)]
        [RegularExpression(@"^[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}$", ErrorMessage = "ImageVersion must be a valid container image tag.")]
        public string? ImageVersion { get; set; }

        /// <summary>
        /// Environment key variables in M3 service for the adapter.
        /// </summary>
        [JsonPropertyOrder(4)]
        public Dictionary<string, string> EnvironmentVariables { get; set; } = [];

        /// <summary>
        /// Replica count for the adapter.
        /// </summary>
        [JsonPropertyOrder(5)]
        public int ReplicaCount { get; set; } = 1;

        /// <summary>
        /// A description of the adapter.
        /// </summary>
        [JsonPropertyOrder(6)]
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Indicates whether to use workload identity for the deployed adapter instance. Default is false.
        /// </summary>
        [JsonPropertyOrder(7)]
        public bool UseWorkloadIdentity { get; set; } = false;

        /// <summary>
        /// Optional list of roles allowed to access this adapter besides the creator and admins.
        /// </summary>
        [JsonPropertyOrder(8)]
        public IList<string> RequiredRoles { get; set; } = [];

        /// <summary>
        /// When set, the adapter is treated as <b>external</b>: the gateway proxies MCP traffic to this
        /// absolute http(s) URL (e.g. <c>https://contoso.crm.dynamics.com/mcp</c>) and does not create
        /// any Kubernetes deployment. Mutually exclusive with <see cref="ImageName"/>/<see cref="ImageVersion"/>.
        /// </summary>
        [JsonPropertyOrder(20)]
        public string? ExternalUrl { get; set; }

        /// <summary>
        /// Optional headers injected on outbound requests to an external MCP server (for example an
        /// <c>Authorization: Bearer ...</c> token or an <c>x-api-key</c>). Only applied when
        /// <see cref="ExternalUrl"/> is set. These values are never forwarded for container-hosted adapters.
        /// </summary>
        [JsonPropertyOrder(21)]
        public Dictionary<string, string> ExternalHeaders { get; set; } = [];

        /// <summary>
        /// Optional per-tool governance policy enforced by the data-plane proxy. When null or disabled,
        /// any caller with adapter read access may invoke any tool (legacy behaviour).
        /// </summary>
        [JsonPropertyOrder(22)]
        public ToolAccessControl? ToolAccess { get; set; }

        /// <summary>
        /// True when the adapter proxies to an external MCP server rather than a gateway-deployed container.
        /// </summary>
        [JsonIgnore]
        public bool IsExternal => !string.IsNullOrWhiteSpace(ExternalUrl);

        public AdapterData(
            string name,
            string? imageName = null,
            string? imageVersion = null,
            Dictionary<string, string>? environmentVariables = null,
            int? replicaCount = 1,
            string description = "",
            bool useWorkloadIdentity = false,
            IEnumerable<string>? requiredRoles = null,
            string? externalUrl = null,
            Dictionary<string, string>? externalHeaders = null,
            ToolAccessControl? toolAccess = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            Name = name;
            ImageName = imageName;
            ImageVersion = imageVersion;
            ExternalUrl = externalUrl;
            EnvironmentVariables = environmentVariables ?? [];
            ExternalHeaders = externalHeaders ?? [];
            ReplicaCount = replicaCount ?? 1;
            Description = description;
            UseWorkloadIdentity = useWorkloadIdentity;
            RequiredRoles = requiredRoles?.Where(static role => !string.IsNullOrWhiteSpace(role)).Select(static role => role.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
            ToolAccess = toolAccess;
        }

        public AdapterData() { }

        /// <summary>
        /// Enforces the container-vs-external invariant: an external adapter must carry a valid absolute
        /// http(s) URL, while a container-hosted adapter must carry both an image name and version.
        /// </summary>
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (IsExternal)
            {
                if (!Uri.TryCreate(ExternalUrl, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    yield return new ValidationResult(
                        "ExternalUrl must be an absolute http(s) URL.",
                        [nameof(ExternalUrl)]);
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(ImageName))
                {
                    yield return new ValidationResult(
                        "ImageName is required unless ExternalUrl is set.",
                        [nameof(ImageName)]);
                }

                if (string.IsNullOrWhiteSpace(ImageVersion))
                {
                    yield return new ValidationResult(
                        "ImageVersion is required unless ExternalUrl is set.",
                        [nameof(ImageVersion)]);
                }
            }
        }
    }
}
