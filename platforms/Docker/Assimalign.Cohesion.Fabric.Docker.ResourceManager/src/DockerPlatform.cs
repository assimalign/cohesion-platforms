using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

using Assimalign.Cohesion.Fabric.Docker.ResourceManager.Internal;
using Assimalign.Cohesion.Fabric.Platforms;
using Assimalign.Cohesion.Fabric.ResourceManager;

namespace Assimalign.Cohesion.Fabric.Docker.ResourceManager;

/// <summary>
/// The Docker platform of a resource manager: runs workloads as containers and applies volumes as named
/// volumes on one Docker-compatible engine, Podman's included.
/// </summary>
/// <remarks>
/// Pass it to the resource manager builder's <c>AddPlatform</c>. The platform owns its engine connection;
/// dispose it after the resource manager stops. Containers outlive the platform: a resource manager that
/// runs again over the same network finds them by their labels.
/// </remarks>
public sealed partial class DockerPlatform : IResourceManagerPlatform, IDisposable
{
    private readonly IDockerEngine _engine;
    private int _isDisposed;

    internal DockerPlatform(IDockerEngine engine, DockerPlatformOptions options, TimeProvider time)
    {
        _engine = engine;
        Options = options;
        Providers =
        [
            new DockerWorkloadResourceProvider(engine, options, time),
            new DockerVolumeResourceProvider(engine),
        ];
    }

    /// <summary>
    /// Gets the platform's name, <c>docker</c>, which a platform resource of this platform carries.
    /// </summary>
    public static PlatformName PlatformName { get; } = "docker";

    /// <summary>
    /// Gets the platform's name, <c>docker</c>.
    /// </summary>
    public PlatformName Name => PlatformName;

    /// <summary>
    /// Gets the platform's providers: workloads and volumes.
    /// </summary>
    public IReadOnlyList<IResourceManagerProvider> Providers { get; }

    /// <summary>
    /// Gets the options the platform was created with.
    /// </summary>
    public DockerPlatformOptions Options { get; }

    /// <summary>
    /// Creates the platform over the engine the options name.
    /// </summary>
    /// <param name="options">The options; <see langword="null"/> uses the defaults.</param>
    /// <returns>The platform.</returns>
    /// <exception cref="ArgumentException">The network name, the endpoint or an image binding is not valid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The ready timeout is negative, or the poll interval is not positive.</exception>
    /// <exception cref="NotSupportedException">The endpoint asks for TLS or SSH.</exception>
    public static DockerPlatform Create(DockerPlatformOptions? options = null)
    {
        options ??= new DockerPlatformOptions();
        Validate(options);
        return new DockerPlatform(new DockerEngineClient(DockerEngineEndpoint.Resolve(options.Endpoint)), options, TimeProvider.System);
    }

    /// <summary>
    /// Releases the engine connection. The containers keep running.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
        {
            _engine.Dispose();
        }
    }

    internal static void Validate(DockerPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Network is null || options.Network.Length > 63 || !NetworkPattern().IsMatch(options.Network))
        {
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, ErrorMessages.NetworkInvalid, options.Network), nameof(options));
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

        ArgumentException.ThrowIfNullOrWhiteSpace(options.PublishAddress, nameof(options));
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex NetworkPattern();
}
