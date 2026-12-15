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

// Tabla de empresas con scroll propio: deja a media lista el renglón data-empresa=id, sin mover la página.
// marca es un elemento dentro del contenedor. Espera dos cuadros: alto-ventana (abajo) fija antes el alto de la lista.
window.mostrarEmpresaLista = (marca, id) => {
    const lista = marca?.parentElement;
    if (!lista) return;

    requestAnimationFrame(() => requestAnimationFrame(() => {
        const renglon = lista.querySelector(`tr[data-empresa="${id}"]`);
        if (!renglon) return; // no está en la búsqueda

        const r = renglon.getBoundingClientRect();
        lista.scrollTop += r.top - lista.getBoundingClientRect().top - (lista.clientHeight - r.height) / 2;
    }));
};

// Listas que llenan la ventana (8 dic 2026): un contenedor con class="alto-ventana" (y su propio overflow: auto)
// toma el alto que queda desde donde empieza hasta el fondo de la ventana. Así lo de arriba (indicadores,
// pestañas, búsqueda) queda fijo y solo se desplaza la lista. data-alto-margen="24" deja ese espacio abajo (px).
// Se recalcula al cambiar el tamaño de la ventana y cuando Blazor cambia la página (pestañas, avisos que aparecen).
(() => {
    let pendiente = false;

    const ajustar = () => {
        pendiente = false;

        for (const lista of document.querySelectorAll(".alto-ventana")) {
            if (!lista.offsetParent) continue; // oculta (otra pestaña)

            const margen = parseFloat(lista.dataset.altoMargen ?? "24");
            const arriba = lista.getBoundingClientRect().top + window.scrollY;
            const alto = `${Math.max(200, Math.floor(window.innerHeight - arriba - margen))}px`;

            if (lista.style.maxHeight !== alto) lista.style.maxHeight = alto;
        }
    };

    const programar = () => {
        if (pendiente) return;
        pendiente = true;
        requestAnimationFrame(ajustar);
    };

    window.addEventListener("resize", programar);
    // Sin "style" en el filtro: el propio ajuste no vuelve a disparar el observador.
    new MutationObserver(programar).observe(document.documentElement,
        { childList: true, subtree: true, attributes: true, attributeFilter: ["hidden", "class"] });
    programar();
})();
