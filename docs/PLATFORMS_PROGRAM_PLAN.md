# Deployment Platforms Program Plan (`L04.01`)

## Where the program stands

**2026-12-08.** Docker and Kubernetes run on cohesion's December fabric model as
`Assimalign.Cohesion.Fabric.ResourceManager.Docker` and
`Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes`. Each is an `IResourceManagerPlatform` with a workload provider and a volume provider, built on .NET 11
against cohesion `main` (`11.0.0-preview.0.ci.302`, after assimalign/cohesion#1959, #1960 and #1961
merged).

What the platforms do not do yet:

- **No image build.** A program workload runs the image `ProgramImages` binds to it, and fails
  with `ImageUnbound` without one.
- **No identity.** A workload's `Identity` is warned about (`IdentityNotApplied`) and not applied.
- **Docker** runs no one-shot workload, applies no readiness probe and no volume capacity.
- **Pending stays pending.** The resource manager does not reconcile a pending resource again; the
  next deploy does.

See `../cohesion/.claude/rules/fabric.md`.

## Work items

Program root **[#1](https://github.com/assimalign/cohesion-platforms/issues/1) `[L04.01.00] Cohesion - Deployment Platforms`**
in the shared org Project #13, with `Codebase = cohesion-platforms`. The area epics are
Delivery (#2), Kubernetes (#14), and Docker (#23). Features filed before 2026-10-27 describe
the first design. See the [cohesion-work-items skill](../.claude/skills/cohesion-work-items/SKILL.md).

## Cross-repository dependencies

- `CohesionPackageVersion` in
  [`Build.References.Packages.targets`](../build/Targets/Build.References.Packages.targets)
  pins the cohesion CI build. See [Build System](../.claude/rules/build-system.md#consuming-cohesion-packages)
  for the package feed and sibling checkout override.
- `ci-packages.yml` tests, packs and publishes both platform packages on every `main` push and
  same-repository pull request.

## Local development

[`scripts/New-CohesionKindCluster.ps1`](../scripts/New-CohesionKindCluster.ps1) creates a kind
cluster and local registry. See the [local Kubernetes setup](../README.md#local-kubernetes-development)
for the Podman prerequisites.

## Progress log

| Date | Item | Note |
| --- | --- | --- |
| 2026-07-20 | Program | Authored; build chain, package feed, and CI landed. Owner decision: no `IsAotCompatible` mandate in this repo. |
| 2026-09-09 – 2026-10-25 | First design | Kubernetes and Docker gateways on the first ApplicationModel design. Retired by the restart; last at `f779b85`. |
| 2026-10-27 | Application model restart | assimalign/cohesion#1759 replaced the first design. Contracts decision C5 defined the gateway/instance pairs. |
| 2026-10-30 | Kubernetes pair | Rebuilt on the restarted ApplicationModel; kind end-to-end passes locally. |
| 2026-10-31 | Docker pair | Rebuilt on the Kubernetes pair's pattern; Podman end-to-end passes locally. |
| 2026-10-31 | Revision rule | Kubernetes moved to Docker's revision and workload split (GK5, template version 3). |
| 2026-11-24 | Pairs removed | The gateway/instance pairs were removed with cohesion's old application model. |
| 2026-12-08 | Fabric platforms | Docker and Kubernetes resource manager platforms on the December fabric model; Podman end-to-end passes locally, kind end-to-end is CI-only. |
| 2026-12-08 | .NET 11 | Moved to .NET 11 and cohesion main; packages renamed `Fabric.ResourceManager.<Platform>` after cohesion inverted its area resource manager names. Kubernetes rolls a change out one pod at a time. |
