# Conocimientos de UICascaron

Conocimientos reutilizables destilados de la guía [`MAUI-Framework-Developer-Guide.md`](../MAUI-Framework-Developer-Guide.md)
y de la demo [`Demo/`](../Demo/). Un conocimiento no repite el libro: lo condensa en decisiones, criterios y
listas para que un equipo de agentes IA o de personas lo aplique en un proyecto nuevo, y remite al libro y al
código para la evidencia.

| Conocimiento | Para qué sirve | Cuándo se carga |
|---|---|---|
| [Knowledge-App-Hibrida-OTA-Offline-First.md](Knowledge-App-Hibrida-OTA-Offline-First.md) | Arrancar o revisar una app híbrida con contenido OTA: contenedor nativo (*native shell*; en la jerga del proyecto, "cascarón") y contenido web, distribuido como paquete de actualización OTA firmado, y trabajo sin red | Al decidir el enfoque, diseñar puente, canal, outbox o sesión, o planificar pruebas |
| [Knowledge-MAUI.md](Knowledge-MAUI.md) | Construir o revisar el contenedor nativo (.NET MAUI): qué va ahí, la composición, el `HybridWebView`, las pantallas XAML con sus tokens y estados, la compilación y la verificación en emulador o teléfono | Al tocar `src/*.Shell`, agregar una pantalla nativa o una capacidad, o probar y juzgar lo nativo |
| [Knowledge-Blazor-WebAssembly.md](Knowledge-Blazor-WebAssembly.md) | Construir o revisar el contenido (Blazor WebAssembly): por qué sin AOT, el proyecto y la CSP, la red y la sesión por el puente, el estilo con el Kit, qué no se copia de las piezas de servidor y la prueba en navegador con el puente simulado | Al tocar `src/*.Content` o el Kit, adaptar una pieza Blazor de servidor, o probar y juzgar el contenido en un navegador |

**Convenciones.** Encabezado con alias, naturaleza, tema, consumidor, condición de carga, versión, estado y
fecha. Citas `[ruta:líneas]` relativas a esta carpeta, `[Libro §x]` para la guía y `[Rn]` para su Anexo B. Lo que
no está ensayado se marca **propuesta**, **NO VERIFICADO** o **NO EJECUTADO**.
