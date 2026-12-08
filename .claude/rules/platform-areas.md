# Platform Areas (`platforms/**`)

This repository holds each platform's resource manager package,
`Assimalign.Cohesion.Fabric.ResourceManager.<Platform>`, named as a fabric area's resource manager
project is. It holds the platform's `IResourceManagerPlatform` and its resource providers, which
derive from the fabric area bases (`WorkloadResourceProvider`, `VolumeResourceProvider`). See
`../cohesion/.claude/rules/fabric.md`.

## Layout

```
platforms/
├── Shared/        PlatformWorkload.cs: linked into each platform as Internal source
├── Docker/        Fabric.ResourceManager.Docker
└── Kubernetes/    Fabric.ResourceManager.Kubernetes
```

- A platform type package, `Assimalign.Cohesion.Fabric.<Platform>`, comes when a platform needs a
  resource type of its own. None does yet.
- What every platform does the same way for a workload (object names, the runtime contract's
  environment, outputs, the workload hash, diagnostics) is `platforms/Shared/PlatformWorkload.cs`,
  compiled into each platform with `<Compile Include="..\..\..\Shared\PlatformWorkload.cs"
  Link="Internal\PlatformWorkload.cs" />`. It is internal in each assembly, so it is no public
  surface.
- A provider reports a failure as a `ResourceDiagnostic` with a stable code and a Failed state; it
  throws only on a bad argument.

## Layering

Do not reference `Microsoft.Extensions.*` packages.

`build/Targets/Build.Rules.targets` enforces **COHPLT001** for shipped projects under
`platforms/**`. It excludes `tests/`, `samples/`, `examples/`, and `fixtures/` by path.
It checks the project-reference graph and the resolved compile and runtime assembly closure
after `ResolveAssemblyReferences`, including transitive and package-delivered assemblies.
It names every offending assembly.

COHPLT001 rejects `Assimalign.Cohesion.<X>.ApplicationModel`,
`Assimalign.Cohesion.<X>.Hosting[.*]`, `Assimalign.Cohesion.<X>.Application`, and
`Microsoft.Extensions.*`.

Since .NET 11, `Microsoft.NETCore.App` itself carries `Microsoft.Extensions.*.Abstractions` and the
Logging and Options source generators. `build/Targets/Build.References.Framework.targets` removes them
from every project's compile references and analyzers after the targeting pack resolves (owner
decision, 2026-12-08: the partial hide), so code cannot name their types and COHPLT001 never sees
them. They stay in the shared framework at run time. The Cohesion SDK carries the same target.

## CI and packages

- **`ci-packages.yml`** tests and packs every project in `CI_PACKAGE_PROJECTS` on every `main`
  push and same-repository pull request, and publishes them. The
  publisher targets Assimalign GitHub Packages and uses CI versions (`11.0.0-preview.0.ci.<run>`
  or `11.0.0-preview.0.pr.<pr>.<run>`).
- **The cohesion pin.** `CohesionPackageVersion` in
  `build/Targets/Build.References.Packages.targets` pins a single cohesion CI build from its
  own `ci-packages.yml`. A pull request's cohesion CI versions are deleted when it closes.
  Move the pin to a `main` build once it merges. Locally,
  `.github/scripts/Pack-CohesionSibling.ps1 -Local` packs the sibling cohesion checkout,
  and `-p:CohesionSiblingPackageVersion=<version>` selects it.

## AOT posture

**No hard AOT mandate in this repo** (owner decision, 2026-07-20): gateways are deploy-time control
planes, so `KubernetesClient` and similar dependencies need no exception machinery. The cohesion
repo's deployed runtime libraries retain their AOT mandate. Keep source-generated serialization as
the default. Reintroducing a repo-wide mandate requires explicit owner confirmation under
`deviations.md`.

## Changing these rules

Changing a hard rule means updating this file, every affected area `README.md` and `DESIGN.md`, and
any build enforcement in the same commit, with the owner's confirmation under `deviations.md`.
