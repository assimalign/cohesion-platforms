using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

using Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;
using Assimalign.Cohesion.Fabric.Platforms;
using Assimalign.Cohesion.Fabric.ResourceManager;

namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager;

/// <summary>
/// The Kubernetes platform of a resource manager: runs workloads as Deployments, StatefulSets or Jobs with
/// a Service, and applies volumes as PersistentVolumeClaims, in one namespace of one cluster.
/// </summary>
/// <remarks>
/// Pass it to the resource manager builder's <c>AddPlatform</c>. The platform owns its API server
/// connection; dispose it after the resource manager stops. The objects outlive the platform: a resource
/// manager that runs again over the same namespace applies over them.
/// </remarks>
public sealed partial class KubernetesPlatform : IResourceManagerPlatform, IDisposable
{
    private readonly IKubernetesApi _api;
    private int _isDisposed;

    internal KubernetesPlatform(IKubernetesApi api, KubernetesPlatformOptions options, TimeProvider time)
    {
        _api = api;
        Options = options;
        Providers =
        [
            new KubernetesWorkloadResourceProvider(api, options, time),
            new KubernetesVolumeResourceProvider(api, options),
        ];
    }

    /// <summary>
    /// Gets the platform's name, <c>kubernetes</c>, which a platform resource of this platform carries.
    /// </summary>
    public static PlatformName PlatformName { get; } = "kubernetes";

    /// <summary>
    /// Gets the platform's name, <c>kubernetes</c>.
    /// </summary>
    public PlatformName Name => PlatformName;

    /// <summary>
    /// Gets the platform's providers: workloads and volumes.
    /// </summary>
    public IReadOnlyList<IResourceManagerProvider> Providers { get; }

    /// <summary>
    /// Gets the options the platform was created with.
    /// </summary>
    public KubernetesPlatformOptions Options { get; }

    /// <summary>
    /// Creates the platform over the cluster the options name.
    /// </summary>
    /// <param name="options">The options; <see langword="null"/> uses the defaults.</param>
    /// <returns>The platform.</returns>
    /// <exception cref="ArgumentException">The namespace or the image pull policy is not valid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The ready timeout is negative, or the poll interval is not positive.</exception>
    /// <exception cref="FileNotFoundException">The named kubeconfig does not exist.</exception>
    /// <exception cref="k8s.Exceptions.KubeConfigException">No kubeconfig was found and the resource manager does not run in a cluster.</exception>
    public static KubernetesPlatform Create(KubernetesPlatformOptions? options = null)
    {
        options ??= new KubernetesPlatformOptions();
        Validate(options);
        if (options.KubeConfigPath is { } path && !File.Exists(path))
        {
            throw new FileNotFoundException(string.Format(CultureInfo.CurrentCulture, ErrorMessages.KubeConfigMissing, path), path);
        }

        return new KubernetesPlatform(new KubernetesApi(KubernetesApi.ResolveConfiguration(options), options.Namespace), options, TimeProvider.System);
    }

    /// <summary>
    /// Releases the API server connection. The objects stay in the cluster.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
        {
            _api.Dispose();
        }
    }

    internal static void Validate(KubernetesPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Namespace is null || options.Namespace.Length > 63 || !NamespacePattern().IsMatch(options.Namespace))
        {
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, ErrorMessages.NamespaceInvalid, options.Namespace), nameof(options));
        }

        if (!Enum.IsDefined(options.ImagePullPolicy))
        {
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, ErrorMessages.ImagePullPolicyInvalid, options.ImagePullPolicy), nameof(options));
        }

        if (options.ReadyTimeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.ReadyTimeout, ErrorMessages.ReadyTimeoutInvalid);
        }

        if (options.PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.PollInterval, ErrorMessages.PollIntervalInvalid);
        }
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex NamespacePattern();
}
