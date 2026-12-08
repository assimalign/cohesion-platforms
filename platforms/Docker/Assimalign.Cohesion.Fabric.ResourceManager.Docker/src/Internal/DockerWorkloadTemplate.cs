using System;
using System.Collections.Generic;
using System.Globalization;

using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;

/// <summary>
/// What the Docker platform builds for a workload: one container per replica of its image on the
/// platform's network, under the workload's object name as a network alias, each with the runtime
/// contract as its environment and every TCP port published on an ephemeral port of the engine's host.
/// </summary>
internal static class DockerWorkloadTemplate
{
    /// <summary>The prefix of every label the platform puts on a container or volume.</summary>
    public const string LabelPrefix = "com.assimalign.cohesion.";

    /// <summary>The label every container, network and volume the platform creates carries, with <see cref="ManagedByValue"/>.</summary>
    public const string ManagedByLabel = LabelPrefix + "managed-by";

    /// <summary>The value of <see cref="ManagedByLabel"/>.</summary>
    public const string ManagedByValue = "cohesion";

    /// <summary>The label that names the network a container belongs to.</summary>
    public const string NetworkLabel = LabelPrefix + "network";

    /// <summary>The label that holds the hash of the workload a container runs; a different hash is replaced.</summary>
    public const string WorkloadLabel = LabelPrefix + "workload";

    /// <summary>The label that numbers a container among its workload's replicas, from 0.</summary>
    public const string ReplicaLabel = LabelPrefix + "replica";

    /// <summary>The restarts of one container that make it a restart loop.</summary>
    public const int RestartLoopCount = 2;

    /// <summary>The lines of a failed container's output a diagnostic carries.</summary>
    public const int FailureLogLines = 20;

    /// <summary>
    /// The version of the container this platform builds. Every workload hash includes it, so a change
    /// to what the platform builds replaces the containers an earlier version created. Bump it with any
    /// such change.
    /// </summary>
    public const int TemplateVersion = 1;

    /// <summary>
    /// The labels that select every container of one resource of one application on the network.
    /// </summary>
    public static Dictionary<string, string> SelectResource(string network, ApplicationId application, IResource resource)
    {
        var labels = PlatformWorkload.CreateLabels(LabelPrefix, application, resource);
        labels[ManagedByLabel] = ManagedByValue;
        labels[NetworkLabel] = network;
        return labels;
    }

    /// <summary>
    /// The hash that decides whether a workload's containers are replaced: what every platform hashes,
    /// and the network and publish address this one adds.
    /// </summary>
    public static string GetWorkloadHash(string image, WorkloadResource workload, IReadOnlyList<KeyValuePair<string, string>> environment,
        IReadOnlyList<DockerMount> mounts, string network, string publishAddress)
    {
        var text = PlatformWorkload.CreateHashInput(TemplateVersion, image, workload, environment);
        PlatformWorkload.Append(text, "network", network);
        PlatformWorkload.Append(text, "publish", publishAddress);
        foreach (var mount in mounts)
        {
            PlatformWorkload.Append(text, "volume", string.Concat(mount.Source, "=", mount.Target));
        }

        return PlatformWorkload.Hash(text.ToString())[..16];
    }

