using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Assimalign.Cohesion.Fabric.Docker.ResourceManager.Internal;

namespace Assimalign.Cohesion.Fabric.Docker.ResourceManager.Tests.TestObjects;

/// <summary>
/// An engine in memory: it keeps the containers, networks, volumes and images the platform creates, and
/// publishes every container port on its own host port.
/// </summary>
internal sealed class FakeDockerEngine : IDockerEngine
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, FakeContainer> _containers = new(StringComparer.Ordinal);
    private int _nextPort = 40000;

    public HashSet<string> Images { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Networks { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, DockerVolumeCreateRequest> Volumes { get; } = new(StringComparer.Ordinal);

    public List<string> Pulled { get; } = [];

    /// <summary>Called with each container the engine starts, such as to make it fail.</summary>
    public Action<FakeContainer>? Started { get; set; }

    public bool IsDisposed { get; private set; }

    public IReadOnlyList<FakeContainer> Containers
    {
        get
        {
            lock (_lock)
            {
                return [.. _containers.Values];
            }
        }
    }

    public Task<DockerImageInspectResponse?> InspectImageAsync(string image, CancellationToken cancellationToken)
    {
        return Task.FromResult(Images.Contains(image) ? new DockerImageInspectResponse { Id = image } : null);
    }

    public Task PullImageAsync(string image, CancellationToken cancellationToken)
    {
        Pulled.Add(image);
        Images.Add(image);
        return Task.CompletedTask;
    }

    public Task<DockerNetworkInspectResponse?> InspectNetworkAsync(string name, CancellationToken cancellationToken)
    {
        return Task.FromResult(Networks.Contains(name) ? new DockerNetworkInspectResponse { Name = name } : null);
    }

    public Task CreateNetworkAsync(DockerNetworkCreateRequest request, CancellationToken cancellationToken)
    {
        Networks.Add(request.Name);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DockerContainerSummary>> ListContainersAsync(IReadOnlyDictionary<string, string> labels, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<DockerContainerSummary> matching =
            [
                .. _containers.Values
                    .Where(container => labels.All(label => container.Labels.TryGetValue(label.Key, out var value) && value == label.Value))
                    .Select(static container => container.Summarize()),
            ];
            return Task.FromResult(matching);
        }
    }

    public Task<DockerContainerInspectResponse?> InspectContainerAsync(string container, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_containers.TryGetValue(container, out var found) ? found.Inspect() : null);
        }
    }

    public Task<string> CreateContainerAsync(string name, DockerContainerCreateRequest request, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_containers.ContainsKey(name))
            {
                throw new InvalidOperationException($"A container named '{name}' exists.");
            }

            var ports = (request.ExposedPorts?.Keys.ToArray() ?? []).ToDictionary(static port => port, _ => _nextPort++, StringComparer.Ordinal);
            _containers[name] = new FakeContainer(name, request, ports);
            return Task.FromResult(name);
        }
    }

    public Task StartContainerAsync(string container, CancellationToken cancellationToken)
    {
        FakeContainer found;
        lock (_lock)
        {
            found = _containers[container];
            found.State = "running";
        }

        Started?.Invoke(found);
        return Task.CompletedTask;
    }

    public Task<string> ReadLogsAsync(string container, int lines, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_containers.TryGetValue(container, out var found) ? found.Logs : string.Empty);
        }
    }

    public Task RemoveContainerAsync(string container, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _containers.Remove(container);
        }

        return Task.CompletedTask;
    }

    public Task<DockerVolumeInspectResponse?> InspectVolumeAsync(string name, CancellationToken cancellationToken)
    {
        return Task.FromResult(Volumes.TryGetValue(name, out var volume) ? new DockerVolumeInspectResponse { Name = name, Labels = volume.Labels } : null);
    }

    public Task CreateVolumeAsync(DockerVolumeCreateRequest request, CancellationToken cancellationToken)
    {
        Volumes.TryAdd(request.Name, request);
        return Task.CompletedTask;
    }

    public Task RemoveVolumeAsync(string name, CancellationToken cancellationToken)
    {
        Volumes.Remove(name);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}

/// <summary>
/// One container of the fake engine.
/// </summary>
internal sealed class FakeContainer
{
    public FakeContainer(string name, DockerContainerCreateRequest request, Dictionary<string, int> ports)
    {
        Name = name;
        Request = request;
        Ports = ports;
    }

    public string Name { get; }

    public DockerContainerCreateRequest Request { get; }

    public Dictionary<string, string> Labels => Request.Labels ?? [];

    public Dictionary<string, int> Ports { get; }

    public string State { get; set; } = "created";

    public int ExitCode { get; set; }

    public int RestartCount { get; set; }

    public string Logs { get; set; } = string.Empty;

    public string? GetEnvironment(string name)
    {
        var prefix = name + "=";
        return Request.Env?.FirstOrDefault(variable => variable.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
    }

    public DockerContainerSummary Summarize()
    {
        return new DockerContainerSummary { Id = Name, Names = ["/" + Name], Labels = Labels, State = State };
    }

    public DockerContainerInspectResponse Inspect()
    {
        return new DockerContainerInspectResponse
        {
            Id = Name,
            Name = "/" + Name,
            RestartCount = RestartCount,
            State = new DockerContainerState { Status = State, Running = State == "running", ExitCode = ExitCode },
            Config = new DockerContainerConfig { Labels = Labels },
            NetworkSettings = new DockerNetworkSettings
            {
                Ports = Ports.ToDictionary(
                    static port => port.Key,
                    static port => (DockerPortBinding[]?)[new DockerPortBinding { HostIp = "127.0.0.1", HostPort = port.Value.ToString(CultureInfo.InvariantCulture) }],
                    StringComparer.Ordinal),
            },
        };
    }
}
