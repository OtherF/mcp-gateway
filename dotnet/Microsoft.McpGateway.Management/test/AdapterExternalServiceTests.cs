// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.McpGateway.Management.Authorization;
using Microsoft.McpGateway.Management.Contracts;
using Microsoft.McpGateway.Management.Deployment;
using Microsoft.McpGateway.Management.Service;
using Microsoft.McpGateway.Management.Store;
using Moq;

namespace Microsoft.McpGateway.Management.Tests
{
    [TestClass]
    public class AdapterExternalServiceTests
    {
        private const string ExternalUrl = "https://contoso.crm.dynamics.com/mcp";

        private readonly Mock<IAdapterDeploymentManager> _deploymentManagerMock;
        private readonly Mock<IAdapterResourceStore> _storeMock;
        private readonly Mock<IPermissionProvider> _permissionProviderMock;
        private readonly Mock<ILogger<AdapterManagementService>> _loggerMock;
        private readonly AdapterManagementService _service;
        private readonly ClaimsPrincipal _accessContext;

        public AdapterExternalServiceTests()
        {
            _deploymentManagerMock = new Mock<IAdapterDeploymentManager>();
            _storeMock = new Mock<IAdapterResourceStore>();
            _permissionProviderMock = new Mock<IPermissionProvider>();
            _loggerMock = new Mock<ILogger<AdapterManagementService>>();
            _permissionProviderMock.Setup(x => x.CheckAccessAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<IManagedResource>(), It.IsAny<Operation>()))
                .ReturnsAsync(true);
            _service = new AdapterManagementService(_deploymentManagerMock.Object, _storeMock.Object, _permissionProviderMock.Object, _loggerMock.Object);
            _accessContext = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "user1")]));
        }

        // ----- Contract validation -----

        [TestMethod]
        public void Validate_External_WithValidUrl_IsValid()
        {
            var data = new AdapterData { Name = "d365", ExternalUrl = ExternalUrl };

            data.IsExternal.Should().BeTrue();
            Validate(data).Should().BeEmpty();
        }

        [TestMethod]
        public void Validate_External_WithNonHttpUrl_IsInvalid()
        {
            var data = new AdapterData { Name = "d365", ExternalUrl = "ftp://contoso/mcp" };

            Validate(data).Should().ContainSingle()
                .Which.MemberNames.Should().Contain(nameof(AdapterData.ExternalUrl));
        }

        [TestMethod]
        public void Validate_Container_WithoutImage_IsInvalid()
        {
            var data = new AdapterData { Name = "local" };

            var members = Validate(data).SelectMany(r => r.MemberNames).ToList();
            members.Should().Contain(nameof(AdapterData.ImageName));
            members.Should().Contain(nameof(AdapterData.ImageVersion));
        }

        [TestMethod]
        public void Validate_Container_WithImage_IsValid()
        {
            var data = new AdapterData { Name = "local", ImageName = "image", ImageVersion = "v1" };

            data.IsExternal.Should().BeFalse();
            Validate(data).Should().BeEmpty();
        }

        // ----- Service behaviour -----

        [TestMethod]
        public async Task CreateAsync_External_SkipsDeployment_AndStores()
        {
            var request = new AdapterData { Name = "d365", ExternalUrl = ExternalUrl };
            _storeMock.Setup(x => x.TryGetAsync("d365", It.IsAny<CancellationToken>())).ReturnsAsync((AdapterResource?)null);

            var result = await _service.CreateAsync(_accessContext, request, CancellationToken.None);

            result.IsExternal.Should().BeTrue();
            result.ExternalUrl.Should().Be(ExternalUrl);
            _deploymentManagerMock.Verify(x => x.CreateDeploymentAsync(It.IsAny<AdapterData>(), It.IsAny<ResourceType>(), It.IsAny<CancellationToken>()), Times.Never);
            _storeMock.Verify(x => x.UpsertAsync(It.IsAny<AdapterResource>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [TestMethod]
        public async Task CreateAsync_External_WithInvalidUrl_Throws()
        {
            var request = new AdapterData { Name = "d365", ExternalUrl = "ftp://bad" };
            _storeMock.Setup(x => x.TryGetAsync("d365", It.IsAny<CancellationToken>())).ReturnsAsync((AdapterResource?)null);

            Func<Task> act = () => _service.CreateAsync(_accessContext, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("ExternalUrl must be an absolute http(s) URL.");
        }

        [TestMethod]
        public async Task UpdateAsync_External_SkipsDeployment()
        {
            var existing = AdapterResource.Create(new AdapterData { Name = "d365", ExternalUrl = ExternalUrl, Description = "old" }, "user1", DateTimeOffset.UtcNow);
            var request = new AdapterData { Name = "d365", ExternalUrl = ExternalUrl, Description = "new" };
            _storeMock.Setup(x => x.TryGetAsync("d365", It.IsAny<CancellationToken>())).ReturnsAsync(existing);

            var result = await _service.UpdateAsync(_accessContext, request, CancellationToken.None);

            result.Description.Should().Be("new");
            _deploymentManagerMock.Verify(x => x.UpdateDeploymentAsync(It.IsAny<AdapterData>(), It.IsAny<ResourceType>(), It.IsAny<CancellationToken>()), Times.Never);
            _storeMock.Verify(x => x.UpsertAsync(It.IsAny<AdapterResource>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [TestMethod]
        public async Task UpdateAsync_ChangingHostingMode_Throws()
        {
            var existing = AdapterResource.Create(new AdapterData { Name = "d365", ExternalUrl = ExternalUrl }, "user1", DateTimeOffset.UtcNow);
            var request = new AdapterData { Name = "d365", ImageName = "image", ImageVersion = "v1" };
            _storeMock.Setup(x => x.TryGetAsync("d365", It.IsAny<CancellationToken>())).ReturnsAsync(existing);

            Func<Task> act = () => _service.UpdateAsync(_accessContext, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*hosting mode*");
        }

        [TestMethod]
        public async Task DeleteAsync_External_SkipsDeploymentDelete()
        {
            var existing = AdapterResource.Create(new AdapterData { Name = "d365", ExternalUrl = ExternalUrl }, "user1", DateTimeOffset.UtcNow);
            _storeMock.Setup(x => x.TryGetAsync("d365", It.IsAny<CancellationToken>())).ReturnsAsync(existing);

            await _service.DeleteAsync(_accessContext, "d365", CancellationToken.None);

            _storeMock.Verify(x => x.DeleteAsync("d365", It.IsAny<CancellationToken>()), Times.Once);
            _deploymentManagerMock.Verify(x => x.DeleteDeploymentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private static IList<ValidationResult> Validate(AdapterData data) =>
            data.Validate(new ValidationContext(data)).ToList();
    }
}
