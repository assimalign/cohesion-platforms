using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using k8s;
using k8s.Models;
using Shouldly;
using Xunit;

using Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;
using Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Tests.TestObjects;
using Assimalign.Cohesion.Fabric.ResourceManager.Hosting;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Tests;

public sealed class KubernetesEndToEndTests
{
    // A small public image that answers HTTP on port 80.
    private const string image = "docker.io/library/nginx:alpine";

    [KubernetesClusterFact(DisplayName = "Cohesion Test [Fabric.Kubernetes.ResourceManager] - End to end: Should run a workload a resource manager deploys, then remove it")]
    public async Task DeployAsync_OnRealCluster_ShouldRunAndRemoveWorkload()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var options = new KubernetesPlatformOptions
        {
            Context = Environment.GetEnvironmentVariable(KubernetesClusterFactAttribute.ContextVariable),
            Namespace = string.Concat("cohesion-e2e-", Guid.NewGuid().ToString("N")[..8]),
            ReadyTimeout = TimeSpan.FromMinutes(3),
        };
        using var platform = KubernetesPlatform.Create(options);
        var manager = ResourceManagerBuilder.Create().AddPlatform(platform).Build();
        using var client = new k8s.Kubernetes(KubernetesApi.ResolveConfiguration(options));
        var workload = new WorkloadResource("web", image)
        {
            Spec = new WorkloadSpec { Ports = [new WorkloadPort("http", 80)], Readiness = new WorkloadProbe("http", "/") },
        };

        try
        {
            // Act
            var deployed = await manager.DeployAsync(KubernetesDeployment.Model(workload), cancellation.Token);
            var deployment = await client.AppsV1.ReadNamespacedDeploymentAsync("storefront-web", options.Namespace, cancellationToken: cancellation.Token);
            var service = await client.CoreV1.ReadNamespacedServiceAsync("storefront-web", options.Namespace, cancellationToken: cancellation.Token);
            var removed = await manager.DeployAsync(KubernetesDeployment.Model(Array.Empty<IResource>()), cancellation.Token);
            var remaining = await client.AppsV1.ListNamespacedDeploymentAsync(options.Namespace, cancellationToken: cancellation.Token);

            // Assert
            deployed.Diagnostics.ShouldBeEmpty(string.Join(Environment.NewLine, deployed.Diagnostics.Select(static diagnostic => diagnostic.Message)));
            deployment.Status.ReadyReplicas.ShouldBe(1);
            service.Spec.Ports.ShouldHaveSingleItem().Port.ShouldBe(80);
            removed.Diagnostics.ShouldBeEmpty();
            remaining.Items.ShouldBeEmpty();
        }
        finally
        {
            await client.CoreV1.DeleteNamespaceAsync(options.Namespace, cancellationToken: CancellationToken.None);
        }
    }
}
