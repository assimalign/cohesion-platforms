# Kubernetes platform

The Kubernetes platform of a Cohesion resource manager: it runs fabric workloads as Deployments,
StatefulSets or Jobs with a ClusterIP Service, and fabric volumes as PersistentVolumeClaims, in one
namespace of one cluster.

| Project | Holds |
| --- | --- |
| [`Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes`](Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes/docs/OVERVIEW.md) | `KubernetesPlatform`, its options, and the workload and volume providers ([design](Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes/docs/DESIGN.md)) |

## Dependencies

- cohesion packages: `Assimalign.Cohesion.Fabric.ResourceManager.Workloads` and
  `Assimalign.Cohesion.Fabric.ResourceManager.Storage`, at the build `CohesionPackageVersion` pins.
- `KubernetesClient`, pinned in `build/Targets/Build.References.Packages.targets`.
- `platforms/Shared/PlatformWorkload.cs`, compiled in as internal source.

## Tests

`dotnet test platforms/Kubernetes/Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes/tests` runs the
unit tests against an in-memory cluster. Set `COHESION_KIND_CONTEXT` to a kubeconfig context (such
as `kind-cohesion` from `scripts/New-CohesionKindCluster.ps1`) to also run `KubernetesEndToEndTests`;
`e2e-kubernetes.yml` runs it weekly and on demand.
