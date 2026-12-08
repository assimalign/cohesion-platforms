# Assimalign.Cohesion.Fabric.ResourceManager.Kubernetes

The Kubernetes platform of a Cohesion resource manager. `KubernetesPlatform` is an
`IResourceManagerPlatform` named `kubernetes` with two providers:

| Provider | Category | Applies |
| --- | --- | --- |
| Workload | `cohesion.workloads/workload` | A Deployment (a StatefulSet when stateful, a Job when it runs once) and a ClusterIP Service over its ports |
| Volume | `cohesion.storage/volume` | A PersistentVolumeClaim of the volume's capacity and access mode |

## Usage

```csharp
using var platform = KubernetesPlatform.Create(new KubernetesPlatformOptions
{
    Context = "kind-cohesion",
    Namespace = "storefront",
    ProgramImages = { ["Storefront.Web"] = "localhost:5001/storefront-web:1" },
});

var manager = ResourceManagerBuilder.Create().AddPlatform(platform).Build();
var result = await manager.DeployAsync(model);
```

The cluster is resolved as kubectl does: `KubeConfigPath`, else `KUBECONFIG`, else the default
kubeconfig, else the pod's service account.

## Outputs

A workload's outputs are `host` (`<name>.<namespace>.svc`), `port.<name>` for each port, and `url`
for its `http` port (else its first TCP port). A volume's output is `claim`.

## Dependencies

`Assimalign.Cohesion.Fabric.ResourceManager.Workloads`, `Assimalign.Cohesion.Fabric.ResourceManager.Storage`, `KubernetesClient`.
