// Calendario de FechaInput: dónde abrirlo. Va con position: fixed para que no lo recorte un contenedor con
// overflow: hidden (el marco de Empresas); abre hacia arriba si abajo no cabe y no se sale por la derecha.
window.cfdiFecha = {
    posicion: function (campo, alto, ancho) {
        if (!campo) {
            return null;
        }

        const r = campo.getBoundingClientRect();
        const margen = 6;
        const abajo = window.innerHeight - r.bottom;
        const arriba = abajo < alto + margen && r.top > abajo;
        const top = arriba ? Math.max(margen, r.top - alto - margen) : r.bottom + margen;
        const left = Math.max(margen, Math.min(r.left, window.innerWidth - ancho - margen));

        return { top: Math.round(top), left: Math.round(left) };
    }
};
