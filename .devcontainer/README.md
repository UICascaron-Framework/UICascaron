# Devcontainer de UICascaron

El entorno para compilar, probar e iterar en local sin instalar nada más que Docker: el SDK de .NET 10, el workload
`maui-android`, el JDK 17 y el SDK de Android (con `adb`) viven en la imagen que arma el [`Dockerfile`](Dockerfile) de
esta carpeta. Se usa de dos maneras, con la misma receta y el mismo montaje:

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
.devcontainer/dev.sh down                # apaga el contenedor; la caché NuGet y las claves de adb quedan
```

Sólo `up` construye la imagen y crea el contenedor. `exec` y `prueba` usan el que dejó `up`:
- si está detenido, lo arrancan con las mismas opciones;
- si no existe, o la receta cambió, piden correr `up` otra vez.

Así los límites y las etiquetas de `DEV_DOCKER` son siempre los del `up`. Quien comparte la máquina y necesita reservar
CPU y memoria lo hace antes del `up`, que es el que construye la imagen la primera vez.

| Variable | Para qué | Por omisión |
| --- | --- | --- |
| `DEV_NOMBRE` | Nombre del contenedor | `uicascaron-dev` |
| `DEV_NUGET` | Volumen de la caché NuGet | `uicascaron-dev-nuget`, el mismo de `devcontainer.json` |
| `DEV_ADB` | Volumen de las claves de adb | `uicascaron-dev-adb`, el mismo de `devcontainer.json` |
| `DEV_DOCKER` | Opciones extra para el `docker run` de `up`: límites de CPU y memoria, etiquetas, red | — |
| `FC_BASE_REF` | La rama de destino que compara `prueba` | `origin/main`, como `ci-local.sh` |

## `prueba` es la compuerta de la CI

`dev.sh prueba` corre `Demo/scripts/ci-local.sh --hasta 4`, el mismo comando que el paso «Pasos 0 a 4 de ci-local.sh»
de [`compuerta.yml`](../.github/workflows/compuerta.yml). La compuerta controla que siga siendo el mismo. Los pasos son:

- la base del PR;
- el build sin el cascarón MAUI, con avisos como error;
- Core.Tests, Update.Tests y Gate.Tests.

La salida empieza con la imagen (con su id), el comando y la rama de destino, para que sirva de evidencia. Si git no
encuentra la rama de destino adentro del contenedor, `prueba` se corta: el paso 0 compararía contra una base vacía.

Dos diferencias con la CI:
- **La base.** La CI trae la rama de destino recién bajada; `prueba` compara contra el `origin/main` que tenga el clon.
  Hacé `git fetch` antes.
- **El SDK.** La CI no usa esta imagen: instala el SDK que pide `Demo/global.json` (`rollForward: latestPatch`, así que
  puede ser un parche más nuevo). La imagen tiene el SDK fijo de la receta.

Adentro del contenedor `dotnet` está instalado, así que `ci-local.sh` corre los pasos ahí mismo, sin lanzar otro
contenedor. Si el clon es un worktree, `up` monta también el repositorio principal, en la misma ruta, para que git
funcione adentro.

## Una sola receta

El `Dockerfile` de esta carpeta empieza con una copia exacta de la receta de compilación de la demo,
[`Demo/contenedor/Dockerfile`](../Demo/contenedor/Dockerfile): las mismas versiones fijas que usa
`Demo/scripts/contenedor.sh`. Después agrega lo propio del devcontainer:

- un usuario `dev` con el UID y el GID de quien lo abre;
- `/nuget` para el volumen de la caché;
- `~/.android` para el volumen de las claves de adb.

La compuerta controla que la copia siga siendo exacta (`ci-local.sh`, paso 0, «Receta y comando del devcontainer»).
Si cambia la receta de la demo, hay que copiarla acá en el mismo PR.

La imagen es `linux/amd64`, como la de la demo: `JAVA_HOME` y el SDK de Android son de x86_64.

`Demo/scripts/contenedor.sh` sigue siendo el camino de un solo uso de la demo y de las apps hechas con la plantilla:
corre un comando y se borra.

## El teléfono y el emulador

El contenedor no monta USB. El emulador o el teléfono se alcanzan por red, con el `adb` de la imagen. Las claves de
adb quedan en su volumen: un teléfono que ya autorizó la clave no vuelve a pedir permiso al recrear el contenedor.

```bash
.devcontainer/dev.sh exec adb connect <máquina>:<puerto>
.devcontainer/dev.sh exec adb devices -l
```

Para depurar por USB hace falta montar `/dev/bus/usb` y correr el contenedor privilegiado. No está en esta receta.

## Lo que no está verificado

- **Abrirlo con VS Code.** Se probaron en Linux x86_64 la imagen y `dev.sh` (`up`, `exec`, `prueba`, `down`); «Reopen in
  Container» no.
- **Otras máquinas.** En arm64 (por ejemplo, una Mac con Apple Silicon) la imagen corre emulada como `linux/amd64`. No
  se probó, y `dev.sh` usa `sha256sum`, que macOS no trae.
- **Depurar con F5** desde la extensión de .NET MAUI contra un emulador conectado por red.
- **Un depurador de línea de comandos.** La imagen no trae ninguno; la traza es `adb logcat` más la autoprueba de la
  app.
