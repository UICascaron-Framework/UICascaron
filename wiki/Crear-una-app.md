# Crear una app

Antes: [Instalar los paquetes](Instalar-los-paquetes). Hace falta **Docker**: el guion compila todo dentro de un contenedor con .NET y el SDK de Android, así que no hay que instalar nada más. Si ya tenés el SDK de .NET de `global.json` (y, para el APK, el workload de Android, el JDK 17 y el SDK de Android), `FC_CONTENEDOR=env scripts/guion.sh …` usa los de tu máquina.

## 1. La app

```bash
dotnet new uicascaron-app -n Relevamiento --prefijo com.miempresa
cd Relevamiento
```

| Carpeta | Qué es |
|---|---|
| `src/Relevamiento.Shell` | El contenedor nativo. Las acciones del negocio se declaran en `Hosting/AccionesDeLaApp.cs` |
| `src/Relevamiento.Content` | Las pantallas (Blazor). Empezá por `Pages/Inicio.razor` |
| `scripts/guion.sh` | Publicar, firmar, armar la semilla y el APK |
| `versionado/contenido.json` | La versión de las pantallas |

El paquete Android sale del nombre: `com.miempresa.relevamiento`. El nombre puede llevar guiones (`-n relevamiento-vial`): las carpetas, el guion y el título de la app lo usan tal cual desde los paquetes 0.1.3.

## 2. El contenido, firmado

```bash
scripts/guion.sh claves          # par de firma de prueba: la privada (claves/privada-demo.pem) NO se sube al repo
scripts/guion.sh publicar v1     # compila las pantallas y arma el paquete de la versión de versionado/contenido.json
scripts/guion.sh firmar          # índice del canal firmado
scripts/guion.sh semilla         # lo que va dentro del APK para el primer arranque (sin red)
```

## 3. El APK

El teléfono tiene que llegar a tu máquina **por un nombre** (en Android, el nombre completo, porque Android no completa nombres cortos):

```bash
HOST=mi-maquina.example.net
FC_TLS_DNS=$HOST scripts/guion.sh tls                                     # certificado HTTPS de prueba con ese nombre
FC_RID=android-x64 FC_URL_CANAL=https://$HOST:8099 scripts/guion.sh apk  # android-x64 = emulador; android-arm64 = teléfono
```

## 4. El servidor de prueba

La app baja las pantallas del **canal** y envía lo que se carga al **receptor**. Para probar, usá el receptor didáctico del repo del framework, apuntando a las carpetas de tu app:

```bash
git clone https://github.com/UICascaron-Framework/UICascaron.git
cd UICascaron/Demo
ASPNETCORE_Kestrel__Certificates__Default__Path=../../Relevamiento/claves/tls/receptor.crt \
ASPNETCORE_Kestrel__Certificates__Default__KeyPath=../../Relevamiento/claves/tls/receptor.key \
dotnet run --project tools/UICascaron.Receptor -- --urls https://0.0.0.0:8099 \
  --canal ../../Relevamiento/salida/canal --datos ../../Relevamiento/salida/receptor
```

En producción va tu servidor, con las mismas rutas: el canal estático, `POST /respuestas`, `POST /acciones/{accion}` y `GET /referencias/{conjunto}`.

## 5. En el emulador

Instalá el APK (`src/Relevamiento.Shell/bin/Debug/net10.0-android/android-x64/*-Signed.apk`) y abrí la app. En el registro (`adb logcat | grep I/FC`) tenés que ver:

```text
actualizador: activada la semilla 1.0.0+…
puente Listo(1.0.0+…)
red: EnLinea (señal SaludOk; …)
```

«Listo» quiere decir que las pantallas arrancaron bien. Si una versión nueva no llega a «Listo», el próximo arranque vuelve a la anterior.

Siguiente: [Acciones sin red](Acciones-sin-red).