    /// <summary>
    /// The name of one container of a workload: its object name, the workload hash and its replica, so a
    /// reconcile's containers never collide with those of the workload they replace.
    /// </summary>
    public static string GetContainerName(string objectName, string hash, int replica)
    {
        return string.Concat(objectName, "-", hash[..8], "-", replica.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Builds one container of the workload.
    /// </summary>
    public static DockerContainerCreateRequest CreateContainer(
        ApplicationId application,
        WorkloadResource workload,
        string objectName,
        string image,
        string hash,
        int replica,
        IReadOnlyList<KeyValuePair<string, string>> environment,
        IReadOnlyList<DockerMount> mounts,
        DockerPlatformOptions options)
    {
        var labels = SelectResource(options.Network, application, workload);
        labels[WorkloadLabel] = hash;
        labels[ReplicaLabel] = replica.ToString(CultureInfo.InvariantCulture);

        var exposed = new Dictionary<string, DockerEmptyObject>(StringComparer.Ordinal);
        var bindings = new Dictionary<string, DockerPortBinding[]?>(StringComparer.Ordinal);
        foreach (var port in workload.Properties.Ports)
        {
            var key = Port(port);
            exposed[key] = new DockerEmptyObject();
            bindings[key] = [new DockerPortBinding { HostIp = options.PublishAddress, HostPort = string.Empty }];
        }

        var variables = new string[environment.Count];
        for (var index = 0; index < environment.Count; index++)
        {
            variables[index] = string.Concat(environment[index].Key, "=", environment[index].Value);
        }

        return new DockerContainerCreateRequest
        {
            Image = image,
            Env = variables,
            Labels = labels,
            ExposedPorts = exposed,
            HostConfig = new DockerHostConfig
            {
                NetworkMode = options.Network,

                // The engine's init is the container's PID 1, so the program is not: a program that is
                // PID 1 cannot end itself on an unhandled start failure, and the wait would never see it.
                Init = true,

                // The engine restarts a container whose program ends, as a Deployment restarts its pods;
                // the wait reports a container that keeps ending.
                RestartPolicy = new DockerRestartPolicy { Name = "unless-stopped" },
                PortBindings = bindings,
                Mounts = mounts.Count == 0 ? null : [.. mounts],
            },
            NetworkingConfig = new DockerNetworkingConfig
            {
                EndpointsConfig = new Dictionary<string, DockerEndpointSettings>(StringComparer.Ordinal)
                {
                    [options.Network] = new DockerEndpointSettings { Aliases = [objectName] },
                },
            },
        };
    }

    /// <summary>
    /// Reads whether an inspected container runs as it should: running, and not in a restart loop.
    /// </summary>
    public static bool IsHealthy(DockerContainerInspectResponse container)
    {
        return container.State is { Running: true, Restarting: false } && container.RestartCount < RestartLoopCount && GetFailure(container) is null;
    }

    /// <summary>
    /// Reads why a container cannot run, as the engine reports it: it ended, the engine could not start
    /// it, or it keeps restarting; <see langword="null"/> while it runs.
    /// </summary>
    public static string? GetFailure(DockerContainerInspectResponse container)
    {
        var state = container.State;
        if (state is null)
        {
            return null;
        }

        var exit = string.Concat(
            "exited with code ", state.ExitCode.ToString(CultureInfo.InvariantCulture),
            state.OomKilled ? " (out of memory)" : string.Empty,
            string.IsNullOrWhiteSpace(state.Error) ? string.Empty : string.Concat(": ", state.Error));

        if (state.Dead || state.Status is "exited" or "dead")
        {
            return exit;
        }

        if (container.RestartCount >= RestartLoopCount)
        {
            // While the engine restarts it, a container reports the exit of its current run, not the last.
            return string.Concat(
                "restarted ", container.RestartCount.ToString(CultureInfo.InvariantCulture), " times",
                state.ExitCode != 0 || state.OomKilled ? string.Concat("; it last ", exit) : string.Empty);
        }

        if (state.Status == "created" && !string.IsNullOrWhiteSpace(state.Error))
        {
            return string.Concat("the engine could not start it: ", state.Error);
        }

        return null;
    }

    /// <summary>
    /// Reads the host port the engine published a container port on.
    /// </summary>
    public static int? GetHostPort(DockerContainerInspectResponse container, WorkloadPort port)
    {
        if (container.NetworkSettings?.Ports is not { } ports || !ports.TryGetValue(Port(port), out var bindings) || bindings is null)
        {
            return null;
        }

        foreach (var binding in bindings)
        {
            if (int.TryParse(binding.HostPort, NumberStyles.None, CultureInfo.InvariantCulture, out var published) && published > 0)
            {
                return published;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a container's name from a listing, which prefixes it with a slash.
    /// </summary>
    public static string? GetName(DockerContainerSummary container)
    {
        return container.Names is [{ } name, ..] ? name.TrimStart('/') : null;
    }

    /// <summary>
    /// Normalizes an image reference to the one tag the engine pulls: a reference with neither a tag nor
    /// a digest is <c>:latest</c>, as the docker CLI makes it, since the Engine API pulls every tag of a
    /// repository named without one.
    /// </summary>
    public static (string Image, string Tag) SplitPullReference(string image)
    {
        if (image.Contains('@', StringComparison.Ordinal))
        {
            // A digest pulls exactly that manifest.
            return (image, string.Empty);
        }

        // A colon after the last slash is a tag; one before it is a registry's port.
        var slash = image.LastIndexOf('/');
        var colon = image.LastIndexOf(':');
        return colon > slash
            ? (image[..colon], image[(colon + 1)..])
            : (image, "latest");
    }

    private static string Port(WorkloadPort port)
    {
        return string.Concat(port.Number.ToString(CultureInfo.InvariantCulture), "/", port.Protocol == WorkloadPortProtocol.Udp ? "udp" : "tcp");
    }
}
