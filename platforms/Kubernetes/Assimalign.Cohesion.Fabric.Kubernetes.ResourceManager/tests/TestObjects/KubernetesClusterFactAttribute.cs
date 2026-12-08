using System;

using Xunit;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Tests.TestObjects;

/// <summary>
/// A test that runs against a real cluster: skipped unless <c>COHESION_KIND_CONTEXT</c> names a
/// kubeconfig context, such as <c>kind-cohesion</c> from <c>scripts/New-CohesionKindCluster.ps1</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class KubernetesClusterFactAttribute : FactAttribute
{
    public const string ContextVariable = "COHESION_KIND_CONTEXT";

    public KubernetesClusterFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ContextVariable)))
        {
            Skip = $"Set {ContextVariable} to a kubeconfig context, such as kind-cohesion, to run it against that cluster.";
        }
    }
}
