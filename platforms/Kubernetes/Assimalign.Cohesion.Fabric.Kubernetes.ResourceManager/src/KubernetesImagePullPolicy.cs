namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager;

/// <summary>
/// When a node pulls a workload's image, as Kubernetes' <c>imagePullPolicy</c> says it.
/// </summary>
public enum KubernetesImagePullPolicy
{
    /// <summary>
    /// Pull the image only when the node has none by its reference. The default.
    /// </summary>
    IfNotPresent,

    /// <summary>
    /// Pull the image every time a container starts, so a moved tag is followed.
    /// </summary>
    Always,

    /// <summary>
    /// Never pull: the node must have the image already, as one loaded into a kind cluster does.
    /// </summary>
    Never,
}
