# Publicar y actualizar

Las pantallas se actualizan **sin tienda**: se publica una versión nueva en el canal y el teléfono la baja cuando tiene red.

## Una versión nueva

1. Cambiá las pantallas en `src/<App>.Content`.
2. Subí la versión en `versionado/contenido.json` (por ejemplo de `1.0.0` a `1.1.0`). Sin pre-release: nada de `1.1.0-beta`.
3. Publicá y firmá:

```bash
scripts/guion.sh publicar v1     # «v1» publica la versión que dice versionado/contenido.json
scripts/guion.sh firmar
```

4. Abrí la app con red: busca la versión nueva, la baja, verifica la firma y la activa en el próximo arranque.

## Si la versión nueva falla

Si las pantallas nuevas no avisan «Listo» al arrancar, el siguiente arranque **vuelve solo a la anterior**. Nadie se queda sin app.

## Lo que necesita tienda

Las pantallas no pueden pedir algo que el contenedor no tiene. Cada contenido declara qué necesita en `declaracion-del-contenido.json`:

```json
{
  "compatibleConPuente": ">=1.4.0 <2.0.0",
  "capabilities": { "requires": [], "optional": [ { "id": "device.info", "rango": ">=1.0.0 <2.0.0" } ] }
}
```

Si el contenedor instalado no cumple, esa versión de las pantallas no se activa y sigue la anterior. Una capacidad nueva (cámara, ubicación) cambia el contenedor y sale por tienda.
