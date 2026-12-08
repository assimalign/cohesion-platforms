using System;

using Xunit;

namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Tests.TestObjects;

/// <summary>
/// A test that runs against a real Docker-compatible engine: skipped unless <c>COHESION_DOCKER_E2E</c>
/// is <c>1</c>. The engine is the one <c>DOCKER_HOST</c> names, or the platform's default socket.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DockerEngineFactAttribute : FactAttribute
{
    public const string EnableVariable = "COHESION_DOCKER_E2E";

    public DockerEngineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) is not ("1" or "true"))
        {
            Skip = $"Set {EnableVariable}=1 to run it against the Docker-compatible engine DOCKER_HOST names, or the platform's default socket.";
        }
    }
}
