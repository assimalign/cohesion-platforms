# Assimalign.Cohesion.Fabric.ResourceManager.Docker

The Docker platform of a Cohesion resource manager. `DockerPlatform` is an
`IResourceManagerPlatform` named `docker` with two providers:

| Provider | Category | Applies |
| --- | --- | --- |
| Workload | `cohesion.workloads/workload` | One container per replica, on a bridge network, with the runtime contract as its environment |
| Volume | `cohesion.storage/volume` | A named volume on the engine's `local` driver |

## Usage

```csharp
using var platform = DockerPlatform.Create(new DockerPlatformOptions
{
    Network = "cohesion",
    ProgramImages = { ["Storefront.Web"] = "registry.example/storefront-web:1" },
});

var manager = ResourceManagerBuilder.Create().AddPlatform(platform).Build();
var result = await manager.DeployAsync(model);
```

The engine is the one `DockerPlatformOptions.Endpoint` names, else `DOCKER_HOST`, else the
platform's default socket or pipe. TLS and SSH endpoints are not supported yet.

## Outputs

A workload's outputs are `host` (its network alias), `port.<name>` for each port, `url` for its
`http` port (else its first TCP port), and `localUrl`, the address the first replica's URL port is
published at on `PublishAddress`. A volume's output is `name`.

## Dependencies

`Assimalign.Cohesion.Fabric.ResourceManager.Workloads`, `Assimalign.Cohesion.Fabric.ResourceManager.Storage`.
