// Editor de correos (componente EditorCorreo): texto con formato e imágenes pegadas (Ctrl+V) o insertadas.
// Las imágenes quedan como data: URI; al enviar, CorreoService las manda como imágenes en línea (CID). Tomado de CFDISender.

const ANCHO_MAXIMO = 1400; // px: las más anchas se reducen antes de insertarlas (pesan menos en el correo)

// Firma: el logotipo a la izquierda se muestra a lo más con este ancho (y se guarda al doble para pantallas nítidas).
const ANCHO_LOGO = 180;

/**
 * conTexto = true (firma): la imagen va a la izquierda y el texto en renglones a su derecha (tabla de dos celdas,
 * que es lo que respetan Outlook y Gmail). false (mensaje): la imagen va en su propio renglón.
 */
export function iniciar(editor, barra, archivo, html, conTexto) {
    editor.innerHTML = html || "<div><br></div>";
    const insertarImagen = conTexto ? insertarImagenConTexto : insertarImagenEnRenglon;

    // Los botones no deben quitar el foco ni la selección del editor.
    barra.addEventListener("mousedown", e => {
        if (e.target.closest("button")) e.preventDefault();
    });

    barra.addEventListener("click", e => {
        const boton = e.target.closest("button[data-cmd]");
        if (!boton) return;

        const comando = boton.dataset.cmd;
        if (comando === "imagen") {
            archivo.click();
            return;
        }

        editor.focus();
        document.execCommand(comando, false, boton.dataset.valor ?? null);
        actualizarBarra(editor, barra);
    });

    barra.querySelectorAll("select[data-cmd]").forEach(lista => {
        lista.addEventListener("change", () => {
            editor.focus();
            document.execCommand(lista.dataset.cmd, false, lista.value);
        });
    });

    barra.querySelectorAll("input[type=color][data-cmd]").forEach(color => {
        // Guarda la selección antes de abrir el selector de color (al abrirlo el editor pierde el foco).
        let rango = null;
        color.addEventListener("mousedown", () => { rango = rangoActual(editor); });
        color.addEventListener("input", () => {
            restaurar(rango);
            document.execCommand("styleWithCSS", false, true);
            document.execCommand(color.dataset.cmd, false, color.value);
        });
    });

    archivo.addEventListener("change", async () => {
        for (const f of archivo.files) {
            if (f.type.startsWith("image/")) await insertarImagen(editor, f);
        }
        archivo.value = "";
    });

    // Imagen copiada (captura de pantalla, imagen de un programa): el navegador no la pega sola.
    editor.addEventListener("paste", async e => {
        const datos = e.clipboardData;
        if (!datos) return;

        const imagenes = [...datos.items].filter(i => i.kind === "file" && i.type.startsWith("image/")).map(i => i.getAsFile());
        const html = datos.getData("text/html");

        // Si trae HTML con su propia imagen (copiada de una página), se deja pegar normal.
        if (imagenes.length === 0 || (html && /<img[^>]+src=["']https?:/i.test(html))) return;

        e.preventDefault();
        for (const f of imagenes) await insertarImagen(editor, f);
    });

    editor.addEventListener("keyup", () => actualizarBarra(editor, barra));
    editor.addEventListener("mouseup", () => actualizarBarra(editor, barra));
}

/** El HTML del editor como bytes (stream): con imágenes puede pasar del límite de un mensaje de SignalR. */
export function obtener(editor) {
    return new TextEncoder().encode(editor.innerHTML);
}

function actualizarBarra(editor, barra) {
    for (const comando of ["bold", "italic", "underline", "justifyLeft", "justifyCenter", "justifyRight", "insertUnorderedList", "insertOrderedList"]) {
        const boton = barra.querySelector(`button[data-cmd="${comando}"]`);
        if (boton) boton.classList.toggle("active", document.queryCommandState(comando));
    }
}

function rangoActual(editor) {
    const seleccion = window.getSelection();
    if (!seleccion.rangeCount) return null;
    const rango = seleccion.getRangeAt(0);
    return editor.contains(rango.commonAncestorContainer) ? rango.cloneRange() : null;
}

function restaurar(rango) {
    if (!rango) return;
    const seleccion = window.getSelection();
    seleccion.removeAllRanges();
    seleccion.addRange(rango);
}

/**
 * La imagen va en su propio renglón y el cursor queda en un renglón nuevo abajo, para seguir escribiendo
 * debajo de ella (no a un lado). Si el renglón donde estaba el cursor está vacío, la imagen lo ocupa.
 */
async function insertarImagenEnRenglon(editor, archivo) {
    const { url } = await reducir(archivo, ANCHO_MAXIMO);
    editor.focus();

    // Renglón (hijo directo del editor) donde está el cursor.
    const seleccion = window.getSelection();
    let bloque = seleccion.rangeCount && editor.contains(seleccion.anchorNode) ? seleccion.anchorNode : null;
    while (bloque && bloque.parentNode !== editor) bloque = bloque.parentNode;

    const conImagen = document.createElement("div");
    const imagen = document.createElement("img");
    imagen.src = url;
    imagen.alt = "";
    imagen.style.cssText = "max-width:100%;height:auto";
    conImagen.appendChild(imagen);

    const debajo = document.createElement("div");
    debajo.appendChild(document.createElement("br"));

    const vacio = bloque && bloque.nodeType === Node.ELEMENT_NODE
        && bloque.textContent.trim() === "" && !bloque.querySelector("img");

    if (!bloque) {
        editor.append(conImagen, debajo);
    } else if (vacio) {
        bloque.replaceWith(conImagen);
        conImagen.after(debajo);
    } else {
        bloque.after(conImagen, debajo);
    }

    const rango = document.createRange();
    rango.setStart(debajo, 0);
    rango.collapse(true);
    seleccion.removeAllRanges();
    seleccion.addRange(rango);
    debajo.scrollIntoView({ block: "nearest" });
}

/**
 * Firma: imagen a la izquierda y texto a la derecha.
 * - Cursor en la celda de la imagen (sin texto): se cambia la imagen.
 * - Cursor en la celda del texto: la imagen se inserta ahí, en la línea (p. ej. un ícono).
 * - Si no hay tabla: se crea; lo que ya estaba escrito pasa a la derecha de la imagen.
 */
async function insertarImagenConTexto(editor, archivo) {
    const { url, ancho } = await reducir(archivo, ANCHO_LOGO * 2);
    editor.focus();

    const imagen = document.createElement("img");
    imagen.src = url;
    imagen.alt = "";
    if (ancho > ANCHO_LOGO) imagen.setAttribute("width", String(ANCHO_LOGO)); // Outlook ignora max-width
    imagen.style.cssText = `max-width:${ANCHO_LOGO}px;height:auto;display:block`;

    const seleccion = window.getSelection();
    const nodo = seleccion.rangeCount && editor.contains(seleccion.anchorNode) ? seleccion.anchorNode : null;
    const celda = nodo ? (nodo.nodeType === Node.ELEMENT_NODE ? nodo : nodo.parentElement).closest("td") : null;

    if (celda && editor.contains(celda)) {
        if (celda.textContent.trim() === "" && celda.querySelector("img")) {
            celda.replaceChildren(imagen);
        } else {
            imagen.style.display = "inline";
            seleccion.getRangeAt(0).insertNode(imagen);
        }
        return;
    }

    // Lo escrito (sin los renglones vacíos) se mueve a la celda del texto.
    const escrito = [...editor.childNodes];
    while (escrito.length && vacio(escrito[escrito.length - 1])) escrito.pop();
    while (escrito.length && vacio(escrito[0])) escrito.shift();

    const tabla = document.createElement("table");
    tabla.setAttribute("cellpadding", "0");
    tabla.setAttribute("cellspacing", "0");
    tabla.setAttribute("border", "0");
    const fila = tabla.insertRow();

    const celdaImagen = fila.insertCell();
    celdaImagen.style.cssText = "vertical-align:middle;padding:0 18px 0 0";
    celdaImagen.appendChild(imagen);

    const celdaTexto = fila.insertCell();
    celdaTexto.style.cssText = "vertical-align:middle";
    if (escrito.length) {
        celdaTexto.append(...escrito);
    } else {
        const renglon = document.createElement("div");
        renglon.appendChild(document.createElement("br"));
        celdaTexto.appendChild(renglon);
    }

    const despues = document.createElement("div");
    despues.appendChild(document.createElement("br"));
    editor.replaceChildren(tabla, despues);

    // Cursor al final del texto, para seguir escribiendo renglones junto a la imagen.
    const rango = document.createRange();
    rango.selectNodeContents(celdaTexto.lastChild ?? celdaTexto);
    rango.collapse(false);
    seleccion.removeAllRanges();
    seleccion.addRange(rango);
}

function vacio(nodo) {
    if (nodo.nodeType === Node.TEXT_NODE) return nodo.data.trim() === "";
    if (nodo.nodeType !== Node.ELEMENT_NODE) return true;
    return nodo.textContent.trim() === "" && !nodo.querySelector("img") && nodo.tagName !== "IMG";
}

/**
 * data: URI de la imagen y su ancho final; si es más ancha que anchoMaximo se reduce (PNG sigue PNG, lo demás JPEG).
 */
function reducir(archivo, anchoMaximo) {
    return new Promise((resolve, reject) => {
        const lector = new FileReader();
        lector.onerror = () => reject(lector.error);
        lector.onload = () => {
            const original = String(lector.result);
            const imagen = new Image();
            imagen.onerror = () => resolve({ url: original, ancho: 0 });
            imagen.onload = () => {
                if (imagen.naturalWidth <= anchoMaximo) {
                    resolve({ url: original, ancho: imagen.naturalWidth });
                    return;
                }

                const escala = anchoMaximo / imagen.naturalWidth;
                const lienzo = document.createElement("canvas");
                lienzo.width = anchoMaximo;
                lienzo.height = Math.round(imagen.naturalHeight * escala);
                lienzo.getContext("2d").drawImage(imagen, 0, 0, lienzo.width, lienzo.height);

                const png = archivo.type === "image/png";
                resolve({ url: lienzo.toDataURL(png ? "image/png" : "image/jpeg", 0.9), ancho: anchoMaximo });
            };
            imagen.src = original;
        };
        lector.readAsDataURL(archivo);
    });
}
