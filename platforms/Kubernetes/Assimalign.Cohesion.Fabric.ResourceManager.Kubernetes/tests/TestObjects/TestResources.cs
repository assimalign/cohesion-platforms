using System;
using System.Collections.Generic;

using Assimalign.Cohesion.Fabric.Storage.ResourceModel;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Tests.TestObjects;

/// <summary>
/// Builds the workloads and volumes the tests deploy, from one initializer each.
/// </summary>
internal static class TestResources
{
    public static WorkloadResource Workload(ResourceName name, string image, TestWorkloadSpec? spec = null)
    {
        var workload = new WorkloadResource(name);
        workload.Properties.Image = image;
        Apply(workload.Properties, spec ?? new TestWorkloadSpec());
        return workload;
    }

    public static WorkloadResource Program(ResourceName name, string projectPath, string assemblyName, TestWorkloadSpec? spec = null)
    {
        var workload = new WorkloadResource(name);
        workload.Properties.Program = new ProgramInfo { ProjectPath = projectPath, AssemblyName = assemblyName };
        Apply(workload.Properties, spec ?? new TestWorkloadSpec());
        return workload;
    }

    public static VolumeResource Volume(ResourceName name, TestVolumeSpec spec)
    {
        var volume = new VolumeResource(name);
        volume.Properties.CapacityBytes = spec.CapacityBytes;
        volume.Properties.AccessMode = spec.AccessMode;
        volume.Properties.Reclaim = spec.Reclaim;
        return volume;
    }

    private static void Apply(WorkloadResourceProperties properties, TestWorkloadSpec spec)
    {
        properties.Replicas = spec.Replicas;
        properties.Stateful = spec.Stateful;
        properties.OneShot = spec.OneShot;
        properties.Readiness = spec.Readiness;
        properties.Identity = spec.Identity;
        foreach (var port in spec.Ports)
        {
            properties.Ports.Add(port);
        }

        foreach (var mount in spec.Mounts)
        {
            properties.Mounts.Add(mount);
        }

        foreach (var setting in spec.Settings)
        {
            properties.Settings.Add(setting);
        }
    }
}

/// <summary>The workload properties a test sets, in one initializer.</summary>
internal sealed record TestWorkloadSpec
{
    public int Replicas { get; init; } = 1;

    public IReadOnlyList<WorkloadPort> Ports { get; init; } = [];

    public IReadOnlyDictionary<string, ResourceValue<string>> Settings { get; init; } = new Dictionary<string, ResourceValue<string>>();

    public bool Stateful { get; init; }

    public bool OneShot { get; init; }

    public IReadOnlyList<WorkloadMount> Mounts { get; init; } = [];

    public WorkloadProbe? Readiness { get; init; }

    public ResourceId? Identity { get; init; }
}

/// <summary>The volume properties a test sets, in one initializer.</summary>
internal sealed record TestVolumeSpec
{
    public required long CapacityBytes { get; init; }

    public VolumeAccessMode AccessMode { get; init; } = VolumeAccessMode.ReadWriteOnce;

    public VolumeReclaim Reclaim { get; init; } = VolumeReclaim.Delete;
}
