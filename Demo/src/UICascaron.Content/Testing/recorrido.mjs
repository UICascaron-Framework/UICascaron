// Recorrido del contenido en un navegador headless (Chromium), con el PUENTE SIMULADO.
// Lo lanza probar-en-navegador.sh dentro del contenedor de Playwright; no se corre a mano.
//
// Qué hace: levanta un servidor estático por variante (v1, v2 y sin-listo del contenido publicado), sirve
// Testing/puente-simulado.js en la ruta _framework/hybridwebview.js y recorre las pantallas. Cada
// comprobación que falla se anota; al final sale con código 1 si hubo alguna. Cada captura deja su .txt de
// tres líneas: qué muestra, cómo se obtuvo y qué se comprobó.
//
// Variables: V1, V2, V3 (carpetas wwwroot publicadas; V3 = sin-listo), SIM (puente-simulado.js), DEFINICIONES (carpeta
// definiciones/), SALIDA (dónde dejar capturas), PLAYWRIGHT_CORE (módulo playwright-core).
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const { chromium } = require(process.env.PLAYWRIGHT_CORE);

const SALIDA = process.env.SALIDA;
// La versión del puente que informa el simulador por defecto, leída del mismo archivo que se sirve (SIM): la espera
// sigue al simulador y no hay que tocarla en cada subida del puente.
const PUENTE_SIMULADO = /definicion: '1', puente: '(\d+\.\d+\.\d+)'/.exec(fs.readFileSync(process.env.SIM, 'utf8'))?.[1];
if (!PUENTE_SIMULADO) throw new Error(`no encuentro la versión por defecto del puente en ${process.env.SIM}`);
const TIPOS = {
    '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
    '.json': 'application/json', '.wasm': 'application/wasm', '.dat': 'application/octet-stream', '.png': 'image/png'
};

// --- Servidor estático: como el servidor de contenido del cascarón, pero en HTTP común ----------------------
function servir(raiz, puerto) {
    const servidor = http.createServer((pedido, respuesta) => {
        const ruta = decodeURIComponent(new URL(pedido.url, 'http://x').pathname);
        let archivo;
        if (ruta === '/_framework/hybridwebview.js') archivo = process.env.SIM;           // el transporte simulado
        else if (ruta.startsWith('/sim/definiciones/')) archivo = path.join(process.env.DEFINICIONES, ruta.slice('/sim/definiciones/'.length));
        else archivo = path.join(raiz, ruta);
        // Rutas del router de Blazor (/formulario): se responde index.html.
        if (!fs.existsSync(archivo) || fs.statSync(archivo).isDirectory()) archivo = path.join(raiz, 'index.html');
        respuesta.writeHead(200, { 'Content-Type': TIPOS[path.extname(archivo)] || 'application/octet-stream', 'Cache-Control': 'no-store' });
        fs.createReadStream(archivo).pipe(respuesta);
    });
    return new Promise(listo => servidor.listen(puerto, '127.0.0.1', () => listo(servidor)));
}

// --- Comprobaciones y capturas ------------------------------------------------------------------------------
const fallas = [];
const comprobadas = [];
function comprobar(condicion, descripcion) {
    (condicion ? comprobadas : fallas).push(descripcion);
    console.log((condicion ? 'OK    ' : 'FALLA ') + descripcion);
    return condicion;
}

async function capturar(pagina, nombre, queMuestra, comprobado) {
    const archivo = path.join(SALIDA, `contenido-navegador-${nombre}.png`);
    await pagina.waitForTimeout(250);   // que terminen las transiciones de borde (.15s) antes de capturar
    await pagina.screenshot({ path: archivo, fullPage: true });
    fs.writeFileSync(archivo.replace(/\.png$/, '.txt'), [
        queMuestra,
        `Chromium headless (playwright-core ${require(process.env.PLAYWRIGHT_CORE + '/package.json').version}), puente SIMULADO (Testing/puente-simulado.js), ${new Date().toISOString()}; NO es el cascarón ni el teléfono.`,
        comprobado
    ].join('\n') + '\n');
    console.log('captura ' + archivo);
}

const navegador = await chromium.launch({ args: ['--no-sandbox'] });
const servidorV1 = await servir(process.env.V1, 5101);
const servidorV2 = await servir(process.env.V2, 5102);
const servidorV3 = await servir(process.env.V3, 5103);   // R-0012: la variante sin Listo (1.2.0)

// Cada escenario abre un contexto nuevo (almacenamiento limpio), con tamaño de teléfono.
let ultimaPagina = null;   // para diagnosticar si un escenario se corta a mitad
async function abrir(base, consulta) {
    const contexto = await navegador.newContext({ viewport: { width: 412, height: 915 }, deviceScaleFactor: 1, locale: 'es-AR' });
    const pagina = await contexto.newPage();
    ultimaPagina = pagina;
    pagina.errores = [];
    pagina.csp = [];
    pagina.on('pageerror', e => pagina.errores.push('pageerror: ' + e.message));
    pagina.on('console', m => {
        if (m.type() === 'error') pagina.errores.push('console: ' + m.text());
        if (m.text().includes('Content Security Policy')) pagina.csp.push(m.text());
    });
    await pagina.addInitScript(() => document.addEventListener('securitypolicyviolation',
        e => console.error('Content Security Policy violada: ' + e.violatedDirective + ' ' + e.blockedURI)));
    await pagina.goto(`${base}/${consulta}`, { waitUntil: 'load' });
    await pagina.waitForSelector('[data-testid=linea-de-estado], [data-testid=estado-puente]', { timeout: 60000 });
    return pagina;
}

const texto = (pagina, testid) => pagina.locator(`[data-testid="${testid}"]`).first().innerText();
const hay = (pagina, testid) => pagina.locator(`[data-testid="${testid}"]`).count().then(n => n > 0);
const sim = (pagina, expresion) => pagina.evaluate(expresion);
const V1 = 'http://127.0.0.1:5101';
const V2 = 'http://127.0.0.1:5102';
const V3 = 'http://127.0.0.1:5103';

// El formulario genérico de la PoC (definiciones/poc-formulario): dos pasos, un tipo de pregunta de cada clase.
async function completarPaso1(pagina, nombre) {
    await pagina.fill('#pregunta-nombre', nombre);
    await pagina.fill('#pregunta-edad', '34');
    await pagina.fill('#pregunta-medida', '12.5');
    await pagina.click('[data-testid=boton-siguiente]');
    await pagina.waitForSelector('[data-testid=paso-2]');
}

// El último paso: se completa y el que llama aprieta «Registrar».
async function completarPaso2(pagina) {
    await pagina.selectOption('#pregunta-motivo', 'prueba');
    await pagina.check('[data-testid=opcion-etiquetas-a]');
    await pagina.check('[data-testid=opcion-etiquetas-c]');
}

