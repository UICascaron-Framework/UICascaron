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

## Si algo falla

| Mensaje | Qué pasa |
|---|---|
| `401 Unauthorized` al restaurar | Falta el token o no tiene `read:packages` |
| `NU1101: no se encuentra el paquete UICascaron.Core` | La fuente `uicascaron` no está configurada |
| La plantilla no aparece en `dotnet new list` | Falta `dotnet new install UICascaron.Templates` |
