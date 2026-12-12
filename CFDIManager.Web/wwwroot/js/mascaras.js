// Máscaras de captura: <input data-mascara="orden|tramite">. Se aplican al escribir; Blazor recibe el valor ya
// formateado en el change. Orden (Anexo 24, NumOrden): 3 letras + 7 dígitos + "/" + 2 dígitos (ABC1234567/12).
// Trámite (NumTramite): 2 letras + 12 dígitos (AB123456789012). Folio de contabilidad electrónica: 22 dígitos.
(function () {
    const formatos = {
        orden: { letras: 3, digitos: 9, diagonal: 7 },
        tramite: { letras: 2, digitos: 12, diagonal: 0 },
        folio: { letras: 0, digitos: 22, diagonal: 0 }
    };

    function formatear(valor, f, borrando) {
        let letras = "";
        let digitos = "";

        for (const c of valor.toUpperCase()) {
            if (letras.length < f.letras) {
                if (c >= "A" && c <= "Z") letras += c;
            } else if (c >= "0" && c <= "9" && digitos.length < f.digitos) {
                digitos += c;
            }
        }

        if (!f.diagonal || digitos.length < f.diagonal || (digitos.length === f.diagonal && borrando))
            return letras + digitos;

        return letras + digitos.slice(0, f.diagonal) + "/" + digitos.slice(f.diagonal);
    }

    document.addEventListener("input", e => {
        const campo = e.target;
        const f = campo instanceof HTMLInputElement ? formatos[campo.dataset.mascara] : null;

        if (!f) return;

        const nuevo = formatear(campo.value, f, (e.inputType || "").startsWith("delete"));

        if (nuevo !== campo.value) campo.value = nuevo;
    });
})();
