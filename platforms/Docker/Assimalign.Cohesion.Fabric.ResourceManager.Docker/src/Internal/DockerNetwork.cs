using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;

/// <summary>
/// The one network every container of the resource manager joins. The platform creates it when it is
/// missing and never removes it: workloads outlive the resource manager, as they outlive its process.
/// </summary>
internal static class DockerNetwork
{
    /// <summary>
    /// Creates the network unless the engine has it.
    /// </summary>
    public static async Task EnsureAsync(IDockerEngine engine, string network, CancellationToken cancellationToken)
    {
        if (await engine.InspectNetworkAsync(network, cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        await engine.CreateNetworkAsync(new DockerNetworkCreateRequest
        {
            Name = network,
            Driver = "bridge",
            Labels = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [DockerWorkloadTemplate.ManagedByLabel] = DockerWorkloadTemplate.ManagedByValue,
            },
        }, cancellationToken).ConfigureAwait(false);
    }
}
