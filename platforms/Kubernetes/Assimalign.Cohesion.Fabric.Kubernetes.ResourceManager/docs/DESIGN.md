# Design: Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager

## Design intent

The provider set for one namespace of one cluster. It states each resource's objects with
server-side apply, waits for the rollout, and says why when a pod cannot run.

```mermaid
flowchart LR
    RM[ResourceManagerHost] -->|ReconcileAsync| WP[KubernetesWorkloadResourceProvider]
    RM -->|ReconcileAsync| VP[KubernetesVolumeResourceProvider]
    WP --> T[KubernetesWorkloadTemplate]
    WP --> S[PlatformWorkload<br/>platforms/Shared]
    WP --> A[IKubernetesApi]
    VP --> A
    A -->|server-side apply| K[(API server)]
```

## Decisions

- **Named `Fabric.Kubernetes.ResourceManager`**, as a fabric area's provider project is; see the
  Docker platform's DESIGN.md for the same reasoning.
- **Server-side apply with force, under the field manager `cohesion-resource-manager`.** A reconcile
  states the whole object and never reads a resource version first.
- **Apply only when the hash changed.** Each object carries the workload hash as an annotation; a
  reconcile reads it and skips the apply when it matches, so an unchanged deploy writes nothing.
- **One kind per workload.** Stateless is a Deployment, `Stateful` a StatefulSet (its Service named
  as its governing service), `OneShot` a Job. Applying one kind deletes the other two of the same
  name, so a workload that changes kind leaves nothing behind.
- **A Job is replaced, not patched.** Its pod template cannot change, so a new hash deletes the Job,
  waits until it is gone, and applies a new one.
- **Selectors never change.** They carry application, category and resource labels, never the hash
  or the tenant, because a Deployment's selector is immutable.
- **Ready means the controller observed the applied generation and every replica of it is ready**
  (`Replicas`, `UpdatedReplicas`, `ReadyReplicas` and `AvailableReplicas` all equal the spec), or,
  for a Job, that it succeeded. A pod of the current hash that is waiting on a reason that does not
  resolve by itself (`ImagePullBackOff`, `CrashLoopBackOff`, `CreateContainerConfigError`, …) or has
  restarted three times fails the reconcile at once.
- **The process namespace is shared** (`ShareProcessNamespace`), so the pause container is PID 1 and
  the program can end itself on a start failure.
- **The claim is ready once applied.** A claim in a `WaitForFirstConsumer` class binds only when a
  pod that mounts it is scheduled, so waiting for `Bound` would deadlock the workload that mounts it.

## Lifecycle

`KubernetesPlatform` owns its client and disposes it; the objects stay in the cluster. The platform
applies its namespace on every reconcile and never deletes it. A released workload deletes its
Deployment, StatefulSet, Job and Service with background propagation; a released volume deletes its
claim unless the volume's reclaim is `Retain`.

## Error model

A provider never throws for a cluster condition. It returns a Failed result with a stable code:
`ImageUnbound`, `SettingOutputMissing`, `WorkloadMountUnresolved`, `WorkloadFailed`,
`ApiCallFailed` (with the API server's answer), `ApiUnreachable`. A workload not ready within
`ReadyTimeout` is Pending with the warning `WorkloadNotReady`. `Create` throws only for invalid
options or a missing kubeconfig.

## Non-goals and gaps

- No image build: a program workload needs a `ProgramImages` entry.
- A workload's identity is not applied (`IdentityNotApplied` warning).
- No ingress: a workload is reachable inside the cluster through its Service.
- The StatefulSet's Service is a ClusterIP Service, not a headless one, so pods have no stable
  per-pod DNS names yet.
