# Rojos provocados

Cada suite que la compuerta exige entra con un parche que la pone en rojo (P8; VPI §3.4, T2). Así se ve que la suite
mira lo que dice mirar. Los parches se aplican desde la carpeta de la demo y se deshacen con `-R`:

```bash
patch -p1 < etapas/M-validador-largo-minimo.patch      # aplicar
patch -R -p1 < etapas/M-validador-largo-minimo.patch   # deshacer
```

| Parche | Capa de P8 | Qué cambia | Qué tiene que pasar |
| --- | --- | --- | --- |
| `M-validador-largo-minimo.patch` | Unitarias del framework (`Core.Tests`) | El validador de definiciones pide un carácter más que el largo mínimo de un texto (`>` en lugar de `>=`) | `Core.Tests` en rojo (`DefinicionValidatorTests`). Reemplaza al parche M-13 sobre `LocalidadRules`, que salió con el dominio de la encuesta en el corte (T1-5) |
| `aviso-promovido-a-error.patch` | Build sin MAUI, avisos como error | Una variable asignada y nunca usada en `VersionSemantica.TryParse` (aviso CS0219) | Con `CI=true` el build falla; sin `CI` compila con un aviso |
| `error-de-compilacion-en-el-cascaron.patch` | APK del contenedor nativo (*native shell*; en la jerga del proyecto, "cascarón") | Asigna un texto a un `int` en `App.cs` (CS0029) | El APK no compila |

Los demás rojos de la compuerta (instantánea del contrato, definiciones, catálogo, contenido (contenido web, distribuido como paquete de actualización OTA firmado) con AOT o con
`navigator.geolocation`) se provocan desde las propias pruebas o con `guion.sh humo`.
Las corridas medidas están en el expediente (E02-Demo-Integracion, `correcciones.md`).
