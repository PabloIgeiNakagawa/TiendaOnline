document.addEventListener("DOMContentLoaded", function () {
    const selectCategoria = document.querySelector('[name="CategoriaId"]');
    const contenedor = document.getElementById("contenedorCaracteristicas");
    const marcador = document.getElementById("caracteristicasCargadas");

    if (!selectCategoria || !contenedor || !marcador) return;

    const url = contenedor.dataset.url;
    const productoId = contenedor.dataset.productoId;
    const valoresIniciales = leerValoresIniciales(contenedor.dataset.valoresIniciales);
    let peticion = 0;

    function leerValoresIniciales(texto) {
        // Un POST que vuelve con errores de validación repinta el form con lo
        // que el usuario había tipeado: se superpone a los valores de la BD.
        if (!texto) return new Map();

        try {
            const lista = JSON.parse(texto);
            if (!Array.isArray(lista)) return new Map();

            return new Map(lista.map(function (item) {
                return [item.caracteristicaCategoriaId, item.valor ?? ""];
            }));
        } catch {
            return new Map();
        }
    }

    function reemplazarConMensaje(texto) {
        const mensaje = document.createElement("span");
        mensaje.className = "text-muted small";
        mensaje.textContent = texto;
        contenedor.replaceChildren(mensaje);
    }

    function renderizar(campos) {
        if (!Array.isArray(campos) || campos.length === 0) {
            reemplazarConMensaje("Esta categoría no tiene campos definidos.");
            return;
        }

        const fila = document.createElement("div");
        fila.className = "row g-3";

        campos.forEach(function (campo, indice) {
            const columna = document.createElement("div");
            columna.className = "col-12 col-md-6";

            const idInput = `caracteristica-${indice}-${campo.caracteristicaCategoriaId}`;

            const label = document.createElement("label");
            label.className = "form-label small fw-semibold";
            label.htmlFor = idInput;
            label.textContent = campo.nombre;

            const input = document.createElement("input");
            input.type = "text";
            input.className = "form-control";
            input.id = idInput;
            input.name = `Caracteristicas[${indice}].Valor`;
            input.maxLength = 200;
            input.value = valoresIniciales.get(campo.caracteristicaCategoriaId) ?? campo.valor ?? "";

            const oculto = document.createElement("input");
            oculto.type = "hidden";
            oculto.name = `Caracteristicas[${indice}].CaracteristicaCategoriaId`;
            oculto.value = String(campo.caracteristicaCategoriaId);

            columna.append(label, input, oculto);
            fila.append(columna);
        });

        contenedor.replaceChildren(fila);
    }

    async function cargar() {
        const categoriaId = selectCategoria.value;

        // Se resetea antes de pedir: si la carga falla, el POST no debe
        // interpretar que la sección se renderizó y borrar valores.
        marcador.value = "false";

        if (!categoriaId) {
            reemplazarConMensaje("Elegí una categoría para ver sus campos.");
            return;
        }

        const turno = ++peticion;
        reemplazarConMensaje("Cargando especificaciones…");

        const parametros = new URLSearchParams({ categoriaId: categoriaId });
        if (productoId) parametros.set("productoId", productoId);

        try {
            const respuesta = await fetch(`${url}?${parametros.toString()}`, {
                headers: { "Accept": "application/json" }
            });

            if (!respuesta.ok) throw new Error(`Respuesta ${respuesta.status}`);

            const campos = await respuesta.json();
            if (turno !== peticion) return; // una respuesta vieja no pisa la categoría actual

            renderizar(campos);
            marcador.value = "true";
        } catch {
            if (turno !== peticion) return;
            reemplazarConMensaje("No se pudieron cargar las especificaciones. Podés guardar igual: los valores actuales no se modifican.");
        }
    }

    selectCategoria.addEventListener("change", cargar);
    cargar();
});
