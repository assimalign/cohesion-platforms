# Design: Assimalign.Cohesion.Fabric.ResourceManager.Docker

## Design intent

A resource manager reconciles each resource of a model through the provider of its category. This
package is the provider set for one Docker-compatible engine. It converges the engine on the model
and says why when it cannot, as diagnostics the deploy result carries.

```mermaid
flowchart LR
    RM[ResourceManagerHost] -->|ReconcileAsync| WP[DockerWorkloadResourceProvider]
    RM -->|ReconcileAsync| VP[DockerVolumeResourceProvider]
    WP --> T[DockerWorkloadTemplate]
    WP --> S[PlatformWorkload<br/>platforms/Shared]
    WP --> E[IDockerEngine]
    VP --> E
    E -->|HTTP over socket / pipe / TCP| D[(Docker or Podman engine)]
```

## Decisions

- **Named `Fabric.ResourceManager.Docker`, not `Fabric.Docker.Drivers`.** The fabric areas name the
  project that holds resource providers `Fabric.ResourceManager.<Area>`; a platform's providers are
  the same kind of project. A `Fabric.Docker` types project comes when the platform needs a resource
  type of its own.
- **Providers derive from the fabric area bases** (`WorkloadResourceProvider`,
  `VolumeResourceProvider`), so the category and the typed plan step come from the area.
- **The engine API over `HttpClient`, not a Docker SDK.** It keeps the closure small and speaks to
  Podman unchanged. `IDockerEngine` is the seam the tests fake.
- **A workload hash decides replacement.** The hash covers the template version, image, shape
  (ports, mounts, readiness, stateful, one-shot), environment, network and publish address, but not
  the replica count: scaling adds or removes replicas of the same hash and replaces none. A container whose hash label matches is kept;
  any other container of the resource is replaced, and removed only once the new replicas run, so a
  failed rollout leaves the old one serving.
- **Ready means running on two inspections in a row**, so a program that exits at start is not
  taken for one that runs. A container that exits or cannot start fails the reconcile at once, with
  its last log lines in the diagnostic.
- **Init in every container** (`HostConfig.Init`), so the program is not PID 1 and can end itself on
  an unhandled start failure.

## Lifecycle

`DockerPlatform` owns its engine connection and disposes it; the containers outlive it and a later
resource manager finds them by label. A resource removed from the model is released: its containers
are removed, and its volume too unless the volume's reclaim is `Retain`.

## Error model

A provider never throws for a cluster condition. It returns a Failed result with a diagnostic whose
code is stable: `ImageUnbound`, `ImageMissingLocally`, `ImagePullFailed`, `SettingOutputMissing`,
`WorkloadMountUnresolved`, `WorkloadOneShotUnsupported`, `WorkloadFailed`, `EngineCallFailed`. A
workload not ready within `ReadyTimeout` is Pending with the warning `WorkloadNotReady`. `Create`
throws only for invalid options.

## Non-goals and gaps

- No image build: a program workload needs a `ProgramImages` entry.
- No one-shot workloads, no readiness probe, no volume capacity or access mode (the local driver
  has neither).
- A workload's identity is not applied (`IdentityNotApplied` warning).
- No TLS or SSH engine endpoints.
