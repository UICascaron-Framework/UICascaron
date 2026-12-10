# Devcontainer de UICascaron

El entorno para compilar, probar e iterar en local sin instalar nada más que Docker: el SDK de .NET 10, el workload
`maui-android`, el JDK 17 y el SDK de Android (con `adb`) viven en la imagen que arma el [`Dockerfile`](Dockerfile) de
esta carpeta. Se usa de dos maneras, con la misma imagen y el mismo montaje:

- **Con VS Code:** «Reopen in Container» sobre la raíz del repo. Lee [`devcontainer.json`](devcontainer.json) y suma las
  extensiones de C#, C# Dev Kit y .NET MAUI.
- **Sin editor:** [`dev.sh`](dev.sh), para la terminal o para un agente.

## Uso sin editor

Desde la raíz del repo:

```bash
.devcontainer/dev.sh up                  # construye la imagen si falta y levanta el contenedor
.devcontainer/dev.sh prueba              # la compuerta de los PR, igual que la CI
.devcontainer/dev.sh exec bash           # una terminal adentro, en la raíz del repo
.devcontainer/dev.sh exec dotnet build Demo/UICascaron.Demo.SinMaui.slnf -c Release
.devcontainer/dev.sh down                # apaga el contenedor; la caché NuGet queda en su volumen
```

`exec` y `prueba` levantan el contenedor si no está corriendo, o lo recrean si la receta cambió.

| Variable | Para qué | Por omisión |
| --- | --- | --- |
| `DEV_NOMBRE` | Nombre del contenedor | `uicascaron-dev` |
| `DEV_NUGET` | Volumen de la caché NuGet | `uicascaron-dev-nuget`, el mismo de `devcontainer.json` |
| `DEV_DOCKER` | Opciones extra para `docker run`: límites de CPU y memoria, etiquetas, red | — |
| `FC_BASE_REF` | La rama de destino que compara `prueba` | `origin/main`, como `ci-local.sh` |

## `prueba` es la compuerta de la CI

`dev.sh prueba` corre `Demo/scripts/ci-local.sh --hasta 4`, el mismo comando que el paso «Pasos 0 a 4 de ci-local.sh»
de [`compuerta.yml`](../.github/workflows/compuerta.yml):

- la base del PR;
- el build sin el cascarón MAUI, con avisos como error;
- Core.Tests, Update.Tests y Gate.Tests.

La salida empieza con la imagen (con su id) y el comando, para que sirva de evidencia.

Adentro del contenedor `dotnet` está instalado, así que `ci-local.sh` corre los pasos ahí mismo, sin lanzar otro
contenedor.

## Una sola receta

El `Dockerfile` de esta carpeta empieza con una copia exacta de la receta de compilación de la demo,
[`Demo/contenedor/Dockerfile`](../Demo/contenedor/Dockerfile): las mismas versiones fijas que usan
`Demo/scripts/contenedor.sh` y la CI. Después agrega lo propio del devcontainer:

- un usuario `dev` con el UID y el GID de quien lo abre;
- `/nuget` para el volumen de la caché.

La compuerta controla que la copia siga siendo exacta (`ci-local.sh`, paso 0, «Receta del devcontainer»). Si cambia
la receta de la demo, hay que copiarla acá en el mismo PR.

`Demo/scripts/contenedor.sh` sigue siendo el camino de un solo uso de la demo y de las apps hechas con la plantilla:
corre un comando y se borra.

## El teléfono y el emulador

El contenedor no monta USB. El emulador o el teléfono se alcanzan por red, con el `adb` de la imagen:

```bash
.devcontainer/dev.sh exec adb connect <máquina>:<puerto>
.devcontainer/dev.sh exec adb devices -l
```

Para depurar por USB hace falta montar `/dev/bus/usb` y correr el contenedor privilegiado. No está en esta receta.

## Lo que no está verificado

- **Abrirlo con VS Code.** Se probó la imagen y `dev.sh`; «Reopen in Container» no.
- **Depurar con F5** desde la extensión de .NET MAUI contra un emulador conectado por red.
- **Un depurador de línea de comandos.** La imagen no trae ninguno; la traza es `adb logcat` más la autoprueba de la
  app.
