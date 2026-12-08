using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;
using Assimalign.Cohesion.Fabric.Workloads;
using Assimalign.Cohesion.Fabric.ResourceManager.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;

/// <summary>
/// Runs a workload as containers on a Docker-compatible engine: creates the replicas a new workload hash
/// needs, waits for them to run, fails fast with the engine's reason, and then removes the containers of
/// the hash they replaced.
/// </summary>
internal sealed class DockerWorkloadResourceProvider : WorkloadResourceProvider
{
    /// <summary>The output that holds the address of the first replica's URL port on the engine's host.</summary>
    public const string LocalUrlOutput = "localUrl";

    private readonly IDockerEngine _engine;
    private readonly DockerPlatformOptions _options;
    private readonly TimeProvider _time;

    public DockerWorkloadResourceProvider(IDockerEngine engine, DockerPlatformOptions options, TimeProvider time)
    {
        _engine = engine;
        _options = options;
        _time = time;
    }

    protected override Task<ResourcePlan> PlanAsync(WorkloadResource workload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ResourcePlan());
    }

    public override async ValueTask<ResourceReconcileResult> ReconcileAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var workload = (WorkloadResource)context.Resource;
        var application = context.Address.Application;
        var diagnostics = new List<ResourceDiagnostic>();
        PlatformWorkload.AddUnappliedWarnings(workload, diagnostics);

        if (workload.Properties.OneShot)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadOneShotUnsupported",
                Format(ErrorMessages.WorkloadOneShotUnsupported, workload.Id)));
            return PlatformWorkload.Failed(diagnostics);
        }

        var image = PlatformWorkload.GetImage(workload, _options.ProgramImages.AsReadOnly());
        if (image is null)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "ImageUnbound", Format(ErrorMessages.ImageUnbound, workload.Id, workload.Source.Program)));
            return PlatformWorkload.Failed(diagnostics);
        }

        var settings = PlatformWorkload.ResolveSettings(workload, context, diagnostics);
        if (settings is null)
        {
            return PlatformWorkload.Failed(diagnostics);
        }

        var mounts = new List<DockerMount>(workload.Properties.Mounts.Count);
        foreach (var mount in workload.Properties.Mounts)
        {
            if (!mount.Volume.Category.Equals(ResourceCategory.StorageVolume))
            {
                diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadMountUnresolved",
                    Format(ErrorMessages.WorkloadMountUnresolved, workload.Id, mount.Volume, application)));
                return PlatformWorkload.Failed(diagnostics);
            }

            mounts.Add(new DockerMount
            {
                Type = "volume",
                Source = PlatformWorkload.GetObjectName(application, mount.Volume.Name),
                Target = mount.Path,
            });
        }

        var objectName = PlatformWorkload.GetObjectName(application, workload.Name);
        var environment = PlatformWorkload.CreateEnvironment(DockerPlatform.PlatformName, application, workload, settings);
        var hash = DockerWorkloadTemplate.GetWorkloadHash(image, workload, environment, mounts, _options.Network, _options.PublishAddress);
        var selector = DockerWorkloadTemplate.SelectResource(_options.Network, application, workload);

        try
        {
            await DockerNetwork.EnsureAsync(_engine, _options.Network, cancellationToken).ConfigureAwait(false);
            var existing = await _engine.ListContainersAsync(selector, cancellationToken).ConfigureAwait(false);
            var current = new Dictionary<int, string>();
            var replaced = new List<string>();
            foreach (var container in existing)
            {
                var name = DockerWorkloadTemplate.GetName(container) ?? container.Id;
                if (name is null)
                {
                    continue;
                }

                var labels = container.Labels ?? [];
                if (labels.TryGetValue(DockerWorkloadTemplate.WorkloadLabel, out var label) && label == hash &&
                    labels.TryGetValue(DockerWorkloadTemplate.ReplicaLabel, out var replicaText) &&
                    int.TryParse(replicaText, NumberStyles.None, CultureInfo.InvariantCulture, out var replica) &&
                    replica < workload.Properties.Replicas && !current.ContainsKey(replica))
                {
                    current[replica] = name;
                }
                else
                {
                    replaced.Add(name);
                }
            }

            if (current.Count < workload.Properties.Replicas)
            {
                if (await EnsureImageAsync(workload, image, diagnostics, cancellationToken).ConfigureAwait(false) is false)
                {
                    return PlatformWorkload.Failed(diagnostics);
                }

                for (var replica = 0; replica < workload.Properties.Replicas; replica++)
                {
                    if (current.ContainsKey(replica))
                    {
                        continue;
                    }

                    var name = DockerWorkloadTemplate.GetContainerName(objectName, hash, replica);
                    var request = DockerWorkloadTemplate.CreateContainer(application, workload, objectName, image, hash, replica,
                        environment, mounts, _options);
                    await _engine.CreateContainerAsync(name, request, cancellationToken).ConfigureAwait(false);
                    await _engine.StartContainerAsync(name, cancellationToken).ConfigureAwait(false);
                    current[replica] = name;
                }
            }

            var containers = current.OrderBy(static entry => entry.Key).Select(static entry => entry.Value).ToArray();
            var state = await WaitAsync(workload, containers, diagnostics, cancellationToken).ConfigureAwait(false);
            if (state == ResourceReconcileState.Failed)
            {
                return PlatformWorkload.Failed(diagnostics);
            }

            var outputs = PlatformWorkload.CreateOutputs(workload, objectName);
            if (state == ResourceReconcileState.Ready)
            {
                // The replicas run, so the containers of the workload they replace go.
                foreach (var name in replaced)
                {
                    await _engine.RemoveContainerAsync(name, cancellationToken).ConfigureAwait(false);
                }

                await AddLocalUrlAsync(workload, containers[0], outputs, cancellationToken).ConfigureAwait(false);
            }

            return new ResourceReconcileResult { State = state, Outputs = outputs, Diagnostics = [.. diagnostics] };
        }
        catch (HttpRequestException exception)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "EngineCallFailed", Format(ErrorMessages.EngineCallFailed, workload.Id, exception.Message)));
            return PlatformWorkload.Failed(diagnostics);
        }
        catch (NotSupportedException exception)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "EngineCallFailed", Format(ErrorMessages.EngineCallFailed, workload.Id, exception.Message)));
            return PlatformWorkload.Failed(diagnostics);
        }
    }

    public override async ValueTask<bool> ReleaseAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var selector = DockerWorkloadTemplate.SelectResource(_options.Network, context.Address.Application, context.Resource);
        try
        {
            foreach (var container in await _engine.ListContainersAsync(selector, cancellationToken).ConfigureAwait(false))
            {
                if ((DockerWorkloadTemplate.GetName(container) ?? container.Id) is { } name)
                {
                    await _engine.RemoveContainerAsync(name, cancellationToken).ConfigureAwait(false);
                }
            }

            return true;
        }
        catch (HttpRequestException)
        {
            // The resource manager records a release that did not finish as a warning.
            return false;
        }
    }

    private async ValueTask<bool> EnsureImageAsync(WorkloadResource workload, string image, List<ResourceDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var policy = _options.ImagePullPolicy;
        if (policy != DockerImagePullPolicy.Always && await _engine.InspectImageAsync(image, cancellationToken).ConfigureAwait(false) is not null)
        {
            return true;
        }

        if (policy == DockerImagePullPolicy.Never)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "ImageMissingLocally", Format(ErrorMessages.ImageMissingLocally, image, workload.Id)));
            return false;
        }

        try
        {
            await _engine.PullImageAsync(image, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException exception)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "ImagePullFailed", Format(ErrorMessages.ImagePullFailed, image, workload.Id, exception.Message)));
            return false;
        }
    }

    // Ready once every replica runs on two inspections in a row, so a program that starts and ends at once
    // is not taken for one that runs; failed at once when one cannot run.
    private async ValueTask<ResourceReconcileState> WaitAsync(WorkloadResource workload, string[] containers,
        List<ResourceDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (_options.ReadyTimeout <= TimeSpan.Zero)
        {
            return ResourceReconcileState.Pending;
        }

        var deadline = _time.GetTimestamp();
        var healthyPasses = 0;
        while (true)
        {
            var healthy = true;
            foreach (var name in containers)
            {
                var container = await _engine.InspectContainerAsync(name, cancellationToken).ConfigureAwait(false);
                if (container is null)
                {
                    healthy = false;
                    continue;
                }

                if (DockerWorkloadTemplate.GetFailure(container) is { } failure)
                {
                    var message = Format(ErrorMessages.WorkloadFailed, name, workload.Id, failure);
                    var logs = await _engine.ReadLogsAsync(name, DockerWorkloadTemplate.FailureLogLines, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(logs))
                    {
                        message = Format(ErrorMessages.WorkloadOutput, message, Environment.NewLine, logs.TrimEnd());
                    }

                    diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadFailed", message));
                    return ResourceReconcileState.Failed;
                }

                healthy &= DockerWorkloadTemplate.IsHealthy(container);
            }

            healthyPasses = healthy ? healthyPasses + 1 : 0;
            if (healthyPasses >= 2)
            {
                return ResourceReconcileState.Ready;
            }

            if (_time.GetElapsedTime(deadline) >= _options.ReadyTimeout)
            {
                diagnostics.Add(PlatformWorkload.Warning(workload, "WorkloadNotReady",
                    Format(ErrorMessages.WorkloadNotReady, workload.Id, containers.Length, _options.ReadyTimeout)));
                return ResourceReconcileState.Pending;
            }

            await Task.Delay(_options.PollInterval, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask AddLocalUrlAsync(WorkloadResource workload, string container, Dictionary<string, string> outputs,
        CancellationToken cancellationToken)
    {
        var port = workload.Properties.Ports.FirstOrDefault(static port => port.Name == PlatformWorkload.HttpPortName) ??
            workload.Properties.Ports.FirstOrDefault(static port => port.Protocol == WorkloadPortProtocol.Tcp);
        if (port is null)
        {
            return;
        }

        var inspected = await _engine.InspectContainerAsync(container, cancellationToken).ConfigureAwait(false);
        if (inspected is not null && DockerWorkloadTemplate.GetHostPort(inspected, port) is { } published)
        {
            outputs[LocalUrlOutput] = string.Concat(PlatformWorkload.IsHttp(port) ? "http://" : "tcp://", _options.PublishAddress, ":",
                published.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string Format(string format, params object?[] arguments)
    {
        return string.Format(CultureInfo.CurrentCulture, format, arguments);
    }
}
