document.addEventListener("DOMContentLoaded", function () {
    document.addEventListener("click", function (e) {
        const btn = e.target.closest(".btn-eliminar-caracteristica");
        if (!btn) return;

        mostrarModalEliminar(btn.dataset.id, btn.dataset.nombre);
    });
});

function mostrarModalEliminar(id, nombre) {
    const modal = new bootstrap.Modal(document.getElementById("modalCambioEstado"));
    const titulo = document.getElementById("modalTitulo");
    const mensaje = document.getElementById("mensajeCambioEstado");
    const boton = document.getElementById("botonDerecho");
    const icono = document.getElementById("iconoEstado");

    titulo.textContent = "Eliminar característica";
    mensaje.textContent = `¿Eliminar "${nombre}"? También se borran los valores cargados en los productos de esta categoría. Esta acción no se puede deshacer.`;
    icono.className = "bi bi-exclamation-triangle text-warning display-4 mb-3";
    boton.className = "btn btn-danger";
    boton.textContent = "Eliminar";

    // Limpiar listeners anteriores
    boton.replaceWith(boton.cloneNode(true));
    const nuevoBoton = document.getElementById("botonDerecho");

    nuevoBoton.addEventListener("click", function () {
        nuevoBoton.innerHTML = '<i class="bi bi-arrow-repeat spin me-2"></i>Procesando...';
        nuevoBoton.disabled = true;

        document.getElementById(`eliminarCaracteristica${id}`).submit();
    }, { once: true });

    modal.show();
}
