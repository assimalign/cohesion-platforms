using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using k8s;
using k8s.Models;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;

/// <summary>
/// The API server calls the platform makes, in its one namespace. The real one is
/// <see cref="KubernetesApi"/>; tests use a fake cluster.
/// </summary>
internal interface IKubernetesApi : IDisposable
{
    /// <summary>Gets the namespace every call is made in.</summary>
    string Namespace { get; }

    /// <summary>Applies the namespace, server-side, as the platform's field manager.</summary>
    Task ApplyNamespaceAsync(CancellationToken cancellationToken);

    /// <summary>Applies an object of the namespace, server-side, as the platform's field manager.</summary>
    Task ApplyAsync<T>(T value, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>;

    /// <summary>Reads an object of the namespace; <see langword="null"/> when there is none by that name.</summary>
    Task<T?> ReadAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>;

    /// <summary>Deletes an object of the namespace and, in the background, what it owns; one that is gone is not an error.</summary>
    Task DeleteAsync<T>(string name, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>;

    /// <summary>Lists the pods of the namespace that match a label selector.</summary>
    Task<IReadOnlyList<V1Pod>> ListPodsAsync(string labelSelector, CancellationToken cancellationToken);
}
