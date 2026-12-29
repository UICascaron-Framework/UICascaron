// Tema del contenido. El PO, 20/12/2026 (pregunta 5): el tema es del usuario, por accesibilidad; claro u oscuro.
// Script clásico y sin dependencias, en el <head> antes de las hojas: pone html[data-theme="dark"] antes del primer
// pintado desde lo guardado (sin destello claro), sigue a prefers-color-scheme en vivo con «sistema» y expone
// aplicar(valor), que TemaDelContenido llama con el valor resuelto de ui.tema cada vez que cambia.
// sistema(oscuro) lo llama el cascarón cuando el sistema cambia de tema con la app abierta: en Android la actividad no
// se recrea y el WebView sigue respondiendo prefers-color-scheme con el tema del arranque. Lo que dice el cascarón
// rige hasta que la media query vuelva a cambiar.
(function () {
    'use strict';
    var CLAVE = 'uicascaron.tema';
    var sistema = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
    var actual = 'sistema';
    var delCascaron = null;   // null: manda la media query; true o false: el tema del sistema que vio el cascarón
    try { actual = localStorage.getItem(CLAVE) || 'sistema'; } catch (e) { /* sin almacenamiento: sigue al sistema */ }

    function pintar() {
        var oscuro = actual === 'oscuro' || (actual === 'sistema' && sistemaOscuro());
        if (oscuro) document.documentElement.setAttribute('data-theme', 'dark');
        else document.documentElement.removeAttribute('data-theme');
    }

    function sistemaOscuro() {
        return delCascaron !== null ? delCascaron : (!!sistema && sistema.matches);
    }
    function alCambiarLaMedia() { delCascaron = null; pintar(); }
    pintar();
    if (sistema) {
        if (sistema.addEventListener) sistema.addEventListener('change', alCambiarLaMedia);
        else if (sistema.addListener) sistema.addListener(alCambiarLaMedia);
    }

    window.uicascaronTema = {
        /** Valor resuelto de ui.tema: «sistema», «claro» u «oscuro» (otro valor cuenta como «sistema»). */
        aplicar: function (valor) {
            actual = valor === 'claro' || valor === 'oscuro' ? valor : 'sistema';
            try { localStorage.setItem(CLAVE, actual); } catch (e) { /* se aplica igual */ }
            pintar();
        },
        /** El tema del sistema que ve el cascarón (true: oscuro). Con «claro» u «oscuro» elegidos no cambia nada. */
        sistema: function (oscuro) {
            delCascaron = !!oscuro;
            pintar();
        },
        valor: function () { return actual; }
    };
})();
