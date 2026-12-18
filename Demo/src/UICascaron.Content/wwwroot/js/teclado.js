// Teclado en pantalla: con el teclado abierto se ocultan las pestañas de abajo (app.css, html[data-teclado]), para
// que el campo con foco y las acciones del formulario tengan lugar. Archivo propio del mismo origen: la CSP
// (script-src 'self') no permite scripts en línea.
//
// Se detecta con window.visualViewport: el teclado achica la vista visual. Según cómo lo maneje el WebView, la vista
// de diseño (innerHeight) queda igual o se achica con ella; por eso la referencia es el mayor alto visto con este
// ancho, y no sólo innerHeight. Abierto = foco en un campo de texto y vista visual por debajo del UMBRAL de esa
// referencia (el zoom con los dedos no cuenta: se compensa con scale). Sin visualViewport no hace nada.
(function () {
    'use strict';
    var vista = window.visualViewport;
    if (!vista) return;

    var UMBRAL = 0.75;
    var SIN_TECLADO = { button: 1, checkbox: 1, color: 1, file: 1, hidden: 1, image: 1, radio: 1, range: 1, reset: 1, submit: 1 };
    var ancho = window.innerWidth;
    var altoDeReferencia = window.innerHeight;

    function esCampoDeTexto(elemento) {
        if (!elemento || !elemento.tagName) return false;
        var etiqueta = elemento.tagName.toLowerCase();
        if (etiqueta === 'textarea' || etiqueta === 'select') return true;
        if (etiqueta === 'input') return !SIN_TECLADO[(elemento.getAttribute('type') || 'text').toLowerCase()];
        return elemento.isContentEditable === true;
    }

    function evaluar() {
        // Al girar el teléfono cambia el ancho: la referencia vuelve a empezar.
        if (window.innerWidth !== ancho) {
            ancho = window.innerWidth;
            altoDeReferencia = window.innerHeight;
        }
        altoDeReferencia = Math.max(altoDeReferencia, window.innerHeight);
        var alto = vista.height * (vista.scale || 1);
        var abierto = esCampoDeTexto(document.activeElement) && alto < UMBRAL * altoDeReferencia;
        var raiz = document.documentElement;
        if (abierto) {
            if (raiz.getAttribute('data-teclado') !== 'abierto') raiz.setAttribute('data-teclado', 'abierto');
        } else if (raiz.hasAttribute('data-teclado')) {
            raiz.removeAttribute('data-teclado');
        }
    }

    vista.addEventListener('resize', evaluar);
    window.addEventListener('resize', evaluar);
    document.addEventListener('focusin', evaluar);
    // Al salir de un campo el foco todavía no cambió: se mira en la vuelta siguiente.
    document.addEventListener('focusout', function () { setTimeout(evaluar, 0); });
})();
