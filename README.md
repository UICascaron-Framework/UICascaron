---
doc_id: GUIA-PORTADA
doc_type: portada
title: UICascaron — portada del repositorio
status: borrador
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-10-26
audience: [humano, agente]
traces: [FC-GUIA-INDICE]
---

# UICascaron — portada del repositorio

## Índice

0. [Empezá acá](#0-empezá-acá)
1. [Qué hay acá](#1-qué-hay-acá)
2. [Dónde está el índice](#2-dónde-está-el-índice)
3. [Fallas, dudas y wiki](#3-fallas-dudas-y-wiki)

## 0. Empezá acá

1. [`Developer-Guide`](Developer-Guide.md) §1 y §4: la
   idea en una página.
2. Ejercicio 1 de la misma guía: compilar sin instalar nada.
3. [`Demo/README`](Demo/README.md): para el teléfono.
4. Para leerlo todo de corrido, como un libro: [`MAUI-Framework-Developer-Guide`](MAUI-Framework-Developer-Guide.md), que reúne todos los documentos en un solo texto autocontenido. Para empezar un proyecto con estos principios: el Conocimiento [`Knowledge-App-Hibrida-OTA-Offline-First`](Conocimientos/Knowledge-App-Hibrida-OTA-Offline-First.md).

Vocabulario: app híbrida con contenido OTA = contenedor nativo (*native shell*; en la jerga del proyecto, "cascarón") + contenido web, distribuido como paquete de actualización OTA firmado (update bundle, Blazor WASM)
actualizado OTA (live updates / code push), offline-first con outbox.

## 1. Qué hay acá

Una guía de estudio para construir apps .NET MAUI con pantallas Blazor WebAssembly que se actualizan desde un servidor
propio sin pasar por las tiendas, con procedimientos de PR, integración y versionado que impiden romper lo que ya
funcionaba, y una demo que la ilustra en [`Demo/`](Demo/README.md).

## 2. Dónde está el índice

Esta portada **no es un índice**: la decisión P10 del expediente 0001
([folio 037](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Expedientes/0001-Framework-Concept-Maui-Autoactualizable/actuaciones/037-resolucion-plan-de-aplicacion-y-cierre-de-la-mesa.md))
fija un único índice, que es
[`Developer-Guide.md`](Developer-Guide.md). Su §3 tiene
la tabla de documentos y la ruta de lectura.

```mermaid
flowchart LR
    R[README<br/>esta portada] --> G[Developer-Guide<br/>único índice]
    G --> M[00 Marco] --> T[01 → 07 temas] --> C[08 Cohesión] --> A[99 Anexos]
```

## 3. Fallas, dudas y wiki

- **[Wiki](https://github.com/UICascaron-Framework/UICascaron/wiki):** para empezar, con ejemplos (paquetes, plantilla, acciones sin red, publicar). Se escribe en [`wiki/`](wiki/Home.md) y se publica sola después de cada PR.
- **[Issues](https://github.com/UICascaron-Framework/UICascaron/issues/new/choose):** fallas, con la plantilla «Falla». Cada una pasa a un reporte `R-NNNN` en [UICascaron.Documentacion](https://github.com/UICascaron-Framework/UICascaron.Documentacion/tree/main/Reportes).
- **[Discussions](https://github.com/UICascaron-Framework/UICascaron/discussions):** dudas (Q&A), ideas y anuncios.
- Todos leen; escriben los colaboradores del repositorio (límite de interacción «sólo colaboradores»). Ver [cómo se pide permiso](wiki/Fallas-y-dudas.md).

El archivo `Framework-APP.md` que está en esta carpeta es el borrador del PO: es un insumo **fuera del conjunto**, no
se edita ni forma parte de la guía (ver
[`FC-ANEXO-99` §8](99-Anexos.md#8-insumos-fuera-del-conjunto-y-apartamientos-declarados)).
