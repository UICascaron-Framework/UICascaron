# NombreDeLaAppTalCual

Una app hecha con [UICascaron](https://github.com/UICascaron-Framework/UICascaron): un contenedor nativo .NET MAUI que
cambia poco, y un contenido Blazor WebAssembly que se publica firmado, se actualiza por OTA con vuelta atrás y trabaja
sin red.

## Qué hay

| Carpeta | Qué es |
|---|---|
| `src/NombreDeLaAppTalCual.Shell` | El contenedor nativo (MAUI). Se instala una vez; usa el paquete `UICascaron.Core`. Las acciones del negocio, con su clase según la red, se declaran en `Hosting/AccionesDeLaApp.cs` |
| `src/NombreDeLaAppTalCual.Content` | El contenido (Blazor WebAssembly). Usa el paquete `UICascaron.Content.Kit`. Su versión está en `versionado/contenido.json` |
| `scripts/guion.sh` | Publicar, firmar, armar la semilla, el certificado de demostración y el APK. Corre todo en el contenedor de compilación (`scripts/contenedor.sh`): no hace falta instalar .NET ni Android. Si ya tenés el SDK de `global.json` (y, para el APK, el workload de Android, el JDK 17 y el SDK de Android), `FC_CONTENEDOR=env` usa los de tu máquina |
| `versionado/` | Versiones del contenido, del puente y del contenedor nativo |

## La marca: emblema y color

El arranque (splash), el ícono y la pantalla de carga del contenedor nativo usan el mismo emblema y el mismo color:

- **Emblema:** `src/NombreDeLaAppTalCual.Shell/Resources/Splash/emblema.svg`. Reemplazalo por el tuyo con el mismo nombre: un SVG blanco sobre transparente, con el dibujo dentro del círculo central de 2/3 del lienzo (es lo que muestra Android 12 o posterior).
- **Color:** el `--primario` del estilo de la app, el mismo que toma el contenido. Si la app trae su `tokens.json` (`<UICascaronEstilo>`), el arranque y el ícono toman el `primario` de ahí al compilar; no hay otro color que cambiar.

Las pantallas propias del contenedor (carga, desbloqueo, errores, diagnóstico) también salen de esos tokens.

## Primeros pasos

1. Configurá el acceso a los paquetes: un token de GitHub con `read:packages` en la variable `GITHUB_PACKAGES_TOKEN` y tu usuario en `GITHUB_PACKAGES_USUARIO`. `scripts/contenedor.sh` las pasa al contenedor de compilación sin escribirlas en ningún archivo.
2. Claves y contenido:

```bash
bash scripts/guion.sh claves               # par de firma de demostración (la privada no se versiona)
bash scripts/guion.sh publicar v1          # contenido de versionado/contenido.json
bash scripts/guion.sh firmar               # índice firmado del canal
bash scripts/guion.sh semilla              # lo que va dentro del APK para el primer arranque
HOST=receptor.example.net             # el nombre con que el teléfono llega al servidor (en Android, el completo)
FC_TLS_DNS=$HOST bash scripts/guion.sh tls
bash scripts/guion.sh servir               # receptor didáctico de desarrollo en el puerto 8099 (HTTPS si hay certificado)
FC_RID=android-x64 FC_URL_CANAL=https://$HOST:8099 bash scripts/guion.sh apk
```

3. El servidor: el canal estático y el receptor de lo que envía la app (`/respuestas`, `/acciones/{accion}`, `/referencias/{conjunto}`). El receptor didáctico sirve para probar: es la herramienta local `uicascaron-receptor` (paquete `UICascaron.Receptor`), y lo levanta `scripts/guion.sh servir`. En producción va el tuyo, con esas mismas rutas.

## Ingreso con cuenta

`FC_INGRESO` elige cómo entra la persona a la app: `Ninguno` (por defecto: sesión por dispositivo, sin usuario ni clave), `Api` (usuario y clave contra el receptor, o contra la API del producto si definís `FC_API_URL`) u `Oidc` (un emisor OpenID Connect en `FC_OIDC_AUTORIDAD`; el framework no trae un emisor de ensayo). `guion.sh apk` lo pasa al cascarón como `-p:FcIngreso`, y con `Api` `guion.sh servir` levanta el receptor con las cuentas de `salida/cuentas.json` (otro archivo con `FC_CUENTAS`; no se versiona).

`guion.sh cuenta-nueva <usuario> [nombre visible]` crea una cuenta de demo para el ingreso `Api`, o le da una clave nueva si ya existe. La clave se genera y se muestra una sola vez; en el archivo queda sólo su hash. Con `FC_CLAVE=<clave>` usa esa clave (se la pasa al receptor como `--clave`) y no la muestra: sólo para desarrollo.

```bash
bash scripts/guion.sh cuenta-nueva ana "Ana Pérez"        # anotá la clave: se muestra una vez
FC_CLAVE=1234 bash scripts/guion.sh cuenta-nueva prueba   # clave fija, sólo para desarrollo
FC_INGRESO=Api bash scripts/guion.sh servir               # receptor con ingreso por usuario y clave
FC_INGRESO=Api FC_RID=android-x64 FC_URL_CANAL=https://$HOST:8099 bash scripts/guion.sh apk
```

## Conservar la sesión cuando el sistema cierra la app

Por defecto (`FC_DESBLOQUEO=Ninguno`) la app no guarda nada atado a la seguridad del teléfono. Con ingreso con cuenta (`FC_INGRESO=Api` u `Oidc`), la renovación de la sesión vive en memoria. Si Android mata el proceso (por falta de memoria, por ejemplo con la cámara abierta, o por un cierre forzado), al volver a abrir la app no hay sesión, y para ingresar de nuevo hace falta red. Es lo previsto: los valores por defecto son los mínimos, y una app suma piezas cuando las necesita ([ADR-0002 §2](https://github.com/UICascaron-Framework/UICascaron/blob/main/Decisiones/ADR-0002-Autenticacion-Por-Piezas.md#2-decisión)).

**Cuándo encenderlo.** Encendé `FC_DESBLOQUEO=Sistema` cuando la sesión tiene que sobrevivir a la muerte del proceso, y sobre todo si la app trabaja sin red. Ingresar es una acción que necesita servidor, así que una app que trabaja sin red combina `Api` con `Sistema` ([ADR-0002 §4](https://github.com/UICascaron-Framework/UICascaron/blob/main/Decisiones/ADR-0002-Autenticacion-Por-Piezas.md#4-consecuencias)). Con `Sistema`:
- la renovación se guarda cifrada en un cofre atado a la seguridad del teléfono;
- al volver a abrir la app, se pide la huella, el rostro o el PIN, y se sigue con la misma cuenta, sin el formulario de ingreso y sin red;
- el desbloqueo es obligatorio: no hay «Ahora no»;
- la app queda fuera de la copia de seguridad de Android.

**Lo que pide del teléfono.** Android 11 o más y un bloqueo de pantalla (PIN, patrón, contraseña o huella). Si el teléfono no los cumple:
- con ingreso con cuenta, la app abre igual, pero no guarda la renovación: se ingresa con la cuenta en cada apertura, como sin `Sistema`;
- sin ingreso (`FC_INGRESO=Ninguno`), la app no abre y dice el motivo.

La app se puede instalar desde Android 7. Si tiene que conservar la sesión también en teléfonos más viejos que Android 11, el desbloqueo del sistema no alcanza.

**Cómo se enciende.** Es una propiedad del contenedor nativo, no del contenido: `guion.sh apk` la pasa como `-p:FcDesbloqueo`. Cambiarla es un APK nuevo, no una versión nueva de las pantallas.

```bash
FC_INGRESO=Api FC_DESBLOQUEO=Sistema FC_RID=android-x64 FC_URL_CANAL=https://$HOST:8099 bash scripts/guion.sh apk
```

**Cómo se prueba en el emulador.**
1. Antes de instalar, poné un bloqueo de pantalla: `adb shell locksettings set-pin 1111`.
2. Ingresá con una cuenta. El sistema pide el PIN para configurar el cofre.
3. Mandá la app a segundo plano y matá el proceso como lo haría el sistema: `adb shell am kill <paquete>` (el paquete Android de la app: `com.<prefijo>.<nombre en minúsculas>`).
4. Al volver a abrirla, la app tiene que pedir el PIN y seguir con la misma cuenta, sin el formulario de ingreso.
5. Al terminar, sacá el bloqueo: `adb shell locksettings clear --old 1111`.

Con `FC_DESBLOQUEO=Ninguno`, después del paso 3 la app abre en la pantalla de ingreso.

Al subir de versión los paquetes de UICascaron (`VersionUICascaron` en `Directory.Build.props` y `.config/dotnet-tools.json`), copiá también `versionado/puente.json` de esa versión del framework: el guion lo usa para la carpeta del canal.
Si venís de la 0.1.3 o de una anterior, subí además `VersionAspNetCore` a 10.0.16 en `Directory.Build.props`: la 10.0.11 tiene un aviso de vulnerabilidad alta y, con los avisos como error, el contenido no compila.

La guía completa, con la arquitectura y los ejercicios, está en el repositorio del framework.
