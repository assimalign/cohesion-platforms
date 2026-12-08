namespace Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager.Internal;

// This repository generates no resource accessors, so the messages are constants in one place.
internal static class ErrorMessages
{
    public const string NamespaceInvalid = "A namespace is 1 to 63 lowercase ASCII letters, digits, or hyphens, starting and ending with a letter or digit; '{0}' is not one.";

    public const string ReadyTimeoutInvalid = "The ready timeout is zero or more; zero applies the objects without waiting for them to be ready.";

    public const string PollIntervalInvalid = "The poll interval is more than zero.";

    public const string ImagePullPolicyInvalid = "The image pull policy is IfNotPresent, Always, or Never; '{0}' is none of them.";

    public const string KubeConfigMissing = "The kubeconfig file '{0}' does not exist.";

    public const string ImageUnbound = "Workload '{0}' runs program '{1}', and no image is bound to it: bind one in KubernetesPlatformOptions.ProgramImages. Nothing turns a project into an image yet.";

    public const string WorkloadMountUnresolved = "Workload '{0}' mounts volume '{1}', which is not a volume of application '{2}' on this platform.";

    public const string WorkloadFailed = "Pod '{0}' of workload '{1}' cannot run: {2}";

    public const string WorkloadJobFailed = "Job '{0}' of workload '{1}' failed: {2}";

    public const string WorkloadNotReady = "Workload '{0}' was not ready within {1}; the resource manager records it as pending.";

    public const string WorkloadReplacedNotGone = "The earlier Job '{0}' of workload '{1}' was still being deleted after {2}; the resource manager records the workload as pending.";

    public const string ApiCallFailed = "The Kubernetes API server refused a call for '{0}': {1}";

    public const string ApiUnreachable = "The Kubernetes API server cannot be reached for '{0}': {1}";
}
