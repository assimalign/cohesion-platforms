using System;
using System.Linq;

using Assimalign.Cohesion.Fabric.Docker.ResourceManager.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager.Hosting;

namespace Assimalign.Cohesion.Fabric.Docker.ResourceManager.Tests.TestObjects;

/// <summary>
/// A resource manager in process over a Docker platform, and the models the tests deploy to it.
/// </summary>
internal static class DockerDeployment
{
    public static readonly ApplicationId Application = new(new TenantId("playground"), "storefront");

    public static DockerPlatformOptions FastOptions() => new()
    {
        ReadyTimeout = TimeSpan.FromSeconds(5),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    public static (ResourceManagerHost Manager, DockerPlatform Platform) Build(IDockerEngine engine, DockerPlatformOptions? options = null)
    {
        options ??= FastOptions();
        DockerPlatform.Validate(options);
        var platform = new DockerPlatform(engine, options, TimeProvider.System);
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
