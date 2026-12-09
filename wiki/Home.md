# UICascaron

UICascaron es un framework para hacer apps móviles con **.NET MAUI** que siguen andando **sin red** y que se **actualizan sin pasar por la tienda**.

La app tiene dos partes:

| Parte | Qué es | Cuánto cambia |
|---|---|---|
| **Contenedor nativo** (MAUI) | Se instala una vez desde la tienda. Guarda los datos en el teléfono, maneja la red, la sesión y las capacidades del dispositivo | Poco: cada cambio sale por tienda |
| **Contenido** (Blazor WebAssembly) | Las pantallas. Se publica firmado en un servidor y el teléfono lo baja solo; si una versión nueva no arranca, vuelve a la anterior | Todo el tiempo, sin tienda |

El contenido le pide cosas al contenedor por un **puente** (mensajes JSON-RPC): guardar un documento, saber si hay red, ejecutar una acción del negocio. Lo que se hace sin red queda en una **cola (outbox)** y se envía cuando vuelve la conexión.

## Por dónde empezar

1. [Instalar los paquetes](Instalar-los-paquetes): el token de GitHub y la configuración de NuGet.
2. [Crear una app](Crear-una-app): `dotnet new uicascaron-app`, paso a paso, hasta verla en un emulador.
3. [Acciones sin red](Acciones-sin-red): qué se puede hacer sin conexión y cómo lo decide el framework, con ejemplos.
4. [Publicar y actualizar](Publicar-y-actualizar): una versión nueva de las pantallas, sin tienda.
5. [Fallas y dudas](Fallas-y-dudas): dónde avisar y cómo se pide permiso para escribir.

## Más a fondo

- [La guía del desarrollador](https://github.com/UICascaron-Framework/UICascaron/blob/main/Developer-Guide.md), con la idea en una página y diez ejercicios.
- [El libro completo](https://github.com/UICascaron-Framework/UICascaron/blob/main/MAUI-Framework-Developer-Guide.md), de corrido.
- [Los reportes de fallas](https://github.com/UICascaron-Framework/UICascaron.Documentacion/tree/main/Reportes) y las bitácoras de prueba.

> Estas páginas se escriben en el repo (carpeta `wiki/`) y se publican solas después de cada cambio aprobado. Una corrección a la wiki va como PR al repo, no editando acá.
