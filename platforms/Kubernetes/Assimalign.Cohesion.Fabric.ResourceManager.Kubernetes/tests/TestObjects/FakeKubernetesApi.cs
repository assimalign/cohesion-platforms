using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using k8s;
using k8s.Autorest;
using k8s.Models;

using Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Internal;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes.Tests.TestObjects;

/// <summary>
/// A cluster in memory: stores what is applied by kind and name, and plays a controller that makes every
/// applied workload ready unless a test says otherwise.
/// </summary>
internal sealed class FakeKubernetesApi : IKubernetesApi
{
    private readonly Dictionary<(Type Kind, string Name), IKubernetesObject<V1ObjectMeta>> _objects = [];

    public string Namespace { get; init; } = "cohesion";

    public int NamespaceApplies { get; private set; }

    public List<IKubernetesObject<V1ObjectMeta>> Applied { get; } = [];

    public List<(Type Kind, string Name)> Deleted { get; } = [];

    public List<V1Pod> Pods { get; } = [];

    /// <summary>Gets or sets whether the controller makes an applied workload ready. Defaults to <see langword="true"/>.</summary>
    public bool Ready { get; set; } = true;

    /// <summary>Gets or sets the waiting reason of the pod the controller starts for each applied Deployment or StatefulSet; <see langword="null"/> starts none.</summary>
    public string? PodWaitingReason { get; set; }

    /// <summary>Gets or sets the error every apply throws, as an API server that refuses it.</summary>
    public HttpStatusCode? RefuseApply { get; set; }

    public T? Get<T>(string name) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        return _objects.TryGetValue((typeof(T), name), out var value) ? (T)value : null;
    }

    public IEnumerable<T> All<T>() where T : class, IKubernetesObject<V1ObjectMeta>
    {
        return _objects.Values.OfType<T>();
    }

    public Task ApplyNamespaceAsync(CancellationToken cancellationToken)
    {
        NamespaceApplies++;
        return Task.CompletedTask;
    }

    public Task ApplyAsync<T>(T value, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        if (RefuseApply is { } status)
        {
            throw new HttpOperationException("Operation returned an invalid status code '" + status + "'")
            {
                Response = new HttpResponseMessageWrapper(new HttpResponseMessage(status), "field is immutable"),
            };
        }

        var key = (value.GetType(), value.Metadata.Name);
        var generation = _objects.TryGetValue(key, out var existing) ? (existing.Metadata.Generation ?? 0) + 1 : 1;
        value.Metadata.Generation = generation;
        _objects[key] = value;
        Applied.Add(value);
        if (PodWaitingReason is { } reason && value is V1Deployment or V1StatefulSet)
        {
            var template = value is V1Deployment deployment ? deployment.Spec.Template : ((V1StatefulSet)(object)value).Spec.Template;
            Pods.Add(new V1Pod
            {
                Metadata = new V1ObjectMeta { Name = value.Metadata.Name + "-0", Labels = new Dictionary<string, string>(template.Metadata.Labels) },
                Status = new V1PodStatus
                {
                    Phase = "Pending",
                    ContainerStatuses = [new V1ContainerStatus
                    {
                        Name = KubernetesWorkloadTemplate.ContainerName,
                        Image = template.Spec.Containers[0].Image,
                        ImageID = string.Empty,
                        Ready = false,
                        RestartCount = 0,
                        State = new V1ContainerState { Waiting = new V1ContainerStateWaiting { Reason = reason, Message = "pull access denied" } },
                    }],
                },
            });
        }
        return Task.CompletedTask;
    }

    public Task<T?> ReadAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        var value = Get<T>(name);
        if (value is not null && Ready)
        {
            Reconcile(value);
        }

        return Task.FromResult(value);
    }

    public Task DeleteAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        if (_objects.Remove((typeof(T), name)))
        {
            Deleted.Add((typeof(T), name));
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<V1Pod>> ListPodsAsync(string labelSelector, CancellationToken cancellationToken)
    {
        var wanted = labelSelector.Split(',').Select(static pair => pair.Split('=')).ToDictionary(static pair => pair[0], static pair => pair[1]);
        IReadOnlyList<V1Pod> pods =
        [
            .. Pods.Where(pod => wanted.All(label => pod.Metadata?.Labels is { } labels && labels.TryGetValue(label.Key, out var value) && value == label.Value)),
        ];
        return Task.FromResult(pods);
    }

    public void Dispose()
    {
    }

    private static void Reconcile(IKubernetesObject<V1ObjectMeta> value)
    {
        switch (value)
        {
            case V1Deployment deployment:
                var replicas = deployment.Spec.Replicas ?? 1;
                deployment.Status = new V1DeploymentStatus
                {
                    ObservedGeneration = deployment.Metadata.Generation,
                    Replicas = replicas,
                    UpdatedReplicas = replicas,
                    ReadyReplicas = replicas,
                    AvailableReplicas = replicas,
                };
                break;
            case V1StatefulSet statefulSet:
                var count = statefulSet.Spec.Replicas ?? 1;
                statefulSet.Status = new V1StatefulSetStatus
                {
                    ObservedGeneration = statefulSet.Metadata.Generation,
                    Replicas = count,
                    UpdatedReplicas = count,
                    ReadyReplicas = count,
                    CurrentRevision = "r1",
                    UpdateRevision = "r1",
                };
                break;
            case V1Job job:
                job.Status = new V1JobStatus { Succeeded = 1 };
                break;
        }
    }
}
