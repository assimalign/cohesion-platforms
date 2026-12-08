using System;
using System.Collections.Generic;

namespace Assimalign.Cohesion.Fabric.Docker.ResourceManager;

/// <summary>
/// Configures the Docker platform: which engine it reaches, the network its containers join, where a
/// program's image comes from, and how long a reconcile waits for a workload to run.
/// </summary>
public sealed class DockerPlatformOptions
{
    /// <summary>
    /// Gets or sets the engine's API endpoint, in the docker CLI's forms: <c>unix:///var/run/docker.sock</c>,
    /// <c>npipe:////./pipe/docker_engine</c> or <c>tcp://host:2375</c>. Unset uses the <c>DOCKER_HOST</c>
    /// variable, then the platform's default socket. Podman's Docker-compatible API is reached the same way.
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the network every container of the resource manager joins, which the platform creates
    /// when it is missing and never removes. Defaults to <c>cohesion</c>.
    /// </summary>
    public string Network { get; set; } = "cohesion";

    /// <summary>
    /// Gets or sets when an image is pulled. Defaults to <see cref="DockerImagePullPolicy.IfNotPresent"/>.
    /// </summary>
    public DockerImagePullPolicy ImagePullPolicy { get; set; } = DockerImagePullPolicy.IfNotPresent;

    /// <summary>
    /// Gets the image each program runs as, keyed by the program a workload names (its assembly name, or
    /// its project path when it has none). Nothing turns a project into an image yet, so a workload of a
    /// program that has no entry here fails its reconcile.
    /// </summary>
    public IDictionary<string, string> ProgramImages { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets how long a reconcile waits for a workload's containers to run before it records the
    /// workload as pending. Zero creates the containers without waiting. Defaults to two minutes.
    /// </summary>
    public TimeSpan ReadyTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets or sets how often a reconcile inspects the containers while it waits. Defaults to one second.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the address of the engine's host that each container port is published on, at an
    /// ephemeral port, for a developer to reach. Defaults to loopback, <c>127.0.0.1</c>.
    /// </summary>
    public string PublishAddress { get; set; } = "127.0.0.1";
}
