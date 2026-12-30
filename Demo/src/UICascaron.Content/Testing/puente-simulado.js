// PUENTE SIMULADO — sólo para probar el contenido en un navegador común, sin el cascarón.
//
// En la app, _framework/hybridwebview.js lo sirve el HybridWebView del cascarón y define
// window.HybridWebView.InvokeDotNet. En la prueba en navegador, el servidor de prueba sirve ESTE archivo en
// esa misma ruta: el contenido no se entera de la diferencia. Responde los métodos de la tabla del puente
// (Core/Contracts/Puente/TablaDeMetodos.cs) con datos en memoria del navegador.
//
// No es el cascarón: no firma, no tiene SQLite ni outbox real, no envía nada. Sirve para ver que el contenido
// arma bien los sobres, dibuja las definiciones y reacciona a capacidades faltantes.
//
// Se configura con la dirección de la página (se recuerda en sessionStorage):
//   ?definicion=1|2        versión vigente de poc-formulario (archivo definiciones/poc-formulario/vN.json)
//   ?puente=2.8.0          versión del puente que informa el handshake (por defecto 2.9.0). Como un cascarón
//                          anterior: con 2.2.0 o menos, diagnostics.open contesta Método inexistente; con 2.3.0 o
//                          menos, también diagnostics.lastExit, diagnostics.reportFault y camera.pending; con 2.4.0
//                          o menos, también config.get, config.set, outbox.items, sync.run, sync.status y
//                          sync.setAutomatic
//   ?acceso=cerrada        puente 2.5: el administrador cerró la configuración (sólo las claves libres se cambian)
//   ?cierre=bajoMemoria    puente 2.4: el cierre inesperado anterior que devuelve diagnostics.lastExit, UNA vez
//                          (bajoMemoria, fallaNativa, anr, fallaAdministrada u otro; sin el parámetro, ninguno)
//   ?catalogo=a,b          ids del catálogo (por defecto device.info,network.status,auth.session; «ninguno» = vacío)
//   ?camara=1              suma «camera.capture» 1.0.0 al catálogo (puente 2.2). Por defecto no está: el formulario
//                          muestra el texto de «versión próxima», como antes.
//   ?camaraFalla=cancelar  cómo contesta camera.capture (sin el parámetro, saca una foto simulada), con los textos
//                          del cascarón:
//                            cancelar      la persona cerró la cámara: {foto: null}, sin error
//                            negar         permiso negado esta vez: PermisoDenegado (-32003)
//                            negarSiempre  permiso negado para siempre: PermisoDenegado (-32003), que manda a Ajustes
//                            sincamara     el teléfono no tiene cámara: CapacidadNoDisponible (-32002)
//                            bloqueada     la app está bloqueada: AccionBloqueada (-32005)
//                            muere         el sistema cierra la app con la cámara abierta y la cámara llega a guardar
//                                          la foto: camera.capture no contesta nunca y queda una captura pendiente
//                                          (en localStorage); después de recargar, camera.pending la entrega
//                            muerePerdida  lo mismo, pero la foto no llega: camera.pending contesta {perdida: true}
//                          maxLado (256 a 4096, por defecto 1600) y calidad (30 a 95, por defecto 80): fuera de rango,
//                          ParametrosInvalidos (-32602). La foto simulada es una miniatura que se dibuja en un canvas
//                          (data URL JPEG); la «foto completa» no existe: sólo se anotan sus medidas.
//                          camera.discard {id} la descarta. formulario.enviar (encuestas.enqueueRespuesta) acepta
//                          «envio.fotos: [id…]» y rechaza con -32602 un id que no esté sacado y un «fotos» al lado de
//                          «envio» (sería un parámetro nuevo: cambio mayor del puente).
//   ?red=0|1               conectividad que informa network.status
//   ?rechazadas=N          cuántos envíos rechazados informa el outbox (por defecto 0): para ver «Rechazadas: N»
//   ?estado=enLinea        estado combinado de red (folio 038): sinRed, redSinServidor, enLinea, enLineaMedida
//   ?sesion=dispositivo    modo y estado de la sesión («auth.session» 2.1.0):
//                            dispositivo         sin cuenta: abierta (con ?desbloqueo=sistema, «activado»)
//                            dispositivo-bloqueada  sin cuenta y bloqueada (arranque en frío con el desbloqueo del sistema)
//                            api-<estado>        ingreso con usuario y clave (modoDeIngreso «formulario»):
//                                                api-sinCuenta, api-activa, api-bloqueada, api-vencida, api-revocada
//                            oidc-<estado>       ingreso en el navegador del sistema (modoDeIngreso «navegador»):
//                                                oidc-sinCuenta, oidc-activa, oidc-bloqueada…
//                          El modo de ingreso sale del modo: ?ingreso= ya no existe y, si llega, se ignora.
//   ?desbloqueo=ninguno    la pieza A del cascarón (desbloqueo con la seguridad del teléfono), como FcDesbloqueo:
//                            ninguno (por defecto)  desbloqueoLocal «noDisponible» en todos los modos, sin motivo;
//                                                   auth.enableUnlock y auth.lock contestan CapacidadNoDisponible (-32002)
//                            sistema                el cascarón ya lo activó en el primer arranque: «activado» en todos
//                                                   los modos y estados, sin oferta; auth.lock y auth.unlock valen también
//                                                   sin cuenta. Un ?sesion=…-bloqueada implica sistema.
//                          Mientras la sesión está bloqueada (con cuenta o sin ella), todo método que no sea auth.*,
//                          bridge.handshake, bridge.ready, device.info, network.status, outbox.status o actions.policy
//                          contesta AccionBloqueada (-32005).
//                          Sin cuenta, lo pendiente sigue saliendo con la app bloqueada (la reconexión vacía el outbox).
//   ?sesionFalla=cancelar  auth.signIn y auth.unlock contestan AutenticacionCancelada (-32006)
//   ?sinpuente=1           no define window.HybridWebView (el contenido abierto fuera del cascarón)
//   ?reiniciar=1           borra los datos guardados
//   ?plan=vencido|no       T1-6: el plan del día bajado hace una hora (vencido) o sin bajar
// Y expone window.puenteSimulado para que la prueba mire y provoque cosas (eventos, outbox, llamadas).
//
// auth.signInWithPassword (sólo en modo api) acepta UN par de demostración, propio de este simulador y que no es
// una credencial real: usuario «encuestador», clave «demo-encuestador». Otro par contesta AutenticacionFallida
// (-32007); después de 5 intentos fallidos seguidos, también -32007 con el motivo «demasiados intentos». En modo
// oidc o dispositivo contesta CapacidadNoDisponible (-32002), y auth.signIn (el navegador) sólo vale en oidc.
// auth.signIn, auth.signInWithPassword y auth.signOut piden cuenta; el bloqueo y el desbloqueo, no.
(function () {
    'use strict';

    const CLAVE_CONFIG = 'puente-simulado.config';
    const CLAVE_DATOS = 'puente-simulado.datos';

    // --- Configuración -----------------------------------------------------------------------------------
    const consulta = new URLSearchParams(location.search);
    const config = Object.assign(
        { definicion: '1', puente: '2.9.0', acceso: 'abierta', cierre: '', catalogo: 'device.info,network.status,auth.session,config.managed', red: '1', estado: '', sinpuente: '0', sesion: 'dispositivo', sesionFalla: '', desbloqueo: 'ninguno', camara: '0', camaraFalla: '', rechazadas: '0' },
        JSON.parse(sessionStorage.getItem(CLAVE_CONFIG) || '{}'));
    for (const clave of Object.keys(config)) {
        if (consulta.has(clave)) config[clave] = consulta.get(clave);
    }
    sessionStorage.setItem(CLAVE_CONFIG, JSON.stringify(config));
    if (consulta.has('reiniciar')) localStorage.removeItem(CLAVE_DATOS);

    // --- Datos (documentos y outbox), en localStorage para sobrevivir a una recarga -----------------------
    const datos = JSON.parse(localStorage.getItem(CLAVE_DATOS) || '{"documentos":{},"outbox":[]}');
    datos.referencias = datos.referencias || {};   // T1-6: conjuntos de referencia bajados
    if (consulta.get('plan') === 'vencido') datos.referencias.plan = { id: 'plan', version: 1, bajadoEl: new Date(Date.now() - 3600000).toISOString(), datos: { simulado: true } };
    if (consulta.get('plan') === 'no') delete datos.referencias.plan;
    const guardar = () => localStorage.setItem(CLAVE_DATOS, JSON.stringify(datos));
    const llamadas = [];       // cada sobre recibido, para que la prueba lo mire
    let listo = null;          // la versión que avisó bridge.ready

    // Versión de cada entrada como en Core/Contracts/Puente/CatalogoDeCapacidades.cs («auth.session» 2.1.0: el
    // desbloqueo del sistema, también sin cuenta; «camera.capture» 1.0.0, puente 2.2).
    const versionDeEntrada = { 'device.info': '1.0.0', 'network.status': '1.1.0', 'auth.session': '2.1.0', 'camera.capture': '1.0.0', 'config.managed': '1.0.0' };
    const catalogo = config.catalogo === 'ninguno' ? [] : config.catalogo.split(',').filter(Boolean)
        .map(id => ({ id: id, version: versionDeEntrada[id] || '1.0.0' }));
    if (config.camara === '1' && !catalogo.some(e => e.id === 'camera.capture')) catalogo.push({ id: 'camera.capture', version: versionDeEntrada['camera.capture'] });
    const tiene = id => catalogo.some(e => e.id === id);

    // --- Métodos -----------------------------------------------------------------------------------------
    class ErrorDelPuente extends Error {
        constructor(code, message, data) { super(message); this.code = code; this.data = data; }
    }

    const coleccion = nombre => (datos.documentos[nombre] = datos.documentos[nombre] || {});

    const metodos = {
        'bridge.handshake': () => ({
            versionPuente: config.puente,
            catalogo: catalogo,
            huellaContrato: 'simulado00000000000000000000000000000000000000000000000000000000'
        }),
        'bridge.ready': p => { listo = p.version; return { aceptado: true }; },

        'documents.get': p => {
            const d = coleccion(p.coleccion)[p.id];
            return d ? { documento: d } : {};
        },
        'documents.list': p => ({ documentos: Object.values(coleccion(p.coleccion)) }),
        'documents.put': p => {
            const actual = coleccion(p.coleccion)[p.id];
            if (p.versionEsperada !== undefined && (!actual || actual.version !== p.versionEsperada)) {
                throw new ErrorDelPuente(-32004, 'El documento cambió: versión esperada ' + p.versionEsperada + '.');
            }
            const version = actual ? actual.version + 1 : 1;
            coleccion(p.coleccion)[p.id] = { coleccion: p.coleccion, id: p.id, versionDeForma: p.versionDeForma, version: version, json: p.json };
            guardar();
            return { version: version };
        },
        'documents.delete': p => {
            const habia = !!coleccion(p.coleccion)[p.id];
            delete coleccion(p.coleccion)[p.id];
            guardar();
            return { borrado: habia };
        },

        'encuestas.getDefinicion': async p => {
            if (p.encuestaId !== 'poc-formulario') throw new ErrorDelPuente(-32602, 'Encuesta desconocida: ' + p.encuestaId);
            const r = await fetch('sim/definiciones/poc-formulario/v' + config.definicion + '.json');
            return { definicion: await r.json() };
        },
        'encuestas.enqueueRespuesta': p => {
            const e = p.envio;
            if (!e || !e.claveIdempotencia || !e.encuestaId || !(e.versionDefinicion >= 1) || !e.versionContenido) {
                throw new ErrorDelPuente(-32602, 'Falta claveIdempotencia, encuestaId, versionDefinicion o versionContenido.');
            }
            // Puente 2.2: «envio.fotos» (opcional) son ids de camera.capture todavía sacados (ni descartados ni enviados).
            if (p.fotos !== undefined) throw new ErrorDelPuente(-32602, '«fotos» va dentro de «envio» (envio.fotos), no al lado.');
            const fotos = e.fotos === undefined || e.fotos === null ? [] : e.fotos;
            if (!Array.isArray(fotos) || fotos.some(id => typeof id !== 'string')) throw new ErrorDelPuente(-32602, '«envio.fotos» tiene que ser una lista de ids.');
            const desconocida = fotos.find(id => !fotosSacadas.has(id));
            const repetida = datos.outbox.some(f => f.claveIdempotencia === e.claveIdempotencia);
            if (desconocida !== undefined && !repetida) throw new ErrorDelPuente(-32602, 'Foto desconocida o ya descartada: ' + desconocida + '.');
            if (!repetida) {
                for (const id of fotos) { fotosEnviadas.set(id, e.claveIdempotencia); fotosSacadas.delete(id); }
                guardarFotos();
                datos.outbox.push(e); guardar();
            }
            emitir('outbox.changed', { pendientes: datos.outbox.length, rechazadas: rechazadas() });
            // Como el cascarón, que despierta al sincronizador al encolar: con servidor y sesión, sale enseguida.
            const envio = politica().find(x => x.accion === 'formulario.enviar');
            if (!repetida && envio && !evaluar(envio).quedaPendiente) setTimeout(vaciarOutbox, 300);
            return { claveIdempotencia: e.claveIdempotencia, encolada: !repetida };
        },
        'outbox.status': () => ({ pendientes: datos.outbox.length, rechazadas: rechazadas(), enviando: 0, otrosDuenos: 0, segundoPlano: 'avisa' }),   // K2-6: con sync.segundoPlano apagado, el trabajo de fondo avisa,
        // Puente 2.9.0, notifications.local: el simulador no tiene avisos del sistema («sin avisos»).
        'notifications.status': () => ({ permitidas: false }),
        'notifications.request': () => ({ permitidas: false }),
        // Puente 2.5, 02 §2.8: el estado de cada envío. Lo encolado es «pendiente»; lo que vació «Enviar ahora» queda
        // «enviado» 24 h (el recibo). Sin cascarón no hay «enviando», «rechazado» ni «enRevision» reales, ni
        // «adjuntos» con su «avance» de la subida reanudable (K2-12): sin receptor, nada sube por partes.
        'outbox.items': (p) => {
            exigirPuente25('outbox.items');
            const desde = Date.now() - 24 * 3600 * 1000;
            const anuladas = datos.anuladas || {};
            const conAnulacion = e => anuladas[e.clave] ? Object.assign(e, { anulada: anuladas[e.clave] }) : e;
            const envios = datos.outbox.map(f => ({ clave: f.claveIdempotencia, estado: 'pendiente', intentos: 0 }))
                .concat((datos.enviados || []).filter(f => f.enviadoEn >= desde)
                    .map(f => ({ clave: f.clave, estado: 'enviado', intentos: 1, enviadoEn: f.enviadoEn })))
                .map(conAnulacion);
            const claves = p && Array.isArray(p.claves) ? p.claves : null;
            return { envios: claves ? envios.filter(e => claves.includes(e.clave)) : envios };
        },

        // Puente 2.7.0, 02 §2.9: anular un envío guardado y leer su carga para la nueva. El parámetro es «claveDeEnvio».
        'outbox.anular': p => {
            exigirPuente25('outbox.anular');
            const clave = p && p.claveDeEnvio, m = p && p.motivo;
            if (typeof clave !== 'string' || !clave) throw new ErrorDelPuente(-32602, 'Falta claveDeEnvio.');
            if (!m || typeof m.codigo !== 'string' || !/^\S{1,64}$/.test(m.codigo)) throw new ErrorDelPuente(-32602, 'motivo.codigo: texto sin espacios, de 1 a 64.');
            const existe = datos.outbox.some(f => f.claveIdempotencia === clave) || (datos.enviados || []).some(f => f.clave === clave);
            if (!existe) throw new ErrorDelPuente(-32602, 'Envío desconocido: ' + clave + '.');
            datos.anuladas = datos.anuladas || {};
            const previa = datos.anuladas[clave];
            if (previa && (previa.codigo !== m.codigo || (previa.texto || null) !== (m.texto || null)))
                throw new ErrorDelPuente(-32602, 'Ya está anulada con otro motivo.');
            datos.anuladas[clave] = Object.assign({ codigo: m.codigo, el: Date.now(), enviada: false },
                m.texto ? { texto: m.texto } : {}, previa || {}, p.reemplazadaPor ? { reemplazadaPor: p.reemplazadaPor } : {});
            guardar();
            emitir('outbox.changed', { pendientes: datos.outbox.length, rechazadas: rechazadas() });
            return {};
        },
        'outbox.datos': p => {
            exigirPuente25('outbox.datos');
            if (!p || typeof p.claveDeEnvio !== 'string') throw new ErrorDelPuente(-32602, 'Falta claveDeEnvio.');
            return datos.outbox.find(f => f.claveIdempotencia === p.claveDeEnvio) || null;
        },

        // --- Puente 2.2: la cámara («camera.capture» 1.0.0) ----------------------------------------------------
        'camera.capture': p => {
            const maxLado = p.maxLado === undefined ? 1600 : p.maxLado;
            const calidad = p.calidad === undefined ? 80 : p.calidad;
            if (!Number.isInteger(maxLado) || maxLado < 256 || maxLado > 4096) throw new ErrorDelPuente(-32602, 'maxLado tiene que ser un entero de 256 a 4096.');
            if (!Number.isInteger(calidad) || calidad < 30 || calidad > 95) throw new ErrorDelPuente(-32602, 'calidad tiene que ser un entero de 30 a 95.');
            if (config.camaraFalla === 'cancelar') return { foto: null };
            if (config.camaraFalla === 'negar') throw new ErrorDelPuente(-32003, MENSAJE_CAMARA_NEGADA);
            if (config.camaraFalla === 'negarSiempre') throw new ErrorDelPuente(-32003, MENSAJE_CAMARA_NEGADA_SIEMPRE);
            if (config.camaraFalla === 'sincamara') throw new ErrorDelPuente(-32002, MENSAJE_SIN_CAMARA);
            if (config.camaraFalla === 'bloqueada') throw new ErrorDelPuente(-32005, MENSAJE_BLOQUEADA);
            if (config.camaraFalla === 'muere' || config.camaraFalla === 'muerePerdida') {
                // Puente 2.4: la marca de la captura queda guardada antes de abrir la cámara; la respuesta no llega nunca.
                datos.camaraPendiente = { llega: config.camaraFalla === 'muere', maxLado: maxLado, calidad: calidad };
                guardar();
                return new Promise(() => {});
            }
            return { foto: sacarFoto(maxLado, calidad) };
        },
        'camera.discard': p => {
            if (typeof p.id !== 'string' || !p.id) throw new ErrorDelPuente(-32602, 'Falta el id de la foto.');
            if (fotosSacadas.delete(p.id)) { fotosDescartadas.push(p.id); guardarFotos(); }
            return {};
        },

        // Puente 2.3: la pantalla Diagnóstico es del cascarón; acá sólo se cuenta. Un puente anterior no tiene el método.
        'diagnostics.open': () => {
            const [mayor, menor] = config.puente.split('.').map(Number);
            if (mayor === 2 && menor < 3) throw new ErrorDelPuente(-32601, 'Método inexistente: diagnostics.open');
            diagnosticosAbiertos++;
            return {};
        },

        // Puente 2.4: la captura de fallas. lastExit entrega el cierre de ?cierre= una sola vez (queda visto, también
        // después de recargar la página); reportFault anota la falla del contenido en memoria, recortada como el cascarón.
        'diagnostics.lastExit': () => {
            exigirPuente24('diagnostics.lastExit');
            cierresPedidos++;
            if (!config.cierre || sessionStorage.getItem(CLAVE_CIERRE_VISTO) === '1') return {};
            sessionStorage.setItem(CLAVE_CIERRE_VISTO, '1');
            return { cierre: { clase: config.cierre, texto: TEXTOS_DEL_CIERRE[config.cierre] || TEXTOS_DEL_CIERRE.otro, fecha: new Date(Date.now() - 60000).toISOString(), codigo: CODIGOS_DEL_CIERRE[config.cierre] } };
        },
        'diagnostics.reportFault': p => {
            exigirPuente24('diagnostics.reportFault');
            if (typeof p.mensaje !== 'string') throw new ErrorDelPuente(-32602, 'Falta el parámetro «mensaje» (string).');
            const recortar = (t, tope) => typeof t === 'string' && t.length > tope ? t.slice(0, tope - 1) + '…' : t;
            fallasDelContenido.push({ mensaje: recortar(p.mensaje, 500), detalle: recortar(p.detalle, 4000), pantalla: recortar(p.pantalla, 200) });
            return {};
        },
        // Puente 2.4: la captura que dejó ?camaraFalla=muere o muerePerdida, una sola vez (como el cascarón, que borra la marca).
        'camera.pending': () => {
            exigirPuente24('camera.pending');
            const pendiente = datos.camaraPendiente;
            if (!pendiente) return {};
            delete datos.camaraPendiente;
            guardar();
            return pendiente.llega ? { foto: sacarFoto(pendiente.maxLado, pendiente.calidad) } : { perdida: true };
        },

        // Puente 2.5 (ADR-0005): la configuración en dos capas contra el esquema de la demo, en memoria.
        'config.get': p => {
            exigirPuente25('config.get');
            const claves = Array.isArray(p && p.claves) ? p.claves : null;
            return {
                ajustes: ESQUEMA_DE_AJUSTES.filter(d => !claves || claves.includes(d.clave)).map(ajusteResuelto),
                version: { epoca: 1, numero: 1 }, acceso: ajusteResuelto(ESQUEMA_DE_AJUSTES.find(d => d.clave === 'config.acceso')).valor,
                avisos: avisosDeConfiguracion,
            };
        },
        'config.set': p => {
            exigirPuente25('config.set');
            const d = ESQUEMA_DE_AJUSTES.find(x => x.clave === (p && p.clave));
            if (!d) throw new ErrorDelPuente(-32009, 'Este ajuste no existe en esta versión de la app.');
            const admin = CAPA_DEL_ADMINISTRADOR[d.clave];
            if (d.clave === 'config.acceso') throw new ErrorDelPuente(-32008, 'El acceso a la configuración lo define el administrador.', { motivo: 'solo_administrador' });
            if (admin && admin.modo === 'fijo') throw new ErrorDelPuente(-32008, 'Lo definió el administrador.', { motivo: admin.motivo });
            if (!d.libre && config.acceso === 'cerrada') throw new ErrorDelPuente(-32008, 'La configuración está cerrada.', { motivo: 'configuracion_cerrada' });
            const valido = d.tipo === 'bool' ? typeof p.valor === 'boolean' : d.opciones.includes(p.valor);
            if (!valido) throw new ErrorDelPuente(-32010, 'Ese valor no sirve para este ajuste.');
            eleccionesDelUsuario[d.clave] = { valor: p.valor, fecha: new Date().toISOString() };
            const ajuste = ajusteResuelto(d);
            emitir('config.changed', { claves: [d.clave], version: { epoca: 1, numero: 1 } });
            return { ajuste: ajuste };
        },
        'device.info': () => ({ fabricante: 'Simulador', modelo: 'Navegador', plataforma: 'Web', versionSistema: navigator.userAgent.match(/Chrome\/[\d.]+/)?.[0] || '?' }),
        'network.status': () => Object.assign({ conectado: config.red === '1', estado: estadoDeRed() }, motivoDeRed() ? { motivo: motivoDeRed() } : {}),

        // --- Folio 038: red combinada y acciones (sección del constructor de red) ---------------------------
        // Evalúa como el cascarón (EvaluadorDeAcciones, DISENO §4.3) con el estado de red y la sesión simulados.
        'actions.policy': () => ({ acciones: politica().map(evaluar) }),
        'actions.check': p => {
            const a = politica().find(x => x.accion === p.accion);
            if (!a) throw new ErrorDelPuente(-32602, 'Acción desconocida: ' + p.accion);
            return { evaluacion: evaluar(a) };
        },
        // «Enviar ahora»: la guardia (más abajo) ya la dejó pasar; «envía» todo lo pendiente.
        'outbox.sendNow': () => ({ enviadas: vaciarOutbox(), pendientes: datos.outbox.length, rechazadas: rechazadas() }),
        // ADR-0004 (puente 2.5): sync.run sube con la misma pasada y «baja» sin conjuntos; fin en la hora del navegador.
        'sync.run': () => {
            exigirPuente25('sync.run');
            const subidas = vaciarOutbox();
            const pendientes = datos.outbox.length;
            datos.comprobante = { resultado: pendientes === 0 ? 'completa' : 'incompleta',
                motivo: pendientes === 0 ? undefined : 'quedan ' + pendientes + ' por enviar', fin: Date.now(), subidas,
                bajadas: [], pendientes, otrosDuenos: 0, enRevision: 0 };
            emitir('sync.changed', { enCurso: false, comprobante: datos.comprobante });
            return { comprobante: datos.comprobante };
        },
        'sync.status': () => {
            exigirPuente25('sync.status');
            return { ultimo: datos.comprobante, automatica: datos.automatica || 'wifiYDatos', desfaseSeg: 0 };
        },
        'sync.setAutomatic': (p) => {
            exigirPuente25('sync.setAutomatic');
            if (!['apagada', 'wifi', 'wifiYDatos'].includes(p && p.red)) throw new ErrorDelPuente(-32602, 'Red de la automática desconocida: ' + (p && p.red));
            datos.automatica = p.red;
            return { automatica: p.red };
        },

        // --- T1-6 (puente 1.4): acciones de la app y datos de referencia ------------------------------------
        // referencias.actualizar: el simulador inventa el conjunto (versión 1, bajado ahora). Con ?plan=vencido arranca
        // con el plan bajado hace una hora; con ?plan=no, sin bajar.
        'referencias.actualizar': p => {
            const c = { id: p.conjunto, version: 1, bajadoEl: new Date().toISOString(), datos: { simulado: true } };
            datos.referencias[p.conjunto] = c; guardar();
            emitirAcciones();
            return { conjunto: c };
        },
        'referencias.get': p => ({ conjunto: datos.referencias[p.conjunto] || null }),
        // Como AtencionDeAcciones: las encolables SIEMPRE van al outbox (con servidor, el «sincronizador» las manda
        // enseguida); SoloEnLinea responde aceptada. La clave es de la ejecución (la del contenido o una nueva).
        'acciones.ejecutar': p => {
            const a = politica().find(x => x.accion === p.accion);
            if (!a || !a.deLaApp) throw new ErrorDelPuente(-32602, '«' + p.accion + '» no es una acción declarada por la app.');
            if (String(p.coleccion).startsWith('_')) throw new ErrorDelPuente(-32602, 'La colección «' + p.coleccion + '» es del cascarón.');
            const e = evaluar(a);
            if (!e.permitida) throw new ErrorDelPuente(-32005, e.motivo);
            const clave = p.claveIdempotencia || crypto.randomUUID();
            const versiones = {};
            for (const v of (a.vigencias || [])) if (datos.referencias[v.conjunto]) versiones[v.conjunto] = datos.referencias[v.conjunto].version;
            const resultado = (encolada, aceptada, motivo) => ({ resultado: Object.assign(
                { accion: p.accion, claveIdempotencia: clave, encolada: encolada, aceptada: aceptada, versionesDeReferencia: versiones }, motivo ? { motivo: motivo } : {}) });
            if (a.clase === 'encolable' || a.clase === 'encolableConDatosVigentes') {
                if (datos.outbox.some(f => f.claveIdempotencia === clave)) return resultado(false, false, 'Ya había un envío con esa clave: no se encoló otra vez');
                coleccion(p.coleccion)[p.id] = { coleccion: p.coleccion, id: p.id, versionDeForma: 1, version: 1, json: p.datos };
                datos.outbox.push({ claveIdempotencia: clave, accion: p.accion, versionesDeReferencia: versiones });
                guardar();
                emitir('outbox.changed', { pendientes: datos.outbox.length, rechazadas: rechazadas() });
                if (!e.quedaPendiente) setTimeout(vaciarOutbox, 300);   // con servidor y sesión, sale enseguida
                emitirAcciones();
                return resultado(true, false);
            }
            coleccion(p.coleccion)[p.id] = { coleccion: p.coleccion, id: p.id, versionDeForma: 1, version: 1, json: p.datos };
            guardar();
            return resultado(false, true);
        },

        // --- Folio 038: sesión (sección del constructor de autenticación) -----------------------------------
        // Simulación mínima del arquitecto: modo dispositivo, activa. Nunca devuelve tokens (P3).
        // Como Shell/Auth/SesionDelUsuario: el navegador del sistema y el diálogo del sistema no existen acá; el ingreso
        // y el desbloqueo salen bien al instante, salvo que la prueba pida cancelarlos (?sesionFalla=cancelar).
        // Nunca devuelve tokens (P3): sólo SesionInformada.
        'auth.status': () => ({ sesion: sesionSimulada() }),
        'auth.signIn': () => {
            exigirCuenta();
            if (sesionSimulada().modo !== 'oidc') throw new ErrorDelPuente(-32002, 'Esta app ingresa con usuario y clave, no con el navegador.');
            if (config.sesionFalla === 'cancelar') throw new ErrorDelPuente(-32006, 'Cerraste el navegador sin terminar el ingreso.');
            return { sesion: cambiarSesion({ estado: 'activa', usuario: 'encuestador', motivo: undefined }) };
        },
        // Ingreso con usuario y clave (modo api): el par de demostración de la cabecera. La clave no se guarda ni se registra.
        'auth.signInWithPassword': p => {
            const modo = sesionSimulada().modo;
            if (modo === 'oidc') throw new ErrorDelPuente(-32002, 'Esta app ingresa con tu cuenta en el navegador, no con usuario y clave.');
            if (modo !== 'api') throw new ErrorDelPuente(-32002, 'Esta app no usa cuenta: no hace falta ingresar.');
            if (intentosFallidos >= MAXIMO_DE_INTENTOS) throw new ErrorDelPuente(-32007, 'Hiciste demasiados intentos. Esperá unos minutos y probá de nuevo.');
            if (!p || !p.usuario || !p.clave) throw new ErrorDelPuente(-32007, 'Escribí tu usuario y tu clave.');
            if (p.usuario !== PAR_DE_DEMOSTRACION.usuario || p.clave !== PAR_DE_DEMOSTRACION.clave) {
                intentosFallidos++;
                throw new ErrorDelPuente(-32007, 'El usuario o la clave no son correctos. Revisalos y probá de nuevo.');
            }
            intentosFallidos = 0;
            // El desbloqueo no cambia al ingresar: con ?desbloqueo=sistema ya está «activado», sin oferta.
            return { sesion: cambiarSesion({ estado: 'activa', usuario: p.usuario, motivo: undefined }) };
        },
        // Puente 2.8.0, primera entrada: canjea un código de alta y elige la clave nueva (modo api). Vale el código de
        // demostración CODIGO_DE_DEMOSTRACION, de un solo uso como el del receptor; la clave nueva, de 15 o más
        // caracteres (el mínimo por defecto del receptor). Los textos son los del cascarón. No se guarda ni se registra.
        // Primera entrada (puente 2.8.0): el simulador no recibe enlaces de alta; no hay código que tomar.
        'auth.takeSignupCode': () => ({ codigo: null }),
        'auth.signInWithCode': p => {
            const modo = sesionSimulada().modo;
            if (modo !== 'api') throw new ErrorDelPuente(-32002, 'Esta app no tiene alta con código.');
            if (intentosFallidos >= MAXIMO_DE_INTENTOS) throw new ErrorDelPuente(-32007, 'Demasiados intentos: probá en 30 segundos.');
            const codigo = String((p && p.codigo) || '').toUpperCase().replace(/[\s-]/g, '').replace(/O/g, '0').replace(/[IL]/g, '1');
            if (!p || !p.clave) throw new ErrorDelPuente(-32007, 'Escribí la clave nueva.');
            if (codigoUsado || codigo !== CODIGO_DE_DEMOSTRACION.replace(/-/g, '')) {
                intentosFallidos++;
                throw new ErrorDelPuente(-32007, 'El código no sirve: pedile otro al administrador.');
            }
            if (p.clave.length < 15) throw new ErrorDelPuente(-32007, 'La clave tiene que tener al menos 15 caracteres.');
            intentosFallidos = 0;
            codigoUsado = true;
            return { sesion: cambiarSesion({ estado: 'activa', usuario: 'nuevo', motivo: undefined }) };
        },
        // Pieza A (ADR-0002): bloquear y desbloquear valen con cuenta y sin ella; sin la pieza no hay qué bloquear.
        'auth.lock': () => {
            exigirDesbloqueoDelSistema();
            const actual = sesionSimulada();
            if (actual.estado !== 'activa') return { sesion: actual };
            if (actual.desbloqueoLocal !== 'activado') throw new ErrorDelPuente(-32007, 'Este teléfono no tiene bloqueo de pantalla: no se puede bloquear la app.');
            return { sesion: cambiarSesion({ estado: 'bloqueada', motivo: 'Desbloqueá con la seguridad del teléfono.' }) };
        },
        // Con «sistema» el cascarón ya lo activó solo en el primer arranque: no hay oferta y la llamada no cambia nada.
        'auth.enableUnlock': () => {
            exigirDesbloqueoDelSistema();
            return { sesion: sesionSimulada() };
        },
        'auth.unlock': () => {
            if (sesionSimulada().estado !== 'bloqueada') return { sesion: sesionSimulada() };
            if (config.sesionFalla === 'cancelar') throw new ErrorDelPuente(-32006, 'Cancelaste el desbloqueo.');
            return { sesion: cambiarSesion({ estado: 'activa', motivo: undefined }) };
        },
        'auth.signOut': () => {
            exigirCuenta();
            // P4 — Cerrar sesión no borra pendientes: quedan con su dueño.
            const pendientesConservados = datos.outbox.length;
            // El desbloqueo es del cascarón, no de la cuenta: cerrar sesión no lo cambia.
            return { sesion: cambiarSesion({ estado: 'sinCuenta', usuario: undefined, motivo: undefined }), pendientesConservados };
        }
    };
    const capacidadDe = {
        'device.info': 'device.info', 'network.status': 'network.status',
        'camera.capture': 'camera.capture', 'camera.discard': 'camera.capture', 'camera.pending': 'camera.capture',
        'auth.status': 'auth.session', 'auth.signIn': 'auth.session', 'auth.enableUnlock': 'auth.session',
        'auth.signInWithPassword': 'auth.session', 'auth.signInWithCode': 'auth.session', 'auth.takeSignupCode': 'auth.session', 'auth.lock': 'auth.session',
        'auth.unlock': 'auth.session', 'auth.signOut': 'auth.session'
    };

    // Folio 038 (red) — Doble cerrojo, como DespachadorDelPuente: un método que ejecuta una acción no permitida se
    // rechaza con AccionBloqueada (-32005) aunque el contenido no haya deshabilitado el botón.
    const metodosDeAccion = { 'documents.put': 'documentos.guardar', 'documents.delete': 'documentos.guardar',
        'encuestas.enqueueRespuesta': 'formulario.enviar', 'outbox.sendNow': 'outbox.enviarAhora', 'sync.run': 'sync.sincronizar', 'auth.signIn': 'sesion.ingresar',
        'auth.signInWithPassword': 'sesion.ingresar', 'auth.signInWithCode': 'sesion.ingresar', 'referencias.actualizar': 'referencias.actualizar' };
    // T1-6 — Las colecciones que empiezan con «_» son del cascarón (como DespachadorDelPuente).
    for (const metodo of ['documents.put', 'documents.delete']) {
        const ejecutar = metodos[metodo];
        metodos[metodo] = p => {
            if (String(p.coleccion).startsWith('_')) throw new ErrorDelPuente(-32602, 'La colección «' + p.coleccion + '» es del cascarón: el contenido no la escribe.');
            return ejecutar(p);
        };
    }
    // T1-6 — Como la guardia: una vez por minuto se reevalúa, para que una vigencia que vence se note sola.
    setInterval(() => emitirAcciones(), 60000);
    for (const [metodo, accion] of Object.entries(metodosDeAccion)) {
        const ejecutar = metodos[metodo];
        metodos[metodo] = p => {
            const e = evaluar(politica().find(x => x.accion === accion));
            if (!e.permitida) throw new ErrorDelPuente(-32005, e.motivo);
            return ejecutar(p);
        };
    }

    // Estado combinado: el de ?estado=, o el que se deduce de ?red= (como el esqueleto del cascarón).
    function rechazadas() { return Number(config.rechazadas) || 0; }
    function estadoDeRed() { return config.estado || (config.red === '1' ? 'enLinea' : 'sinRed'); }
    // TransicionesDeRed.MotivoDe (DISENO §2.1): el texto que el cascarón manda en «motivo».
    function motivoDeRed() {
        return { sinRed: 'Sin conexión. Lo que hagas se guarda y se envía cuando vuelva.',
            redSinServidor: 'Hay red pero el servidor no responde. Reintentando…', enLineaMedida: 'Datos móviles' }[estadoDeRed()];
    }

    // Core/Red/PoliticaDeAcciones.cs (AccionesDelFramework) y Shell/Hosting/AccionesDeLaApp.cs (AccionesDeLaPoc),
    // copiadas a mano: si cambian allá, cambian acá. T1-6: la vigencia del plan es de 5 minutos, como en la PoC.
    function politica() {
        return [
            { accion: 'documentos.guardar', clase: 'soloLocal' },
            { accion: 'formulario.enviar', clase: 'encolable' },
            { accion: 'outbox.enviarAhora', clase: 'soloEnLinea' },
            { accion: 'sync.sincronizar', clase: 'soloEnLinea' },
            { accion: 'sesion.ingresar', clase: 'soloEnLinea' },
            { accion: 'referencias.actualizar', clase: 'soloEnLinea' },
            { accion: 'actas.alta', clase: 'soloEnLinea', deLaApp: true },
            { accion: 'actas.altaConPlan', clase: 'encolableConDatosVigentes', deLaApp: true, vigencias: [{ conjunto: 'plan', minutos: 5 }] },
            { accion: 'jornada.terminar', clase: 'soloEnLinea', deLaApp: true, outboxVacio: true }
        ];
    }
    function emitirAcciones() { emitir('actions.changed', { acciones: politica().map(evaluar) }); }
    // Core/Red/PoliticaDeAcciones.cs → EvaluadorDeAcciones.Evaluar, copiado a mano (DISENO §4.3).
    function evaluar(a) {
        const red = estadoDeRed();
        const s = sesionSimulada();
        const dispositivo = s.modo === 'dispositivo';
        // Pieza A: sin cuenta también se bloquea; bloqueada, la entrada está cerrada.
        const abiertaSinCuenta = dispositivo && s.estado !== 'bloqueada';
        const entradaAbierta = abiertaSinCuenta || ['activa', 'vencida', 'revocada'].includes(s.estado);
        const sesionValida = abiertaSinCuenta || s.estado === 'activa';
        const conServidor = red === 'enLinea' || red === 'enLineaMedida';
        const sinServidor = red === 'sinRed' ? 'Sin conexión' : 'El servidor no responde';
        const sinEntrada = s.estado === 'bloqueada' ? 'Desbloqueá la app'
            : s.estado === 'ingresando' ? (s.modo === 'oidc' ? 'Completá el ingreso en el navegador' : 'Ingresando')
            : 'Ingresá con tu cuenta';
        // En el puente, encolableConDatosVigentes se informa como encolable (compatibilidad con contenidos < 1.4).
        const clase = a.clase === 'encolableConDatosVigentes' ? 'encolable' : a.clase;
        const r = (permitida, quedaPendiente, motivo) =>
            Object.assign({ accion: a.accion, clase: clase, permitida: permitida, quedaPendiente: quedaPendiente }, motivo ? { motivo: motivo } : {});

        if (a.accion === 'sesion.ingresar') {
            if (dispositivo) return r(false, false, 'Esta app no usa cuenta');
            if (s.estado === 'activa') return r(false, false, 'Ya ingresaste');
            if (!entradaAbierta && s.estado !== 'sinCuenta') return r(false, false, sinEntrada);
            return conServidor ? r(true, false) : r(false, false, sinServidor);
        }
        if (!entradaAbierta) return r(false, false, sinEntrada);
        // T1-6 — Requisitos: datos de referencia vigentes y outbox vacío (EvaluadorDeAcciones).
        for (const v of (a.vigencias || [])) {
            const c = datos.referencias[v.conjunto];
            if (!c) return r(false, false, 'Faltan los datos de «' + v.conjunto + '»: bajalos con conexión');
            if (Date.parse(c.bajadoEl) - Date.now() > 60000) return r(false, false, 'La hora del teléfono cambió: actualizá los datos con conexión');
            if (Date.now() - Date.parse(c.bajadoEl) > v.minutos * 60000) return r(false, false, 'Los datos de «' + v.conjunto + '» vencieron: actualizalos con conexión');
        }
        if (a.outboxVacio && datos.outbox.length > 0)
            return r(false, false, datos.outbox.length === 1 ? 'Queda 1 envío pendiente' : 'Quedan ' + datos.outbox.length + ' envíos pendientes');
        if (a.clase === 'soloLocal') return r(true, false);
        if (a.clase === 'encolable' || a.clase === 'encolableConDatosVigentes') {
            if (red === 'sinRed') return r(true, true, 'Sin conexión: se guarda y se envía cuando vuelva');
            if (red === 'redSinServidor') return r(true, true, 'El servidor no responde: se guarda y se envía cuando responda');
            if (!sesionValida) return r(true, true, 'Se guarda; se envía cuando vuelvas a ingresar');
            return r(true, false);
        }
        if (!conServidor) return r(false, false, sinServidor);
        if (!sesionValida) return r(false, false, 'Tu sesión venció: ingresá de nuevo');
        if (a.clase === 'soloWiFi' && red === 'enLineaMedida') return r(false, false, 'Sólo con WiFi');
        return r(true, false);
    }

    // Lo que hace el sincronizador del cascarón al enviar: la fila sale y el conteo baja. Devuelve cuántas salieron.
    function vaciarOutbox() {
        const salieron = datos.outbox.length;
        const claves = datos.outbox.map(f => f.claveIdempotencia);
        datos.enviados = (datos.enviados || []).concat(claves.map(clave => ({ clave, enviadoEn: Date.now() })));
        datos.outbox.length = 0;
        guardar();
        if (salieron > 0) { emitir('outbox.changed', { pendientes: 0, rechazadas: rechazadas(), enviando: 0, claves }); emitirAcciones(); }
        return salieron;
    }

    // Cambió la red: network.changed, actions.changed y, si volvió el servidor con sesión válida, la reconexión
    // automática del cascarón (SincronizadorDelOutbox): lo pendiente sale solo, sin que nadie toque nada.
    function avisarCambioDeRed(antes) {
        const ahora = estadoDeRed();
        emitir('network.changed', Object.assign({ conectado: config.red === '1', estado: ahora }, motivoDeRed() ? { motivo: motivoDeRed() } : {}));
        emitir('actions.changed', { acciones: politica().map(evaluar) });
        const conServidor = e => e === 'enLinea' || e === 'enLineaMedida';
        const s = sesionSimulada();
        // Sin cuenta, lo pendiente sale aunque la app esté bloqueada (ADR-0002, pieza A); con cuenta, con la sesión activa.
        if (!conServidor(antes) && conServidor(ahora) && (s.modo === 'dispositivo' || s.estado === 'activa')) {
            setTimeout(vaciarOutbox, 300);
        }
    }

    // --- Folio 038: sesión (sección del constructor de autenticación) -----------------------------------------
    // ?sesion=dispositivo | dispositivo-bloqueada | api-<estado> | oidc-<estado> fija el estado inicial; después cambia
    // con auth.* y puenteSimulado.cambiarSesion. modoDeIngreso sale del modo (api: formulario, oidc: navegador), como en
    // el cascarón. Sin prefijo (p. ej. ?sesion=activa) se toma como oidc, igual que antes de que existiera el modo api.
    // ?desbloqueo= es la pieza A del cascarón (FcDesbloqueo): «sistema» deja el desbloqueo «activado» desde el primer
    // arranque, en todos los modos; «ninguno» (por defecto), «noDisponible» y sin motivo. Una sesión inicial bloqueada
    // sólo existe con la pieza, así que la implica.
    let sesion = null;
    const PAR_DE_DEMOSTRACION = { usuario: 'encuestador', clave: 'demo-encuestador' };   // no es una credencial real
    const MAXIMO_DE_INTENTOS = 5;
    // Primera entrada (puente 2.8.0): el código de alta de demostración de auth.signInWithCode, de un solo uso.
    const CODIGO_DE_DEMOSTRACION = 'DEMA-2026-ABCD';
    let codigoUsado = false;
    let intentosFallidos = 0;
    const DESBLOQUEO = config.desbloqueo === 'sistema' || /(^|-)bloqueada$/.test(config.sesion) ? 'sistema' : 'ninguno';
    const DESBLOQUEO_LOCAL = DESBLOQUEO === 'sistema' ? 'activado' : 'noDisponible';
    // Mientras está bloqueada sólo pasan éstos (y auth.*): el saludo, el aviso de listo y lo que no muestra datos.
    const PERMITIDOS_BLOQUEADA = ['bridge.handshake', 'bridge.ready', 'device.info', 'network.status', 'outbox.status', 'actions.policy'];
    const MENSAJE_BLOQUEADA = 'La app está bloqueada: desbloqueala con la seguridad del teléfono.';
    // Los textos del cascarón para la cámara, copiados tal cual.
    const MENSAJE_CAMARA_NEGADA = 'Sin permiso para usar la cámara, no se puede sacar la foto. Podés volver a intentarlo.';
    const MENSAJE_CAMARA_NEGADA_SIEMPRE = 'La app no tiene permiso para usar la cámara. Para sacar la foto, activalo en Ajustes > Apps > esta app > Permisos > Cámara.';
    const MENSAJE_SIN_CAMARA = 'Este teléfono no tiene una cámara que la app pueda usar.';

    // Puente 2.2 — Fotos sacadas (esperan envío o descarte), descartadas y enviadas (id → clave). Las sacadas se guardan
    // con los datos (localStorage), como en el cascarón: un borrador que sobrevive a una recarga las sigue nombrando.
    const fotosSacadas = new Map(Object.entries(datos.fotosSacadas || {}));
    const guardarFotos = () => { datos.fotosSacadas = Object.fromEntries(fotosSacadas); guardar(); };
    function sacarFoto(maxLado, calidad) {
        // Como si la cámara diera 4000 × 3000 y el cascarón la achicara hasta maxLado (nunca la agranda).
        const ancho = Math.min(4000, maxLado), alto = Math.round(ancho * 3 / 4);
        datos.numeroDeFoto = (datos.numeroDeFoto || 0) + 1;
        const id = 'foto-sim-' + datos.numeroDeFoto;
        const foto = { id: id, tipo: 'image/jpeg', ancho: ancho, alto: alto, bytes: Math.round(ancho * alto * calidad / 400), miniatura: miniaturaSimulada(datos.numeroDeFoto) };
        fotosSacadas.set(id, foto);
        guardarFotos();
        return foto;
    }
    const fotosDescartadas = [];
    let diagnosticosAbiertos = 0;
    // Puente 2.4: captura de fallas.
    const CLAVE_CIERRE_VISTO = 'puente-simulado.cierreVisto';
    if (consulta.has('reiniciar') || consulta.has('cierre')) sessionStorage.removeItem(CLAVE_CIERRE_VISTO);
    const TEXTOS_DEL_CIERRE = {   // CausaDeCierre.Texto (Core/Fallas)
        bajoMemoria: 'el teléfono se quedó sin memoria y el sistema la cerró',
        fallaNativa: 'falló una parte nativa de la app',
        anr: 'dejó de responder y el sistema la cerró',
        fallaAdministrada: 'tuvo un error y se cerró',
        otro: 'el sistema la cerró'
    };
    const CODIGOS_DEL_CIERRE = { bajoMemoria: 3, fallaNativa: 5, anr: 6, fallaAdministrada: 4, otro: 13 };   // ApplicationExitInfo
    const fallasDelContenido = [];
    let cierresPedidos = 0;
    // El esquema de Core/Configuracion/ajustes.demo.json y una capa del administrador de ejemplo: un fijo con motivo, un
    // sugerido y un «volver a lo sugerido» ya aplicado (el aviso). Fijo > usuario > sugerido > defecto (K2-1).
    const ESQUEMA_DE_AJUSTES = [
        { clave: 'sync.automatica', tipo: 'bool', defecto: true },
        { clave: 'sync.red', tipo: 'opcion', opciones: ['solo_wifi', 'cualquiera', 'sistema'], defecto: 'solo_wifi' },
        { clave: 'envio.appCerrada', tipo: 'bool', defecto: false },
        { clave: 'envio.red', tipo: 'opcion', opciones: ['solo_wifi', 'cualquiera', 'sistema'], defecto: 'solo_wifi' },
        { clave: 'sync.segundoPlano', tipo: 'opcion', opciones: ['apagado', 'cualquiera', 'wifi'], defecto: 'apagado' },
        { clave: 'ui.tema', tipo: 'opcion', opciones: ['sistema', 'claro', 'oscuro'], defecto: 'sistema', libre: true },
        { clave: 'ui.tamanoLetra', tipo: 'opcion', opciones: ['normal', 'grande', 'muy_grande'], defecto: 'normal', libre: true },
        { clave: 'ui.idioma', tipo: 'opcion', opciones: ['es'], defecto: 'es', libre: true },
        { clave: 'config.acceso', tipo: 'opcion', opciones: ['abierta', 'cerrada'], defecto: 'abierta' },
    ];
    const CAPA_DEL_ADMINISTRADOR = {
        'envio.appCerrada': { valor: true, modo: 'fijo', motivo: 'Política del área' },
        'sync.red': { valor: 'cualquiera', modo: 'sugerido', motivo: 'Recomendado por el área' },
    };
    if (config.acceso === 'cerrada') CAPA_DEL_ADMINISTRADOR['config.acceso'] = { valor: 'cerrada', modo: 'fijo', motivo: 'Equipo compartido' };
    const eleccionesDelUsuario = {};
    const avisosDeConfiguracion = [{ id: 'aviso-1', clave: 'sync.red', texto: 'El administrador volvió «Red para sincronizar» a lo sugerido.', fecha: new Date().toISOString() }];
    function ajusteResuelto(d) {
        const admin = CAPA_DEL_ADMINISTRADOR[d.clave];
        const usuario = eleccionesDelUsuario[d.clave];
        const base = { clave: d.clave, libre: !!d.libre };
        if (admin && admin.modo === 'fijo') return Object.assign(base, { valor: admin.valor, modo: 'fijo', motivo: admin.motivo });
        if (usuario) return Object.assign(base, { valor: usuario.valor, modo: 'usuario', fecha: usuario.fecha });
        if (admin) return Object.assign(base, { valor: admin.valor, modo: 'sugerido' });
        return Object.assign(base, { valor: d.defecto, modo: 'defecto' });
    }
    function exigirPuente25(metodo) {
        const [mayor, menor] = config.puente.split('.').map(Number);
        if (mayor === 2 && menor < 5) throw new ErrorDelPuente(-32601, 'Método inexistente: ' + metodo);
    }
    function exigirPuente24(metodo) {
        const [mayor, menor] = config.puente.split('.').map(Number);
        if (mayor === 2 && menor < 4) throw new ErrorDelPuente(-32601, 'Método inexistente: ' + metodo);
    }
    const fotosEnviadas = new Map();
    // La miniatura: un JPEG chico dibujado en un canvas, distinto por foto. La foto completa no se simula.
    function miniaturaSimulada(numero) {
        const lienzo = document.createElement('canvas');
        lienzo.width = 96; lienzo.height = 72;
        const g = lienzo.getContext('2d');
        g.fillStyle = ['#2E6F9E', '#3C8D5A', '#9E5A2E'][(numero - 1) % 3];
        g.fillRect(0, 0, 96, 72);
        g.fillStyle = '#FFFFFF';
        g.font = 'bold 28px sans-serif';
        g.textAlign = 'center'; g.textBaseline = 'middle';
        g.fillText(String(numero), 48, 36);
        return lienzo.toDataURL('image/jpeg', 0.7);
    }
    function sesionSimulada() {
        if (sesion) return sesion;
        if (config.sesion === 'dispositivo' || config.sesion === 'dispositivo-bloqueada') {
            return (sesion = { modo: 'dispositivo', estado: config.sesion === 'dispositivo' ? 'activa' : 'bloqueada', desbloqueoLocal: DESBLOQUEO_LOCAL });
        }
        const partes = /^(api|oidc)-(.+)$/.exec(config.sesion);
        const modo = partes ? partes[1] : 'oidc';
        const estado = partes ? partes[2] : config.sesion;
        const motivos = { vencida: 'Tu sesión venció: ingresá para enviar lo pendiente.', revocada: 'El servidor cerró tu sesión: ingresá de nuevo para enviar lo pendiente.' };
        return (sesion = {
            modo: modo, estado: estado, usuario: estado === 'sinCuenta' ? undefined : 'encuestador',
            desbloqueoLocal: DESBLOQUEO_LOCAL,
            motivo: motivos[estado],
            modoDeIngreso: modo === 'api' ? 'formulario' : 'navegador'
        });
    }

    // Ingresar y cerrar sesión valen igual con api y con oidc; en modo dispositivo no hay cuenta.
    function exigirCuenta() {
        if (sesionSimulada().modo === 'dispositivo') throw new ErrorDelPuente(-32007, 'Esta app no usa cuenta.');
    }

    // Sin la pieza A (FcDesbloqueo=Ninguno) el cascarón no tiene el desbloqueo: CapacidadNoDisponible.
    function exigirDesbloqueoDelSistema() {
        if (DESBLOQUEO !== 'sistema') throw new ErrorDelPuente(-32002, 'Esta app no usa la seguridad del teléfono para abrirse.');
    }

    // La puerta del cascarón: bloqueada, los métodos de datos (lecturas incluidas) se rechazan, con cuenta o sin ella.
    // Como PuertaDelDesbloqueo.Rechaza: depende sólo del estado y del método, no de que el catálogo traiga auth.session.
    function exigirDesbloqueada(metodo) {
        if (metodo.startsWith('auth.') || PERMITIDOS_BLOQUEADA.includes(metodo)) return;
        if (sesionSimulada().estado === 'bloqueada') throw new ErrorDelPuente(-32005, MENSAJE_BLOQUEADA);
    }

    // Como SesionDelUsuario.Publicar: auth.changed y, como la guardia escucha la sesión, actions.changed.
    function cambiarSesion(cambios) {
        sesion = Object.assign({}, sesionSimulada(), cambios);
        for (const k of Object.keys(sesion)) if (sesion[k] === undefined) delete sesion[k];
        emitir('auth.changed', { sesion: sesion });
        emitir('actions.changed', { acciones: politica().map(evaluar) });
        return sesion;
    }

    async function call(sobreTexto) {
        const sobre = JSON.parse(sobreTexto);
        llamadas.push(sobre);
        const responder = cuerpo => JSON.stringify(Object.assign({ jsonrpc: '2.0', v: config.puente, id: sobre.id }, cuerpo));
        try {
            if (sobre.jsonrpc !== '2.0' || typeof sobre.method !== 'string' || typeof sobre.id !== 'string') {
                throw new ErrorDelPuente(-32600, 'Sobre inválido.');
            }
            if (String(sobre.v).split('.')[0] !== config.puente.split('.')[0]) {
                throw new ErrorDelPuente(-32001, 'El contenido espera el puente ' + sobre.v + ' y este es ' + config.puente + '.');
            }
            const metodo = metodos[sobre.method];
            if (!metodo) throw new ErrorDelPuente(-32601, 'Método inexistente: ' + sobre.method);
            if (capacidadDe[sobre.method] && !tiene(capacidadDe[sobre.method])) {
                throw new ErrorDelPuente(-32002, 'Capacidad no disponible: ' + sobre.method);
            }
            exigirDesbloqueada(sobre.method);
            return responder({ result: await metodo(sobre.params || {}) });
        } catch (e) {
            return responder({ error: Object.assign({ code: e.code || -32603, message: e.message }, e.data ? { data: e.data } : {}) });
        }
    }

    function emitir(metodo, params) {
        // Como el cascarón con puenteRecibirEvento: un sobre sin id.
        setTimeout(() => window.puenteRecibirEvento && window.puenteRecibirEvento({ jsonrpc: '2.0', v: config.puente, method: metodo, params: params }), 0);
    }

    if (config.sinpuente !== '1') {
        window.HybridWebView = {
            // Firma de HybridWebView: InvokeDotNet(nombreDelMétodo, [parámetros]). El cascarón sólo registra «Call».
            InvokeDotNet: async (nombre, parametros) => {
                if (nombre !== 'Call') throw new Error('El cascarón sólo expone Call(sobre); se pidió ' + nombre + '.');
                return call(parametros[0]);
            }
        };
    }

    window.puenteSimulado = {
        config: config,
        llamadas: llamadas,
        outbox: () => datos.outbox,
        documentos: () => datos.documentos,
        listo: () => listo,
        emitir: emitir,
        cambiarRed: conectado => {
            const antes = estadoDeRed();
            config.red = conectado ? '1' : '0'; config.estado = '';
            avisarCambioDeRed(antes);
        },
        // Folio 038: la sesión cambia sin que el contenido la pida (p. ej. {estado: 'vencida'} o {estado: 'bloqueada'}).
        cambiarSesion: cambios => cambiarSesion(cambios),
        sesion: () => sesionSimulada(),
        // Pieza A: «ninguno» o «sistema» (ver ?desbloqueo=).
        desbloqueo: () => DESBLOQUEO,
        // Puente 2.2: ids de las fotos sacadas (sin enviar ni descartar), descartadas y enviadas.
        fotos: () => ({ sacadas: [...fotosSacadas.keys()], descartadas: fotosDescartadas.slice(), enviadas: [...fotosEnviadas.keys()] }),
        // Puente 2.4: cambia ?camaraFalla= sin recargar (p. ej. 'muere' para la tercera foto, '' para volver a la normal).
        fallaDeCamara: falla => { config.camaraFalla = falla; sessionStorage.setItem(CLAVE_CONFIG, JSON.stringify(config)); },
        capturaPendiente: () => datos.camaraPendiente || null,
        // Puente 2.3: cuántas veces el contenido pidió la pantalla Diagnóstico (diagnostics.open).
        diagnosticos: () => diagnosticosAbiertos,
        // Puente 2.4: las fallas que anotó el contenido (diagnostics.reportFault) y cuántas veces pidió el cierre anterior.
        fallasDelContenido: () => fallasDelContenido.slice(),
        cierresPedidos: () => cierresPedidos,
        // Folio 038: estado combinado explícito (p. ej. 'redSinServidor': hay red pero el servidor no responde).
        cambiarEstadoDeRed: estado => {
            const antes = estadoDeRed();
            config.estado = estado; config.red = estado === 'sinRed' ? '0' : '1';
            avisarCambioDeRed(antes);
        },
        // Tema en vivo: el sistema cambia de tema con la app abierta. Hace lo mismo que el cascarón
        // (Shell/Estilo/TemaDelCascaron, ResolucionDelTema.ScriptAlContenido): con «sistema», le pasa el tema a js/tema.js.
        cambiarTemaDelSistema: oscuro => {
            const tema = window.uicascaronTema;
            if (!tema || tema.valor() !== 'sistema') return false;
            tema.sistema(!!oscuro);
            return true;
        }
    };
    console.log('puente simulado: ' + JSON.stringify(config));
})();
