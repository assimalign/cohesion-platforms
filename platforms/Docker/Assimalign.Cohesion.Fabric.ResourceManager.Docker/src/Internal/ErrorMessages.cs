namespace Assimalign.Cohesion.Fabric.ResourceManager.Docker.Internal;

// This repository generates no resource accessors, so the messages are constants in one place.
internal static class ErrorMessages
{
    public const string NetworkInvalid = "A network name is 1 to 63 lowercase ASCII letters, digits, or hyphens, starting and ending with a letter or digit; '{0}' is not one.";

    public const string ReadyTimeoutInvalid = "The ready timeout is zero or more; zero applies the containers without waiting for them to run.";

    public const string PollIntervalInvalid = "The poll interval is more than zero.";

    public const string ImageUnbound = "Workload '{0}' runs program '{1}', and no image is bound to it: bind one in DockerPlatformOptions.ProgramImages. Nothing turns a project into an image yet.";

    public const string ImageMissingLocally = "The engine has no image '{0}' for workload '{1}', and the image pull policy is Never.";

    public const string ImagePullFailed = "The engine could not pull image '{0}' for workload '{1}': {2}";

    public const string ImagePullPolicyInvalid = "The image pull policy is IfNotPresent, Always, or Never; '{0}' is none of them.";

    public const string WorkloadFailed = "Container '{0}' of workload '{1}' cannot run: {2}";

    public const string WorkloadOutput = "{0} Its last output:{1}{2}";

    public const string WorkloadNotReady = "Workload '{0}' did not have {1} running container(s) within {2}; the resource manager records it as pending.";

    public const string WorkloadOneShotUnsupported = "Workload '{0}' runs once to completion, which the Docker platform does not run yet.";

    public const string WorkloadMountUnresolved = "Workload '{0}' mounts volume '{1}', which is not a volume of application '{2}' on this platform.";

    public const string EngineCallFailed = "The Docker engine refused a call for '{0}': {1}";

    public const string EngineEndpointInvalid = "A Docker engine endpoint is unix:///path/to/socket, npipe:////./pipe/name, or tcp://host:port; '{0}' is none of them.";

    public const string EngineTlsUnsupported = "The Docker platform speaks to an engine over a Unix socket, a named pipe, or plain TCP; '{0}' asks for TLS or SSH, which it does not speak yet.";

    public const string EngineUnreachable = "The Docker engine at '{0}' cannot be reached. Start Docker, or the Podman machine, or name the engine with DockerPlatformOptions.Endpoint or the DOCKER_HOST variable.";

    public const string EngineRequestFailed = "The Docker engine answered {0} {1} with HTTP {2}.";

    public const string EngineRequestUnanswered = "The Docker engine did not answer {0} {1}.";

    public const string EngineAnswerInvalid = "The Docker engine's answer is not the JSON the API documents.";

    public const string EngineVersionInvalid = "The Docker engine reports API version '{0}', which is not a version.";

    public const string EngineVersionUnsupported = "The Docker engine speaks API versions {0} to {1}, and this client {2} to {3}.";
}
