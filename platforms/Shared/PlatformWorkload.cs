using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using Assimalign.Cohesion.Fabric.Diagnostics;
using Assimalign.Cohesion.Fabric.ResourceManager;
using Assimalign.Cohesion.Fabric.Workloads;

// Deviates from the repo namespace-matches-assembly rule per design decision: linked source that every
// platform's resource manager package compiles keeps one namespace, as platforms/Shared always has.
namespace Assimalign.Cohesion.Fabric.Platforms.Internal;

/// <summary>
/// What every platform does the same way for a workload: the name of its platform objects, the image it
/// runs, its settings resolved against the outputs the resource manager holds, the runtime-contract
/// environment it receives, the hash that decides whether a reconcile changes anything, and its outputs.
/// </summary>
/// <remarks>
/// Linked into each platform package from <c>platforms/Shared/</c>, so each keeps its own copy. Stateless.
/// </remarks>
internal static class PlatformWorkload
{
    /// <summary>The output that holds the address the workload's dependents reach it at, for example <c>http://storefront-web:8080</c>.</summary>
    public const string UrlOutput = "url";

    /// <summary>The output that holds the host name the workload's dependents reach it at.</summary>
    public const string HostOutput = "host";

    /// <summary>The prefix of the outputs that hold each port's number: <c>port.http</c>.</summary>
    public const string PortOutputPrefix = "port.";

    /// <summary>The name of the port whose address becomes the <see cref="UrlOutput"/>, when the workload has one.</summary>
    public const string HttpPortName = "http";

    // A Kubernetes object name and a Docker network alias are both at most 63 characters of DNS label.
    private const int maximumNameLength = 63;
    private const int hashLength = 10;

    /// <summary>
    /// The name of a resource's objects on the platform: the application's name, a hyphen and the
    /// resource's name. A name past 63 characters keeps its start and ends with a hash of the whole.
    /// </summary>
    /// <remarks>
    /// One resource manager serves one tenant, so the tenant is not in the name; two applications of the
    /// tenant with a resource of the same name still get distinct objects.
    /// </remarks>
    public static string GetObjectName(ApplicationId application, ResourceName resource)
    {
        var name = string.Concat(application.Name.Value, "-", resource.Value).ToLowerInvariant();
        if (name.Length <= maximumNameLength)
        {
            return name;
        }

        var hash = Hash(name)[..hashLength];
        return string.Concat(name.AsSpan(0, maximumNameLength - hashLength - 1).TrimEnd('-'), "-", hash);
    }

    /// <summary>
    /// The image a workload runs: its own image, or the image the platform's options bind to its program.
    /// </summary>
    /// <returns>The image, or <see langword="null"/> when the workload names a program no image is bound to.</returns>
    public static string? GetImage(WorkloadResource workload, IReadOnlyDictionary<string, string> programImages)
    {
        var source = workload.Source;
        if (source.Image is { Length: > 0 } image)
        {
            return image;
        }

        return source.Program is { } program && programImages.TryGetValue(program, out var bound) && !string.IsNullOrWhiteSpace(bound)
            ? bound
            : null;
    }

    /// <summary>
    /// Resolves the workload's settings: a literal is its value, an output is the value the resource
    /// manager recorded for it. An output that is not recorded adds an error diagnostic.
    /// </summary>
    /// <returns>The settings in ordinal key order, or <see langword="null"/> when one could not be resolved.</returns>
    public static SortedDictionary<string, string>? ResolveSettings(
        WorkloadResource workload,
        ResourceOperationContext context,
        List<ResourceDiagnostic> diagnostics)
    {
        var settings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var resolved = true;
        foreach (var setting in workload.Properties.Settings)
        {
            switch (setting.Value)
            {
                case ResourceValue<string>.Literal literal:
                    settings[setting.Key] = literal.Value;
                    break;
                case ResourceValue<string>.Output output when context.Outputs.TryGetValue(output.Reference, out var value):
                    settings[setting.Key] = value;
                    break;
                case ResourceValue<string>.Output output:
                    diagnostics.Add(Error(workload, "SettingOutputMissing", string.Format(CultureInfo.InvariantCulture,
                        "Setting '{0}' of workload '{1}' reads output '{2}' of '{3}', which the resource manager has not recorded.",
                        setting.Key, workload.Id, output.Reference.OutputName, output.Reference.Resource)));
                    resolved = false;
                    break;
                default:
                    diagnostics.Add(Error(workload, "SettingValueUnsupported", string.Format(CultureInfo.InvariantCulture,
                        "Setting '{0}' of workload '{1}' is neither a literal nor an output.", setting.Key, workload.Id)));
                    resolved = false;
                    break;
            }
        }

        return resolved ? settings : null;
    }

