// --- Corazón de favoritos sin cambiar de página ---
// Los forms del catálogo, la ficha y /Favoritos van marcados con data-favorito:
// el POST corre por fetch (mismo endpoint, antiforgery incluido en el FormData)
// y el server responde SIEMPRE JSON { esFavorito, cantidad }. El total lo dicta
// el server: el badge de la navbar se actualiza con ese número, nunca con un
// contador local. En /Favoritos, quitar un producto saca su card de la grilla.

// Badges de favoritos (desktop): misma forma que renderiza el ViewComponent;
// de 0 a 1 el span no existe y lo recrea con los mismos estilos inline.
function actualizarBadgesDeFavoritos(cantidad) {
    document.querySelectorAll('[data-favorito-icono]').forEach(function (icono) {
        var badge = icono.querySelector('[data-favorito-badge]');
        if (cantidad > 0) {
            if (!badge) {
                badge = document.createElement('span');
                badge.className = 'position-absolute badge rounded-pill bg-danger';
                badge.style.fontSize = '0.6rem';
                badge.style.top = '15%';
                badge.style.left = '85%';
                badge.style.transform = 'translate(-50%, -50%)';
                badge.setAttribute('data-favorito-badge', '');
                icono.appendChild(badge);
            }
            badge.textContent = cantidad;
        } else if (badge) {
            badge.remove();
        }
    });
}

function pintarBotonFavorito(form, esFavorito) {
    var boton = form.querySelector('button[type="submit"]');
    if (!boton) return;

    var icono = boton.querySelector('i');
    if (icono) {
        icono.classList.toggle('bi-heart-fill', esFavorito);
        icono.classList.toggle('text-danger', esFavorito);
        icono.classList.toggle('bi-heart', !esFavorito);
    }

    var texto = esFavorito ? 'Quitar de favoritos' : 'Guardar en favoritos';
    boton.classList.toggle('es-favorito', esFavorito);
    boton.setAttribute('aria-label', texto);
    boton.setAttribute('title', texto);
    boton.setAttribute('aria-pressed', esFavorito ? 'true' : 'false');
}

// Estado vacío armado por DOM (nada de innerHTML): el server lo renderiza en
// la carga inicial, esto solo cubre cuando se quita el último desde la página.
function pintarEstadoVacioDeFavoritos() {
    var contenedor = document.getElementById('lista-favoritos');
    if (!contenedor || contenedor.querySelector('[data-favorito-card]')) return;

    contenedor.textContent = '';

    var col = document.createElement('div');
    col.className = 'col-12';

    var card = document.createElement('div');
    card.className = 'card border-0 shadow-sm text-center py-5';

    var cuerpo = document.createElement('div');
    cuerpo.className = 'card-body';

    var icono = document.createElement('i');
    icono.className = 'bi bi-heart fs-1 text-body-secondary';

    var titulo = document.createElement('h5');
    titulo.className = 'mt-3';
    titulo.textContent = 'Todavía no guardaste favoritos';

    var texto = document.createElement('p');
    texto.className = 'text-body-secondary mb-4';
    texto.textContent = 'Tocá el corazón de un producto para encontrarlo acá.';

    var enlace = document.createElement('a');
    enlace.className = 'btn btn-primary';
    enlace.href = '/Productos';
    enlace.textContent = 'Ver catálogo';

    cuerpo.append(icono, titulo, texto, enlace);
    card.appendChild(cuerpo);
    col.appendChild(card);
    contenedor.appendChild(col);
}

document.addEventListener('submit', function (e) {
    var form = e.target.closest('form[data-favorito]');
    if (!form) return;
    e.preventDefault();

    var boton = form.querySelector('button[type="submit"]');
    if (boton && boton.disabled) return;
    if (boton) boton.disabled = true; // un click = un POST (sin dobles)

    fetch(form.action, {
        method: 'POST',
        body: new FormData(form)
    })
        .then(function (respuesta) {
            return respuesta.ok ? respuesta.json() : Promise.reject(new Error('HTTP ' + respuesta.status));
        })
        .then(function (datos) {
            pintarBotonFavorito(form, datos.esFavorito);
            if (typeof datos.cantidad === 'number') {
                actualizarBadgesDeFavoritos(datos.cantidad);
            }

            if (!datos.esFavorito) {
                var card = form.closest('[data-favorito-card]');
                if (card) {
                    card.remove();
                    pintarEstadoVacioDeFavoritos();
                }
            }
        })
        .catch(function () {
            // Respuesta inesperada (caída, HTML en vez de JSON): aviso genérico,
            // nunca el detalle del error interno.
            mostrarToast('No se pudo actualizar favoritos. Probá de nuevo.', 'error');
        })
        .finally(function () {
            if (boton) boton.disabled = false;
        });
});