try {
    // 1. Inicio con contenido v1 y definición v1 -------------------------------------------------------------
    {
        const p = await abrir(V1, '?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=inicio-version-definicion]:has-text("v1")');
        const ok = comprobar(await texto(p, 'inicio-version-contenido') === '1.0.0', 'v1: Inicio muestra contenido 1.0.0')
            & comprobar((await texto(p, 'inicio-version-definicion')).includes('definición v1'), 'v1: Inicio muestra definición v1')
            & comprobar(await texto(p, 'inicio-version-puente') === PUENTE_SIMULADO, `v1: Inicio muestra puente ${PUENTE_SIMULADO} (el que informa el simulador)`)
            & comprobar(!(await hay(p, 'novedades')), 'v1: sin tarjeta de novedades');
        await p.waitForFunction(() => window.puenteSimulado.listo() !== null);
        const listo = await sim(p, () => window.puenteSimulado.listo());
        comprobar(listo === '1.0.0', `v1: avisó Listo(version) tras el primer render (${listo})`);
        const llamadas = await sim(p, () => window.puenteSimulado.llamadas.map(s => s.method));
        comprobar(llamadas[0] === 'bridge.handshake', `el primer sobre es bridge.handshake (${llamadas.slice(0, 3).join(', ')})`);
        const sobre = await sim(p, () => window.puenteSimulado.llamadas[0]);
        // «v» es la versión del puente contra la que se escribió el contenido (Core): cualquier 2.x es compatible.
        comprobar(sobre.jsonrpc === '2.0' && /^2\.\d+\.\d+$/.test(sobre.v) && typeof sobre.id === 'string', `sobre JSON-RPC 2.0 con v=2.x e id (v=${sobre.v})`);
        comprobar(await hay(p, 'estado-red'), 'network.status presente → se muestra el estado de red');
        comprobar(p.csp.length === 0, `sin violaciones de CSP (${p.csp.length})`);
        comprobar(p.errores.length === 0, `sin errores de consola (${p.errores.join(' | ')})`);
        await capturar(p, '01-inicio-v1', 'Inicio del contenido v1 (1.0.0) con la definición v1: versiones de contenido, definición, puente y capacidades.',
            `Comprobado: versiones 1.0.0 / v1 / ${PUENTE_SIMULADO}, Listo(${listo}) recibido por el puente, sobre JSON-RPC 2.0 con v, CSP sin violaciones${ok ? '' : ' (hubo fallas, ver salida)'}.`);
        await p.context().close();
    }

    // 2. Notas: la acción SoloLocal «documentos.guardar» escribe un documento por el puente -------------------
    {
        const p = await abrir(V1, '?reiniciar=1');
        await p.waitForSelector('[data-testid=notas-cantidad]');
        comprobar(/Notas guardadas:\s*0\b/.test(await texto(p, 'notas-cantidad')), 'Notas: arranca sin notas');
        await p.click('[data-testid=boton-guardar-nota]');
        await p.waitForSelector('[data-testid=notas-cantidad]:has-text("1")');
        const docs = await sim(p, () => Object.keys(window.puenteSimulado.documentos().notas || {}).length);
        comprobar(docs === 1, `Notas: 1 documento en la colección «notas» del puente (${docs})`);
        comprobar(p.csp.length === 0 && p.errores.length === 0, 'Notas: sin errores de consola ni CSP');
        await capturar(p, '02-notas', 'Inicio de la PoC: «Guardar una nota» (acción SoloLocal) guarda un documento JSON por documents.put.',
            'Comprobado: la cuenta pasa de 0 a 1 y la colección «notas» del puente tiene 1 documento.');
        await p.context().close();
    }

    // 3. Encuesta v1: errores, tres pasos, registro con {encuestaId, versionDefinicion} ---------------------
    {
        const p = await abrir(V1, '?reiniciar=1&definicion=1');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=error-nombre]');
        comprobar((await texto(p, 'error-edad')).includes('entre 0 y 130'), 'Formulario: el paso 1 vacío muestra los errores de la definición');
        await capturar(p, '03-encuesta-errores', 'Formulario dibujado desde la definición v1 (paso 1): errores al intentar avanzar vacío.',
            'Comprobado: el renderizador genérico dibuja el paso 1 y DefinicionValidator da los mensajes de la definición.');

        await completarPaso1(p, 'Ana Pérez');
        await completarPaso2(p);
        comprobar(await hay(p, 'capacidad-camara'), 'Formulario: capacidad opcional camera.capture explicada en el último paso');
        // Sin ?camara=1 el catálogo no trae camera.capture: el texto de la versión próxima, como antes del puente 2.2.
        comprobar((await texto(p, 'capacidad-camara')).includes('La foto llega en una versión próxima de la app.') && !(await hay(p, 'foto-agregar')),
            'Sin camera.capture: el campo «Foto» anuncia la versión próxima y no ofrece «Agregar foto»');
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const fila = await sim(p, () => window.puenteSimulado.outbox()[0]);
        comprobar(fila && fila.encuestaId === 'poc-formulario' && fila.versionDefinicion === 1,
            `Formulario: encolada con {encuestaId, versionDefinicion} = {${fila?.encuestaId}, ${fila?.versionDefinicion}}`);
        comprobar(fila && fila.versionContenido === '1.0.0', `Formulario: lleva versionContenido ${fila?.versionContenido}`);
        comprobar(fila && JSON.stringify(fila.valores.etiquetas) === '["a","c"]' && fila.valores.medida === 12.5,
            `Formulario: valores con su tipo (etiquetas ${JSON.stringify(fila?.valores?.etiquetas)}, medida ${fila?.valores?.medida})`);
        await p.waitForSelector('[data-testid=estado-outbox]:has-text("1")');
        comprobar(true, 'Formulario: el evento outbox.changed actualiza «Por enviar: 1»');

        // Evento network.changed desde el cascarón (simulado).
        await sim(p, () => window.puenteSimulado.cambiarRed(false));
        await p.waitForSelector('[data-testid=estado-red]:has-text("Sin conexión")');
        comprobar(true, 'Formulario: el evento network.changed cambia el chip de red a «Sin conexión»');
        comprobar(p.csp.length === 0 && p.errores.length === 0, 'Formulario: sin errores de consola ni CSP');
        await capturar(p, '04-encuesta-registrada', 'Formulario registrado con la definición v1, encolada por encuestas.enqueueRespuesta; red cortada por evento.',
            `Comprobado: fila del outbox con encuestaId=poc-formulario, versionDefinicion=1, versionContenido=1.0.0 y clave ${fila?.claveIdempotencia}; eventos outbox.changed y network.changed.`);
        await p.context().close();
    }

    // 4. P13: encuesta empezada con v1, llega v2, se termina con v1; la próxima usa v2 ---------------------
    {
        const p = await abrir(V1, '?reiniciar=1&definicion=1');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(p, 'Juan Gómez');          // al avanzar se guarda el borrador con su definición
        await p.goto(`${V1}/formulario?definicion=2`, { waitUntil: 'load' });   // «llega» la definición v2
        await p.waitForSelector('[data-testid=aviso-version-nueva]');
        comprobar((await texto(p, 'encuesta-version')).includes('v1'), 'P13: la encuesta en curso sigue con la definición v1');
        comprobar(await hay(p, 'paso-2'), 'P13: se retoma en el paso 2 desde el borrador');
        await capturar(p, '05-encuesta-p13-en-curso', 'P13.2: encuesta empezada con la definición v1; llegó la v2 y la pantalla avisa que ésta termina con la v1.',
            'Comprobado: tras recargar con definición vigente v2, el borrador conserva su definición v1 y el paso.');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const fila = await sim(p, () => window.puenteSimulado.outbox()[0]);
        comprobar(fila?.versionDefinicion === 1, `P13: la respuesta empezada con v1 se envía con versionDefinicion=${fila?.versionDefinicion}`);

        await p.click('[data-testid=boton-reiniciar]');
        await p.waitForSelector('[data-testid=paso-1]');
        comprobar((await texto(p, 'encuesta-version')).includes('v2'), 'P13: el próximo formulario empieza con la definición v2');
        comprobar((await p.locator('label[for=pregunta-medida]').innerText()).includes('unidades'), 'Definición v2: etiqueta corregida de medida');
        await completarPaso1(p, 'Juan Gómez');
        comprobar(await hay(p, 'campo-comentario'), 'Definición v2: aparece la pregunta nueva «comentario» sin contenido nuevo');
        await capturar(p, '06-encuesta-v2-paso3', 'La próxima encuesta usa la definición v2: pregunta nueva «Comentario (opcional)» y etiqueta corregida, con el MISMO contenido 1.0.0.',
            'Comprobado: definición v2 dibujada por el renderizador genérico sin publicar contenido nuevo (P1).');
        await p.context().close();
    }

    // 5. Capacidades opcionales que faltan: se ocultan o se explican ------------------------------------------
    // auth.session es obligatoria desde la 2.0.0 (requires del contenido): el catálogo trae sólo esa.
    {
        const p = await abrir(V1, '?reiniciar=1&catalogo=auth.session');
        await p.waitForSelector('[data-testid="capacidad-device.info"]');
        comprobar(!(await hay(p, 'estado-red')), 'Sin network.status: el indicador de red se oculta');
        comprobar(!(await hay(p, 'inicio-dispositivo')), 'Sin device.info: no se llama ni se muestra el dispositivo');
        comprobar((await texto(p, 'capacidad-network.status')).includes('no trae'), 'Sin network.status: se explica por qué');
        const metodos = await sim(p, () => window.puenteSimulado.llamadas.map(s => s.method));
        comprobar(!metodos.includes('device.info') && !metodos.includes('network.status'), 'Capacidades faltantes: el contenido no las llama');
        await capturar(p, '07-capacidades-faltantes', 'Cascarón simulado sólo con auth.session (la obligatoria): las capacidades opcionales se ocultan (red) o se explican (Inicio).',
            'Comprobado: sin llamadas a device.info ni network.status, sin indicador de red, motivo visible por capacidad.');
        await p.context().close();
    }

    // 6. Puente incompatible: no se muestran pantallas y NO se avisa Listo (el cascarón vuelve a previous) ----
    {
        const p = await abrir(V1, '?reiniciar=1&puente=3.0.0');
        comprobar((await texto(p, 'estado-puente')).includes('no es compatible'), 'Puente 3.0.0: el contenido dice que no es compatible');
        await p.waitForTimeout(500);
        comprobar(await sim(p, () => window.puenteSimulado.listo()) === null, 'Puente incompatible: NO avisa Listo (P2: rollback por marca)');
        await capturar(p, '08-puente-incompatible', 'El cascarón informa puente 3.0.0; el contenido (compatible >=2.0.0 <3.0.0) no muestra pantallas.',
            'Comprobado: mensaje de incompatibilidad y bridge.ready NO llamado, para que el próximo arranque vuelva a previous.');
        await p.context().close();
    }

    // 7. Sin puente: el contenido abierto fuera del cascarón ------------------------------------------------
    {
        const p = await abrir(V1, '?reiniciar=1&sinpuente=1');
        comprobar((await texto(p, 'estado-puente')).includes('sólo dentro de la app'), 'Sin puente: el contenido lo dice');
        await capturar(p, '09-sin-puente', 'El contenido abierto en un navegador común, sin window.HybridWebView.',
            'Comprobado: estado «sin puente» en lugar de pantallas que no podrían guardar.');
        await p.context().close();
    }

    // 8. Contenido v2 (1.1.0): el cambio visible ------------------------------------------------------------
    {
        const p = await abrir(V2, '?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=novedades]');
        comprobar(await texto(p, 'inicio-version-contenido') === '1.1.0', 'v2: Inicio muestra contenido 1.1.0');
        await p.waitForSelector('[data-testid=novedades-notas]');
        comprobar(true, 'v2: tarjeta de novedades con la cuenta de notas');
        const barra = await p.locator('header.fc-cabecera').evaluate(e => ({ novedades: e.classList.contains('fc-cabecera--novedades'), fondo: getComputedStyle(e).backgroundColor }));
        comprobar(barra.novedades && barra.fondo !== 'rgb(255, 255, 255)' && barra.fondo !== 'rgba(0, 0, 0, 0)',
            `v2: la barra superior cambia de color (fc-cabecera--novedades, fondo ${barra.fondo})`);
        await p.waitForFunction(() => window.puenteSimulado.listo() !== null);
        comprobar(await sim(p, () => window.puenteSimulado.listo()) === '1.1.0', 'v2: avisó Listo(1.1.0)');
        comprobar(p.csp.length === 0 && p.errores.length === 0, 'v2: sin errores de consola ni CSP');
        await capturar(p, '10-inicio-v2', 'Inicio del contenido v2 (1.1.0): cabecera de otro color y tarjeta «Novedades de esta versión».',
            'Comprobado: versión 1.1.0, tarjeta de novedades visible, Listo(1.1.0) recibido por el puente.');
        await p.context().close();
    }

    // 8b. R-0012 — Contenido sin Listo (1.2.0, -p:ContenidoSinListo=true): se dibuja y NO avisa «Listo» --------
    // Hasta la 0.1.3 el #if de BridgeSession se evaluaba al compilar Content.Kit y esta variante avisaba «Listo»: la
    // vuelta atrás del cascarón (P2) no se disparaba. Primero se espera la marca «primer-render» (P1), que va justo
    // antes del aviso; después, 15 s sin Listo: con el defecto, Listo llega milisegundos después de la marca.
    {
        const p = await abrir(V3, '?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=inicio-version-contenido]');
        comprobar(await texto(p, 'inicio-version-contenido') === '1.2.0', 'sin-listo: Inicio muestra contenido 1.2.0 (se dibuja)');
        await p.waitForFunction(() => performance.getEntriesByName('primer-render').length > 0);
        comprobar(true, 'sin-listo: marcó primer-render (P1: la métrica TPR sigue para esta versión)');
        let listo = null;
        try {
            await p.waitForFunction(() => window.puenteSimulado.listo() !== null, null, { timeout: 15000 });
            listo = await sim(p, () => window.puenteSimulado.listo());
        } catch { /* no llegó en 15 s: es lo esperado */ }
        comprobar(listo === null, `sin-listo: NO avisa Listo (R-0012; recibido: ${listo})`);
        comprobar(p.csp.length === 0 && p.errores.length === 0, 'sin-listo: sin errores de consola ni CSP');
        await capturar(p, '10b-inicio-sin-listo', 'Inicio del contenido sin Listo (1.2.0): se dibuja como cualquier versión.',
            `Comprobado: versión 1.2.0 dibujada, marca primer-render y Listo NO recibido por el puente en 15 s (R-0012)${listo === null ? '' : ' (FALLA: llegó Listo)'}.`);
        await p.context().close();
    }

    // 8c. Puente 2.4 — Límite de error por pantalla: /falla-adrede falla a propósito sólo en la variante defectuosa
    // (sin-listo). El marco sigue, la falla llega al cascarón (diagnostics.reportFault) y las otras pantallas andan.
    {
        const p = await abrir(V3, 'falla-adrede?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=limite-de-error]');
        const llego = await p.waitForFunction(() => window.puenteSimulado.fallasDelContenido().length > 0, null, { timeout: 5000 })
            .then(() => true, () => false);
        const fallas = await sim(p, () => window.puenteSimulado.fallasDelContenido());
        comprobar((await texto(p, 'limite-de-error')).includes('Esta pantalla tuvo un problema y no se pudo mostrar.') && await hay(p, 'linea-de-estado'),
            'Límite de error: la pantalla que falla muestra el texto de estado y «Volver a Inicio», y el marco sigue');
        comprobar(llego && fallas.length === 1 && fallas[0].pantalla === '/falla-adrede' && fallas[0].mensaje.includes('Falla adrede'),
            `Límite de error: la falla llegó al cascarón por diagnostics.reportFault, una vez y con su pantalla (${JSON.stringify(fallas.map(f => f.pantalla))})`);
        await capturar(p, '10c-limite-de-error', 'Pantalla que falla a propósito (variante defectuosa): en su lugar, el límite de error con «Volver a Inicio»; la barra y la navegación siguen.',
            'Comprobado: limite-de-error visible, linea-de-estado presente, una falla anotada por diagnostics.reportFault con pantalla /falla-adrede.');
        await p.click('[data-testid=limite-volver]');
        await p.waitForSelector('[data-testid=inicio-version-contenido]');
        comprobar(!(await hay(p, 'limite-de-error')), 'Límite de error: «Volver a Inicio» lleva a Inicio y el límite se reinicia');
        await p.click('a.fc-nav__enlace[href="formulario"]');
        const formulario = await p.waitForSelector('[data-testid=titulo-formulario]', { timeout: 15000 }).then(() => true, () => false);
        comprobar(formulario && !(await hay(p, 'limite-de-error')), 'Límite de error: otra pantalla (Formulario) anda después de la falla');
        const ajenos = p.errores.filter(e => !e.includes('Falla adrede'));
        comprobar(p.csp.length === 0 && ajenos.length === 0, `Límite de error: sin otros errores de consola ni CSP (${ajenos.join(' | ')})`);
        await p.context().close();
    }

    // 8d. Puente 2.4 — Aviso del cierre anterior: el cascarón (simulado) informa un cierre por poca memoria. Inicio lo
    // muestra una vez; al volver a Inicio ya no está, porque diagnostics.lastExit lo entrega una sola vez.
    {
        const p = await abrir(V1, '?reiniciar=1&definicion=1&cierre=bajoMemoria');
        await p.waitForSelector('[data-testid=aviso-cierre-anterior]');
        comprobar((await texto(p, 'aviso-cierre-anterior')).includes('La app se cerró la última vez: el teléfono se quedó sin memoria y el sistema la cerró.'),
            'Cierre anterior: Inicio muestra «La app se cerró la última vez: …» con la causa (bajo memoria)');
        await capturar(p, '10d-aviso-cierre-anterior', 'Inicio después de un cierre por poca memoria: la banda «La app se cerró la última vez: …», una sola vez.',
            'Comprobado: aviso-cierre-anterior con el texto de bajoMemoria, pedido por diagnostics.lastExit.');
        await p.click('a.fc-nav__enlace[href="formulario"]');
        await p.waitForSelector('[data-testid=titulo-formulario]');
        await p.click('a.fc-nav__enlace[href=""]');
        await p.waitForSelector('[data-testid=inicio-version-contenido]');
        await p.waitForFunction(() => window.puenteSimulado.cierresPedidos() >= 2, null, { timeout: 5000 }).catch(() => {});
        comprobar(!(await hay(p, 'aviso-cierre-anterior')) && await sim(p, () => window.puenteSimulado.cierresPedidos()) >= 2,
            'Cierre anterior: al volver a Inicio la banda ya no aparece (diagnostics.lastExit la entrega una sola vez)');
        comprobar(p.csp.length === 0 && p.errores.length === 0, `Cierre anterior: sin errores de consola ni CSP (${p.errores.join(' | ')})`);
        await p.context().close();

        // Sin cierre, no hay banda; y con un cascarón anterior al puente 2.4 el contenido no pide nada.
        const q = await abrir(V1, '?reiniciar=1&definicion=1&puente=2.3.0');
        await q.waitForSelector('[data-testid=inicio-version-contenido]');
        comprobar(!(await hay(q, 'aviso-cierre-anterior')) && await sim(q, () => window.puenteSimulado.cierresPedidos()) === 0
            && q.errores.length === 0, `Cierre anterior con puente 2.3.0: no se pide ni se muestra, sin errores (${q.errores.join(' | ')})`);
        await q.context().close();
    }

    // 9. Acciones sin red (T1-6): Actas, datos de referencia vigentes, outbox vacío y «sólo consulta» ----------
    {
        const motivo = (p, accion) => texto(p, `motivo-${accion}`);
        // Sin red y sin el plan: las tres de escritura bloqueadas y el cartel con sus motivos.
        let p = await abrir(V1, 'actas?reiniciar=1&red=0&plan=no');
        await p.waitForSelector('[data-testid=cartel-solo-consulta]');
        const cartel = await texto(p, 'cartel-solo-consulta');
        comprobar(cartel.trim().startsWith('Sólo consulta: estas acciones necesitan el servidor') && cartel.includes('Faltan los datos'), `Actas sin red ni plan: cartel «sólo consulta» con motivos (${cartel.replace(/\s+/g, ' ')})`);
        comprobar(await p.locator('[data-testid=acta-alta]').isDisabled() && (await motivo(p, 'actas.alta')) === 'Sin conexión', 'Actas: «Dar de alta» (SoloEnLinea) deshabilitado con «Sin conexión»');
        comprobar((await motivo(p, 'actas.altaConPlan')).startsWith('Faltan los datos'), 'Actas: «según el plan» bloqueado porque falta el plan');
        const directo = await sim(p, () => window.puente.llamar('2.0.0', 'acciones.ejecutar',
            JSON.stringify({ accion: 'actas.alta', coleccion: 'actas', id: 'x', datos: {} })).then(r => typeof r === 'string' ? r : JSON.stringify(r)).catch(e => 'excepción: ' + String(e)));
        comprobar(String(directo).includes('-32005'), `Actas: el doble cerrojo rechaza acciones.ejecutar con AccionBloqueada (${String(directo).slice(0, 120)})`);
        // Puente 2.9.0 (K2-6, D4) — El simulador informa los campos nuevos de outbox.status y contesta notifications.*.
        const llamar = (metodo) => p.evaluate(m => window.puente.llamar('2.0.0', m, '{}')
            .then(r => typeof r === 'string' ? r : JSON.stringify(r)).catch(e => 'excepción: ' + String(e)), metodo);
        const estadoDelOutbox = String(await llamar('outbox.status'));
        comprobar(estadoDelOutbox.includes('"otrosDuenos":0') && estadoDelOutbox.includes('"segundoPlano":"avisa"'),
            `Puente 2.9.0: outbox.status trae otrosDuenos y segundoPlano «avisa» con la pieza apagada (${estadoDelOutbox.slice(0, 160)})`);
        for (const metodo of ['notifications.status', 'notifications.request']) {
            const avisos = String(await llamar(metodo));
            comprobar(avisos.includes('"permitidas":false'), `Puente 2.9.0: ${metodo} contesta «sin avisos» en el simulador (${avisos.slice(0, 120)})`);
        }
        await capturar(p, '11-actas-sin-red', 'Actas sin red y sin el plan: cartel «Sólo consulta» (el estado lo dice el aviso) y los tres botones con su motivo.',
            'Comprobado: cartel con motivos, botones deshabilitados, AccionBloqueada al llamar directo.');
        comprobar(p.csp.length === 0 && p.errores.length === 0, `Actas: sin errores de consola ni CSP (${p.errores.join(' | ')})`);
        await p.context().close();

        // Con red: se baja el plan; sin red, el alta según el plan se encola con su versión y «terminé» queda bloqueado.
        p = await abrir(V1, 'actas?reiniciar=1&red=1');
        await p.click('[data-testid=plan-bajar]');
        await p.waitForSelector('[data-testid=plan-estado]:has-text("Versión 1")');
        await p.goto(`${V1}/actas?red=0`, { waitUntil: 'load' });
        await p.waitForSelector('[data-testid=acta-dominio]');
        await p.fill('[data-testid=acta-dominio]', 'ac456ef');
        await p.click('[data-testid=acta-alta-plan]');
        await p.waitForSelector('[data-testid=actas-mensaje]:has-text("se envía cuando haya conexión")');
        comprobar((await texto(p, 'actas-mensaje')).includes('plan versión 1'), 'Actas: sin red, el alta según el plan se encola con la versión del plan');
        const fila = (await sim(p, () => window.puenteSimulado.outbox())).at(-1);
        comprobar(fila && fila.versionesDeReferencia && fila.versionesDeReferencia.plan === 1, `Actas: la fila encolada lleva {plan: 1} (${JSON.stringify(fila)})`);
        comprobar((await motivo(p, 'jornada.terminar')) === 'Queda 1 envío pendiente', 'Actas: «Terminé» bloqueado por el envío pendiente');
        comprobar(!(await hay(p, 'cartel-solo-consulta')), 'Actas: con el plan vigente no aparece el cartel (una acción de escritura sigue permitida)');
        await capturar(p, '12-actas-encolada', 'Actas sin red con el plan vigente: acta encolada con su versión y «Terminé» bloqueado por el pendiente.',
            'Comprobado: mensaje con la versión del plan, fila del outbox con {plan: 1}, motivo «Queda 1 envío pendiente».');
        await p.context().close();

        // Plan vencido: cartel con los dos motivos.
        p = await abrir(V1, 'actas?reiniciar=1&red=0&plan=vencido');
        await p.waitForSelector('[data-testid=cartel-solo-consulta]');
        comprobar((await motivo(p, 'actas.altaConPlan')).includes('vencieron'), 'Actas: con el plan vencido, «según el plan» bloqueado con «vencieron»');
        await p.context().close();
    }

    // 10. Estado en la barra y menú ⋮ (propuesta del PO #699, M3 y M4): la cuenta de lo pendiente en el chip neutro;
    // el detalle de envíos se abre tocando el chip; «Todo enviado» sólo con 0 pendientes y 0 rechazadas;
    // «Rechazadas: N» a la vista y el detalle abierto. ?rechazadas=N hace que el simulador informe N rechazadas.
    {
        let p = await abrir(V1, 'formulario?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=estado-outbox]:has-text("Por enviar: 0")');
        const chip = p.locator('[data-testid=estado-detalle]');
        comprobar(await chip.getAttribute('aria-expanded') === 'false' && !(await p.locator('[data-testid=detalle-envios]').isVisible()),
            'Estado: sin pendientes ni rechazadas el detalle de envíos arranca cerrado');
        comprobar(await p.locator('[data-testid=estado-outbox]').evaluate(e => e.classList.contains('fc-chip--neutro')),
            'Estado: «Por enviar» va en el chip neutro (el rojo queda para lo rechazado)');
        await chip.click();
        await p.waitForSelector('[data-testid=todo-enviado]');
        comprobar(await chip.getAttribute('aria-expanded') === 'true' && !(await hay(p, 'boton-sincronizar')),
            'Estado: tocando el chip se abre el detalle: «Todo enviado» (0 y 0) y sin «Sincronizar»');
        await capturar(p, '40-estado-detalle-abierto', 'Formulario con el detalle de envíos abierto desde el chip de la barra: «Todo enviado», sin pendientes ni rechazadas.',
            'Comprobado: estado-detalle aria-expanded=true, todo-enviado visible, sin boton-sincronizar.');
        await chip.click();
        comprobar(await chip.getAttribute('aria-expanded') === 'false' && !(await p.locator('[data-testid=detalle-envios]').isVisible()),
            'Estado: tocando otra vez el chip se cierra el detalle');

        // Menú ⋮: «Diagnóstico», primero, le pide la pantalla al cascarón (diagnostics.open, puente 2.3), cierra el menú
        // y la página sigue donde estaba (la pantalla es nativa; en el navegador sólo se cuenta el pedido).
        await p.click('[data-testid=menu-mas]');
        await p.waitForSelector('[data-testid=menu-diagnostico]');
        comprobar(await p.locator('.fc-menu__panel .fc-menu__opcion').first().getAttribute('data-testid') === 'menu-diagnostico',
            'Menú ⋮: «Diagnóstico» es la primera opción, antes de «Versiones»');
        await p.click('[data-testid=menu-diagnostico]');
        comprobar(await p.waitForFunction(() => window.puenteSimulado.diagnosticos() === 1, null, { timeout: 5000 }).then(() => true, () => false)
            && await p.waitForSelector('.fc-menu[open]', { state: 'detached', timeout: 5000 }).then(() => true, () => false)
            && !(await hay(p, 'inicio-version-contenido')),
            'Menú ⋮: «Diagnóstico» llama una vez a diagnostics.open, cierra el menú y no navega');

        // Menú ⋮: «Versiones» lleva a Inicio y el menú queda cerrado.
        await p.click('[data-testid=menu-mas]');
        await p.waitForSelector('[data-testid=menu-versiones]');
        // El texto de la captura sale de las opciones que el menú muestra de verdad, en su orden.
        const NOMBRES_DEL_MENU = { 'menu-diagnostico': 'Diagnóstico', 'menu-ajustes': 'Ajustes', 'menu-versiones': 'Versiones', 'menu-sesion': 'Sesión' };
        const opciones41 = await p.$$eval('.fc-menu[open] .fc-menu__opcion', els => els
            .filter(el => el.getClientRects().length > 0).map(el => el.dataset.testid));
        comprobar(opciones41[0] === 'menu-diagnostico' && opciones41.includes('menu-versiones') && opciones41.every(o => o in NOMBRES_DEL_MENU),
            `Menú ⋮ desde el formulario: «Diagnóstico» primero y «Versiones» (opciones: ${opciones41.join(', ')})`);
        await capturar(p, '41-menu-abierto',
            `Menú ⋮ abierto desde el formulario, con ${opciones41.length} opciones: ${opciones41.map(o => '«' + NOMBRES_DEL_MENU[o] + '»').join(', ')}. «Diagnóstico» abre la pantalla del cascarón; las demás llevan a Inicio.`,
            `Comprobado: opciones visibles ${opciones41.join(', ')}, en ese orden.`);
        await p.click('[data-testid=menu-versiones]');
        await p.waitForSelector('[data-testid=inicio-version-contenido]');
        comprobar(await p.waitForSelector('.fc-menu[open]', { state: 'detached', timeout: 5000 }).then(() => true, () => false),
            'Menú ⋮: «Versiones» lleva a Inicio y el menú se cierra');
        comprobar(p.csp.length === 0 && p.errores.length === 0, `Estado y menú: sin errores de consola ni CSP (${p.errores.join(' | ')})`);
        await p.context().close();

        // Un cascarón anterior al puente 2.3 no tiene diagnostics.open: el menú no ofrece «Diagnóstico» y sigue andando.
        p = await abrir(V1, '?reiniciar=1&definicion=1&puente=2.2.0');
        await p.waitForSelector('[data-testid=inicio-version-puente]:has-text("2.2.0")');
        await p.click('[data-testid=menu-mas]');
        await p.waitForSelector('[data-testid=menu-versiones]');
        comprobar(!(await hay(p, 'menu-diagnostico')) && await sim(p, () => window.puenteSimulado.diagnosticos()) === 0
            && p.errores.length === 0, `Menú ⋮ con puente 2.2.0: sin «Diagnóstico» y sin errores (${p.errores.join(' | ')})`);
        await p.context().close();

        p = await abrir(V1, '?reiniciar=1&definicion=1&rechazadas=2');
        await p.waitForSelector('[data-testid=estado-rechazadas]');
        comprobar((await texto(p, 'estado-rechazadas')).includes('Rechazadas: 2') && await p.locator('[data-testid=estado-rechazadas]').isVisible(),
            'Estado: «Rechazadas: 2» a la vista en la barra');
        comprobar(await p.locator('[data-testid=detalle-envios]').isVisible() && !(await hay(p, 'todo-enviado')),
            'Estado: con rechazadas el detalle arranca abierto y no dice «Todo enviado»');
        await capturar(p, '42-estado-rechazadas', 'Inicio con 2 envíos rechazados (simulador ?rechazadas=2): «Rechazadas: 2» en rojo en la barra y el detalle abierto.',
            'Comprobado: estado-rechazadas «Rechazadas: 2» visible, detalle-envios visible, sin todo-enviado.');
        await p.context().close();
    }

    // 11. Teclado en pantalla (js/teclado.js, M7): con el foco en un campo y la vista por debajo del 75 % del alto de
    // referencia, <html data-teclado="abierto"> y sin pestañas; al volver, reaparecen. setViewportSize achica la vista de
    // diseño y la visual a la vez: es el caso del WebView que se redimensiona con el teclado. No mide un teclado real.
    {
        const p = await abrir(V1, 'formulario?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=paso-1]');
        const espera = (condicion, ms = 5000) => p.waitForFunction(condicion, null, { timeout: ms }).then(() => true, () => false);
        const navVisible = () => p.locator('nav.fc-nav').isVisible();
        comprobar(await navVisible(), 'Teclado: con el teclado cerrado se ven las pestañas');
        await p.focus('#pregunta-nombre');
        await p.setViewportSize({ width: 412, height: 520 });
        const abierto = await espera(() => document.documentElement.getAttribute('data-teclado') === 'abierto');
        comprobar(abierto && !(await navVisible()), 'Teclado: foco en un campo y vista de 520 de 915 px (57 %): data-teclado=abierto y sin pestañas');
        await capturar(p, '43-teclado-abierto', 'Formulario con el teclado simulado (vista de 412×520 con el foco en «Nombre»): sin pestañas abajo.',
            'Comprobado: html[data-teclado=abierto] y nav.fc-nav oculta.');
        await p.setViewportSize({ width: 412, height: 915 });
        const cerrado = await espera(() => !document.documentElement.hasAttribute('data-teclado'));
        comprobar(cerrado && await navVisible(), 'Teclado: al volver al alto completo se quita data-teclado y vuelven las pestañas');
        await p.evaluate(() => document.activeElement && document.activeElement.blur());
        await p.setViewportSize({ width: 412, height: 520 });
        const sinFoco = !(await espera(() => document.documentElement.hasAttribute('data-teclado'), 1500));
        comprobar(sinFoco && await navVisible(), 'Teclado: sin foco en un campo, una vista más baja no se toma por el teclado');
        await p.context().close();
    }
    // 12. Medidas de teléfono a 360×800, al 100 % y con la letra al 200 %. La letra se agranda por CSSOM
    // (style.fontSize de <html>): la CSP no deja inyectar una etiqueta <style>. «Fijo» es lo que no se va con el
    // desplazamiento: position fixed o sticky visible y, como la página se desplaza dentro de main.fc-principal, sus
    // hermanos visibles en el marco (barra, envíos, navegación). Las casillas se miden por la caja del propio <input>.
    {
        const medirFijo = () => {
            const alto = innerHeight;
            const principal = document.querySelector('main.fc-principal');
            const dentro = principal && getComputedStyle(principal).overflowY !== 'visible';
            const fijos = [...document.querySelectorAll('body *')].filter(el => {
                const cs = getComputedStyle(el);
                if (cs.display === 'none' || cs.visibility === 'hidden') return false;
                const r = el.getBoundingClientRect();
                if (r.width === 0 || r.height === 0 || r.bottom <= 0 || r.top >= alto) return false;
                if (cs.position === 'fixed' || cs.position === 'sticky') return true;
                return dentro && el !== principal && el.parentElement === principal.parentElement;
            });
            const sueltos = fijos.filter(el => !fijos.some(otro => otro !== el && otro.contains(el)));
            const suma = sueltos.reduce((s, el) => {
                const r = el.getBoundingClientRect();
                return s + Math.min(r.bottom, alto) - Math.max(r.top, 0);
            }, 0);
            return {
                porcentaje: Math.round(1000 * suma / alto) / 10,
                detalle: sueltos.map(el => el.tagName.toLowerCase() + '.' + String(el.className).split(' ')[0] + ' ' + Math.round(el.getBoundingClientRect().height)).join(', ')
            };
        };
        for (const [letra, tamano] of [['100 %', ''], ['200 %', '200%']]) {
            const p = await abrir(V1, 'formulario?reiniciar=1&definicion=1');
            await p.setViewportSize({ width: 360, height: 800 });
            await p.evaluate(t => { document.documentElement.style.fontSize = t; }, tamano);
            await p.waitForSelector('[data-testid=paso-1]');
            await completarPaso1(p, 'Ana Medida');

            const paso2 = await p.evaluate(medirFijo);
            // C-2 (recomendado) mide lo fijo con la letra al 100 %. Al 200 % la barra crece con la letra (C-19,
            // obligatorio) y la cuenta se anota, sin exigir el 20 %.
            if (letra === '100 %')
                comprobar(paso2.porcentaje < 20, `Teléfono ${letra}: en el paso 2, lo fijo ocupa menos del 20 % del alto (${paso2.porcentaje} %: ${paso2.detalle})`);
            else
                console.log(`  (anotado) Teléfono ${letra}: en el paso 2, lo fijo ocupa ${paso2.porcentaje} % del alto (${paso2.detalle})`);
            const casillas = await p.$$eval('input[data-testid^="opcion-etiquetas-"]', els => els.map(el => {
                const r = el.getBoundingClientRect();
                return { id: el.id, ancho: Math.round(r.width), alto: Math.round(r.height) };
            }));
            comprobar(casillas.length === 3 && casillas.every(c => c.ancho >= 48 && c.alto >= 48),
                `Teléfono ${letra}: las casillas del paso 2 tienen un área tocable de 48×48 o más (${casillas.map(c => c.id + ' ' + c.ancho + '×' + c.alto).join(', ')})`);
            if (letra === '200 %')
                await capturar(p, '44-telefono-paso2-letra-200', 'Paso 2 del formulario a 360×800 con la letra al 200 %.',
                    `Comprobado: lo fijo ocupa ${paso2.porcentaje} % del alto y las casillas miden 48×48 o más.`);

            await p.locator('a.fc-nav__enlace').first().click();
            await p.waitForSelector('[data-testid=inicio-version-contenido]');
            const inicio = await p.evaluate(medirFijo);
            if (letra === '100 %')
                comprobar(inicio.porcentaje < 20, `Teléfono ${letra}: en Inicio, lo fijo ocupa menos del 20 % del alto (${inicio.porcentaje} %: ${inicio.detalle})`);
            else
                console.log(`  (anotado) Teléfono ${letra}: en Inicio, lo fijo ocupa ${inicio.porcentaje} % del alto (${inicio.detalle})`);
            const desborde = await p.$eval('main.fc-principal', el => ({ scroll: el.scrollWidth, cliente: el.clientWidth }));
            comprobar(desborde.scroll <= desborde.cliente,
                `Teléfono ${letra}: en Inicio, main.fc-principal no desborda a lo ancho (scrollWidth ${desborde.scroll}, clientWidth ${desborde.cliente})`);
            if (letra === '200 %')
                await capturar(p, '45-telefono-inicio-letra-200', 'Inicio a 360×800 con la letra al 200 %.',
                    `Comprobado: lo fijo ocupa ${inicio.porcentaje} % del alto y la página no desborda a lo ancho.`);
            await p.context().close();
        }
    }
    // 12b. Menú ⋮, cabecera y chips de Inicio en el teléfono, a 360×800 y 412×915, con la letra al 100 % y al 200 %
    // (por CSSOM, como el bloque 12). Cada opción del menú abierto se tiene que poder tocar: elementFromPoint en el
    // centro de su caja devuelve la opción o algo suyo (no la cabecera ni la página), y la caja queda dentro de la
    // pantalla. Los textos de la cabecera no se recortan (scrollWidth <= clientWidth) y los chips no se enciman.
    {
        for (const [ancho, alto] of [[360, 800], [412, 915]]) {
            let tituloAl100 = null;
            for (const [letra, tamano] of [['100 %', ''], ['200 %', '200%']]) {
                const vista = `Teléfono ${ancho}×${alto} ${letra}`;
                const p = await abrir(V1, '?reiniciar=1');
                await p.setViewportSize({ width: ancho, height: alto });
                await p.evaluate(t => { document.documentElement.style.fontSize = t; }, tamano);
                await p.waitForSelector('[data-testid=inicio-version-contenido]');

                const cabecera = await p.evaluate(() => {
                    const medir = sel => {
                        const el = document.querySelector(sel);
                        if (!el || el.getClientRects().length === 0) return null;
                        return { scroll: el.scrollWidth, cliente: el.clientWidth };
                    };
                    const barra = document.querySelector('.fc-cabecera').getBoundingClientRect();
                    const tit = document.querySelector('.fc-cabecera__titulo').getBoundingClientRect();
                    const menu = document.querySelector('[data-testid=menu-mas]').getBoundingClientRect();
                    const tocado = document.elementFromPoint(menu.left + menu.width / 2, menu.top + menu.height / 2);
                    return {
                        alto: Math.round(barra.height),
                        altoTitulo: Math.round(tit.height),
                        tituloDentro: tit.top >= barra.top - 0.5 && tit.bottom <= barra.bottom + 0.5,
                        menuTocable: tocado !== null && document.querySelector('[data-testid=menu-mas]').contains(tocado),
                        menuTocado: tocado ? tocado.tagName.toLowerCase() + (tocado.className ? '.' + String(tocado.className).split(' ')[0] : '') : 'nada',
                        version: document.querySelector('.fc-cabecera__version') !== null,
                        titulo: medir('.fc-cabecera__titulo'),
                        estado: medir('[data-testid=linea-de-estado]'),
                        boton: medir('[data-testid=estado-detalle]')
                    };
                });
                const sinRecorte = m => m === null || m.scroll <= m.cliente;
                const cifras = m => m === null ? 'no se muestra' : `scrollWidth ${m.scroll}, clientWidth ${m.cliente}`;
                if (letra === '100 %') {
                    tituloAl100 = cabecera.altoTitulo;
                    comprobar(cabecera.alto === 60, `${vista}: la cabecera mide 60 px de alto (${cabecera.alto} px)`);
                } else {
                    // C-19: la letra de la barra está en rem y el alto es mínimo, no fijo: el título crece y la barra lo contiene.
                    comprobar(tituloAl100 !== null && cabecera.altoTitulo > tituloAl100,
                        `${vista}: el título de la cabecera crece con la letra (${tituloAl100} px al 100 %, ${cabecera.altoTitulo} px al 200 %)`);
                }
                comprobar(cabecera.tituloDentro, `${vista}: la cabecera (${cabecera.alto} px) contiene al título (${cabecera.altoTitulo} px), no lo tapa ni lo corta`);
                comprobar(cabecera.menuTocable, `${vista}: el menú ⋮ de la cabecera se puede tocar (en el centro de su caja está ${cabecera.menuTocable ? 'el menú' : cabecera.menuTocado})`);
                comprobar(!cabecera.version, `${vista}: la cabecera no muestra la versión del contenido (está en Diagnóstico)`);
                comprobar(cabecera.titulo !== null && sinRecorte(cabecera.titulo),
                    `${vista}: el título de la cabecera entra sin recortarse ni «…» (${cifras(cabecera.titulo)})`);
                comprobar(cabecera.estado !== null && sinRecorte(cabecera.estado) && sinRecorte(cabecera.boton),
                    `${vista}: el estado de la cabecera no se recorta (línea: ${cifras(cabecera.estado)}; botón: ${cifras(cabecera.boton)})`);

                const chips = await p.$$eval('.fc-principal .fc-chip', els => els
                    .map(el => { const r = el.getBoundingClientRect(); return { texto: el.textContent.trim(), x: r.left, y: r.top, d: r.right, b: r.bottom }; })
                    .filter(c => c.d > c.x && c.b > c.y));
                const encimados = [];
                for (let i = 0; i < chips.length; i++)
                    for (let j = i + 1; j < chips.length; j++) {
                        const a = chips[i], c = chips[j];
                        if (a.x < c.d - 0.5 && c.x < a.d - 0.5 && a.y < c.b - 0.5 && c.y < a.b - 0.5) encimados.push(a.texto + ' / ' + c.texto);
                    }
                comprobar(chips.length > 0 && encimados.length === 0,
                    `${vista}: los ${chips.length} chips de Inicio no se enciman entre sí${encimados.length ? ' (encimados: ' + encimados.join(', ') + ')' : ''}`);

                await p.click('[data-testid=menu-mas]');
                await p.waitForSelector('.fc-menu[open] .fc-menu__panel');
                const opciones = await p.evaluate(() => [...document.querySelectorAll('.fc-menu[open] .fc-menu__opcion')]
                    .filter(el => el.getClientRects().length > 0)
                    .map(el => {
                        const r = el.getBoundingClientRect();
                        const tocado = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
                        return {
                            id: el.dataset.testid,
                            alcanzable: tocado !== null && el.contains(tocado),
                            tocado: tocado ? tocado.tagName.toLowerCase() + (tocado.className ? '.' + String(tocado.className).split(' ')[0] : '') : 'nada',
                            dentro: r.left >= 0 && r.top >= 0 && r.right <= innerWidth && r.bottom <= innerHeight,
                            caja: `${Math.round(r.left)},${Math.round(r.top)} ${Math.round(r.width)}×${Math.round(r.height)}`
                        };
                    }));
                const ids = opciones.map(o => o.id);
                comprobar(ids.includes('menu-diagnostico') && ids.includes('menu-versiones'),
                    `${vista}: el menú ⋮ abierto muestra «Diagnóstico» (puente simulado ${PUENTE_SIMULADO}) y «Versiones» (opciones: ${ids.join(', ')})`);
                for (const o of opciones) {
                    comprobar(o.alcanzable,
                        `${vista}: la opción ${o.id} del menú ⋮ se puede tocar (en el centro de su caja está ${o.alcanzable ? 'la opción' : o.tocado})`);
                    comprobar(o.dentro,
                        `${vista}: la opción ${o.id} del menú ⋮ queda dentro de la pantalla (caja ${o.caja} en ${ancho}×${alto})`);
                }
                if (ancho === 360 && letra === '200 %')
                    await capturar(p, '46-telefono-menu-letra-200', 'Inicio a 360×800 con la letra al 200 % y el menú ⋮ abierto.',
                        `Comprobado: ${opciones.filter(o => o.alcanzable && o.dentro).length} de ${opciones.length} opciones se pueden tocar y quedan dentro de la pantalla; título y estado sin recorte; chips sin encimarse.`);
                await p.context().close();
            }
        }
    }
    // 12c. C-4: los cortes son de móvil hacia arriba (sólo min-width 600 y 840). A 599 px rige el teléfono (navegación
    // abajo, en columnas, y el menú ⋮ al final de la barra); a 600 px, el riel (navegación en filas) y el menú en su lugar.
    // Con un max-width: 599.98px, un ancho fraccionario entre 599,98 y 600 quedaba sin ninguno de los dos.
    {
        for (const [ancho, esperado] of [[599, { flujo: 'column', orden: '3' }], [600, { flujo: 'row', orden: '1' }]]) {
            const p = await abrir(V1, '?reiniciar=1');
            await p.setViewportSize({ width: ancho, height: 800 });
            await p.waitForSelector('[data-testid=inicio-version-contenido]');
            const medida = await p.evaluate(() => ({
                flujo: getComputedStyle(document.querySelector('.fc-nav')).gridAutoFlow,
                orden: getComputedStyle(document.querySelector('.fc-menu')).order
            }));
            comprobar(medida.flujo === esperado.flujo && medida.orden === esperado.orden,
                `Ancho ${ancho} px: navegación en ${medida.flujo} (se esperaba ${esperado.flujo}) y menú ⋮ con order ${medida.orden} (se esperaba ${esperado.orden})`);
            await p.context().close();
        }
    }

    // El PO, 20/12/2026 (pregunta 5) — El tema es del usuario: «oscuro» en Ajustes pone html[data-theme="dark"] sin
    // recargar y el fondo pasa al --bg del oscuro; al recargar, js/tema.js lo pinta antes que Blazor (sin destello).
    {
        const p = await abrir(V1, 'ajustes');
        const tema = '[id="ajuste-ui.tema"]';
        await p.waitForSelector(tema);
        await p.selectOption(tema, 'oscuro');
        await p.waitForFunction(() => document.documentElement.dataset.theme === 'dark', null, { timeout: 10000 }).catch(() => {});
        const fondo = await p.evaluate(() => getComputedStyle(document.body).backgroundColor);
        comprobar(await p.evaluate(() => document.documentElement.dataset.theme === 'dark') && fondo === 'rgb(14, 25, 23)',
            `Tema oscuro desde Ajustes: html[data-theme="dark"] y fondo ${fondo} (se esperaba rgb(14, 25, 23), --bg del oscuro)`);
        await p.reload({ waitUntil: 'domcontentloaded' });
        comprobar(await p.evaluate(() => document.documentElement.dataset.theme === 'dark'),
            'Tema oscuro al recargar: el atributo ya está con el DOM recién cargado, antes del primer render de Blazor (sin destello claro)');
        await p.selectOption(tema, 'claro').catch(async () => { await p.waitForSelector(tema); await p.selectOption(tema, 'claro'); });
        await p.waitForFunction(() => !document.documentElement.dataset.theme, null, { timeout: 10000 }).catch(() => {});
        comprobar(await p.evaluate(() => !document.documentElement.dataset.theme), 'Tema claro desde Ajustes: sin atributo data-theme');
        await p.context().close();
    }

    // Tema en vivo: con «sistema», el sistema pasa a oscuro con la app abierta y el cascarón se lo pasa al contenido
    // (en Android el WebView no ve el cambio de prefers-color-scheme). Con «claro» elegido, el cambio no mueve nada.
    {
        const p = await abrir(V1, 'ajustes');
        const tema = '[id="ajuste-ui.tema"]';
        await p.waitForSelector(tema);
        await p.selectOption(tema, 'sistema');
        await p.waitForFunction(() => window.uicascaronTema && window.uicascaronTema.valor() === 'sistema', null, { timeout: 10000 }).catch(() => {});
        const avisado = await p.evaluate(() => window.puenteSimulado.cambiarTemaDelSistema(true));
        comprobar(avisado && await p.evaluate(() => document.documentElement.dataset.theme === 'dark'),
            'Tema en vivo con «sistema»: el sistema pasa a oscuro y queda html[data-theme="dark"] sin recargar');
        await p.evaluate(() => window.puenteSimulado.cambiarTemaDelSistema(false));
        comprobar(await p.evaluate(() => !document.documentElement.dataset.theme),
            'Tema en vivo con «sistema»: el sistema vuelve a claro y se quita data-theme');
        await p.selectOption(tema, 'claro');
        await p.waitForFunction(() => window.uicascaronTema && window.uicascaronTema.valor() === 'claro', null, { timeout: 10000 }).catch(() => {});
        const conClaro = await p.evaluate(() => window.puenteSimulado.cambiarTemaDelSistema(true));
        comprobar(!conClaro && await p.evaluate(() => !document.documentElement.dataset.theme),
            'Tema en vivo con «claro»: el cambio del sistema a oscuro no mueve nada');
        await p.context().close();
    }
} catch (e) {
    fallas.push('excepción: ' + e.message);
    console.log('FALLA excepción: ' + e.stack);
    if (ultimaPagina) {
        // Diagnóstico: dónde quedó la pantalla y qué dijo la consola. No es evidencia de la prueba.
        console.log('errores de la página: ' + ultimaPagina.errores.join(' | '));
        console.log('texto visible: ' + (await ultimaPagina.locator('body').innerText().catch(() => '?')).replace(/\s+/g, ' ').slice(0, 1500));
        await ultimaPagina.screenshot({ path: path.join(SALIDA, 'diagnostico-falla.png'), fullPage: true }).catch(() => {});
    }
} finally {
    await navegador.close();
    servidorV1.close();
    servidorV2.close();
    servidorV3.close();
}