    /// <summary>
    /// The environment a workload's program receives: the runtime contract's names for who it is, where
    /// each port listens, where each mount is, and its settings as configuration.
    /// </summary>
    /// <param name="platform">The platform's name, for <c>COHESION_PLATFORM</c>.</param>
    /// <param name="application">The application the workload belongs to.</param>
    /// <param name="workload">The workload.</param>
    /// <param name="settings">The resolved settings.</param>
    /// <returns>The variables in a stable order.</returns>
    public static List<KeyValuePair<string, string>> CreateEnvironment(
        PlatformName platform,
        ApplicationId application,
        WorkloadResource workload,
        IReadOnlyDictionary<string, string> settings)
    {
        var environment = new List<KeyValuePair<string, string>>
        {
            new(AppEnvironment.Variables.Application, application.Name.Value),
            new(AppEnvironment.Variables.Resource, new ResourceAddress(application, workload.Id).ToString()),
            new(AppEnvironment.Variables.Platform, platform.Value),
        };

        if (workload.Source.Tier is { Length: > 0 } tier)
        {
            environment.Add(new(AppEnvironment.Variables.Tier, tier));
        }

        foreach (var port in workload.Properties.Ports)
        {
            environment.Add(new(AppEnvironment.Variables.Endpoint(port.Name, "HOST"), "0.0.0.0"));
            environment.Add(new(AppEnvironment.Variables.Endpoint(port.Name, "PORT"), port.Number.ToString(CultureInfo.InvariantCulture)));
            if (port.Protocol == WorkloadPortProtocol.Tcp)
            {
                environment.Add(new(AppEnvironment.Variables.Endpoint(port.Name, "SCHEME"), IsHttp(port) ? Uri.UriSchemeHttp : "tcp"));
            }
        }

        foreach (var mount in workload.Properties.Mounts)
        {
            environment.Add(new(AppEnvironment.Variables.Mount(mount.Volume.Name.Value), mount.Path));
        }

        foreach (var setting in settings)
        {
            environment.Add(new(AppEnvironment.Variables.Configuration(setting.Key), setting.Value));
        }

        return environment;
    }

    /// <summary>
    /// The workload's outputs once it is ready: its host, each port's number and, for the port named
    /// <c>http</c> or else the first TCP port, its address as <see cref="UrlOutput"/>.
    /// </summary>
    public static Dictionary<string, string> CreateOutputs(WorkloadResource workload, string host)
    {
        var outputs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [HostOutput] = host,
        };

        WorkloadPort? url = null;
        foreach (var port in workload.Properties.Ports)
        {
            outputs[PortOutputPrefix + port.Name] = port.Number.ToString(CultureInfo.InvariantCulture);
            if (port.Protocol == WorkloadPortProtocol.Tcp && (url is null || (port.Name == HttpPortName && url.Name != HttpPortName)))
            {
                url = port;
            }
        }

        if (url is not null)
        {
            outputs[UrlOutput] = string.Concat(IsHttp(url) ? "http://" : "tcp://", host, ":", url.Number.ToString(CultureInfo.InvariantCulture));
        }

