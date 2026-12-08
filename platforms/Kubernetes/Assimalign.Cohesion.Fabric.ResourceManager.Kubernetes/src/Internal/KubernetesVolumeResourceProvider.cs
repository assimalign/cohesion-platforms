using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using k8s.Autorest;
using k8s.Models;

using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager;
using Assimalign.Cohesion.Fabric.ResourceManager.Storage;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Internal;

/// <summary>
/// Applies a volume as a PersistentVolumeClaim of the volume's capacity and access mode, in the storage
/// class the options name or the cluster's default one.
/// </summary>
internal sealed class KubernetesVolumeResourceProvider : VolumeResourceProvider
{
    /// <summary>The output that holds the claim's name in the platform's namespace.</summary>
    public const string ClaimOutput = "claim";

    private readonly IKubernetesApi _api;
    private readonly KubernetesPlatformOptions _options;

    public KubernetesVolumeResourceProvider(IKubernetesApi api, KubernetesPlatformOptions options)
    {
        _api = api;
        _options = options;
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
        var claim = new V1PersistentVolumeClaim
        {
            ApiVersion = "v1",
            Kind = "PersistentVolumeClaim",
            Metadata = new V1ObjectMeta { Name = name, Labels = KubernetesWorkloadTemplate.CreateLabels(context.Address.Application, volume) },
            Spec = new V1PersistentVolumeClaimSpec
            {
                AccessModes = [volume.Properties.AccessMode == VolumeAccessMode.ReadWriteMany ? "ReadWriteMany" : "ReadWriteOnce"],
                StorageClassName = _options.StorageClass,
                Resources = new V1VolumeResourceRequirements
                {
                    Requests = new Dictionary<string, ResourceQuantity>
                    {
                        ["storage"] = new ResourceQuantity(volume.Properties.CapacityBytes.ToString(CultureInfo.InvariantCulture)),
                    },
                },
            },
        };

        try
        {
            await _api.ApplyNamespaceAsync(cancellationToken).ConfigureAwait(false);

            // A claim binds when the first pod that mounts it is scheduled, in a storage class that waits
            // for one, so the claim is ready once it is applied.
            await _api.ApplyAsync(claim, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpOperationException exception)
        {
            var content = exception.Response?.Content;
            return PlatformWorkload.Failed([PlatformWorkload.Error(volume, "ApiCallFailed", string.Format(CultureInfo.CurrentCulture, ErrorMessages.ApiCallFailed,
                volume.Id, string.IsNullOrWhiteSpace(content) ? exception.Message : string.Concat(exception.Message, " ", content)))]);
        }
        catch (HttpRequestException exception)
        {
            return PlatformWorkload.Failed([PlatformWorkload.Error(volume, "ApiUnreachable",
                string.Format(CultureInfo.CurrentCulture, ErrorMessages.ApiUnreachable, volume.Id, exception.Message))]);
        }

        return new ResourceReconcileResult
        {
            State = ResourceReconcileState.Ready,
            Outputs = new Dictionary<string, string>(StringComparer.Ordinal) { [ClaimOutput] = name },
        };
    }

    public override async ValueTask<bool> ReleaseAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var volume = (VolumeResource)context.Resource;
        if (volume.Properties.Reclaim == VolumeReclaim.Retain)
        {
            // A retained volume keeps its claim, and its data, after the resource is gone.
            return true;
        }

        try
        {
            await _api.DeleteAsync<V1PersistentVolumeClaim>(PlatformWorkload.GetObjectName(context.Address.Application, volume.Name), cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (HttpOperationException)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }
}
