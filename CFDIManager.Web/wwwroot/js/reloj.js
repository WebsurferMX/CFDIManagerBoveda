// Reloj de la barra superior (RelojBarra.razor): gira las agujas cada segundo con la hora de esta computadora.
// Busca los relojes en cada vuelta porque Blazor puede volver a crear la barra al navegar.
(function () {
    const formato = new Intl.DateTimeFormat('es-MX', { dateStyle: 'full', timeStyle: 'medium' });

    function girar(reloj, nombre, grados) {
        const aguja = reloj.querySelector('[data-aguja="' + nombre + '"]');
        if (!aguja) {
            return;
        }
        const cx = aguja.dataset.cx || '50';
        const cy = aguja.dataset.cy || '50';
        aguja.setAttribute('transform', 'rotate(' + grados.toFixed(2) + ' ' + cx + ' ' + cy + ')');
    }

    function actualizar() {
        const relojes = document.querySelectorAll('.reloj-barra');
        if (relojes.length === 0) {
            return;
        }

        const ahora = new Date();
        const s = ahora.getSeconds();
        const m = ahora.getMinutes() + s / 60;
        const h = (ahora.getHours() % 12) + m / 60;
        const texto = formato.format(ahora);

        relojes.forEach(function (reloj) {
            girar(reloj, 'segundo', s * 6);
            girar(reloj, 'minuto', m * 6);
            girar(reloj, 'hora', h * 30);
            // Mes: enero arriba a la derecha, diciembre arriba; día: domingo arriba.
            girar(reloj, 'mes', (ahora.getMonth() + 1) * 30);
            girar(reloj, 'dia', ahora.getDay() * 360 / 7);
            reloj.setAttribute('title', texto);
            reloj.setAttribute('aria-label', texto);
        });
    }

    actualizar();
    setInterval(actualizar, 1000);
    document.addEventListener('DOMContentLoaded', actualizar);
})();
