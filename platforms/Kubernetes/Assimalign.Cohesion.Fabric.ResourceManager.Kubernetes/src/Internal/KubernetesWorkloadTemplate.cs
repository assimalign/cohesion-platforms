using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using k8s.Models;

using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Internal;

/// <summary>
/// What the Kubernetes platform builds for a workload: a Deployment (a StatefulSet when it is stateful, a
/// Job when it runs once) whose pods receive the runtime contract as their environment, and a ClusterIP
/// Service over its ports.
/// </summary>
internal static class KubernetesWorkloadTemplate
{
    /// <summary>The prefix of every label and annotation the platform puts on an object.</summary>
    public const string LabelPrefix = "cohesion.assimalign.com/";

    /// <summary>The well-known label every object the platform creates carries, with <see cref="ManagedByValue"/>.</summary>
    public const string ManagedByLabel = "app.kubernetes.io/managed-by";

    /// <summary>The value of <see cref="ManagedByLabel"/>.</summary>
    public const string ManagedByValue = "cohesion";

    /// <summary>The annotation, and pod label, that holds the hash of the workload an object runs.</summary>
    public const string WorkloadHashKey = LabelPrefix + "workload-hash";

    /// <summary>The name of the one container in each pod.</summary>
    public const string ContainerName = "workload";

    /// <summary>The restarts of a container that make it a crash loop even before the kubelet says so.</summary>
    public const int RestartLoopCount = 3;

    /// <summary>
    /// The version of the objects this platform builds. Every workload hash includes it, so a change to
    /// what the platform builds is applied over the objects an earlier version created. Bump it with any
    /// such change.
    /// </summary>
    public const int TemplateVersion = 2;

    // Waiting reasons that do not resolve without a change to what the workload runs.
    private static readonly HashSet<string> _fatalReasons = new(StringComparer.Ordinal)
    {
        "ErrImagePull",
        "ImagePullBackOff",
        "InvalidImageName",
        "ErrImageNeverPull",
        "CrashLoopBackOff",
        "CreateContainerConfigError",
        "CreateContainerError",
        "RunContainerError",
    };

    /// <summary>
    /// The labels that select one resource's pods. They never change for the resource, as a selector may not.
    /// </summary>
    public static Dictionary<string, string> SelectResource(ApplicationId application, IResource resource)
    {
        var labels = PlatformWorkload.CreateLabels(LabelPrefix, application, resource);
        labels.Remove(LabelPrefix + "tenant");
        return labels;
    }

    /// <summary>
    /// The labels every object of the resource carries.
    /// </summary>
    public static Dictionary<string, string> CreateLabels(ApplicationId application, IResource resource)
    {
        var labels = PlatformWorkload.CreateLabels(LabelPrefix, application, resource);
        labels[ManagedByLabel] = ManagedByValue;
        return labels;
    }

    /// <summary>
    /// Renders a selector as a label-selector string, keys in ordinal order.
    /// </summary>
    public static string ToSelector(IReadOnlyDictionary<string, string> labels)
    {
        return string.Join(',', labels.OrderBy(static label => label.Key, StringComparer.Ordinal).Select(static label => string.Concat(label.Key, "=", label.Value)));
    }

    /// <summary>
    /// The hash that decides whether a reconcile applies a workload's objects again.
    /// </summary>
    public static string GetWorkloadHash(string image, WorkloadResource workload, IReadOnlyList<KeyValuePair<string, string>> environment,
        KubernetesImagePullPolicy pullPolicy)
    {
        var text = PlatformWorkload.CreateHashInput(TemplateVersion, image, workload, environment);
        PlatformWorkload.Append(text, "pullPolicy", pullPolicy.ToString());
        return PlatformWorkload.Hash(text.ToString())[..16];
    }

