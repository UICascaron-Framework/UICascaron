// Desplazamiento de la puerta de sesión (Auth/PuertaDeSesion.razor). Módulo del mismo origen: la CSP no permite guiones
// en línea. La puerta lo carga con «import» de JS interop; un nombre con puntos como «Element.prototype.scrollIntoView.call»
// no lo resuelve Blazor (busca «prototype» sobre window) y la llamada fallaba sin desplazar nada.

/** Lleva el final del elemento al borde de abajo del área que se desplaza. Espera al próximo cuadro: el aviso de error
 *  que empujó el formulario hacia abajo ya está dibujado. */
export function alFinal(elemento) {
    if (!elemento) return;
    requestAnimationFrame(() => elemento.scrollIntoView({ block: 'end' }));
}
