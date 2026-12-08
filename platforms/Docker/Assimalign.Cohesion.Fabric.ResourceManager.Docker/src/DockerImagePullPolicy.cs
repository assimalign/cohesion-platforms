namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker;

/// <summary>
/// When the Docker platform pulls a workload's image before it creates the workload's containers.
/// </summary>
public enum DockerImagePullPolicy
{
    /// <summary>
    /// Pull the image only when the engine has none by its reference. The default.
    /// </summary>
    IfNotPresent,

    /// <summary>
    /// Pull the image on every reconcile that creates containers, so a moved tag is followed.
    /// </summary>
    Always,

    /// <summary>
    /// Never pull: the engine must have the image already, as one built on the same machine does.
    /// </summary>
    Never,
}