    /// <summary>
    /// Builds the pod template of a workload.
    /// </summary>
    public static V1PodTemplateSpec CreatePodTemplate(
        ApplicationId application,
        WorkloadResource workload,
        string image,
        string hash,
        IReadOnlyList<KeyValuePair<string, string>> environment,
        KubernetesImagePullPolicy pullPolicy,
        bool runsOnce)
    {
        var labels = CreateLabels(application, workload);
        labels[WorkloadHashKey] = hash;

        var container = new V1Container
        {
            Name = ContainerName,
            Image = image,
            ImagePullPolicy = pullPolicy.ToString(),
            Env = [.. environment.Select(static variable => new V1EnvVar(variable.Key, variable.Value))],
            Ports = workload.Properties.Ports.Count == 0
                ? null
                : [.. workload.Properties.Ports.Select(static port => new V1ContainerPort(port.Number, name: port.Name, protocol: Protocol(port)))],
            VolumeMounts = workload.Properties.Mounts.Count == 0
                ? null
                : [.. workload.Properties.Mounts.Select(static mount => new V1VolumeMount(mount.Path, VolumeName(mount)))],
        };

        if (workload.Properties.Readiness is { } readiness)
        {
            container.ReadinessProbe = new V1Probe
            {
                HttpGet = new V1HTTPGetAction(readiness.Port, path: readiness.Path),
                PeriodSeconds = readiness.Period is { } period ? Math.Max(1, (int)Math.Ceiling(period.TotalSeconds)) : null,
            };
        }

        return new V1PodTemplateSpec
        {
            Metadata = new V1ObjectMeta { Labels = labels, Annotations = new Dictionary<string, string> { [WorkloadHashKey] = hash } },
            Spec = new V1PodSpec
            {
                Containers = [container],

                // The pause container is PID 1 of a pod that shares its process namespace, so the program
                // is not: a program that is PID 1 cannot end itself on an unhandled start failure.
                ShareProcessNamespace = true,
                RestartPolicy = runsOnce ? "Never" : "Always",
                Volumes = workload.Properties.Mounts.Count == 0
                    ? null
                    : [.. workload.Properties.Mounts.Select(mount => new V1Volume
                    {
                        Name = VolumeName(mount),
                        PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource(PlatformWorkload.GetObjectName(application, mount.Volume.Name)),
                    })],
            },
        };
    }

    /// <summary>
    /// Builds the Deployment of a stateless workload, which rolls a change out one pod at a time.
    /// </summary>
    public static V1Deployment CreateDeployment(string name, ApplicationId application, WorkloadResource workload, string hash, V1PodTemplateSpec template)
    {
        return new V1Deployment
        {
            ApiVersion = "apps/v1",
            Kind = "Deployment",
            Metadata = Metadata(name, application, workload, hash),
            Spec = new V1DeploymentSpec
            {
                Replicas = workload.Properties.Replicas,
                Selector = new V1LabelSelector { MatchLabels = SelectResource(application, workload) },
                Template = template,

                // One pod at a time: a new pod starts beside the old ones, and an old pod stops only
                // once its replacement is ready, so a change never takes the workload down and a bad
                // change stops at its first pod while the old pods keep serving.
                Strategy = new V1DeploymentStrategy
                {
                    Type = "RollingUpdate",
                    RollingUpdate = new V1RollingUpdateDeployment { MaxSurge = 1, MaxUnavailable = 0 },
                },
            },
        };
    }

    /// <summary>
    /// Builds the StatefulSet of a stateful workload, governed by the workload's Service.
    /// </summary>
    public static V1StatefulSet CreateStatefulSet(string name, ApplicationId application, WorkloadResource workload, string hash, V1PodTemplateSpec template)
    {
        return new V1StatefulSet
        {
            ApiVersion = "apps/v1",
            Kind = "StatefulSet",
            Metadata = Metadata(name, application, workload, hash),
            Spec = new V1StatefulSetSpec
            {
                Replicas = workload.Properties.Replicas,
                ServiceName = name,
                Selector = new V1LabelSelector { MatchLabels = SelectResource(application, workload) },
                Template = template,

                // A StatefulSet keeps each pod's identity, so it cannot start a replacement beside the
                // old pod: it replaces one pod at a time, from the highest ordinal down, and waits for
                // each to be ready before the next.
                PodManagementPolicy = "OrderedReady",
                UpdateStrategy = new V1StatefulSetUpdateStrategy
                {
                    Type = "RollingUpdate",
                    RollingUpdate = new V1RollingUpdateStatefulSetStrategy { Partition = 0 },
                },
            },
        };
    }

