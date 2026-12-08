using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using k8s;
using k8s.Autorest;
using k8s.Models;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.Platforms.Internal;
using Assimalign.Cohesion.Fabric.ResourceManager;
using Assimalign.Cohesion.Fabric.Storage.ResourceModel;
using Assimalign.Cohesion.Fabric.Workloads;
using Assimalign.Cohesion.Fabric.ResourceManager.Workloads;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Internal;

/// <summary>
/// Runs a workload on a cluster: applies its Deployment, StatefulSet or Job and its Service when the
/// workload hash changed, waits for the rollout, and fails fast with the kubelet's reason when a pod
/// cannot run.
/// </summary>
internal sealed class KubernetesWorkloadResourceProvider : WorkloadResourceProvider
{
    private enum WorkloadKind
    {
        Deployment,
        StatefulSet,
        Job,
    }

    private readonly IKubernetesApi _api;
    private readonly KubernetesPlatformOptions _options;
    private readonly TimeProvider _time;

    public KubernetesWorkloadResourceProvider(IKubernetesApi api, KubernetesPlatformOptions options, TimeProvider time)
    {
        _api = api;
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

        foreach (var mount in workload.Properties.Mounts)
        {
            if (!mount.Volume.Category.Equals(ResourceCategory.StorageVolume))
            {
                diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadMountUnresolved",
                    Format(ErrorMessages.WorkloadMountUnresolved, workload.Id, mount.Volume, application)));
                return PlatformWorkload.Failed(diagnostics);
            }
        }

        var kind = workload.Properties.OneShot ? WorkloadKind.Job : workload.Properties.Stateful ? WorkloadKind.StatefulSet : WorkloadKind.Deployment;
        var name = PlatformWorkload.GetObjectName(application, workload.Name);
        var environment = PlatformWorkload.CreateEnvironment(KubernetesPlatform.PlatformName, application, workload, settings);
        var hash = KubernetesWorkloadTemplate.GetWorkloadHash(image, workload, environment, _options.ImagePullPolicy);
        var template = KubernetesWorkloadTemplate.CreatePodTemplate(application, workload, image, hash, environment, _options.ImagePullPolicy,
            runsOnce: kind == WorkloadKind.Job);
        var outputs = PlatformWorkload.CreateOutputs(workload, KubernetesWorkloadTemplate.GetHost(name, _api.Namespace));

        try
        {
            await _api.ApplyNamespaceAsync(cancellationToken).ConfigureAwait(false);

            // A workload that changed kind leaves no object of its earlier kind behind.
            foreach (var other in Enum.GetValues<WorkloadKind>().Where(other => other != kind))
            {
                await DeleteAsync(other, name, cancellationToken).ConfigureAwait(false);
            }

            switch (kind)
            {
                case WorkloadKind.Deployment:
                    var deployment = await _api.ReadAsync<V1Deployment>(name, cancellationToken).ConfigureAwait(false);
                    if (!IsCurrent(deployment, hash) || deployment!.Spec?.Replicas != workload.Properties.Replicas)
                    {
                        await _api.ApplyAsync(KubernetesWorkloadTemplate.CreateDeployment(name, application, workload, hash, template), cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;
                case WorkloadKind.StatefulSet:
                    var statefulSet = await _api.ReadAsync<V1StatefulSet>(name, cancellationToken).ConfigureAwait(false);
                    if (!IsCurrent(statefulSet, hash) || statefulSet!.Spec?.Replicas != workload.Properties.Replicas)
                    {
                        await _api.ApplyAsync(KubernetesWorkloadTemplate.CreateStatefulSet(name, application, workload, hash, template), cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;
                case WorkloadKind.Job:
                    var job = await _api.ReadAsync<V1Job>(name, cancellationToken).ConfigureAwait(false);
                    if (!IsCurrent(job, hash))
                    {
                        if (job is not null)
                        {
                            // A Job's pod template cannot change, so a new hash runs a new Job.
                            await _api.DeleteAsync<V1Job>(name, cancellationToken).ConfigureAwait(false);
                            if (!await WaitGoneAsync<V1Job>(name, cancellationToken).ConfigureAwait(false))
                            {
                                diagnostics.Add(PlatformWorkload.Warning(workload, "WorkloadNotReady",
                                    Format(ErrorMessages.WorkloadReplacedNotGone, name, workload.Id, _options.ReadyTimeout)));
                                return new ResourceReconcileResult { State = ResourceReconcileState.Pending, Outputs = outputs, Diagnostics = [.. diagnostics] };
                            }
                        }

                        await _api.ApplyAsync(KubernetesWorkloadTemplate.CreateJob(name, application, workload, hash, template), cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;
            }

            if (workload.Properties.Ports.Count > 0)
            {
                if (!IsCurrent(await _api.ReadAsync<V1Service>(name, cancellationToken).ConfigureAwait(false), hash))
                {
                    await _api.ApplyAsync(KubernetesWorkloadTemplate.CreateService(name, application, workload, hash), cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                await _api.DeleteAsync<V1Service>(name, cancellationToken).ConfigureAwait(false);
            }

            var state = await WaitAsync(kind, name, application, workload, hash, diagnostics, cancellationToken).ConfigureAwait(false);
            if (state == ResourceReconcileState.Failed)
            {
                return PlatformWorkload.Failed(diagnostics);
            }

            return new ResourceReconcileResult { State = state, Outputs = outputs, Diagnostics = [.. diagnostics] };
        }
        catch (HttpOperationException exception)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "ApiCallFailed", Format(ErrorMessages.ApiCallFailed, workload.Id, Describe(exception))));
            return PlatformWorkload.Failed(diagnostics);
        }
        catch (HttpRequestException exception)
        {
            diagnostics.Add(PlatformWorkload.Error(workload, "ApiUnreachable", Format(ErrorMessages.ApiUnreachable, workload.Id, exception.Message)));
            return PlatformWorkload.Failed(diagnostics);
        }
    }

    public override async ValueTask<bool> ReleaseAsync(ResourceOperationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var name = PlatformWorkload.GetObjectName(context.Address.Application, context.Resource.Name);
        try
        {
            foreach (var kind in Enum.GetValues<WorkloadKind>())
            {
                await DeleteAsync(kind, name, cancellationToken).ConfigureAwait(false);
            }

            await _api.DeleteAsync<V1Service>(name, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (HttpOperationException)
        {
            // The resource manager records a release that did not finish as a warning.
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private Task DeleteAsync(WorkloadKind kind, string name, CancellationToken cancellationToken)
    {
        return kind switch
        {
            WorkloadKind.Deployment => _api.DeleteAsync<V1Deployment>(name, cancellationToken),
            WorkloadKind.StatefulSet => _api.DeleteAsync<V1StatefulSet>(name, cancellationToken),
            _ => _api.DeleteAsync<V1Job>(name, cancellationToken),
        };
    }

    private async ValueTask<bool> WaitGoneAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        var start = _time.GetTimestamp();
        while (await _api.ReadAsync<T>(name, cancellationToken).ConfigureAwait(false) is not null)
        {
            if (_time.GetElapsedTime(start) >= _options.ReadyTimeout)
            {
                return false;
            }

            await Task.Delay(_options.PollInterval, _time, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    // Ready once the controller observed the applied generation and every replica of it is ready (a Job:
    // once it succeeded); failed at once when a pod of the current hash cannot run.
    private async ValueTask<ResourceReconcileState> WaitAsync(WorkloadKind kind, string name, ApplicationId application, WorkloadResource workload,
        string hash, List<ResourceDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (_options.ReadyTimeout <= TimeSpan.Zero)
        {
            return ResourceReconcileState.Pending;
        }

        var selector = KubernetesWorkloadTemplate.SelectResource(application, workload);
        selector[KubernetesWorkloadTemplate.WorkloadHashKey] = hash;
        var podSelector = KubernetesWorkloadTemplate.ToSelector(selector);
        var start = _time.GetTimestamp();
        while (true)
        {
            bool ready;
            switch (kind)
            {
                case WorkloadKind.Deployment:
                    ready = IsReady(await _api.ReadAsync<V1Deployment>(name, cancellationToken).ConfigureAwait(false), workload.Properties.Replicas);
                    break;
                case WorkloadKind.StatefulSet:
                    ready = IsReady(await _api.ReadAsync<V1StatefulSet>(name, cancellationToken).ConfigureAwait(false), workload.Properties.Replicas);
                    break;
                default:
                    var job = await _api.ReadAsync<V1Job>(name, cancellationToken).ConfigureAwait(false);
                    if (GetFailure(job) is { } jobFailure)
                    {
                        diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadFailed", Format(ErrorMessages.WorkloadJobFailed, name, workload.Id, jobFailure)));
                        return ResourceReconcileState.Failed;
                    }

                    ready = job?.Status?.Succeeded is > 0;
                    break;
            }

            if (ready)
            {
                return ResourceReconcileState.Ready;
            }

            // A pod of a Job that failed once is retried by the Job; the Job's own condition says when it gave up.
            if (kind != WorkloadKind.Job)
            {
                foreach (var pod in await _api.ListPodsAsync(podSelector, cancellationToken).ConfigureAwait(false))
                {
                    if (KubernetesWorkloadTemplate.GetFailure(pod) is { } failure)
                    {
                        diagnostics.Add(PlatformWorkload.Error(workload, "WorkloadFailed",
                            Format(ErrorMessages.WorkloadFailed, pod.Metadata?.Name, workload.Id, failure)));
                        return ResourceReconcileState.Failed;
                    }
                }
            }

            if (_time.GetElapsedTime(start) >= _options.ReadyTimeout)
            {
                diagnostics.Add(PlatformWorkload.Warning(workload, "WorkloadNotReady", Format(ErrorMessages.WorkloadNotReady, workload.Id, _options.ReadyTimeout)));
                return ResourceReconcileState.Pending;
            }

            await Task.Delay(_options.PollInterval, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsCurrent(IKubernetesObject<V1ObjectMeta>? value, string hash)
    {
        return value?.Metadata?.Annotations is { } annotations &&
            annotations.TryGetValue(KubernetesWorkloadTemplate.WorkloadHashKey, out var current) &&
            current == hash;
    }

    private static bool IsReady(V1Deployment? deployment, int replicas)
    {
        if (deployment?.Status is not { } status || status.ObservedGeneration < deployment.Metadata?.Generation)
        {
            return false;
        }

        // Replicas counts the pods of every revision, so an old pod still running keeps the rollout open.
        return (status.Replicas ?? 0) == replicas && (status.UpdatedReplicas ?? 0) == replicas &&
            (status.ReadyReplicas ?? 0) == replicas && (status.AvailableReplicas ?? 0) == replicas;
    }

    private static bool IsReady(V1StatefulSet? statefulSet, int replicas)
    {
        if (statefulSet?.Status is not { } status || status.ObservedGeneration < statefulSet.Metadata?.Generation)
        {
            return false;
        }

        return status.Replicas == replicas && (status.UpdatedReplicas ?? 0) == replicas && (status.ReadyReplicas ?? 0) == replicas &&
            (status.UpdateRevision is null || status.CurrentRevision == status.UpdateRevision);
    }

    private static string? GetFailure(V1Job? job)
    {
        foreach (var condition in job?.Status?.Conditions ?? [])
        {
            if (condition.Type == "Failed" && condition.Status == "True")
            {
                return string.IsNullOrWhiteSpace(condition.Message) ? condition.Reason ?? "the Job failed" : condition.Message;
            }
        }

        return null;
    }

    private static string Describe(HttpOperationException exception)
    {
        var content = exception.Response?.Content;
        return string.IsNullOrWhiteSpace(content) ? exception.Message : string.Concat(exception.Message, " ", content);
    }

    private static string Format(string format, params object?[] arguments)
    {
        return string.Format(CultureInfo.CurrentCulture, format, arguments);
    }
}
