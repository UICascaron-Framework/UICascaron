# Avisos de terceros

UICascaron se publica con licencia MIT (`LICENSE`). Este repositorio también incluye componentes de terceros: la
semilla de la demo, `Demo/semilla/paquetes/contenido-1.0.0.zip`, es la salida publicada de Blazor WebAssembly y trae
componentes de .NET. Este archivo los lista con su licencia.

## Índice

1. [.NET y ASP.NET Core](#1-net-y-aspnet-core)
2. [Datos de ICU](#2-datos-de-icu)

## 1. .NET y ASP.NET Core

Qué incluye el paquete:
- `_framework/dotnet.js`, `dotnet.native.js`, `dotnet.native.wasm` y `dotnet.runtime.js`;
- `_framework/blazor.webassembly.js`;
- los ensamblados `System.*`, `Microsoft.AspNetCore.*`, `Microsoft.Extensions.*` y `Microsoft.JSInterop`.

Vienen de [dotnet/runtime](https://github.com/dotnet/runtime) y [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), con licencia MIT:

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

El runtime trae a su vez componentes de terceros (por ejemplo, zlib en `dotnet.native.wasm`). Sus avisos están en
[THIRD-PARTY-NOTICES.TXT de dotnet/runtime](https://github.com/dotnet/runtime/blob/release/10.0/THIRD-PARTY-NOTICES.TXT).

## 2. Datos de ICU

Los archivos `_framework/icudt_CJK.dat`, `icudt_EFIGS.dat` y `icudt_no_CJK.dat` son datos de ICU (International
Components for Unicode), en la versión que distribuye .NET ([dotnet/icu](https://github.com/dotnet/icu)). Tienen la
licencia de ICU de Unicode, Inc. («COPYRIGHT AND PERMISSION NOTICE (ICU 58 and later)»). El texto está en el
[LICENSE de dotnet/icu](https://github.com/dotnet/icu/blob/dotnet/main/LICENSE) y en el THIRD-PARTY-NOTICES.TXT de
dotnet/runtime.
