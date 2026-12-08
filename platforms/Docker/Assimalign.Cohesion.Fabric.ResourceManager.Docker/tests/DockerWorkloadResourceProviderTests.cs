using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Shouldly;
using Xunit;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager.Docker.Tests.TestObjects;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Tests;

public sealed class DockerWorkloadResourceProviderTests
{
    private const string image = "registry.example/storefront:1";

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should run one container per replica with the runtime contract")]
    public async Task DeployAsync_WithImageWorkload_ShouldRunContainersWithRuntimeContract()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        var workload = TestResources.Workload("web", image, new TestWorkloadSpec {
                Replicas = 2,
                Ports = [new WorkloadPort("http", 8080)],
                Settings = new Dictionary<string, ResourceValue<string>> { ["Greeting"] = new ResourceValue<string>.Literal("hello") },
            });

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(workload));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Revision.ShouldBe(1);
        engine.Networks.ShouldContain("cohesion");
        engine.Pulled.ShouldBe([image]);
        engine.Containers.Count.ShouldBe(2);
        foreach (var container in engine.Containers)
        {
            container.State.ShouldBe("running");
            container.Request.Image.ShouldBe(image);
            container.Request.HostConfig!.Init.ShouldBe(true);
            container.Request.NetworkingConfig!.EndpointsConfig!["cohesion"].Aliases.ShouldBe(["storefront-web"]);
            container.Labels["com.assimalign.cohesion.application"].ShouldBe("storefront");
            container.Labels["com.assimalign.cohesion.resource"].ShouldBe("web");
            container.GetEnvironment("COHESION_APPLICATION").ShouldBe("storefront");
            container.GetEnvironment("COHESION_PLATFORM").ShouldBe("docker");
            container.GetEnvironment("COHESION_ENDPOINT_HTTP_PORT").ShouldBe("8080");
            container.GetEnvironment("COHESION_CONFIG__Greeting").ShouldBe("hello");
        }
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should leave the containers alone when nothing changed")]
    public async Task DeployAsync_Unchanged_ShouldKeepContainers()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));
        var before = engine.Containers.Select(static container => container.Name).ToArray();

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Revision.ShouldBe(2);
        engine.Containers.Select(static container => container.Name).ShouldBe(before);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should keep the running containers when the replica count grows")]
    public async Task DeployAsync_ReplicasGrow_ShouldKeepContainers()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image, new TestWorkloadSpec { Replicas = 1 })));
        var before = engine.Containers.ShouldHaveSingleItem().Name;

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image, new TestWorkloadSpec { Replicas = 3 })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Containers.Count.ShouldBe(3);
        engine.Containers.Select(static container => container.Name).ShouldContain(before);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should replace the containers when a setting changes")]
    public async Task DeployAsync_SettingChanged_ShouldReplaceContainers()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        await manager.DeployAsync(DockerDeployment.Model(Workload("one")));
        var before = engine.Containers.ShouldHaveSingleItem().Name;

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(Workload("two")));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var after = engine.Containers.ShouldHaveSingleItem();
        after.Name.ShouldNotBe(before);
        after.GetEnvironment("COHESION_CONFIG__Value").ShouldBe("two");

        static WorkloadResource Workload(string value) => TestResources.Workload("web", image, new TestWorkloadSpec
        {
            Settings = new Dictionary<string, ResourceValue<string>> { ["Value"] = new ResourceValue<string>.Literal(value) },
        });
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should fail with the engine's reason and the container's output")]
    public async Task DeployAsync_ContainerExits_ShouldFailWithReasonAndOutput()
    {
        // Arrange
        var engine = new FakeDockerEngine
        {
            Started = static container =>
            {
                container.State = "exited";
                container.ExitCode = 3;
                container.Logs = "Unhandled exception: no database";
            },
        };
        var (manager, _) = DockerDeployment.Build(engine);

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Revision.ShouldBe(0);
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Severity.ShouldBe(ResourceDiagnosticSeverity.Error);
        diagnostic.Code.ShouldBe("WorkloadFailed");
        diagnostic.Message.ShouldContain("exited with code 3", Case.Sensitive);
        diagnostic.Message.ShouldContain("no database", Case.Sensitive);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should fail a program workload no image is bound to")]
    public async Task DeployAsync_ProgramWithoutImage_ShouldFail()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Program("web", "src/Web/Web.csproj", "Storefront.Web")));

        // Assert
        result.Revision.ShouldBe(0);
        result.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("ImageUnbound");
        engine.Containers.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should run a program workload as the image bound to its program")]
    public async Task DeployAsync_ProgramWithBoundImage_ShouldRunImage()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var options = DockerDeployment.FastOptions();
        options.ProgramImages["Storefront.Web"] = image;
        var (manager, _) = DockerDeployment.Build(engine, options);

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Program("web", "src/Web/Web.csproj", "Storefront.Web")));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Containers.ShouldHaveSingleItem().Request.Image.ShouldBe(image);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should hand a workload the output of the workload it reads")]
    public async Task DeployAsync_SettingFromOutput_ShouldResolveOutput()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        var api = TestResources.Workload("api", image, new TestWorkloadSpec { Ports = [new WorkloadPort("http", 8080)] });
        var reference = new ResourceOutputReference(DockerDeployment.Application.Tenant.Name, DockerDeployment.Application.Name, api.Id, "url");
        var web = TestResources.Workload("web", image, new TestWorkloadSpec { Settings = new Dictionary<string, ResourceValue<string>> { ["Api:Url"] = new ResourceValue<string>.Output(reference) } });

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model((api, []), (web, [api.Id])));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Containers.Single(static container => container.Labels["com.assimalign.cohesion.resource"] == "web")
            .GetEnvironment("COHESION_CONFIG__Api__Url").ShouldBe("http://storefront-api:8080");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should remove the containers of a workload the model no longer has")]
    public async Task DeployAsync_WorkloadRemoved_ShouldRemoveContainers()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image), TestResources.Workload("worker", image)));

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Containers.ShouldHaveSingleItem().Labels["com.assimalign.cohesion.resource"].ShouldBe("web");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should mount a volume the model declares")]
    public async Task DeployAsync_WithVolume_ShouldCreateAndMountVolume()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        var volume = TestResources.Volume("data", new TestVolumeSpec { CapacityBytes = 1024 * 1024 });
        var workload = TestResources.Workload("db", image, new TestWorkloadSpec { Mounts = [new WorkloadMount(volume.Id, "/var/data")] });

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model((volume, []), (workload, [volume.Id])));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Volumes.Keys.ShouldBe(["storefront-data"]);
        var mount = engine.Containers.ShouldHaveSingleItem().Request.HostConfig!.Mounts.ShouldHaveSingleItem();
        mount.Source.ShouldBe("storefront-data");
        mount.Target.ShouldBe("/var/data");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should keep a retained volume the model no longer has")]
    public async Task DeployAsync_RetainedVolumeRemoved_ShouldKeepVolume()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        await manager.DeployAsync(DockerDeployment.Model(
            TestResources.Volume("kept", new TestVolumeSpec { CapacityBytes = 1, Reclaim = VolumeReclaim.Retain }),
            TestResources.Volume("dropped", new TestVolumeSpec { CapacityBytes = 1 })));

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        engine.Volumes.Keys.ShouldBe(["storefront-kept"]);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should warn that a workload's identity is not applied")]
    public async Task DeployAsync_WithIdentity_ShouldWarn()
    {
        // Arrange
        var engine = new FakeDockerEngine();
        var (manager, _) = DockerDeployment.Build(engine);
        var workload = TestResources.Workload("web", image, new TestWorkloadSpec { Identity = new ResourceId("web", new ResourceCategory("cohesion.identity", "identity")) });

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(workload));

        // Assert
        result.Revision.ShouldBe(1);
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Severity.ShouldBe(ResourceDiagnosticSeverity.Warning);
        diagnostic.Code.ShouldBe("IdentityNotApplied");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - DeployAsync: Should record a workload that is not running in time as pending")]
    public async Task DeployAsync_NotRunningInTime_ShouldRecordPending()
    {
        // Arrange
        var engine = new FakeDockerEngine { Started = static container => container.State = "created" };
        var options = DockerDeployment.FastOptions();
        options.ReadyTimeout = TimeSpan.FromMilliseconds(50);
        var (manager, _) = DockerDeployment.Build(engine, options);

        // Act
        var result = await manager.DeployAsync(DockerDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Revision.ShouldBe(1);
        result.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("WorkloadNotReady");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Docker] - GetObjectName: Should keep a long name's start and its hash")]
    public void GetObjectName_LongName_ShouldTruncateWithHash()
    {
        // Arrange
        var application = new ApplicationId(new TenantId("playground"), new string('a', 40));

        // Act
        var name = Platforms.Internal.PlatformWorkload.GetObjectName(application, new string('b', 40));

        // Assert
        name.Length.ShouldBe(63);
        name.ShouldStartWith(new string('a', 40) + "-");
        DockerWorkloadTemplate.GetContainerName(name, new string('0', 16), 1).ShouldEndWith("-00000000-1");
    }
}
