// Desplaza una lista (ul con scroll propio) hasta su opción .resaltada, sin mover la página.
// centrar: al abrir, la deja a media lista; si no, solo lo necesario para que se vea (flechas).
window.mostrarOpcionLista = (lista, centrar) => {
    const opcion = lista?.querySelector("li.resaltada");
    if (!opcion) return;

    const arriba = opcion.offsetTop - lista.offsetTop;
    const abajo = arriba + opcion.offsetHeight;

    if (centrar)
        lista.scrollTop = arriba - (lista.clientHeight - opcion.offsetHeight) / 2;
    else if (arriba < lista.scrollTop)
        lista.scrollTop = arriba;
    else if (abajo > lista.scrollTop + lista.clientHeight)
        lista.scrollTop = abajo - lista.clientHeight;
};
