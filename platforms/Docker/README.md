# Docker platform

The Docker platform of a Cohesion resource manager: it runs fabric workloads as containers and
fabric volumes as named volumes on one Docker-compatible engine, Podman's included.

| Project | Holds |
| --- | --- |
| [`Assimalign.Cohesion.Fabric.ResourceManager.Docker`](Assimalign.Cohesion.Fabric.ResourceManager.Docker/docs/OVERVIEW.md) | `DockerPlatform`, its options, and the workload and volume providers ([design](Assimalign.Cohesion.Fabric.ResourceManager.Docker/docs/DESIGN.md)) |

## Dependencies

- cohesion packages: `Assimalign.Cohesion.Fabric.ResourceManager.Workloads` and
  `Assimalign.Cohesion.Fabric.ResourceManager.Storage`, at the build `CohesionPackageVersion` pins.
- `platforms/Shared/PlatformWorkload.cs`, compiled in as internal source.
- No Docker SDK: the engine API is spoken over its Unix socket, named pipe or plain TCP with
  `HttpClient` and source-generated JSON.

## Tests

`dotnet test platforms/Docker/Assimalign.Cohesion.Fabric.ResourceManager.Docker/tests` runs the unit
tests against an in-memory engine. Set `COHESION_DOCKER_E2E=1` to also run `DockerEndToEndTests`
against the engine `DOCKER_HOST` names; `e2e-docker.yml` runs it weekly and on demand.
