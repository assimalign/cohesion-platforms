# Kubernetes platform

The Kubernetes platform of a Cohesion resource manager: it runs fabric workloads as Deployments,
StatefulSets or Jobs with a ClusterIP Service, and fabric volumes as PersistentVolumeClaims, in one
namespace of one cluster.

| Project | Holds |
| --- | --- |
| [`Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager`](Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager/docs/OVERVIEW.md) | `KubernetesPlatform`, its options, and the workload and volume providers ([design](Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager/docs/DESIGN.md)) |

## Dependencies

- cohesion packages: `Assimalign.Cohesion.Fabric.Workloads.ResourceManager` and
  `Assimalign.Cohesion.Fabric.Storage.ResourceManager`, at the build `CohesionPackageVersion` pins.
- `KubernetesClient`, pinned in `build/Targets/Build.References.Packages.targets`.
- `platforms/Shared/PlatformWorkload.cs`, compiled in as internal source.

## Tests

`dotnet test platforms/Kubernetes/Assimalign.Cohesion.Fabric.Kubernetes.ResourceManager/tests` runs the
unit tests against an in-memory cluster. Set `COHESION_KIND_CONTEXT` to a kubeconfig context (such
as `kind-cohesion` from `scripts/New-CohesionKindCluster.ps1`) to also run `KubernetesEndToEndTests`;
`e2e-kubernetes.yml` runs it weekly and on demand.
