// Tema del contenido. El PO, 20/12/2026 (pregunta 5): el tema es del usuario, por accesibilidad; claro u oscuro.
// Script clásico y sin dependencias, en el <head> antes de las hojas: pone html[data-theme="dark"] antes del primer
// pintado desde lo guardado (sin destello claro), sigue a prefers-color-scheme en vivo con «sistema» y expone
// aplicar(valor), que TemaDelContenido llama con el valor resuelto de ui.tema cada vez que cambia.
(function () {
    'use strict';
    var CLAVE = 'uicascaron.tema';
    var sistema = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
    var actual = 'sistema';
    try { actual = localStorage.getItem(CLAVE) || 'sistema'; } catch (e) { /* sin almacenamiento: sigue al sistema */ }

    function pintar() {
        var oscuro = actual === 'oscuro' || (actual === 'sistema' && !!sistema && sistema.matches);
        if (oscuro) document.documentElement.setAttribute('data-theme', 'dark');
        else document.documentElement.removeAttribute('data-theme');
    }

    pintar();
    if (sistema) {
        if (sistema.addEventListener) sistema.addEventListener('change', pintar);
        else if (sistema.addListener) sistema.addListener(pintar);
    }

    window.uicascaronTema = {
        /** Valor resuelto de ui.tema: «sistema», «claro» u «oscuro» (otro valor cuenta como «sistema»). */
        aplicar: function (valor) {
            actual = valor === 'claro' || valor === 'oscuro' ? valor : 'sistema';
            try { localStorage.setItem(CLAVE, actual); } catch (e) { /* se aplica igual */ }
            pintar();
        },
        valor: function () { return actual; }
    };
})();
