using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using k8s.Models;
using Shouldly;
using Xunit;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Tests.TestObjects;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Tests;

public sealed class KubernetesWorkloadResourceProviderTests
{
    private const string image = "registry.example/storefront:1";

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should apply a Deployment and a Service with the runtime contract")]
    public async Task DeployAsync_WithImageWorkload_ShouldApplyDeploymentAndService()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        var workload = TestResources.Workload("web", image, new TestWorkloadSpec {
                Replicas = 2,
                Ports = [new WorkloadPort("http", 8080)],
                Settings = new Dictionary<string, ResourceValue<string>> { ["Greeting"] = new ResourceValue<string>.Literal("hello") },
                Readiness = new WorkloadProbe("http", "/health"),
            });

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(workload));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Revision.ShouldBe(1);
        api.NamespaceApplies.ShouldBeGreaterThan(0);
        var deployment = api.Get<V1Deployment>("storefront-web").ShouldNotBeNull();
        deployment.Spec.Replicas.ShouldBe(2);
        deployment.Metadata.Labels["app.kubernetes.io/managed-by"].ShouldBe("cohesion");
        deployment.Spec.Selector.MatchLabels.ShouldNotContainKey("cohesion.assimalign.com/tenant");
        var pod = deployment.Spec.Template.Spec;
        pod.ShareProcessNamespace.ShouldBe(true);
        var container = pod.Containers.ShouldHaveSingleItem();
        container.Image.ShouldBe(image);
        container.ReadinessProbe.HttpGet.Path.ShouldBe("/health");
        var environment = container.Env.ToDictionary(static variable => variable.Name, static variable => variable.Value);
        environment["COHESION_APPLICATION"].ShouldBe("storefront");
        environment["COHESION_PLATFORM"].ShouldBe("kubernetes");
        environment["COHESION_ENDPOINT_HTTP_PORT"].ShouldBe("8080");
        environment["COHESION_CONFIG__Greeting"].ShouldBe("hello");
        var service = api.Get<V1Service>("storefront-web").ShouldNotBeNull();
        service.Spec.Ports.ShouldHaveSingleItem().TargetPort.Value.ShouldBe("http");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should roll a Deployment out one pod at a time with none down")]
    public async Task DeployAsync_Deployment_ShouldRollOutOnePodAtATime()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image, new TestWorkloadSpec { Replicas = 4 })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var strategy = api.Get<V1Deployment>("storefront-web").ShouldNotBeNull().Spec.Strategy;
        strategy.Type.ShouldBe("RollingUpdate");
        strategy.RollingUpdate.MaxSurge.Value.ShouldBe("1");
        strategy.RollingUpdate.MaxUnavailable.Value.ShouldBe("0");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should update a StatefulSet one pod at a time, in order")]
    public async Task DeployAsync_StatefulSet_ShouldUpdateOnePodAtATime()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("db", image, new TestWorkloadSpec { Replicas = 4, Stateful = true })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var spec = api.Get<V1StatefulSet>("storefront-db").ShouldNotBeNull().Spec;
        spec.PodManagementPolicy.ShouldBe("OrderedReady");
        spec.UpdateStrategy.Type.ShouldBe("RollingUpdate");
        spec.UpdateStrategy.RollingUpdate.Partition.ShouldBe(0);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should scale a Deployment without replacing its pods")]
    public async Task DeployAsync_ReplicasChanged_ShouldScaleWithoutNewTemplate()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image, new TestWorkloadSpec { Replicas = 2 })));
        var before = api.Get<V1Deployment>("storefront-web")!.Spec.Template.Metadata.Annotations[KubernetesWorkloadTemplate.WorkloadHashKey];

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image, new TestWorkloadSpec { Replicas = 4 })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var deployment = api.Get<V1Deployment>("storefront-web")!;
        deployment.Spec.Replicas.ShouldBe(4);
        deployment.Spec.Template.Metadata.Annotations[KubernetesWorkloadTemplate.WorkloadHashKey].ShouldBe(before);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should apply nothing again when nothing changed")]
    public async Task DeployAsync_Unchanged_ShouldNotApplyAgain()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        var workload = TestResources.Workload("web", image, new TestWorkloadSpec { Ports = [new WorkloadPort("http", 8080)] });
        await manager.DeployAsync(KubernetesDeployment.Model(workload));
        var applied = api.Applied.Count;

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(workload));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Revision.ShouldBe(2);
        api.Applied.Count.ShouldBe(applied);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should apply the Deployment again when a setting changes")]
    public async Task DeployAsync_SettingChanged_ShouldApplyAgain()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image)));
        var before = api.Get<V1Deployment>("storefront-web")!.Metadata.Annotations[KubernetesWorkloadTemplate.WorkloadHashKey];
        var changed = TestResources.Workload("web", image, new TestWorkloadSpec { Settings = new Dictionary<string, ResourceValue<string>> { ["Greeting"] = new ResourceValue<string>.Literal("hi") } });

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(changed));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var deployment = api.Get<V1Deployment>("storefront-web")!;
        deployment.Metadata.Annotations[KubernetesWorkloadTemplate.WorkloadHashKey].ShouldNotBe(before);
        deployment.Metadata.Generation.ShouldBe(2);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should fail with the kubelet's reason when a pod cannot run")]
    public async Task DeployAsync_PodCannotPull_ShouldFailWithReason()
    {
        // Arrange
        var api = new FakeKubernetesApi { Ready = false, PodWaitingReason = "ImagePullBackOff" };
        var (manager, _) = KubernetesDeployment.Build(api);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Revision.ShouldBe(0);
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Severity.ShouldBe(ResourceDiagnosticSeverity.Error);
        diagnostic.Code.ShouldBe("WorkloadFailed");
        diagnostic.Message.ShouldContain("ImagePullBackOff: pull access denied", Case.Sensitive);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should record a workload that is not ready in time as pending")]
    public async Task DeployAsync_NotReadyInTime_ShouldRecordPending()
    {
        // Arrange
        var api = new FakeKubernetesApi { Ready = false };
        var options = KubernetesDeployment.FastOptions();
        options.ReadyTimeout = TimeSpan.FromMilliseconds(50);
        var (manager, _) = KubernetesDeployment.Build(api, options);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Revision.ShouldBe(1);
        result.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("WorkloadNotReady");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should run a stateful workload as a StatefulSet and remove its earlier Deployment")]
    public async Task DeployAsync_BecomesStateful_ShouldReplaceDeploymentWithStatefulSet()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("db", image)));

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("db", image, new TestWorkloadSpec { Stateful = true })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        api.Get<V1Deployment>("storefront-db").ShouldBeNull();
        api.Get<V1StatefulSet>("storefront-db").ShouldNotBeNull().Spec.ServiceName.ShouldBe("storefront-db");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should run a one-shot workload as a Job and run a new Job when it changes")]
    public async Task DeployAsync_OneShotChanged_ShouldReplaceJob()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("migrate", image, new TestWorkloadSpec { OneShot = true })));
        var first = api.Get<V1Job>("storefront-migrate").ShouldNotBeNull();
        first.Spec.Template.Spec.RestartPolicy.ShouldBe("Never");

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("migrate", "registry.example/storefront:2", new TestWorkloadSpec { OneShot = true })));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        api.Deleted.ShouldContain((typeof(V1Job), "storefront-migrate"));
        api.Get<V1Job>("storefront-migrate").ShouldNotBeNull().Spec.Template.Spec.Containers[0].Image.ShouldBe("registry.example/storefront:2");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should apply a claim for a volume and mount it")]
    public async Task DeployAsync_WithVolume_ShouldApplyClaimAndMountIt()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var options = KubernetesDeployment.FastOptions();
        options.StorageClass = "standard";
        var (manager, _) = KubernetesDeployment.Build(api, options);
        var volume = TestResources.Volume("data", new TestVolumeSpec { CapacityBytes = 1024 * 1024, AccessMode = VolumeAccessMode.ReadWriteMany });
        var workload = TestResources.Workload("db", image, new TestWorkloadSpec { Mounts = [new WorkloadMount(volume.Id, "/var/data")] });

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model((volume, []), (workload, [volume.Id])));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var claim = api.Get<V1PersistentVolumeClaim>("storefront-data").ShouldNotBeNull();
        claim.Spec.AccessModes.ShouldBe(["ReadWriteMany"]);
        claim.Spec.StorageClassName.ShouldBe("standard");
        claim.Spec.Resources.Requests["storage"].ToString().ShouldBe("1048576");
        var pod = api.Get<V1Deployment>("storefront-db")!.Spec.Template.Spec;
        pod.Volumes.ShouldHaveSingleItem().PersistentVolumeClaim.ClaimName.ShouldBe("storefront-data");
        pod.Containers[0].VolumeMounts.ShouldHaveSingleItem().MountPath.ShouldBe("/var/data");
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should delete what a removed resource left and keep a retained claim")]
    public async Task DeployAsync_ResourcesRemoved_ShouldDeleteObjectsAndKeepRetainedClaim()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);
        await manager.DeployAsync(KubernetesDeployment.Model(
            TestResources.Workload("web", image, new TestWorkloadSpec { Ports = [new WorkloadPort("http", 8080)] }),
            TestResources.Volume("kept", new TestVolumeSpec { CapacityBytes = 1, Reclaim = VolumeReclaim.Retain }),
            TestResources.Volume("dropped", new TestVolumeSpec { CapacityBytes = 1 })));

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("other", image)));

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        api.Get<V1Deployment>("storefront-web").ShouldBeNull();
        api.Get<V1Service>("storefront-web").ShouldBeNull();
        api.All<V1PersistentVolumeClaim>().Select(static claim => claim.Metadata.Name).ShouldBe(["storefront-kept"]);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should fail with the API server's answer when it refuses an apply")]
    public async Task DeployAsync_ApplyRefused_ShouldFailWithAnswer()
    {
        // Arrange
        var api = new FakeKubernetesApi { RefuseApply = HttpStatusCode.UnprocessableEntity };
        var (manager, _) = KubernetesDeployment.Build(api);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Workload("web", image)));

        // Assert
        result.Revision.ShouldBe(0);
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("ApiCallFailed");
        diagnostic.Message.ShouldContain("field is immutable", Case.Sensitive);
    }

    [Fact(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - DeployAsync: Should fail a program workload no image is bound to")]
    public async Task DeployAsync_ProgramWithoutImage_ShouldFail()
    {
        // Arrange
        var api = new FakeKubernetesApi();
        var (manager, _) = KubernetesDeployment.Build(api);

        // Act
        var result = await manager.DeployAsync(KubernetesDeployment.Model(TestResources.Program("web", "src/Web/Web.csproj", "Storefront.Web")));

        // Assert
        result.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("ImageUnbound");
        api.Applied.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Cohesion Test [Fabric.ResourceManager.Kubernetes] - Validate: Should refuse a namespace that is not a DNS label")]
    [InlineData("")]
    [InlineData("Cohesion")]
    [InlineData("-cohesion")]
    [InlineData("co_hesion")]
    public void Validate_InvalidNamespace_ShouldThrow(string ns)
    {
        // Arrange
        var options = new KubernetesPlatformOptions { Namespace = ns };

        // Act
        var action = () => KubernetesPlatform.Validate(options);

        // Assert
        action.ShouldThrow<ArgumentException>();
    }
}
