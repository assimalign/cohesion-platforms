using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager;
using Assimalign.Cohesion.Fabric.ResourceManager.Storage;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;

/// <summary>
/// Applies a volume as a named Docker volume on the engine's local driver. The engine sets no capacity
/// and serves one host, so a volume's capacity and access mode are not applied.
/// </summary>
internal sealed class DockerVolumeResourceProvider : VolumeResourceProvider
{
    /// <summary>The output that holds the volume's name on the engine.</summary>
    public const string NameOutput = "name";

    private readonly IDockerEngine _engine;

    public DockerVolumeResourceProvider(IDockerEngine engine)
    {
        _engine = engine;
    }

    protected override Task<ResourcePlan> PlanAsync(VolumeResource volume, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ResourcePlan());
    }

    public override async ValueTask<ResourceReconcileResult> ReconcileAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var volume = (VolumeResource)context.Resource;
        var name = PlatformWorkload.GetObjectName(context.Address.Application, volume.Name);
        try
        {
            if (await _engine.InspectVolumeAsync(name, cancellationToken).ConfigureAwait(false) is null)
            {
                var labels = PlatformWorkload.CreateLabels(DockerWorkloadTemplate.LabelPrefix, context.Address.Application, volume);
                labels[DockerWorkloadTemplate.ManagedByLabel] = DockerWorkloadTemplate.ManagedByValue;
                await _engine.CreateVolumeAsync(new DockerVolumeCreateRequest { Name = name, Driver = "local", Labels = labels }, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (HttpRequestException exception)
        {
            return PlatformWorkload.Failed([PlatformWorkload.Error(volume, "EngineCallFailed",
                string.Format(CultureInfo.CurrentCulture, ErrorMessages.EngineCallFailed, volume.Id, exception.Message))]);
        }

        return new ResourceReconcileResult
        {
            State = ResourceReconcileState.Ready,
            Outputs = new Dictionary<string, string>(StringComparer.Ordinal) { [NameOutput] = name },
        };
    }

    public override async ValueTask<bool> ReleaseAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var volume = (VolumeResource)context.Resource;
        if (volume.Properties.Reclaim == VolumeReclaim.Retain)
        {
            // A retained volume keeps its data after the resource is gone; only its record goes.
            return true;
        }

        try
        {
            await _engine.RemoveVolumeAsync(PlatformWorkload.GetObjectName(context.Address.Application, volume.Name), cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException)
        {
            // A volume a container still uses cannot be removed; the resource manager records a warning.
            return false;
        }
    }
}
