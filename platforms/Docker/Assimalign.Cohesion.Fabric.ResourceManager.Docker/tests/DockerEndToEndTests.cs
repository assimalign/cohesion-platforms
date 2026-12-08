using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Shouldly;
using Xunit;

using Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager.Docker.Tests.TestObjects;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Tests;

public sealed class DockerEndToEndTests
{
    // A small public image that answers HTTP on port 80.
    private const string image = "docker.io/library/nginx:alpine";

    [DockerEngineFact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - End to end: Should run a workload a resource manager deploys, then remove it")]
    public async Task DeployAsync_OnRealEngine_ShouldRunAndRemoveWorkload()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var network = string.Concat("cohesion-e2e-", Guid.NewGuid().ToString("N")[..8]);
        var options = new DockerPlatformOptions { Network = network, ReadyTimeout = TimeSpan.FromMinutes(2) };
        using var engine = new DockerEngineClient(DockerEngineEndpoint.Resolve(null));
        var (manager, platform) = DockerDeployment.Build(engine, options);
        var workload = TestResources.Workload("web", image, new TestWorkloadSpec { Ports = [new WorkloadPort("http", 80)] });
        var selector = DockerWorkloadTemplate.SelectResource(network, DockerDeployment.Application, workload);

        try
        {
            // Act
            var deployed = await manager.DeployAsync(DockerDeployment.Model(workload), cancellation.Token);
            deployed.Diagnostics.ShouldBeEmpty(string.Join(Environment.NewLine, deployed.Diagnostics.Select(static diagnostic => diagnostic.Message)));
            var containers = await engine.ListContainersAsync(selector, cancellation.Token);
            var inspected = await engine.InspectContainerAsync(DockerWorkloadTemplate.GetName(containers.Single())!, cancellation.Token);
            var port = DockerWorkloadTemplate.GetHostPort(inspected!, workload.Properties.Ports[0]);
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var status = port is { } published
                ? (await http.GetAsync(string.Concat("http://127.0.0.1:", published.ToString(CultureInfo.InvariantCulture), "/"), cancellation.Token)).StatusCode
                : default;
            var removed = await manager.DeployAsync(DockerDeployment.Model(Array.Empty<IResource>()), cancellation.Token);
            var remaining = await engine.ListContainersAsync(selector, cancellation.Token);

            // Assert
            deployed.Diagnostics.ShouldBeEmpty();
            inspected!.State!.Running.ShouldBeTrue();
            port.ShouldNotBeNull();
            status.ShouldBe(System.Net.HttpStatusCode.OK);
            removed.Diagnostics.ShouldBeEmpty();
            remaining.ShouldBeEmpty();
        }
        finally
        {
            foreach (var container in await engine.ListContainersAsync(selector, CancellationToken.None))
            {
                await engine.RemoveContainerAsync(container.Id!, CancellationToken.None);
            }

            await engine.RemoveNetworkAsync(network, CancellationToken.None);
            GC.KeepAlive(platform);
        }
    }
}
