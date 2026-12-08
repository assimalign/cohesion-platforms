using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using k8s;
using k8s.Autorest;
using k8s.Models;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;

/// <summary>
/// The API server, through the Kubernetes client, in one namespace. Every write is a server-side apply
/// under the platform's field manager, so a reconcile states the whole object and never reads a
/// resource version first.
/// </summary>
internal sealed class KubernetesApi : IKubernetesApi
{
    private const string fieldManager = "cohesion-resource-manager";

    private readonly k8s.Kubernetes _client;
    private int _isDisposed;

    public KubernetesApi(KubernetesClientConfiguration configuration, string ns)
    {
        _client = new k8s.Kubernetes(configuration);
        Namespace = ns;
    }

    public string Namespace { get; }

    public async Task ApplyNamespaceAsync(CancellationToken cancellationToken)
    {
        var ns = new V1Namespace
        {
            ApiVersion = "v1",
            Kind = "Namespace",
            Metadata = new V1ObjectMeta
            {
                Name = Namespace,
                Labels = new Dictionary<string, string> { [KubernetesWorkloadTemplate.ManagedByLabel] = KubernetesWorkloadTemplate.ManagedByValue },
            },
        };
        await _client.CoreV1.PatchNamespaceAsync(Apply(ns), Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ApplyAsync<T>(T value, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        var name = value.Metadata.Name;
        var patch = Apply(value);
        switch (value)
        {
            case V1Deployment:
                await _client.AppsV1.PatchNamespacedDeploymentAsync(patch, name, Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case V1StatefulSet:
                await _client.AppsV1.PatchNamespacedStatefulSetAsync(patch, name, Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case V1Job:
                await _client.BatchV1.PatchNamespacedJobAsync(patch, name, Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case V1Service:
                await _client.CoreV1.PatchNamespacedServiceAsync(patch, name, Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case V1PersistentVolumeClaim:
                await _client.CoreV1.PatchNamespacedPersistentVolumeClaimAsync(patch, name, Namespace, fieldManager: fieldManager, force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new NotSupportedException(typeof(T).Name);
        }
    }

    public async Task<T?> ReadAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        try
        {
            object read = typeof(T) switch
            {
                var type when type == typeof(V1Deployment) => await _client.AppsV1.ReadNamespacedDeploymentAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false),
                var type when type == typeof(V1StatefulSet) => await _client.AppsV1.ReadNamespacedStatefulSetAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false),
                var type when type == typeof(V1Job) => await _client.BatchV1.ReadNamespacedJobAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false),
                var type when type == typeof(V1Service) => await _client.CoreV1.ReadNamespacedServiceAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false),
                var type when type == typeof(V1PersistentVolumeClaim) => await _client.CoreV1.ReadNamespacedPersistentVolumeClaimAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false),
                _ => throw new NotSupportedException(typeof(T).Name),
            };
            return (T)read;
        }
        catch (HttpOperationException exception) when (exception.Response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>
    {
        try
        {
            if (typeof(T) == typeof(V1Deployment))
            {
                await _client.AppsV1.DeleteNamespacedDeploymentAsync(name, Namespace, propagationPolicy: "Background", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (typeof(T) == typeof(V1StatefulSet))
            {
                await _client.AppsV1.DeleteNamespacedStatefulSetAsync(name, Namespace, propagationPolicy: "Background", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (typeof(T) == typeof(V1Job))
            {
                await _client.BatchV1.DeleteNamespacedJobAsync(name, Namespace, propagationPolicy: "Background", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (typeof(T) == typeof(V1Service))
            {
                await _client.CoreV1.DeleteNamespacedServiceAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (typeof(T) == typeof(V1PersistentVolumeClaim))
            {
                await _client.CoreV1.DeleteNamespacedPersistentVolumeClaimAsync(name, Namespace, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new NotSupportedException(typeof(T).Name);
            }
        }
        catch (HttpOperationException exception) when (exception.Response.StatusCode == HttpStatusCode.NotFound)
        {
            // Already gone.
        }
    }

    public async Task<IReadOnlyList<V1Pod>> ListPodsAsync(string labelSelector, CancellationToken cancellationToken)
    {
        var pods = await _client.CoreV1.ListNamespacedPodAsync(Namespace, labelSelector: labelSelector, cancellationToken: cancellationToken).ConfigureAwait(false);
        return pods.Items is null ? [] : [.. pods.Items];
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
        {
            _client.Dispose();
        }
    }

    /// <summary>
    /// Resolves the cluster as kubectl does: the named kubeconfig, <c>KUBECONFIG</c>, the default
    /// kubeconfig, then the pod's service account when the resource manager runs in the cluster.
    /// </summary>
    /// <exception cref="FileNotFoundException">The named kubeconfig does not exist.</exception>
    public static KubernetesClientConfiguration ResolveConfiguration(KubernetesPlatformOptions options)
    {
        if (options.KubeConfigPath is { } path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(path, path);
            }

            return KubernetesClientConfiguration.BuildConfigFromConfigFile(path, options.Context);
        }

        if (Environment.GetEnvironmentVariable("KUBECONFIG") is { Length: > 0 } variable)
        {
            foreach (var candidate in variable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (File.Exists(candidate))
                {
                    return KubernetesClientConfiguration.BuildConfigFromConfigFile(candidate, options.Context);
                }
            }
        }

        if (File.Exists(KubernetesClientConfiguration.KubeConfigDefaultLocation))
        {
            return KubernetesClientConfiguration.BuildConfigFromConfigFile(KubernetesClientConfiguration.KubeConfigDefaultLocation, options.Context);
        }

        return KubernetesClientConfiguration.InClusterConfig();
    }

    private static V1Patch Apply<T>(T value)
    {
        return new V1Patch(KubernetesJson.Serialize(value), V1Patch.PatchType.ApplyPatch);
    }
}
