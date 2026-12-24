// Confirmación de acciones destructivas del panel de tarjetas de regalo.
// El form declara el texto en data-confirmar; la CSP bloquea handlers inline.
document.addEventListener('submit', function (e) {
    const form = e.target.closest('[data-confirmar]');
    if (!form) return;
    if (!confirm(form.dataset.confirmar)) {
        e.preventDefault();
    }
});
