using System;
using System.Collections.Generic;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager;

/// <summary>
/// Configures the Kubernetes platform: which cluster it reaches, the namespace its objects live in, where
/// a program's image comes from, and how long a reconcile waits for a workload to be ready.
/// </summary>
public sealed class KubernetesPlatformOptions
{
    /// <summary>
    /// Gets or sets the kubeconfig file to read. Unset reads the <c>KUBECONFIG</c> variable, then the
    /// default kubeconfig, then the pod's service account when the resource manager runs in the cluster.
    /// </summary>
    public string? KubeConfigPath { get; set; }

    /// <summary>
    /// Gets or sets the kubeconfig context to use. Unset uses the kubeconfig's current context.
    /// </summary>
    public string? Context { get; set; }

    /// <summary>
    /// Gets or sets the namespace every object of the resource manager lives in, which the platform
    /// applies on each reconcile and never removes. Defaults to <c>cohesion</c>.
    /// </summary>
    public string Namespace { get; set; } = "cohesion";

    /// <summary>
    /// Gets or sets when a node pulls an image. Defaults to <see cref="KubernetesImagePullPolicy.IfNotPresent"/>.
    /// </summary>
    public KubernetesImagePullPolicy ImagePullPolicy { get; set; } = KubernetesImagePullPolicy.IfNotPresent;

    /// <summary>
    /// Gets the image each program runs as, keyed by the program a workload names (its assembly name, or
    /// its project path when it has none). Nothing turns a project into an image yet, so a workload of a
    /// program that has no entry here fails its reconcile.
    /// </summary>
    public IDictionary<string, string> ProgramImages { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the storage class of the claims the platform creates for volumes. Unset uses the
    /// cluster's default storage class.
    /// </summary>
    public string? StorageClass { get; set; }

    /// <summary>
    /// Gets or sets how long a reconcile waits for a workload to be ready before it records the workload
    /// as pending. Zero applies the objects without waiting. Defaults to five minutes.
    /// </summary>
    public TimeSpan ReadyTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets how often a reconcile reads the workload's status while it waits. Defaults to two seconds.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);
}