    /// <summary>
    /// Builds the Job of a workload that runs once to completion. A Job's template cannot change, so a
    /// different hash deletes the Job and applies a new one.
    /// </summary>
    public static V1Job CreateJob(string name, ApplicationId application, WorkloadResource workload, string hash, V1PodTemplateSpec template)
    {
        return new V1Job
        {
            ApiVersion = "batch/v1",
            Kind = "Job",
            Metadata = Metadata(name, application, workload, hash),
            Spec = new V1JobSpec
            {
                Completions = 1,
                BackoffLimit = 2,
                Template = template,
            },
        };
    }

    /// <summary>
    /// Builds the ClusterIP Service over the workload's ports, each targeting the container port by name.
    /// </summary>
    public static V1Service CreateService(string name, ApplicationId application, WorkloadResource workload, string hash)
    {
        return new V1Service
        {
            ApiVersion = "v1",
            Kind = "Service",
            Metadata = Metadata(name, application, workload, hash),
            Spec = new V1ServiceSpec
            {
                Type = "ClusterIP",
                Selector = SelectResource(application, workload),
                Ports = [.. workload.Properties.Ports.Select(static port => new V1ServicePort(port.Number, name: port.Name, protocol: Protocol(port), targetPort: port.Name))],
            },
        };
    }

    /// <summary>
    /// Reads why a pod of the workload cannot run without a change to what it runs: an image that cannot
    /// be pulled, a container that keeps crashing, or one the kubelet cannot create; <see langword="null"/>
    /// while each can still become ready.
    /// </summary>
    public static string? GetFailure(V1Pod pod)
    {
        foreach (var status in pod.Status?.ContainerStatuses ?? [])
        {
            if (status.State?.Waiting is { } waiting && waiting.Reason is { } reason && _fatalReasons.Contains(reason))
            {
                return string.IsNullOrWhiteSpace(waiting.Message) ? reason : string.Concat(reason, ": ", waiting.Message);
            }

            if (status.RestartCount >= RestartLoopCount && status.LastState?.Terminated is { } terminated)
            {
                return string.Concat("restarted ", status.RestartCount.ToString(CultureInfo.InvariantCulture), " times; it last exited with code ",
                    terminated.ExitCode.ToString(CultureInfo.InvariantCulture),
                    string.IsNullOrWhiteSpace(terminated.Reason) ? string.Empty : string.Concat(" (", terminated.Reason, ")"));
            }
        }

        if (pod.Status?.Phase == "Failed")
        {
            return string.IsNullOrWhiteSpace(pod.Status.Message) ? pod.Status.Reason ?? "the pod failed" : pod.Status.Message;
        }

        return null;
    }

    /// <summary>
    /// The host name the workload's dependents reach its Service at: <c>name.namespace.svc</c>.
    /// </summary>
    public static string GetHost(string name, string ns)
    {
        return string.Concat(name, ".", ns, ".svc");
    }

    private static V1ObjectMeta Metadata(string name, ApplicationId application, IResource resource, string hash)
    {
        return new V1ObjectMeta
        {
            Name = name,
            Labels = CreateLabels(application, resource),
            Annotations = new Dictionary<string, string> { [WorkloadHashKey] = hash },
        };
    }

    private static string Protocol(WorkloadPort port)
    {
        return port.Protocol == WorkloadPortProtocol.Udp ? "UDP" : "TCP";
    }

    // A pod volume name is a DNS label; the volume resource's name already is one.
    private static string VolumeName(WorkloadMount mount)
    {
        return string.Concat("volume-", mount.Volume.Name.Value);
    }
}
