---
doc_id: FC-DECISIONES
doc_type: indice
title: Decisiones de UICascaron
description: Índice de los registros de decisión (ADR) de UICascaron.
status: borrador
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-18
audience: [humano, agente]
traces: [FC-GUIA-LIBRO, FC-ADR-0001, FC-ADR-0002, FC-ADR-0003, FC-ADR-0004, FC-ADR-0005]
---

# Decisiones de UICascaron

Registro de decisiones de arquitectura y de documentación (ADR) que afectan al libro
[`MAUI-Framework-Developer-Guide.md`](../MAUI-Framework-Developer-Guide.md), a su Conocimiento y a la demo. Cada ADR
dice el contexto, la decisión, su alcance exacto, las consecuencias y los riesgos, y no se reescribe: si una
decisión cambia, se agrega un ADR nuevo que la sustituye.

| ADR | Decisión | Estado | Fecha |
|---|---|---|---|
| [ADR-0001](ADR-0001-Contenedor-Nativo.md) | «Contenedor nativo» (*native shell*) reemplaza al coloquial «cascarón» | Aceptado | 2026-11-02 |
| [ADR-0002](ADR-0002-Autenticacion-Por-Piezas.md) | La autenticación se arma con piezas opcionales: desbloqueo con la seguridad del sistema, ingreso con cuenta (ninguno, contra la API del producto u OIDC en teoría) y, como ideas, el manejador de cuentas y la doble autenticación del sistema | Aceptado | 2026-12-15 |
| [ADR-0003](ADR-0003-Estilo-Por-Defecto-Y-Reemplazable.md) | El estilo de la propuesta de diseño móvil del PO (#699) es el estilo por defecto; los nombres de `tokens.json` son el contrato, y un producto lo reemplaza con su propio `tokens.json` al compilar (contenido y contenedor nativo), con los pisos de contraste verificados | Aceptado | 2026-12-18 |
| [ADR-0004](ADR-0004-Sincronizacion-Resiliente.md) | La bandeja sigue enviando con la app cerrada (con cuenta, con una credencial del teléfono que sólo sube y se revoca), la sincronización tiene comprobante en la hora del servidor, un registro cuenta sólo completo y cada capacidad es una pieza que configura el administrador | Aceptado | 2026-12-21 |
| [ADR-0005](ADR-0005-Configuracion-Remota-Y-Equipos.md) | El administrador configura los teléfonos desde el panel, fija o sugiere cada ajuste por etiqueta o para todos (la persona elige en lo sugerido, por cuenta), ve cada equipo, revoca su credencial y registra su salida | Aceptado | 2026-12-26 |
