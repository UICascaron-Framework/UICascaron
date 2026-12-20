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

### 0.6.0

La 0.6.0 sube el puente a **2.4.0** (aditivo: `diagnostics.lastExit`, `diagnostics.reportFault` y `camera.pending`) y
el cascarón a **2.5.0**. Trae la [captura de fallas](Captura-de-fallas), el [componente de foto](Componente-de-foto)
que sobrevive a la muerte del proceso y el ingreso en un teléfono sin bloqueo de pantalla. Los paquetes solos no
alcanzan: el cascarón cambió código nativo. En la app generada, copiá del repo del framework:

1. **Cascarón** (`MiApp.Shell`):
   - fallas: `Fallas.cs`, nuevo; los cambios de `App.cs`, `MauiProgram.cs`, `Bitacora.cs` y
     `Platforms/Android/MainApplication.cs`; la sección «Fallas» de `Pages/DiagnosticoPage.xaml` y su `.xaml.cs`
     («Actualizar» pasa de la barra a la página);
   - cámara: `Platforms/Android/CamaraDelSistema.cs` y `Platforms/Android/Camara/camara_rutas.xml`, nuevos; el
     `OnActivityResult` de `Platforms/Android/MainActivity.cs`; los dos `ItemGroup` de `camara_rutas.xml` del csproj;
     `Catalogo/CamaraDelCascaron.cs` y `Sync/SincronizadorDelOutbox.cs`;
   - puente: `Bridge/DespachadorDelPuente.cs`, con los tres métodos nuevos;
   - sesión: `Auth/SesionDelUsuario.cs`, `Auth/DesbloqueoPage.xaml.cs`, `Auth/IngresoPage.xaml` y su `.xaml.cs`.
   Si cambiaste alguno, conservá tus cambios y tomá sólo lo nuevo.
2. **Contenido** (`MiApp.Content`):
   - `Layout/MainLayout.razor`: `<LimiteDePantalla>` alrededor de `@Body` y la cabecera sin la versión;
   - `Pages/Inicio.razor`: `<AvisoDeCierreAnterior />` arriba;
   - tus formularios con foto: `<CampoDeFotos>` en lugar del botón propio, y el borrador con la lista de fotos (ver
     `Pages/Formulario.razor`);
   - `_Imports.razor`: `@using UICascaron.Content.Camara` (el namespace del campo de foto en el Kit);
   - `wwwroot/css/app.css`: el teléfono pasa a ser la base (lo ancho desde `min-width: 600px`), la cabecera de alto
     mínimo con letra en rem y los estilos del campo de foto.
3. **Paquetes:** subí `UICascaron.Core` y `UICascaron.Content.Kit` a 0.6.0 en los `.csproj`.
4. Subí `ApplicationVersion` en `versionado/version-cascaron.props`.

Para probar: el procedimiento de la muerte forzada con la cámara abierta está en
[Estrategia de pruebas §4.3](https://github.com/UICascaron-Framework/UICascaron/blob/main/04-Estrategia-De-Pruebas.md#43-la-muerte-forzada-con-la-cámara-abierta).

### 0.5.3

La 0.5.3 corrige el contenido en el teléfono (por debajo de 600 px de ancho); no cambia el puente ni el cascarón.
El menú ⋮ se podía abrir pero sus opciones quedaban tapadas por la cabecera, el nombre de la app se cortaba con «…»
con la letra grande y los chips de Inicio se encimaban a 360 px. En la app generada, copiá del repo del framework:

1. **Contenido** (`MiApp.Content`):
   - de `wwwroot/css/app.css`, el bloque `@media (max-width: 599.98px)` de la barra (la cabecera sin
     `overflow: hidden`, la versión oculta, el estado compacto con `data-cifra` y los márgenes en px) y la regla
     nueva `.fc-lista > li:has(> .fc-chip)`, al final de «Sin recortes con letra grande»;
   - de `Layout/MainLayout.razor`, los atributos `data-cifra` y `title` de los chips «Por enviar» y «Rechazadas» y el
     `title` del botón del estado.
2. **Paquetes:** subí `UICascaron.Core` y `UICascaron.Content.Kit` a 0.5.3 en los `.csproj`.

### 0.5.2

La 0.5.2 no cambia el puente (sigue en 2.3.0): trae el diseño de las pantallas propias del cascarón, el splash y el
ícono de marca, y las medidas de teléfono del contenido. En la app generada, copiá del repo del framework:

1. **Cascarón** (`MiApp.Shell`):
   - `Estilo/Componentes.xaml` y `Componentes.xaml.cs`, nuevos, y la línea que los suma en `App.cs`, después de los tokens;
   - `Estilo/EstiloDelCascaron.targets`, con el target `UICascaronColorDeMarca`;
   - `Resources/Splash/emblema.svg` y `Resources/AppIcon/icono.svg`;
   - las entradas `MauiSplashScreen`, `MauiIcon` y `MauiImage` del csproj;
   - el tema `Maui.SplashTheme` en `Platforms/Android/MainActivity.cs` y `icon` y `roundIcon` en `AndroidManifest.xml`;
   - las pantallas `Pages/ArranquePage.xaml`, `Pages/EstadoTerminalPage.xaml`, `Pages/WebViewViejoPage.xaml`,
     `Pages/DiagnosticoPage.xaml` (con su `.xaml.cs`) y `Auth/DesbloqueoPage.xaml`. Si las cambiaste, conservá tus
     cambios y tomá sólo los estilos `Cascaron*` y `NavigationPage.HasNavigationBar="False"`.
2. **Contenido** (`MiApp.Content/wwwroot/css/app.css`): las secciones del final sobre la cabecera de un renglón, la
   navegación de alto fijo, las casillas de 48 px y los cortes con letra grande, y la regla que oculta la navegación
   con menos de dos destinos.
3. Tu emblema va en `Resources/Splash/emblema.svg` (mismo nombre) y tu color en el `primario` de tu `tokens.json`.
4. Subí `ApplicationVersion` en `versionado/version-cascaron.props`.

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
