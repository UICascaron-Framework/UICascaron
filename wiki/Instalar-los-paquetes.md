# Instalar los paquetes

Mientras el framework esté en 0.x, sus paquetes están en **GitHub Packages** de la organización:

| Paquete | Para qué |
|---|---|
| `UICascaron.Core` | El núcleo: contrato del puente, actualizador del contenido, política de acciones y sesión. Lo usa el contenedor nativo |
| `UICascaron.Content.Kit` | El lado del contenido: cliente del puente y componentes (botón de acción, cartel «sólo consulta», puerta de sesión) |
| `UICascaron.Tools` | La herramienta `dotnet uicascaron`: empaqueta, firma y arma la semilla |
| `UICascaron.Templates` | La plantilla `uicascaron-app` |

## 1. Un token de GitHub

GitHub Packages pide un token **también para paquetes públicos**.

1. En GitHub: *Settings → Developer settings → Personal access tokens → Tokens (classic) → Generate new token*.
2. Marcá sólo **`read:packages`**.
3. Guardalo en dos variables de entorno (nunca en un archivo del repo):

```bash
export GITHUB_PACKAGES_USUARIO=tu-usuario-de-github
export GITHUB_PACKAGES_TOKEN=ghp_...     # el token que generaste
```

## 2. La fuente de NuGet

```bash
dotnet nuget add source https://nuget.pkg.github.com/UICascaron-Framework/index.json \
  --name uicascaron --username "$GITHUB_PACKAGES_USUARIO" --password "$GITHUB_PACKAGES_TOKEN" --store-password-in-clear-text
```

Una app creada con la plantilla ya trae su `nuget.config` con esa fuente; lee las dos variables de arriba.

## 3. La plantilla

```bash
dotnet new install UICascaron.Templates
dotnet new list uicascaron        # tiene que aparecer «uicascaron-app»
```

Seguí con [Crear una app](Crear-una-app).

## Actualizar una app ya generada

La plantilla copia el cascarón y el contenido como código propio de la app (`MiApp.Shell` y `MiApp.Content`). Subir
`UICascaron.Core` y `UICascaron.Content.Kit` en los `.csproj` trae lo que vive en los paquetes; lo que cambió en esas
dos carpetas se pasa a mano.

### 0.5.1

Con los paquetes 0.5.1 el puente es el 2.3.0: suma `diagnostics.open`, que abre la pantalla Diagnóstico desde el
contenido. En la app generada:

1. `MiApp.Shell/Pages/ContenidoPage.xaml`: agregá `NavigationPage.HasNavigationBar="False"` en `<ContentPage>` y
   borrá el bloque `<ContentPage.ToolbarItems>` con el botón «Diagnóstico». El aviso de carta muerta sigue abriendo
   Diagnóstico al tocarlo.
2. `MiApp.Shell/Bridge/DespachadorDelPuente.cs`: declará `public event Action? DiagnosticoPedido;` y, en el `switch`
   de `ResolverAsync`, sumá `case "diagnostics.open": DiagnosticoPedido?.Invoke(); return new { };`.
3. `MiApp.Shell/Pages/ContenidoPage.xaml.cs`: en el constructor, `_despachador.DiagnosticoPedido += AlPedirDiagnostico;`
   y el método `AlPedirDiagnostico`, que llama a `AlAbrirDiagnostico` dentro de `MainThread.BeginInvokeOnMainThread`.
4. `MiApp.Content/Layout/MainLayout.razor`: `@inject BridgeClient Puente` y, primera en el menú ⋮, la opción
   «Diagnóstico» dentro de `@if (Sesion.PuedeAbrirDiagnostico)`; al tocarla cierra el menú y llama a
   `Puente.DiagnosticsOpenAsync()` dentro de un `try` que atrapa `BridgeException`.
5. `versionado/puente.json`: `"version": "2.3.0"`. Subí también `ApplicationVersion` en
   `versionado/version-cascaron.props`: el APK nuevo tiene que instalarse encima del anterior.
6. Si la app declara `<UICascaronEstilo>`, copiá `scripts/tokens.py` del repo del framework a `scripts/` de la app.

Un contenido nuevo sobre un APK anterior no muestra la opción: `PuedeAbrirDiagnostico` mira la versión del puente que
informa el cascarón al arrancar.

## Si algo falla

| Mensaje | Qué pasa |
|---|---|
| `401 Unauthorized` al restaurar | Falta el token o no tiene `read:packages` |
| `NU1101: no se encuentra el paquete UICascaron.Core` | La fuente `uicascaron` no está configurada |
| La plantilla no aparece en `dotnet new list` | Falta `dotnet new install UICascaron.Templates` |