// --- Folio 038: red combinada y política de acciones (constructor de red) -----------------------------------
// Aviso permanente con cada estado, «Sincronizar» deshabilitado con motivo, encuesta pendiente sin red,
// reconexión automática (el outbox se vacía solo al volver «enLinea») y el doble cerrojo (AccionBloqueada).
// Abre su propio navegador y servidor: el de arriba ya se cerró en el finally.
{
    const navegadorRed = await chromium.launch({ args: ['--no-sandbox'] });
    const servidorRed = await servir(process.env.V1, 5111);
    const BASE = 'http://127.0.0.1:5111';
    let p = null;
    const abrirRed = async consulta => {
        const contexto = await navegadorRed.newContext({ viewport: { width: 412, height: 915 }, deviceScaleFactor: 1, locale: 'es-AR' });
        const pagina = await contexto.newPage();
        pagina.errores = [];
        pagina.on('pageerror', e => pagina.errores.push('pageerror: ' + e.message));
        pagina.on('console', m => { if (m.type() === 'error') pagina.errores.push('console: ' + m.text()); });
        await pagina.goto(`${BASE}/${consulta}`, { waitUntil: 'load' });
        await pagina.waitForSelector('[data-testid=linea-de-estado]', { timeout: 60000 });
        return pagina;
    };
    try {
        // R1. En línea: lo dice el chip de la barra, una sola vez; la región viva está, vacía.
        p = await abrirRed('?reiniciar=1&definicion=1');
        await p.waitForSelector('[data-testid=estado-red][data-estado=enLinea]');
        comprobar((await texto(p, 'estado-red')).includes('En línea'), 'Red: en línea el chip dice «En línea»');
        comprobar(await hay(p, 'aviso-red-region') && !(await hay(p, 'aviso-red'))
            && (await texto(p, 'aviso-red-region')).trim() === '',
            'Red: en línea no hay aviso suelto (el estado se dice una vez) y la región role=status está, vacía');
        const metodos = await sim(p, () => window.puenteSimulado.llamadas.map(s => s.method));
        comprobar(metodos.includes('actions.policy'), 'Red: el contenido pide actions.policy al arrancar');

        // R2. Sin conexión: aviso permanente, encuesta registrada queda pendiente con su motivo.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('sinRed'));
        await p.waitForSelector('[data-testid=aviso-red][data-estado=sinRed]');
        comprobar((await texto(p, 'aviso-red')).includes('Sin conexión'), 'Red: sin red el aviso dice «Sin conexión»');
        comprobar((await texto(p, 'aviso-red-motivo')).includes('se envía cuando vuelva'), 'Red: el aviso lleva el motivo del cascarón');
        comprobar(!/^\s*sin conexi/i.test(await texto(p, 'aviso-red-motivo')), 'Red: el cuerpo del aviso no repite el título «Sin conexión»');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        comprobar(await hay(p, 'aviso-red'), 'Red: el aviso sigue visible al cambiar de página (permanente)');
        await completarPaso1(p, 'Ana Sin Red');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        comprobar((await texto(p, 'encuesta-pendiente')).includes('Sin conexión'), 'Red: la encuesta (Encolable) se registra sin red y dice que quedó pendiente');
        await p.waitForSelector('[data-testid=estado-outbox]:has-text("1")');
        const boton = p.locator('[data-testid=boton-sincronizar]');
        comprobar(await boton.isDisabled(), 'Red: «Sincronizar» (SoloEnLinea) deshabilitado sin red');
        comprobar((await texto(p, 'motivo-sync.sincronizar')).includes('Sin conexión'), 'Red: «Sincronizar» dice por qué está deshabilitado');
        await capturar(p, '11-red-sin-conexion', 'Sin conexión (estado sinRed): aviso permanente arriba, encuesta registrada «pendiente», «Sincronizar» deshabilitado con motivo.',
            'Comprobado: aviso-red data-estado=sinRed con motivo, encuesta-pendiente, boton-sincronizar disabled y motivo-sync.sincronizar «Sin conexión».');

        // Doble cerrojo: aunque el contenido llamara igual, el puente rechaza con AccionBloqueada (-32005).
        const rechazo = await p.evaluate(async () => JSON.parse(await window.HybridWebView.InvokeDotNet('Call',
            [JSON.stringify({ jsonrpc: '2.0', v: '2.0.0', id: 'red-1', method: 'outbox.sendNow' })])));
        comprobar(rechazo.error?.code === -32005, `Red: outbox.sendNow sin red se rechaza con AccionBloqueada (${rechazo.error?.code} ${rechazo.error?.message})`);

        // R3. Hay red pero el servidor no responde.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('redSinServidor'));
        await p.waitForSelector('[data-testid=aviso-red][data-estado=redSinServidor]');
        comprobar((await texto(p, 'aviso-red')).includes('Sin acceso al servidor'), 'Red: sin servidor el aviso dice «Sin acceso al servidor»');
        comprobar((await texto(p, 'motivo-sync.sincronizar')).includes('El servidor no responde'), 'Red: sin servidor «Sincronizar» dice «El servidor no responde»');
        if (await hay(p, 'encuesta-pendiente')) {
            const tarjeta = await texto(p, 'encuesta-pendiente');
            comprobar(!tarjeta.includes('Sin conexión') && tarjeta.includes('El servidor no responde'),
                'Red: sin servidor la tarjeta de la encuesta nombra el estado real (no dice «Sin conexión»)');
        }
        await capturar(p, '12-red-sin-servidor', 'Hay red pero el servidor no responde (redSinServidor): aviso «Sin acceso al servidor»; lo pendiente espera.',
            'Comprobado: aviso-red data-estado=redSinServidor, «Sincronizar» deshabilitado con motivo «El servidor no responde».');

        // R4. Reconexión automática: vuelve «enLinea» y lo pendiente sale solo, sin tocar nada.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('enLinea'));
        await p.waitForSelector('[data-testid=estado-red][data-estado=enLinea]');
        await p.waitForSelector('[data-testid=estado-outbox]:has-text("Por enviar: 0")');
        comprobar(!(await hay(p, 'aviso-red')) && await hay(p, 'aviso-red-region'),
            'Red: al volver en línea el outbox se vacía solo («Por enviar: 0»), el chip dice «En línea» y el aviso se va');
        comprobar(!(await hay(p, 'boton-sincronizar')), 'Red: sin pendientes no se ofrece «Sincronizar»');
        await capturar(p, '13-red-reconexion', 'Volvió la conexión (enLinea): el cascarón simulado vació el outbox solo y el contenido lo muestra.',
            'Comprobado: estado-red data-estado=enLinea, sin aviso-red, y «Por enviar: 0» sin ninguna acción de la persona.');

        // R5. Datos móviles.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('enLineaMedida'));
        await p.waitForSelector('[data-testid=estado-red][data-estado=enLineaMedida]');
        comprobar((await texto(p, 'estado-red')).includes('datos móviles') && !(await hay(p, 'aviso-red')),
            'Red: en línea medida el chip dice «datos móviles» y no hay aviso suelto');
        comprobar(p.errores.length === 0, `Red: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // R6. En línea con un pendiente (encolado ya en línea: el simulador no tiene pasada propia):
        // «Sincronizar» habilitado, sin motivo, y envía.
        p = await abrirRed('?reiniciar=1&definicion=1&estado=enLinea');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(p, 'Juan En Línea');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        comprobar(!(await hay(p, 'encuesta-pendiente')), 'Red: en línea la encuesta no dice «quedó pendiente»');
        await p.waitForSelector('[data-testid=boton-sincronizar]:not([disabled])');
        comprobar(!(await hay(p, 'motivo-sync.sincronizar')), 'Red: en línea «Sincronizar» habilitado y sin motivo');
        await p.click('[data-testid=boton-sincronizar]');
        await p.waitForSelector('[data-testid=estado-outbox]:has-text("Por enviar: 0")');
        const envios = await sim(p, () => window.puenteSimulado.llamadas.filter(s => s.method === 'sync.run').length);
        comprobar(envios === 1, `Red: «Sincronizar» llamó sync.run (${envios}) y lo pendiente salió («Por enviar: 0»)`);
        await p.context().close();
    } catch (e) {
        fallas.push('excepción (red): ' + e.message);
        console.log('FALLA excepción (red): ' + e.stack);
        if (p) {
            console.log('texto visible: ' + (await p.locator('body').innerText().catch(() => '?')).replace(/\s+/g, ' ').slice(0, 1500));
            await p.screenshot({ path: path.join(SALIDA, 'diagnostico-falla-red.png'), fullPage: true }).catch(() => {});
        }
    } finally {
        await navegadorRed.close();
        servidorRed.close();
    }
}

// --- Folio 038: sesión (constructor de autenticación) --------------------------------------------------------
// Puerta de sesión (DISENO §3.7) en modo dispositivo, oidc (ingreso en el navegador) y api (formulario propio con
// usuario y clave): ingreso (y su botón deshabilitado sin servidor), desbloqueo, vencida con banda de reingreso sin
// cortar el trabajo local, cierre que conserva pendientes, y que ningún sobre lleve tokens (P3). El modo de ingreso
// sale del modo de la sesión («auth.session» 2.0.0): no hay ?ingreso=. Abre su propio navegador y servidor.
// ADR-0002, pieza A («auth.session» 2.1.0): el desbloqueo con la seguridad del teléfono es del cascarón. Con
// ?desbloqueo=sistema queda activado desde el primer arranque, sin oferta, con cuenta o sin ella; con ninguno (por
// defecto) no está, y auth.enableUnlock contesta -32002. Bloqueada, los métodos de datos contestan -32005.
{
    const navegadorSesion = await chromium.launch({ args: ['--no-sandbox'] });
    const servidorSesion = await servir(process.env.V1, 5112);
    const BASE = 'http://127.0.0.1:5112';
    let p = null;
    const abrirSesion = async consulta => {
        const contexto = await navegadorSesion.newContext({ viewport: { width: 412, height: 915 }, deviceScaleFactor: 1, locale: 'es-AR' });
        const pagina = await contexto.newPage();
        pagina.errores = [];
        pagina.on('pageerror', e => pagina.errores.push('pageerror: ' + e.message));
        pagina.on('console', m => { if (m.type() === 'error') pagina.errores.push('console: ' + m.text()); });
        await pagina.goto(`${BASE}/${consulta}`, { waitUntil: 'load' });
        await pagina.waitForSelector('[data-testid=linea-de-estado]', { timeout: 60000 });
        return pagina;
    };
    // Un sobre directo al puente simulado (sin pasar por el Kit), para ver qué contesta el cascarón.
    let sobreDirecto = 0;
    const directo = (pagina, method, params) => pagina.evaluate(async ([m, prm, id]) => JSON.parse(await window.HybridWebView.InvokeDotNet('Call',
        [JSON.stringify({ jsonrpc: '2.0', v: '2.1.0', id: id, method: m, params: prm })])), [method, params || {}, 'directo-' + (++sobreDirecto)]);
    // P3 — Ninguna respuesta ni evento del puente lleva un token: sólo SesionInformada.
    const sinTokens = async pagina => !JSON.stringify(await sim(pagina, () => ({
        llamadas: window.puenteSimulado.llamadas, sesion: window.puenteSimulado.sesion()
    }))).match(/token/i);
    try {
        // S1. Modo dispositivo (APK sin cuenta, FcIngreso=Ninguno): la página como en A3, sin puerta ni usuario.
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=dispositivo&estado=enLinea');
        await p.waitForSelector('[data-testid=estado-red][data-estado=enLinea]');
        comprobar(!(await hay(p, 'puerta')) && !(await hay(p, 'sesion-usuario')), 'Sesión: en modo dispositivo no hay puerta ni usuario (como A3)');
        // Sin la pieza A (por defecto): «noDisponible» también sin cuenta, y auth.enableUnlock contesta -32002.
        const activarSinPieza = await directo(p, 'auth.enableUnlock');
        comprobar(await sim(p, () => window.puenteSimulado.sesion().desbloqueoLocal) === 'noDisponible' && activarSinPieza.error?.code === -32002,
            `Dispositivo sin la pieza A: «noDisponible» y auth.enableUnlock directo contesta -32002 (${activarSinPieza.error?.code})`);
        await p.context().close();

        // S2. Oidc sin cuenta y sin conexión: «Ingresar» deshabilitado con motivo (sesion.ingresar es SoloEnLinea).
        // Con el desbloqueo del sistema (pieza A), que S3 a S5 usan en la misma página.
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=oidc-sinCuenta&estado=sinRed&desbloqueo=sistema');
        await p.waitForSelector('[data-testid=puerta][data-estado=sinCuenta]');
        comprobar((await p.locator('#puerta-titulo').innerText()).trim().startsWith('Ingresá con tu cuenta')
            && await hay(p, 'puerta-ingresar') && !(await hay(p, 'puerta-formulario')) && !(await hay(p, 'puerta-usuario')),
            'Oidc: sin cuenta, «Ingresá con tu cuenta» con el botón del navegador y sin formulario de usuario y clave');
        comprobar(await p.locator('[data-testid=puerta-ingresar]').isDisabled(), 'Sesión: sin cuenta y sin red «Ingresar» está deshabilitado');
        comprobar((await texto(p, 'motivo-sesion.ingresar')).includes('Sin conexión'), 'Sesión: «Ingresar» dice por qué (Sin conexión)');
        comprobar(!(await hay(p, 'paso-1')) && !(await hay(p, 'sesion-usuario')), 'Sesión: sin cuenta la página no se muestra');
        await capturar(p, '21-sesion-sin-cuenta-sin-red', 'Sesión oidc sin cuenta y sin conexión: puerta «Ingresá con tu cuenta» con el botón deshabilitado y su motivo.',
            'Comprobado: puerta data-estado=sinCuenta, puerta-ingresar disabled, motivo-sesion.ingresar «Sin conexión».');

        // S3. Vuelve la red: se habilita; ingresar → activa, con el desbloqueo ya activado por el cascarón y sin oferta.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('enLinea'));
        await p.waitForSelector('[data-testid=puerta-ingresar]:not([disabled])');
        await p.click('[data-testid=puerta-ingresar]');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        comprobar((await texto(p, 'sesion-usuario')).includes('encuestador'), 'Sesión: después de ingresar se ve el usuario');
        const desbloqueoOidc = await sim(p, () => window.puenteSimulado.sesion().desbloqueoLocal);
        comprobar(desbloqueoOidc === 'activado' && !(await hay(p, 'sesion-ofrecer-desbloqueo')) && !(await hay(p, 'sesion-desbloqueo-no-disponible')),
            `Oidc con el desbloqueo del sistema: activa queda «activado» sin oferta ni aviso (${desbloqueoOidc})`);
        await p.waitForSelector('[data-testid=sesion-bloquear]');
        comprobar(await p.locator('[data-testid=sesion-bloquear]').isEnabled(), 'Oidc con el desbloqueo del sistema: «Bloquear» al lado de «Cerrar sesión»');
        await capturar(p, '22-sesion-activa-desbloqueo-del-sistema', 'Sesión oidc activa recién ingresada: usuario arriba, «Bloquear» y «Cerrar sesión», sin oferta (el cascarón ya activó la seguridad del teléfono).',
            'Comprobado: auth.signIn simulado, sesion-usuario «encuestador», desbloqueoLocal activado, sesion-bloquear visible, sin sesion-ofrecer-desbloqueo.');

        // S4. «Bloquear» (auth.lock): puerta «Desbloquear» con el usuario; los datos se rechazan con -32005 → activa.
        await p.click('[data-testid=sesion-bloquear]');
        await p.waitForSelector('[data-testid=puerta][data-estado=bloqueada]');
        comprobar(!(await hay(p, 'sesion-usuario')), 'Sesión: bloqueada no muestra la página');
        comprobar((await p.locator('[data-testid=puerta] .fc-puerta__subtitulo').innerText()).includes('encuestador')
            && !(await hay(p, 'puerta-desbloqueo-sin-cuenta')), 'Sesión: la puerta «Desbloquear» con cuenta saluda al usuario');
        const datosBloqueadaOidc = await directo(p, 'documents.list', { coleccion: 'notas' });
        comprobar(datosBloqueadaOidc.error?.code === -32005, `Oidc bloqueada: documents.list directo contesta -32005 (${datosBloqueadaOidc.error?.code} ${datosBloqueadaOidc.error?.message})`);
        await capturar(p, '23-sesion-bloqueada', 'Sesión oidc bloqueada con «Bloquear»: puerta «Desbloqueá la app» con el usuario (en el teléfono el diálogo es del sistema).',
            'Comprobado: auth.lock simulado, puerta data-estado=bloqueada, la página oculta, documents.list directo -32005.');
        await p.click('[data-testid=puerta-desbloquear]');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        comprobar(true, 'Sesión: «Desbloquear» llama auth.unlock y vuelve a la página');

        // S4c. Arranque en frío o vuelta de segundo plano: el cascarón bloquea solo; la misma puerta.
        await sim(p, () => window.puenteSimulado.cambiarSesion({ estado: 'bloqueada' }));
        await p.waitForSelector('[data-testid=puerta][data-estado=bloqueada]');
        await p.click('[data-testid=puerta-desbloquear]');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        comprobar(true, 'Sesión: bloqueada por el cascarón, «Desbloquear» vuelve a la página');

        // S4b. D-03 = T1: sin bloqueo de pantalla el desbloqueo no se ofrece y se dice por qué, una vez.
        await sim(p, () => window.puenteSimulado.cambiarSesion({ desbloqueoLocal: 'noDisponible',
            motivo: 'Este teléfono no tiene bloqueo de pantalla: configurá un PIN, patrón o huella para usar la seguridad del teléfono.' }));
        await p.waitForSelector('[data-testid=sesion-desbloqueo-no-disponible]');
        comprobar((await texto(p, 'sesion-desbloqueo-no-disponible')).includes('no tiene bloqueo de pantalla')
            && !(await hay(p, 'sesion-ofrecer-desbloqueo')), 'Sesión: sin bloqueo de pantalla no se ofrece el desbloqueo y se dice por qué (D-03)');
        await p.click('[data-testid=sesion-desbloqueo-no-disponible] button');   // «Entendido»
        await p.waitForSelector('[data-testid=sesion-desbloqueo-no-disponible]', { state: 'detached' });
        await sim(p, () => window.puenteSimulado.cambiarSesion({ desbloqueoLocal: 'activado', motivo: undefined }));

        // S5. Vencida: se sigue trabajando (la encuesta se registra y queda pendiente), con banda de reingreso.
        await sim(p, () => window.puenteSimulado.cambiarSesion({ estado: 'vencida', motivo: 'Tu sesión venció: ingresá para enviar lo pendiente.' }));
        await p.waitForSelector('[data-testid=sesion-reingreso][data-estado=vencida]');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(p, 'Eva Vencida');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        comprobar((await texto(p, 'encuesta-pendiente')).includes('vuelvas a ingresar'), 'Sesión: vencida, la encuesta se registra y queda pendiente hasta reingresar');
        comprobar(await hay(p, 'puerta-reingresar'), 'Sesión: vencida muestra «Ingresar de nuevo» sin tapar la página');
        await capturar(p, '24-sesion-vencida', 'Sesión oidc vencida: banda «Tu sesión venció» con reingreso; la encuesta se registró igual y quedó pendiente.',
            'Comprobado: sesion-reingreso data-estado=vencida, encuesta-pendiente «…vuelvas a ingresar», puerta-reingresar visible.');

        // S6. Cerrar sesión: confirmación que dice que lo pendiente se conserva; pendientesConservados = 1.
        // La barra de sesión está en Inicio: desde el formulario se llega por el menú ⋮ («Sesión: usuario»).
        comprobar(!(await hay(p, 'sesion-cerrar')), 'Sesión: fuera de Inicio la barra de sesión no se dibuja (una sola barra arriba)');
        await p.click('[data-testid=menu-mas]');
        await p.click('[data-testid=menu-sesion]');
        await p.waitForSelector('[data-testid=sesion-cerrar]');
        comprobar(await p.waitForSelector('.fc-menu[open]', { state: 'detached', timeout: 5000 }).then(() => true, () => false),
            'Sesión: el menú ⋮ lleva a Inicio, a la barra de sesión, y se cierra');
        await p.click('[data-testid=sesion-cerrar]');
        comprobar((await p.locator('.fc-sesion__confirmar').innerText()).includes('se conserva'), 'Sesión: la confirmación de cierre dice que lo pendiente se conserva');
        await p.click('[data-testid=sesion-cerrar-confirmar]');
        await p.waitForSelector('[data-testid=puerta][data-estado=sinCuenta]');
        comprobar((await texto(p, 'sesion-pendientes-conservados')).includes('Quedó 1 pendiente'), 'Sesión: al cerrar, «Quedó 1 pendiente guardado»');
        const filas = await sim(p, () => window.puenteSimulado.outbox().length);
        comprobar(filas === 1, `Sesión: cerrar sesión no borra la fila pendiente (outbox ${filas})`);
        comprobar(await sinTokens(p), 'Sesión: ningún sobre ni la sesión informada llevan tokens (P3)');
        comprobar(p.errores.length === 0, `Sesión: sin errores de consola (${p.errores.join(' | ')})`);
        await capturar(p, '25-sesion-cerrada-conserva', 'Sesión cerrada: vuelve la puerta de ingreso y avisa que el pendiente quedó guardado para esa cuenta.',
            'Comprobado: auth.signOut simulado → sinCuenta, sesion-pendientes-conservados «1», outbox con 1 fila.');
        await p.context().close();

        // S7. Ingreso cancelado (la persona cierra el navegador): sigue sin cuenta y dice por qué.
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=oidc-sinCuenta&estado=enLinea&sesionFalla=cancelar');
        await p.waitForSelector('[data-testid=puerta-ingresar]:not([disabled])');
        await p.click('[data-testid=puerta-ingresar]');
        await p.waitForSelector('[data-testid=sesion-error]');
        comprobar((await texto(p, 'sesion-error')).includes('Cerraste el navegador'), 'Sesión: ingreso cancelado (-32006) se explica y sigue sin cuenta');
        await p.context().close();

        // S8. Ingreso Api (usuario y clave contra la API del producto): formulario propio, clave incorrecta, ingreso,
        // y con el desbloqueo del sistema (pieza A) bloquear y desbloquear. El par de demostración es el del puente
        // simulado (ver su cabecera).
        // Primera entrada (puente 2.8.0): «Tengo un código de alta» y auth.signInWithCode contra el simulador. El código
        // pegado con espacios y en minúsculas se normaliza; la clave corta muestra el mínimo; la buena entra.
        {
            const pa = await abrirSesion('?reiniciar=1&definicion=1&sesion=api-sinCuenta');
            await pa.waitForSelector('[data-testid=puerta-tengo-codigo]');
            await pa.click('[data-testid=puerta-tengo-codigo]');
            await pa.waitForSelector('[data-testid=puerta-codigo]');
            await pa.fill('[data-testid=puerta-codigo]', 'dema 2026 abcd');
            await pa.fill('[data-testid=puerta-clave-nueva]', 'corta');
            await pa.fill('[data-testid=puerta-clave-repetida]', 'corta');
            await pa.click('[data-testid=puerta-canjear]');
            await pa.waitForFunction(() => document.body.innerText.includes('al menos 15 caracteres'));
            comprobar(true, 'Primera entrada: la clave corta muestra «La clave tiene que tener al menos 15 caracteres»');
            const claveNueva = 'una clave larga de prueba';
            await pa.fill('[data-testid=puerta-clave-nueva]', claveNueva);
            await pa.fill('[data-testid=puerta-clave-repetida]', claveNueva);
            await pa.click('[data-testid=puerta-canjear]');
            await pa.waitForSelector('[data-testid=sesion-usuario]');
            const canje = (await pa.evaluate(() => window.puenteSimulado.llamadas.filter(s => s.method === 'auth.signInWithCode'))).pop();
            comprobar(canje?.params?.codigo === 'DEMA-2026-ABCD' && Object.keys(canje.params).sort().join() === 'clave,codigo',
                `Primera entrada: auth.signInWithCode lleva {codigo, clave} con el código normalizado (${canje?.params?.codigo})`);
            comprobar(pa.errores.length === 0, `Primera entrada: sin errores de consola (${pa.errores.join(' | ')})`);   // abrirSesion junta sólo los errores
            await pa.context().close();
        }
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=api-sinCuenta&estado=sinRed&desbloqueo=sistema');
        await p.waitForSelector('[data-testid=puerta-usuario]');
        const sesionApi = await sim(p, () => window.puenteSimulado.sesion());
        comprobar(sesionApi.modo === 'api' && sesionApi.modoDeIngreso === 'formulario',
            `Ingreso Api: el simulador informa modo api con ingreso por formulario (${sesionApi.modo}/${sesionApi.modoDeIngreso})`);
        comprobar((await p.locator('#puerta-titulo').innerText()).trim().startsWith('Ingresá con tu cuenta')
            && await hay(p, 'puerta-formulario') && await p.getAttribute('[data-testid=puerta]', 'data-estado') === 'sinCuenta',
            'Ingreso Api: sin cuenta, la puerta «Ingresá con tu cuenta» muestra el formulario');
        comprobar(await hay(p, 'puerta-clave') && !(await hay(p, 'inicio-version-puente')), 'Ingreso Api: formulario visible y la página sin montar');
        comprobar(await hay(p, 'puerta-tarjeta') && await hay(p, 'puerta-emblema'), 'Ingreso Api: tarjeta con emblema');
        // Sin autocompletado en Usuario: el sistema no ofrece cuentas guardadas (el WebView además va con
        // importantForAutofill=noExcludeDescendants en Android), ni corrector, ni mayúscula inicial.
        const atributosUsuario = await p.$eval('[data-testid=puerta-usuario]', e => ['autocomplete', 'autocapitalize', 'autocorrect', 'spellcheck']
            .map(n => `${n}=${e.getAttribute(n)}`).join(' '));
        comprobar(atributosUsuario === 'autocomplete=off autocapitalize=none autocorrect=off spellcheck=false',
            `Ingreso Api: el campo Usuario sin autocompletado (${atributosUsuario})`);
        await capturar(p, '26a-login-vacio', 'Ingreso Api: tarjeta, campos con ícono, ojito y «Ingresar» (sin red: deshabilitado con su motivo).',
            'Comprobado: puerta-tarjeta, puerta-emblema, puerta-usuario, puerta-clave.');
        await p.fill('[data-testid=puerta-usuario]', 'encuestador');
        await p.fill('[data-testid=puerta-clave]', 'mal');
        comprobar(await p.locator('[data-testid=puerta-ingresar]').isDisabled(), 'Ingreso Api: sin red «Ingresar» está deshabilitado');
        comprobar(await p.getAttribute('[data-testid=puerta-clave]', 'type') === 'password', 'Ingreso Api: la clave va oculta');
        await p.click('[data-testid=puerta-mostrar-clave]');
        comprobar(await p.getAttribute('[data-testid=puerta-clave]', 'type') === 'text', 'Ingreso Api: «Mostrar» deja ver la clave');
        comprobar(await p.getAttribute('[data-testid=puerta-mostrar-clave]', 'aria-pressed') === 'true'
            && await p.getAttribute('[data-testid=puerta-icono-ojo]', 'data-estado') === 'visible'
            && (await texto(p, 'puerta-clave-visible')).includes('visible'), 'Ingreso Api: el ojito alterna aria-pressed, ícono y aviso');
        await capturar(p, '26b-login-ojito', 'Ingreso Api: ojito activo, la clave se ve en monoespaciada.',
            'Comprobado: aria-pressed=true, puerta-icono-ojo data-estado=visible, puerta-clave-visible.');
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('enLinea'));
        await p.waitForSelector('[data-testid=puerta-ingresar]:not([disabled])');
        await p.fill('[data-testid=puerta-usuario]', '');
        await p.fill('[data-testid=puerta-clave]', '');
        const llamadasAntes = await sim(p, () => window.puenteSimulado.llamadas.length);
        await p.click('[data-testid=puerta-ingresar]');
        await p.waitForSelector('[data-testid=puerta-usuario-error]');
        comprobar(await hay(p, 'puerta-clave-error') && !(await hay(p, 'sesion-error'))
            && await sim(p, () => window.puenteSimulado.llamadas.length) === llamadasAntes
            && await p.evaluate(() => document.activeElement?.id) === 'puerta-usuario',
            'Ingreso Api: vacío muestra el error junto al campo, enfoca el usuario y no llama a la sesión');
        await capturar(p, '26c-login-campos-vacios', 'Ingreso Api: enviar vacío marca los dos campos y dice qué falta.',
            'Comprobado: puerta-usuario-error, puerta-clave-error, foco en el usuario, sin llamadas al puente.');
        await p.fill('[data-testid=puerta-usuario]', 'encuestador');
        await p.fill('[data-testid=puerta-clave]', 'mal');
        await p.click('[data-testid=puerta-ingresar]');
        await p.waitForSelector('[data-testid=sesion-error]');
        comprobar(await p.getAttribute('[data-testid=sesion-error]', 'role') === 'alert' && await p.inputValue('[data-testid=puerta-usuario]') === 'encuestador'
            && await p.evaluate(() => document.activeElement?.id) === 'puerta-clave', 'Ingreso Api: el error tiene role=alert, conserva el usuario y enfoca la clave');
        await capturar(p, '26d-login-error', 'Ingreso Api: credenciales rechazadas, banda de error y la clave vacía con foco.',
            'Comprobado: sesion-error role=alert, usuario conservado, foco en puerta-clave.');
        comprobar((await texto(p, 'sesion-error')).trim().startsWith('El usuario o la clave') && await p.inputValue('[data-testid=puerta-clave]') === '',
            'Ingreso Api: clave incorrecta se explica y el campo de la clave queda vacío');
        await p.fill('[data-testid=puerta-clave]', 'demo-encuestador');
        await capturar(p, '26-login-tradicional', 'Ingreso Api: formulario propio de la app (usuario y clave), sin navegador.',
            'Comprobado: puerta-usuario, puerta-clave (oculta/mostrar), «Ingresar» deshabilitado sin red, error legible con clave incorrecta.');
        await p.click('[data-testid=puerta-ingresar]');
        if (await hay(p, 'puerta-spinner')) await capturar(p, '26e-login-ingresando', 'Ingreso Api: ingresando, el formulario queda y el botón muestra el spinner.',
            'Captura oportunista inmediatamente después del clic (el puente simulado responde enseguida).');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        // ADR-0002, pieza A: con el desbloqueo del sistema, api se bloquea y se desbloquea igual que oidc, sin oferta.
        await p.waitForSelector('[data-testid=sesion-bloquear]');
        const desbloqueoApi = await sim(p, () => window.puenteSimulado.sesion().desbloqueoLocal);
        comprobar(desbloqueoApi === 'activado' && !(await hay(p, 'sesion-ofrecer-desbloqueo')) && !(await hay(p, 'sesion-desbloqueo-no-disponible')),
            `Ingreso Api con el desbloqueo del sistema: activa queda «activado», con «Bloquear» y sin oferta ni aviso (${desbloqueoApi})`);
        await capturar(p, '27-login-tradicional-activa', 'Ingreso Api activo: usuario arriba, «Bloquear» y «Cerrar sesión», sin oferta (el cascarón ya activó la seguridad del teléfono).',
            'Comprobado: auth.signInWithPassword simulado, desbloqueoLocal activado, sesion-bloquear visible, sin sesion-ofrecer-desbloqueo ni sesion-desbloqueo-no-disponible.');
        await p.click('[data-testid=sesion-bloquear]');
        await p.waitForSelector('[data-testid=puerta][data-estado=bloqueada]');
        comprobar(!(await hay(p, 'sesion-usuario')) && (await p.locator('[data-testid=puerta] .fc-puerta__subtitulo').innerText()).includes('encuestador'),
            'Ingreso Api: «Bloquear» tapa la página con la puerta «Desbloquear» y el usuario');
        await p.click('[data-testid=puerta-desbloquear]');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        comprobar(true, 'Ingreso Api: «Desbloquear» llama auth.unlock y vuelve a la página');
        comprobar(!JSON.stringify(await sim(p, () => window.puenteSimulado.sesion())).includes('demo-encuestador'),
            'Ingreso Api: la clave no vuelve en la sesión informada');

        // S9. Ingreso Api: con la sesión activa y sin conexión se registra una encuesta (queda en el outbox; con red
        // saldría enseguida, como en el cascarón), y cerrar sesión la conserva y vuelve al formulario de ingreso.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('sinRed'));
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(p, 'Ana Api');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const pendientesApi = await sim(p, () => window.puenteSimulado.outbox().length);
        comprobar(pendientesApi === 1, `Ingreso Api: la encuesta registrada queda en el outbox (${pendientesApi})`);
        await p.click('[data-testid=menu-mas]');
        await p.click('[data-testid=menu-sesion]');
        await p.click('[data-testid=sesion-cerrar]');
        await p.click('[data-testid=sesion-cerrar-confirmar]');
        await p.waitForSelector('[data-testid=puerta][data-estado=sinCuenta]');
        comprobar((await texto(p, 'sesion-pendientes-conservados')).trim().startsWith('Quedó 1 pendiente')
            && await hay(p, 'puerta-formulario'), 'Ingreso Api: al cerrar sesión vuelve el formulario y avisa «Quedó 1 pendiente guardado»');
        const filasApi = await sim(p, () => window.puenteSimulado.outbox().length);
        comprobar(filasApi === 1, `Ingreso Api: cerrar sesión no borra la fila pendiente (outbox ${filasApi})`);
        comprobar(await sinTokens(p), 'Ingreso Api: ningún sobre ni la sesión informada llevan tokens (P3)');
        await capturar(p, '29-api-cerrada-conserva', 'Ingreso Api cerrado: vuelve el formulario de ingreso y avisa que el pendiente quedó guardado para esa cuenta.',
            'Comprobado: auth.signOut simulado en modo api → sinCuenta, puerta-formulario, sesion-pendientes-conservados «Quedó 1…», outbox con 1 fila.');
        comprobar(p.errores.length === 0, `Ingreso Api: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // S10. Sin cuenta con el desbloqueo del sistema (pieza A): arranque en frío bloqueado en modo dispositivo, la
        // combinación nueva. La puerta «Desbloquear» sin usuario, los datos rechazados con -32005 y, al desbloquear, la página.
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=dispositivo-bloqueada&desbloqueo=sistema&estado=enLinea');
        await p.waitForSelector('[data-testid=puerta][data-estado=bloqueada]');
        const sesionSinCuenta = await sim(p, () => window.puenteSimulado.sesion());
        comprobar(sesionSinCuenta.modo === 'dispositivo' && sesionSinCuenta.estado === 'bloqueada' && sesionSinCuenta.desbloqueoLocal === 'activado',
            `Sin cuenta: el simulador arranca en dispositivo bloqueada con el desbloqueo activado (${sesionSinCuenta.modo}/${sesionSinCuenta.estado}/${sesionSinCuenta.desbloqueoLocal})`);
        comprobar(await hay(p, 'puerta-desbloquear') && (await texto(p, 'puerta-desbloqueo-sin-cuenta')).includes('Desbloqueá la app con la seguridad del teléfono')
            && !(await hay(p, 'sesion-usuario')) && !(await hay(p, 'inicio-version-puente')),
            'Sin cuenta: bloqueada muestra la puerta «Desbloquear» sin usuario y no monta la página');
        const datosSinCuenta = await directo(p, 'documents.list', { coleccion: 'notas' });
        comprobar(datosSinCuenta.error?.code === -32005 && String(datosSinCuenta.error?.message).includes('bloqueada'),
            `Sin cuenta bloqueada: documents.list directo contesta -32005 (${datosSinCuenta.error?.code} ${datosSinCuenta.error?.message})`);
        const infoSinCuenta = await directo(p, 'device.info');
        comprobar(!!infoSinCuenta.result && !infoSinCuenta.error, 'Sin cuenta bloqueada: device.info pasa (no muestra datos)');
        await capturar(p, '30-sin-cuenta-bloqueada', 'App sin cuenta con el desbloqueo del sistema, bloqueada: puerta «Desbloqueá la app» sin usuario (en el teléfono la tapa el cascarón y el diálogo es del sistema).',
            'Comprobado: sesion=dispositivo-bloqueada&desbloqueo=sistema, puerta data-estado=bloqueada, puerta-desbloqueo-sin-cuenta, sin sesion-usuario, documents.list directo -32005, device.info pasa.');
        await p.click('[data-testid=puerta-desbloquear]');
        await p.waitForSelector('[data-testid=inicio-version-puente]');
        comprobar(!(await hay(p, 'puerta')) && !(await hay(p, 'sesion-usuario')), 'Sin cuenta: «Desbloquear» llama auth.unlock y muestra la página, sin barra de sesión');
        const datosDesbloqueada = await directo(p, 'documents.list', { coleccion: 'notas' });
        comprobar(Array.isArray(datosDesbloqueada.result?.documentos), 'Sin cuenta desbloqueada: documents.list directo vuelve a contestar');

        // S10b. Sin cuenta, lo pendiente sigue saliendo con la app bloqueada (ADR-0002): se registra sin red, se
        // bloquea con auth.lock (vale sin cuenta) y, al volver la red, el outbox se vacía con la puerta puesta.
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('sinRed'));
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(p, 'Sara Sin Cuenta');
        await completarPaso2(p);
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const pendientesSinCuenta = await sim(p, () => window.puenteSimulado.outbox().length);
        comprobar(pendientesSinCuenta === 1, `Sin cuenta: la encuesta registrada sin red queda en el outbox (${pendientesSinCuenta})`);
        const bloqueoSinCuenta = await directo(p, 'auth.lock');
        comprobar(bloqueoSinCuenta.result?.sesion?.estado === 'bloqueada',
            `Sin cuenta: auth.lock bloquea también sin cuenta (${bloqueoSinCuenta.result?.sesion?.estado ?? bloqueoSinCuenta.error?.message})`);
        await p.waitForSelector('[data-testid=puerta][data-estado=bloqueada]');
        await sim(p, () => window.puenteSimulado.cambiarEstadoDeRed('enLinea'));
        await p.waitForFunction(() => window.puenteSimulado.outbox().length === 0);
        comprobar(await hay(p, 'puerta-desbloquear'), 'Sin cuenta: con la app bloqueada, lo pendiente salió al volver la red y la puerta sigue');
        await p.click('[data-testid=puerta-desbloquear]');
        await p.waitForSelector('[data-testid=puerta]', { state: 'detached' });
        comprobar(p.errores.length === 0, `Sin cuenta: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // S11. Sin la pieza A (?desbloqueo=ninguno, el valor por defecto, explícito acá) y con cuenta: «noDisponible» sin
        // motivo, sin oferta, sin «Bloquear» ni aviso, y auth.enableUnlock contesta -32002 (la oferta de antes no existe).
        p = await abrirSesion('?reiniciar=1&definicion=1&sesion=oidc-activa&estado=enLinea&desbloqueo=ninguno');
        await p.waitForSelector('[data-testid=sesion-usuario]');
        const sesionNinguno = await sim(p, () => window.puenteSimulado.sesion());
        comprobar(sesionNinguno.desbloqueoLocal === 'noDisponible' && !sesionNinguno.motivo,
            `Sin la pieza A: activa con «noDisponible» y sin motivo (${sesionNinguno.desbloqueoLocal}, ${sesionNinguno.motivo ?? 'sin motivo'})`);
        comprobar(!(await hay(p, 'sesion-ofrecer-desbloqueo')) && !(await hay(p, 'sesion-bloquear')) && !(await hay(p, 'sesion-desbloqueo-no-disponible')),
            'Sin la pieza A: ni oferta de la seguridad del teléfono, ni «Bloquear», ni aviso');
        const activarNinguno = await directo(p, 'auth.enableUnlock');
        comprobar(activarNinguno.error?.code === -32002, `Sin la pieza A: auth.enableUnlock directo contesta -32002 (${activarNinguno.error?.code} ${activarNinguno.error?.message})`);
        comprobar(p.errores.length === 0, `Sin la pieza A: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();
    } catch (e) {
        fallas.push('excepción (sesión): ' + e.message);
        console.log('FALLA excepción (sesión): ' + e.stack);
        if (p) {
            console.log('texto visible: ' + (await p.locator('body').innerText().catch(() => '?')).replace(/\s+/g, ' ').slice(0, 1500));
            await p.screenshot({ path: path.join(SALIDA, 'diagnostico-falla-sesion.png'), fullPage: true }).catch(() => {});
        }
    } finally {
        await navegadorSesion.close();
        servidorSesion.close();
    }
}

// --- Puente 2.2: la cámara («camera.capture» 1.0.0) en el campo «Foto (opcional)» del formulario ---------------
// Con ?camara=1 el catálogo la trae (CampoDeFotos): agregar, revisar en la vista previa y aceptar, quitar
// (camera.discard), repetir, el tope de 3, registrar con «fotos» en el sobre de formulario.enviar; salir sin registrar
// deja las fotos en el borrador; y la captura interrumpida por el sistema (camera.pending) al recargar. ?camaraFalla=cancelar: ni miniatura ni
// aviso. ?camaraFalla=negar (y negarSiempre, sincamara): el mensaje del cascarón en la banda del campo y el formulario
// se registra igual. «fotos» viaja dentro del envío (envio.fotos). Sin
// ?camara, el texto de la versión próxima (caso 3). Abre su propio navegador y servidor.
{
    const navegadorCamara = await chromium.launch({ args: ['--no-sandbox'] });
    const servidorCamara = await servir(process.env.V1, 5113);
    const BASE = 'http://127.0.0.1:5113';
    let p = null;
    const abrirCamara = async consulta => {
        const contexto = await navegadorCamara.newContext({ viewport: { width: 412, height: 915 }, deviceScaleFactor: 1, locale: 'es-AR' });
        const pagina = await contexto.newPage();
        pagina.errores = [];
        pagina.csp = [];
        pagina.on('pageerror', e => pagina.errores.push('pageerror: ' + e.message));
        pagina.on('console', m => {
            if (m.type() === 'error') pagina.errores.push('console: ' + m.text());
            if (m.text().includes('Content Security Policy')) pagina.csp.push(m.text());
        });
        await pagina.addInitScript(() => document.addEventListener('securitypolicyviolation',
            e => console.error('Content Security Policy violada: ' + e.violatedDirective + ' ' + e.blockedURI)));
        await pagina.goto(`${BASE}/${consulta}`, { waitUntil: 'load' });
        await pagina.waitForSelector('[data-testid=linea-de-estado], [data-testid=estado-puente]', { timeout: 60000 });
        return pagina;
    };
    // Hasta el último paso del formulario, con el campo de la foto a la vista.
    const alUltimoPaso = async pagina => {
        await pagina.click('a[href=formulario]');
        await pagina.waitForSelector('[data-testid=paso-1]');
        await completarPaso1(pagina, 'Ana Pérez');
        await completarPaso2(pagina);
        await pagina.waitForSelector('[data-testid=capacidad-camara]');
    };
    const sobres = (pagina, metodo) => pagina.evaluate(m => window.puenteSimulado.llamadas.filter(s => s.method === m), metodo);
    // CampoDeFotos: «Agregar foto» abre la vista previa; «Aceptar» la suma a la tira.
    const sacarYAceptar = async pagina => {
        const antes = await pagina.locator('[data-testid=foto-miniatura]').count();
        await pagina.click('[data-testid=foto-agregar]');
        await pagina.waitForSelector('[data-testid=foto-vista-previa]');
        await pagina.click('[data-testid=foto-aceptar]');
        await pagina.waitForFunction(n => document.querySelectorAll('[data-testid=foto-miniatura]').length === n + 1, antes);
    };
    const borradores = pagina => pagina.evaluate(() => window.puenteSimulado.llamadas
        .map((s, i) => ({ i, s })).filter(x => x.s.method === 'documents.put' && x.s.params?.coleccion === 'encuestas-en-curso'));
    const recargar = async pagina => {
        await pagina.goto(`${BASE}/`, { waitUntil: 'load' });
        await pagina.waitForSelector('[data-testid=linea-de-estado], [data-testid=estado-puente]', { timeout: 60000 });
    };
    try {
        // Agregar, quitar, agregar de nuevo y registrar.
        p = await abrirCamara('?reiniciar=1&camara=1');
        await alUltimoPaso(p);
        comprobar(await hay(p, 'foto-agregar'), 'Cámara: con camera.capture, el campo ofrece «Agregar foto»');
        comprobar(!(await hay(p, 'foto-miniatura')) && !(await hay(p, 'foto-error')), 'Cámara: arranca sin miniaturas ni aviso');
        const alto = (await p.locator('[data-testid=foto-agregar]').boundingBox())?.height ?? 0;
        comprobar(alto >= 48, `Cámara: «Agregar foto» con toque de 48 px como mínimo (${alto})`);
        await p.click('[data-testid=foto-agregar]');
        await p.waitForSelector('[data-testid=foto-vista-previa]');
        comprobar(!(await hay(p, 'foto-miniatura')) && ((await p.locator('[data-testid=foto-revision]').getAttribute('src')) || '').startsWith('data:image/jpeg'),
            'Cámara: la foto nueva va primero a la vista previa (con su miniatura), no a la tira');
        comprobar(await hay(p, 'foto-aceptar') && await hay(p, 'foto-repetir') && !(await hay(p, 'foto-agregar')),
            'Cámara: la vista previa ofrece «Aceptar» y «Repetir», y mientras tanto no «Agregar foto»');
        await p.click('[data-testid=foto-aceptar]');
        await p.waitForSelector('[data-testid=foto-miniatura]');
        const primera = (await sim(p, () => window.puenteSimulado.fotos())).sacadas;
        const captura = (await sobres(p, 'camera.capture'))[0];
        comprobar(captura?.params?.maxLado === 1600 && captura?.params?.calidad === 80,
            `Cámara: camera.capture con maxLado 1600 y calidad 80 (${JSON.stringify(captura?.params)})`);
        const miniatura = p.locator('[data-testid=foto-miniatura]').first();
        comprobar(((await miniatura.getAttribute('src')) || '').startsWith('data:image/jpeg'), 'Cámara: la miniatura es el data URL JPEG que devolvió el puente');
        comprobar(await miniatura.evaluate(img => img.complete && img.naturalWidth > 0), 'Cámara: la miniatura se dibuja (la CSP deja pasar img-src data:)');
        await p.click('[data-testid=foto-quitar]');
        await p.waitForSelector('[data-testid=foto-miniatura]', { state: 'detached' });
        const descartes = (await sobres(p, 'camera.discard')).map(s => s.params?.id);
        comprobar(primera.length === 1 && descartes.length === 1 && descartes[0] === primera[0],
            `Cámara: «Quitar» llama a camera.discard con el id de la foto (${descartes.join(', ')} / ${primera.join(', ')})`);
        await sacarYAceptar(p);
        const segunda = (await sim(p, () => window.puenteSimulado.fotos())).sacadas;
        comprobar(segunda.length === 1 && (await p.locator('[data-testid=foto-miniatura]').count()) === 1, `Cámara: agregada de nuevo, 1 miniatura (${segunda.join(', ')})`);
        await capturar(p, '13-camara-foto', 'Último paso del formulario con camera.capture (?camara=1): una foto agregada, con su miniatura y «Quitar».',
            'Comprobado: «Agregar foto» llama a camera.capture {maxLado 1600, calidad 80}; «Quitar» llama a camera.discard con el id; la miniatura es un data URL JPEG.');
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const envio = (await sobres(p, 'encuestas.enqueueRespuesta')).pop();
        const fotosDelEnvio = envio?.params?.envio?.fotos;
        comprobar(Array.isArray(fotosDelEnvio) && fotosDelEnvio.length === 1 && fotosDelEnvio[0] === segunda[0] && envio.params.fotos === undefined,
            `Cámara: el sobre de formulario.enviar lleva «envio.fotos» con 1 id y nada al lado de «envio» (${JSON.stringify(fotosDelEnvio)})`);
        // 02 §2.9: anular la guardada (sin tocarla) y verla anulada en outbox.items.
        const claveAnulada = envio?.params?.envio?.claveIdempotencia;
        // window.puente.llamar recibe los parámetros como texto JSON y devuelve el sobre de respuesta como texto JSON.
        const vistaAnulada = await p.evaluate(async clave => {
            await window.puente.llamar('2.7.0', 'outbox.anular', JSON.stringify({ claveDeEnvio: clave, motivo: { codigo: 'error_de_carga' } }));
            const sobre = JSON.parse(await window.puente.llamar('2.7.0', 'outbox.items', JSON.stringify({ claves: [clave] })));
            return sobre.result?.envios ?? [];
        }, claveAnulada);
        comprobar(vistaAnulada.length === 1 && vistaAnulada[0].anulada?.codigo === 'error_de_carga',
            `Anulación: outbox.items muestra la guardada como anulada (${JSON.stringify(vistaAnulada)})`);
        const despues = await sim(p, () => window.puenteSimulado.fotos());
        comprobar(despues.sacadas.length === 0 && despues.enviadas.includes(segunda[0]) && (await sobres(p, 'camera.discard')).length === 1,
            `Cámara: la foto registrada no se descarta (sacadas ${despues.sacadas.length}, enviadas ${despues.enviadas.join(', ')})`);
        comprobar(p.csp.length === 0 && p.errores.length === 0, `Cámara: sin errores de consola ni CSP (${p.csp.concat(p.errores).join(' | ')})`);
        await p.context().close();

        // Salir sin registrar: la foto queda en el borrador (no se descarta) y vuelve con el formulario.
        p = await abrirCamara('?reiniciar=1&camara=1');
        await alUltimoPaso(p);
        await sacarYAceptar(p);
        const sacada = (await sim(p, () => window.puenteSimulado.fotos())).sacadas;
        const enBorrador = (await borradores(p)).pop()?.s.params?.json?.fotos?.map(f => f.id) || [];
        comprobar(enBorrador.length === 1 && enBorrador[0] === sacada[0], `Cámara: «Aceptar» guarda el borrador con la lista de fotos (${enBorrador.join(', ')})`);
        await p.click('.fc-nav__enlace[href=""]');
        await p.click('a[href=formulario]');
        await p.waitForSelector('[data-testid=foto-miniatura]');
        comprobar((await sobres(p, 'camera.discard')).length === 0 && (await p.locator('[data-testid=foto-miniatura]').count()) === 1,
            'Cámara: salir sin registrar no descarta la foto; al volver, el formulario la trae del borrador');
        await p.context().close();

        // Repetir: la foto en revisión se descarta y la cámara se abre de nuevo; «Aceptar» suma la nueva.
        p = await abrirCamara('?reiniciar=1&camara=1');
        await alUltimoPaso(p);
        await p.click('[data-testid=foto-agregar]');
        await p.waitForSelector('[data-testid=foto-vista-previa]');
        const enRevision = (await sim(p, () => window.puenteSimulado.fotos())).sacadas[0];
        await p.click('[data-testid=foto-repetir]');
        await p.waitForFunction(() => window.puenteSimulado.llamadas.filter(s => s.method === 'camera.capture').length === 2);
        await p.waitForSelector('[data-testid=foto-aceptar]:not([disabled])');
        const trasRepetir = await sim(p, () => window.puenteSimulado.fotos());
        comprobar(trasRepetir.descartadas.includes(enRevision) && trasRepetir.sacadas.length === 1 && trasRepetir.sacadas[0] !== enRevision,
            `Cámara: «Repetir» descarta la foto en revisión y vuelve a abrir la cámara (descartadas ${trasRepetir.descartadas.join(', ')})`);
        await p.click('[data-testid=foto-aceptar]');
        await p.waitForSelector('[data-testid=foto-miniatura]');
        comprobar((await p.locator('[data-testid=foto-miniatura]').count()) === 1, 'Cámara: tras «Repetir» y «Aceptar», una sola foto en la tira');
        await capturar(p, '15-camara-repetir', 'CampoDeFotos: la foto repetida y aceptada, con la tira de miniaturas.',
            'Comprobado: «Repetir» llama a camera.discard con la foto en revisión y a camera.capture otra vez.');

        // Tope: 3 fotos y «Agregar foto» deshabilitado con el motivo; quitar una lo vuelve a habilitar.
        await sacarYAceptar(p);
        await sacarYAceptar(p);
        comprobar(!(await hay(p, 'foto-agregar')) && (await texto(p, 'foto-tope')).includes('3 fotos'),
            `Cámara: con 3 fotos (el tope) no hay «Agregar foto» y se dice el porqué («${(await texto(p, 'foto-tope')).trim()}»)`);
        await capturar(p, '16-camara-tope', 'CampoDeFotos con el tope lleno (3): «Agregar foto» deshabilitado y el motivo.',
            'Comprobado: la tira tiene 3 miniaturas y el motivo del tope.');
        await p.locator('[data-testid=foto-quitar]').nth(1).click();
        await p.waitForSelector('[data-testid=foto-agregar]');
        const trasQuitar = (await borradores(p)).pop()?.s.params?.json?.fotos || [];
        comprobar((await p.locator('[data-testid=foto-miniatura]').count()) === 2 && trasQuitar.length === 2,
            `Cámara: quitar una deja 2 en la tira y en el borrador (${trasQuitar.length})`);
        comprobar(p.errores.length === 0, `Cámara (repetir y tope): sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // El sistema cierra la app con la cámara abierta (puente 2.4, camera.pending). Con la foto guardada por la
        // cámara: al recargar, el formulario vuelve con las 2 fotos del borrador y la tercera en revisión.
        // La tercera vuelta arranca bloqueada (como en el teléfono con PIN): mientras está bloqueada, documents.get
        // contesta AccionBloqueada y la vuelta al formulario tiene que esperar al desbloqueo, no perderse.
        for (const [falla, llega, conBloqueo] of [['muere', true, false], ['muerePerdida', false, false], ['muere', true, true]]) {
            p = await abrirCamara('?reiniciar=1&camara=1');
            await alUltimoPaso(p);
            await sacarYAceptar(p);
            await sacarYAceptar(p);
            await p.evaluate(f => window.puenteSimulado.fallaDeCamara(f), falla);
            await p.click('[data-testid=foto-agregar]');
            await p.waitForFunction(() => window.puenteSimulado.capturaPendiente() !== null);
            const llamadas = await p.evaluate(() => window.puenteSimulado.llamadas.map(s => s.method));
            const ultimoBorrador = (await borradores(p)).pop();
            comprobar(ultimoBorrador && ultimoBorrador.i < llamadas.lastIndexOf('camera.capture') && ultimoBorrador.s.params.json.fotos.length === 2,
                `Cámara ${falla}: el borrador con las 2 fotos se guarda ANTES de camera.capture`);
            await sim(p, () => window.puenteSimulado.fallaDeCamara(''));
            if (conBloqueo) {
                await p.goto(`${BASE}/?sesion=dispositivo-bloqueada`, { waitUntil: 'load' });
                await p.waitForSelector('[data-testid=puerta-desbloquear]', { timeout: 60000 });
                comprobar(!(await hay(p, 'foto-vista-previa')), 'Cámara muere con bloqueo: al recargar bloqueada, la puerta de desbloqueo tapa el contenido');
                await p.click('[data-testid=puerta-desbloquear]');
            } else await recargar(p);
            if (llega) {
                await p.waitForSelector('[data-testid=foto-recuperada]');
                comprobar(new URL(p.url()).pathname.endsWith('/formulario'),
                    `Cámara ${falla}${conBloqueo ? ' con bloqueo' : ''}: al recargar en Inicio, aterriza sola en el formulario, no en Inicio (${p.url()})`);
                comprobar((await p.locator('[data-testid=foto-miniatura]').count()) === 2 && await hay(p, 'foto-vista-previa'),
                    'Cámara muere: al volver, el formulario está solo en pantalla, con las 2 fotos del borrador y la recuperada en revisión');
                await capturar(p, '17-camara-recuperada', 'CampoDeFotos después de que el sistema cerró la app con la cámara abierta: la foto recuperada (camera.pending).',
                    'Comprobado: el borrador volvió con 2 fotos y la tercera en revisión, con el aviso.');
                await p.click('[data-testid=foto-aceptar]');
                await p.waitForFunction(() => document.querySelectorAll('[data-testid=foto-miniatura]').length === 3);
                comprobar((await sobres(p, 'camera.pending')).length >= 1 && await sim(p, () => window.puenteSimulado.capturaPendiente()) === null,
                    'Cámara muere: camera.pending entregó la foto y la consumió; «Aceptar» deja 3 en la tira (N+1)');
                await p.click('[data-testid=boton-siguiente]');
                await p.waitForSelector('[data-testid=resumen]');
                const envioRecuperado = (await sobres(p, 'encuestas.enqueueRespuesta')).pop();
                comprobar(envioRecuperado?.params?.envio?.fotos?.length === 3, `Cámara muere: se registra con las 3 fotos (${JSON.stringify(envioRecuperado?.params?.envio?.fotos)})`);
            } else {
                await p.waitForSelector('[data-testid=foto-error]');
                comprobar((await texto(p, 'foto-error')).includes('La foto no llegó') && (await p.locator('[data-testid=foto-miniatura]').count()) === 2
                    && !(await hay(p, 'foto-vista-previa')),
                    'Cámara muerePerdida: al volver, las 2 fotos del borrador y el aviso «La foto no llegó»');
            }
            comprobar(p.errores.length === 0, `Cámara ${falla}: sin errores de consola (${p.errores.join(' | ')})`);
            await p.context().close();
        }

        // La persona cancela: ni miniatura ni aviso.
        p = await abrirCamara('?reiniciar=1&camara=1&camaraFalla=cancelar');
        await alUltimoPaso(p);
        await p.click('[data-testid=foto-agregar]');
        await p.waitForFunction(() => window.puenteSimulado.llamadas.some(s => s.method === 'camera.capture'));
        await p.waitForSelector('[data-testid=foto-agregar]:not([disabled])');
        comprobar(!(await hay(p, 'foto-miniatura')) && !(await hay(p, 'foto-error')), 'Cámara cancelada: no aparece miniatura ni aviso');
        comprobar(p.errores.length === 0, `Cámara cancelada: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // Permiso negado: el mensaje del cascarón en la banda del campo, y el formulario se registra igual.
        p = await abrirCamara('?reiniciar=1&camara=1&camaraFalla=negar');
        await alUltimoPaso(p);
        await p.click('[data-testid=foto-agregar]');
        await p.waitForSelector('[data-testid=foto-error]');
        // Vale con los dos textos del cascarón para el permiso negado (esta vez o para siempre).
        const aviso = (await texto(p, 'foto-error-mensaje')).trim();
        comprobar(aviso.startsWith('Sin permiso') || aviso.startsWith('La app no tiene permiso'),
            `Cámara negada: la banda del campo dice el mensaje del cascarón («${aviso}»)`);
        comprobar(!(await hay(p, 'foto-miniatura')) && !(await hay(p, 'aviso')), 'Cámara negada: sin miniatura y sin la banda de error de la página');
        await capturar(p, '14-camara-negada', 'Último paso con camera.capture y el permiso negado (?camaraFalla=negar): banda informativa con el mensaje del cascarón.',
            'Comprobado: camera.capture contesta -32003 y la página muestra el mensaje en el campo, sin cortar el formulario.');
        await p.click('[data-testid=boton-siguiente]');
        await p.waitForSelector('[data-testid=resumen]');
        const envioNegada = (await sobres(p, 'encuestas.enqueueRespuesta')).pop();
        comprobar(envioNegada && envioNegada.params?.envio?.fotos === undefined && envioNegada.params?.fotos === undefined,
            'Cámara negada: se registra igual, sin «fotos» en el sobre');
        comprobar(p.errores.length === 0, `Cámara negada: sin errores de consola (${p.errores.join(' | ')})`);
        await p.context().close();

        // Negada para siempre y teléfono sin cámara: el mensaje del cascarón en la banda del campo.
        for (const [falla, comienzo] of [['negarSiempre', ['Sin permiso', 'La app no tiene permiso']], ['sincamara', ['Este teléfono no tiene una cámara']]]) {
            p = await abrirCamara(`?reiniciar=1&camara=1&camaraFalla=${falla}`);
            await alUltimoPaso(p);
            await p.click('[data-testid=foto-agregar]');
            await p.waitForSelector('[data-testid=foto-error]');
            const mensaje = (await texto(p, 'foto-error-mensaje')).trim();
            comprobar(comienzo.some(c => mensaje.startsWith(c)) && !(await hay(p, 'foto-miniatura')),
                `Cámara ${falla}: la banda del campo dice el mensaje del cascarón («${mensaje}»)`);
            comprobar(p.errores.length === 0, `Cámara ${falla}: sin errores de consola (${p.errores.join(' | ')})`);
            await p.context().close();
        }
    } catch (e) {
        fallas.push('excepción (cámara): ' + e.message);
        console.log('FALLA excepción (cámara): ' + e.stack);
        if (p) {
            console.log('texto visible: ' + (await p.locator('body').innerText().catch(() => '?')).replace(/\s+/g, ' ').slice(0, 1500));
            await p.screenshot({ path: path.join(SALIDA, 'diagnostico-falla-camara.png'), fullPage: true }).catch(() => {});
        }
    } finally {
        await navegadorCamara.close();
        servidorCamara.close();
    }
}

console.log(`\n${comprobadas.length} comprobaciones OK, ${fallas.length} fallas`);
for (const f of fallas) console.log('  FALLA ' + f);
process.exit(fallas.length === 0 ? 0 : 1);
