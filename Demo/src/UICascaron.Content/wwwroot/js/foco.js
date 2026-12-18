// Foco y desplazamiento de las páginas del contenido. Va en un archivo propio: la CSP no permite scripts en línea.
// Lo usa Foco.cs con JS interop («import» de un módulo del mismo origen).

/** Lleva el foco al elemento, sin desplazar la vista. Un botón deshabilitado no se enfoca. */
export function enfocar(selector) {
    const elemento = document.querySelector(selector);
    if (elemento && !elemento.disabled) elemento.focus({ preventScroll: true });
}

/** Vuelve el área que se desplaza al principio y lleva el foco al título (al cambiar de paso). */
export function alInicio(selectorDelTitulo) {
    const principal = document.querySelector('main');
    if (principal) principal.scrollTop = 0;
    window.scrollTo(0, 0);
    enfocar(selectorDelTitulo);
}

/** Copia un texto al portapapeles. Devuelve false si el navegador no lo permite. */
export async function copiar(texto) {
    try {
        await navigator.clipboard.writeText(texto);
        return true;
    } catch {
        return false;
    }
}