        return outputs;
    }

    /// <summary>
    /// Appends one named value to a hash input, length-prefixed so no two sets of values read alike.
    /// </summary>
    public static StringBuilder Append(StringBuilder text, string name, string? value)
    {
        value ??= string.Empty;
        return text.Append(name).Append('=').Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('\n');
    }

    /// <summary>
    /// The hash input every platform shares for a workload: its image, its shape and its environment.
    /// A platform appends what only it builds, its template version first. The replica count is not in
    /// it: scaling adds or removes replicas of the same template, and replaces none.
    /// </summary>
    public static StringBuilder CreateHashInput(int templateVersion, string image, WorkloadResource workload,
        IReadOnlyList<KeyValuePair<string, string>> environment)
    {
        var spec = workload.Properties;
        var text = new StringBuilder();
        Append(text, "template", templateVersion.ToString(CultureInfo.InvariantCulture));
        Append(text, "image", image);
        Append(text, "stateful", spec.Stateful ? "true" : "false");
        Append(text, "oneShot", spec.OneShot ? "true" : "false");
        foreach (var port in spec.Ports)
        {
            Append(text, "port", string.Concat(port.Name, "/", port.Number.ToString(CultureInfo.InvariantCulture), "/", port.Protocol.ToString()));
        }

        foreach (var mount in spec.Mounts)
        {
            Append(text, "mount", string.Concat(mount.Volume.Value, "=", mount.Path));
        }

        if (spec.Readiness is { } readiness)
        {
            Append(text, "readiness", string.Concat(readiness.Port, " ", readiness.Path, " ",
                readiness.Period?.TotalSeconds.ToString(CultureInfo.InvariantCulture) ?? string.Empty));
        }

        foreach (var variable in environment)
        {
            Append(text, string.Concat("env:", variable.Key), variable.Value);
        }

        return text;
    }

    /// <summary>
    /// A lowercase hexadecimal SHA-256 of the text.
    /// </summary>
    public static string Hash(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// An error diagnostic about the workload, with its id as the path.
    /// </summary>
    public static ResourceDiagnostic Error(IResource resource, string code, string message)
    {
        return new ResourceDiagnostic(ResourceDiagnosticSeverity.Error, code, message, resource.Id.ToString());
    }

    /// <summary>
    /// A warning diagnostic about the workload, with its id as the path.
    /// </summary>
    public static ResourceDiagnostic Warning(IResource resource, string code, string message)
    {
        return new ResourceDiagnostic(ResourceDiagnosticSeverity.Warning, code, message, resource.Id.ToString());
    }

    /// <summary>
    /// The diagnostics a platform adds for what the workload asks and no platform applies yet.
    /// </summary>
    public static void AddUnappliedWarnings(WorkloadResource workload, List<ResourceDiagnostic> diagnostics)
    {
        if (workload.Properties.Identity is { } identity)
        {
            diagnostics.Add(Warning(workload, "IdentityNotApplied", string.Format(CultureInfo.InvariantCulture,
                "Workload '{0}' runs as identity '{1}', which this platform does not apply yet: it runs with the platform's default identity.",
                workload.Id, identity)));
        }
    }

    /// <summary>
    /// A failed result with the diagnostics so far.
    /// </summary>
    public static ResourceReconcileResult Failed(List<ResourceDiagnostic> diagnostics)
    {
        return new ResourceReconcileResult { State = ResourceReconcileState.Failed, Diagnostics = [.. diagnostics] };
    }

    /// <summary>
    /// Whether a port speaks HTTP: TCP, and named <c>http</c> or starting with <c>http-</c>.
    /// </summary>
    public static bool IsHttp(WorkloadPort port)
    {
        return port.Protocol == WorkloadPortProtocol.Tcp &&
            (port.Name == HttpPortName || port.Name.StartsWith("http-", StringComparison.Ordinal));
    }

    /// <summary>
    /// The labels or annotations that identify a resource's objects, in the platform's key prefix.
    /// </summary>
    public static Dictionary<string, string> CreateLabels(string prefix, ApplicationId application, IResource resource)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [string.Concat(prefix, "tenant")] = application.Tenant.Name.Value,
            [string.Concat(prefix, "application")] = application.Name.Value,
            [string.Concat(prefix, "category")] = Sanitize(resource.Category.Value),
            [string.Concat(prefix, "resource")] = resource.Name.Value,
        };
    }

    // A label value holds letters, digits, '-', '_' and '.'.
    private static string Sanitize(string value)
    {
        return new string([.. value.Select(static character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '_')]);
    }
}
