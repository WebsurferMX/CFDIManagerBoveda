// Dibuja un PDF dentro de la página con pdf.js (wwwroot/lib/pdfjs, 4.10.38), sin el visor del navegador:
// si este tiene activado "Descargar archivos PDF", un iframe solo muestra el botón "Abrir".
(() => {
    const base = new URL("lib/pdfjs/", document.baseURI).href;
    let libreria;

    const cargar = () => libreria ??= import(`${base}pdf.min.js`).then(pdfjs => {
        pdfjs.GlobalWorkerOptions.workerSrc = `${base}pdf.worker.min.js`;
        return pdfjs;
    }).catch(error => {
        libreria = undefined;
        throw error;
    });

    // Pone las páginas una debajo de otra al ancho del contenedor. Si mientras tanto se pide otro PDF, este se descarta.
    window.mostrarPdf = async (contenedor, url) => {
        if (!contenedor) return;

        const turno = contenedor.turnoPdf = (contenedor.turnoPdf ?? 0) + 1;
        const vigente = () => contenedor.isConnected && contenedor.turnoPdf === turno;
        contenedor.replaceChildren();
        let tarea;

        try {
            const pdfjs = await cargar();
            tarea = pdfjs.getDocument({ url: new URL(url, document.baseURI).href, standardFontDataUrl: `${base}standard_fonts/` });
            const pdf = await tarea.promise;

            for (let numero = 1; numero <= pdf.numPages && vigente(); numero++) {
                const pagina = await pdf.getPage(numero);
                const ancho = contenedor.clientWidth || 350;
                // Al menos el doble de puntos: el texto chico se lee también en pantallas normales.
                const escala = ancho / pagina.getViewport({ scale: 1 }).width * Math.max(2, window.devicePixelRatio || 1);
                const viewport = pagina.getViewport({ scale: escala });
                const lienzo = document.createElement("canvas");
                lienzo.width = Math.ceil(viewport.width);
                lienzo.height = Math.ceil(viewport.height);
                await pagina.render({ canvasContext: lienzo.getContext("2d"), viewport }).promise;
                if (vigente()) contenedor.append(lienzo);
            }
        } catch (error) {
            console.error("No se pudo mostrar el PDF", error);
            if (vigente()) {
                const aviso = document.createElement("p");
                aviso.textContent = "No se pudo mostrar el PDF";
                contenedor.replaceChildren(aviso);
            }
        } finally {
            await tarea?.destroy();
        }
    };
})();
