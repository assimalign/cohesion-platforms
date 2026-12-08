using System;
using System.Linq;

using Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager.Hosting;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Tests.TestObjects;

/// <summary>
/// A resource manager in process over a Kubernetes platform, and the models the tests deploy to it.
/// </summary>
internal static class KubernetesDeployment
{
    public static readonly ApplicationId Application = new(new TenantId("playground"), "storefront");

    public static KubernetesPlatformOptions FastOptions() => new()
    {
        ReadyTimeout = TimeSpan.FromSeconds(5),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    public static (ResourceManagerHost Manager, KubernetesPlatform Platform) Build(IKubernetesApi api, KubernetesPlatformOptions? options = null)
    {
        options ??= FastOptions();
        KubernetesPlatform.Validate(options);
        var platform = new KubernetesPlatform(api, options, TimeProvider.System);
        var manager = ResourceManagerBuilder.Create().AddPlatform(platform).Build();
        return (manager, platform);
    }

    public static ResourceModel Model(params IResource[] resources)
    {
        return new ResourceModel(Application, [.. resources.Select(static resource => new ResourceDefinition(resource, []))]);
    }

    public static ResourceModel Model(params (IResource Resource, ResourceId[] DependsOn)[] resources)
    {
        return new ResourceModel(Application, [.. resources.Select(static entry => new ResourceDefinition(entry.Resource, entry.DependsOn))]);
    }
}
